using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace MoodleTestGen.Moodle.Browser;

/// <summary>
/// Collects browser events while the automation runs and, when a step fails, writes a bundle:
/// <c>page.png</c>, <c>page.html</c>, <c>trace.zip</c> (open with <c>playwright show-trace</c>) and
/// <c>diagnostics.json</c>. Session keys are redacted from the HTML and JSON; the trace may still
/// contain session cookies, so the directory is created readable by the current user only.
/// </summary>
internal sealed partial class MoodleDiagnostics
{
    private const int MaximumEvents = 200;
    private const string Redacted = "REDACTED";

    private readonly Lock _lock = new();
    private readonly Queue<string> _events = new();
    private readonly IPage _page;
    private readonly IReadOnlyList<string> _extraSecrets;

    public MoodleDiagnostics(IPage page, IReadOnlyList<string>? extraSecrets = null)
    {
        _page = page;
        _extraSecrets = extraSecrets ?? [];
        page.Console += (_, message) => RecordConsoleMessage(message);
        page.PageError += (_, error) => Record($"page error: {error}");
        page.Response += (_, response) => RecordResponse(response);
        page.RequestFailed += (_, request) => Record($"request failed: {request.Method} {Scrub(request.Url, _extraSecrets)} {request.Failure}");
    }

    private void RecordConsoleMessage(IConsoleMessage message)
    {
        if (message.Type is not ("error" or "warning"))
        {
            return;
        }
        Record($"console {message.Type}: {message.Text}");
    }

    private void RecordResponse(IResponse response)
    {
        if (response.Status < 400)
        {
            return;
        }
        Record($"HTTP {response.Status} {response.Request.Method} {Scrub(response.Url, _extraSecrets)}");
    }

    private void Record(string text)
    {
        lock (_lock)
        {
            if (_events.Count == MaximumEvents)
            {
                _events.Dequeue();
            }
            _events.Enqueue(Scrub(text, _extraSecrets));
        }
    }

    /// <summary>Writes the bundle and returns its directory.</summary>
    public async Task<string> WriteBundleAsync(
        MoodleBrowserSession session,
        MoodleApplyStep step,
        Exception error)
    {
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var bundlePath = Path.Combine(
            path1: session.Options.DiagnosticsDirectory,
            path2: $"{timestamp}-{step}-{suffix}");
        var directory = Path.GetFullPath(bundlePath);
        CreatePrivateDirectory(directory);
        var problems = new JsonArray();

        var screenshotOptions = new PageScreenshotOptions
        {
            Path = Path.Combine(path1: directory, path2: "page.png"),
            FullPage = true,
        };
        await CaptureAsync(problems, "page.png", () => _page.ScreenshotAsync(screenshotOptions));
        await CaptureAsync(problems, "page.html", async () =>
        {
            var html = await _page.ContentAsync();
            var htmlPath = Path.Combine(path1: directory, path2: "page.html");
            await File.WriteAllTextAsync(path: htmlPath, contents: Scrub(html, _extraSecrets));
        });
        await CaptureAsync(problems, "trace.zip", async () =>
        {
            var tracePath = Path.Combine(path1: directory, path2: "trace.zip");
            await session.StopTracingAsync(tracePath);
        });
        var pendingJs = new JsonArray();
        await CaptureAsync(problems, "pending_js", async () =>
        {
            var pending = await _page.EvaluateAsync<string[]>(MoodleSelectors.Page.PendingJsScript);
            foreach (var item in pending)
            {
                pendingJs.Add(Scrub(item, _extraSecrets));
            }
        });

        var events = new JsonArray();
        lock (_lock)
        {
            foreach (var item in _events)
            {
                events.Add(item);
            }
        }
        var report = new JsonObject
        {
            ["step"] = step.ToString(),
            ["timeUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["url"] = Scrub(_page.Url, _extraSecrets),
            ["errorType"] = error.GetType().FullName,
            ["error"] = Scrub(error.Message, _extraSecrets),
            ["pendingJs"] = pendingJs,
            ["events"] = events,
            ["captureProblems"] = problems,
        };
        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
        };
        var json = report.ToJsonString(jsonOptions);
        var reportPath = Path.Combine(path1: directory, path2: "diagnostics.json");
        await File.WriteAllTextAsync(path: reportPath, contents: json);
        return directory;
    }

    /// <summary>
    /// Captures one artifact. A failure to capture (e.g. the page crashed or hung) is recorded
    /// instead of hiding the original error.
    /// </summary>
    private async Task CaptureAsync(JsonArray problems, string artifact, Func<Task> capture)
    {
        try
        {
            await capture();
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException or IOException)
        {
            var message = Scrub(exception.Message, _extraSecrets);
            problems.Add($"{artifact}: {message}");
        }
    }

