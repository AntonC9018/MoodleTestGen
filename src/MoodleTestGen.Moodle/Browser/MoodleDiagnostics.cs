using System.Globalization;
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

    public MoodleDiagnostics(IPage page)
    {
        _page = page;
        page.Console += (_, message) => RecordConsoleMessage(message);
        page.PageError += (_, error) => Record($"page error: {error}");
        page.Response += (_, response) => RecordResponse(response);
        page.RequestFailed += (_, request) => Record($"request failed: {request.Method} {Scrub(request.Url)} {request.Failure}");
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
        Record($"HTTP {response.Status} {response.Request.Method} {Scrub(response.Url)}");
    }

    private void Record(string text)
    {
        lock (_lock)
        {
            if (_events.Count == MaximumEvents)
            {
                _events.Dequeue();
            }
            _events.Enqueue(Scrub(text));
        }
    }

    /// <summary>Writes the bundle and returns its directory.</summary>
    public async Task<string> WriteBundleAsync(
        MoodleBrowserSession session,
        MoodleApplyStep step,
        Exception error)
    {
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var bundlePath = Path.Combine(session.Options.DiagnosticsDirectory, $"{timestamp}-{step}");
        var directory = Path.GetFullPath(bundlePath);
        CreatePrivateDirectory(directory);
        var problems = new JsonArray();

        var screenshotOptions = new PageScreenshotOptions
        {
            Path = Path.Combine(directory, "page.png"),
            FullPage = true,
        };
        await CaptureAsync(problems, "page.png", () => _page.ScreenshotAsync(screenshotOptions));
        await CaptureAsync(problems, "page.html", async () =>
        {
            var html = await _page.ContentAsync();
            var htmlPath = Path.Combine(directory, "page.html");
            await File.WriteAllTextAsync(path: htmlPath, contents: Scrub(html));
        });
        await CaptureAsync(problems, "trace.zip", async () =>
        {
            var tracePath = Path.Combine(directory, "trace.zip");
            await session.StopTracingAsync(tracePath);
        });
        var pendingJs = new JsonArray();
        await CaptureAsync(problems, "pending_js", async () =>
        {
            var pending = await _page.EvaluateAsync<string[]>(MoodleSelectors.Page.PendingJsScript);
            foreach (var item in pending)
            {
                pendingJs.Add(item);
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
            ["url"] = Scrub(_page.Url),
            ["errorType"] = error.GetType().FullName,
            ["error"] = Scrub(error.Message),
            ["pendingJs"] = pendingJs,
            ["events"] = events,
            ["captureProblems"] = problems,
        };
        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
        };
        var json = report.ToJsonString(jsonOptions);
        var reportPath = Path.Combine(directory, "diagnostics.json");
        await File.WriteAllTextAsync(path: reportPath, contents: json);
        return directory;
    }

    /// <summary>
    /// Captures one artifact. A failure to capture (e.g. the page crashed) is recorded instead of
    /// hiding the original error.
    /// </summary>
    private static async Task CaptureAsync(JsonArray problems, string artifact, Func<Task> capture)
    {
        try
        {
            await capture();
        }
        catch (PlaywrightException exception)
        {
            problems.Add($"{artifact}: {exception.Message}");
        }
    }

    private static void CreatePrivateDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
            return;
        }
        const UnixFileMode PrivateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(directory, PrivateMode);
    }

    internal static string Scrub(string text)
    {
        var pattern = SecretPattern();
        return pattern.Replace(input: text, replacement: $"$1{Redacted}");
    }

    /// <summary><c>sesskey</c> and <c>logintoken</c> in URLs, JSON, JavaScript and form fields.</summary>
    [GeneratedRegex(
        """((?:sesskey|logintoken)(?:%22|%3A|%3D|["'=:\s]|value=|name=|&quot;)*)[A-Za-z0-9]{6,}""",
        RegexOptions.IgnoreCase)]
    private static partial Regex SecretPattern();
}