    internal static void CreatePrivateDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
            return;
        }
        const UnixFileMode PrivateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(directory, PrivateMode);
        File.SetUnixFileMode(directory, PrivateMode);
    }

    internal static string Scrub(string text, IReadOnlyList<string>? extraSecrets = null)
    {
        var result = text;
        if (extraSecrets is not null)
        {
            foreach (var secret in extraSecrets)
            {
                if (string.IsNullOrEmpty(secret))
                {
                    continue;
                }
                result = result.Replace(oldValue: secret, newValue: Redacted, comparisonType: StringComparison.Ordinal);
                var htmlEncoded = WebUtility.HtmlEncode(secret);
                if (!string.Equals(htmlEncoded, secret, StringComparison.Ordinal))
                {
                    result = result.Replace(
                        oldValue: htmlEncoded,
                        newValue: Redacted,
                        comparisonType: StringComparison.Ordinal);
                }
                var urlEncoded = Uri.EscapeDataString(secret);
                if (!string.Equals(urlEncoded, secret, StringComparison.Ordinal))
                {
                    result = result.Replace(
                        oldValue: urlEncoded,
                        newValue: Redacted,
                        comparisonType: StringComparison.Ordinal);
                }
            }
        }
        result = InputTagPattern()
            .Replace(input: result, evaluator: ScrubSecretInputTag);
        result = SecretPattern()
            .Replace(input: result, replacement: $"$1{Redacted}");
        result = MoodleSessionCookiePattern()
            .Replace(input: result, replacement: $"$1{Redacted}");
        result = JsonAuthorizationPattern()
            .Replace(input: result, replacement: $"$1{Redacted}$2");
        result = HeaderAuthorizationPattern()
            .Replace(input: result, replacement: $"$1{Redacted}");
        return result;
    }

    private static string ScrubSecretInputTag(Match match)
    {
        var tag = match.Value;
        var namePattern = SecretInputNamePattern();
        if (!namePattern.IsMatch(tag))
        {
            return tag;
        }
        var valuePattern = InputValueAttributePattern();
        return valuePattern.Replace(input: tag, evaluator: valueMatch =>
        {
            var prefix = valueMatch.Groups[1].Value;
            var quote = valueMatch.Groups[2].Value;
            return $"{prefix}{quote}{Redacted}{quote}";
        });
    }

    /// <summary>HTML <c>&lt;input&gt;</c> tags, inspected for <c>sesskey</c> and <c>logintoken</c> values in any attribute order.</summary>
    [GeneratedRegex(@"<input\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InputTagPattern();

    [GeneratedRegex("""\bname\s*=\s*(?:"(?:sesskey|logintoken)"|'(?:sesskey|logintoken)'|(?:sesskey|logintoken)(?=[\s/>]))""", RegexOptions.IgnoreCase)]
    private static partial Regex SecretInputNamePattern();

    [GeneratedRegex("""(\bvalue\s*=\s*)(?:(")[^"]*"|(')[^']*'|()[^\s"'>/]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex InputValueAttributePattern();

    /// <summary><c>sesskey</c> and <c>logintoken</c> in URLs, JSON, JavaScript and form fields.</summary>
    [GeneratedRegex(
        """((?:sesskey|logintoken)(?:%22|%3A|%3D|["'=:\s]|value=|name=|&quot;)*)[A-Za-z0-9]{6,}""",
        RegexOptions.IgnoreCase)]
    private static partial Regex SecretPattern();

    /// <summary><c>MoodleSession</c> cookies in HTTP headers, URLs and JSON.</summary>
    [GeneratedRegex(
        """(\bMoodleSession[A-Za-z0-9_-]*(?:\s*=\s*|%3D|(?:%22|["'])?\s*(?::|%3A)\s*(?:%22|["'])?))[^;\s"'&<>]+""",
        RegexOptions.IgnoreCase)]
    private static partial Regex MoodleSessionCookiePattern();

    /// <summary><c>Authorization</c> headers serialized as JSON key-value pairs.</summary>
    [GeneratedRegex("""(["']Authorization["']\s*:\s*["'])[^"']+(["'])""", RegexOptions.IgnoreCase)]
    private static partial Regex JsonAuthorizationPattern();

    /// <summary><c>Authorization: ...</c> HTTP header values.</summary>
    [GeneratedRegex("""(\bAuthorization\s*:\s*)[^\r\n"']+""", RegexOptions.IgnoreCase)]
    private static partial Regex HeaderAuthorizationPattern();
}
