using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace MoodleTestGen.Moodle.Browser;

/// <summary>
/// Collects browser events while the automation runs and, when a step fails, writes a bundle:
/// <c>page.png</c>, <c>page.html</c>, <c>trace.zip</c> (open with <c>playwright show-trace</c>) and
/// <c>diagnostics.json</c>. Session keys, cookies, authorization headers and configured secrets are
/// redacted from HTML, JSON and text entries inside <c>trace.zip</c>, and the bundle directory is
/// created readable by the current user only.
/// </summary>
internal sealed partial class MoodleDiagnostics
{
    private const int MaximumEvents = 200;
    private const string Redacted = "REDACTED";

    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".bmp",
        ".woff", ".woff2", ".ttf", ".otf", ".eot",
        ".pdf", ".zip", ".gz", ".mp4", ".webm", ".ogg", ".mp3", ".wasm",
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".network", ".trace", ".stacks", ".json", ".html", ".htm",
        ".txt", ".xml", ".js", ".mjs", ".cjs", ".css", ".svg", ".csv", ".map",
    };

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
            await File.WriteAllTextAsync(
                path: htmlPath,
                contents: Scrub(html, _extraSecrets),
                cancellationToken: CancellationToken.None);
        });
        await CaptureAsync(problems, "trace.zip", async () =>
        {
            var tracePath = Path.Combine(path1: directory, path2: "trace.zip");
            var stopped = await session.StopTracingAsync(tracePath);
            if (stopped && File.Exists(tracePath))
            {
                ScrubTraceArchive(tracePath, _extraSecrets);
            }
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
        await File.WriteAllTextAsync(path: reportPath, contents: json, cancellationToken: CancellationToken.None);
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

    /// <summary>
    /// Creates an app-owned directory and enforces <c>0700</c> permissions on Unix.
    /// Do not use for user-configured parent directories that may already exist.
    /// </summary>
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

    /// <summary>
    /// Ensures the parent directory of a private file exists. Only newly created directories receive
    /// <c>0700</c> permissions on Unix; existing directories keep their current permissions.
    /// </summary>
    internal static void EnsurePrivateParentDirectory(string directory)
    {
        if (string.IsNullOrEmpty(directory) || Directory.Exists(directory))
        {
            return;
        }
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
            return;
        }
        const UnixFileMode PrivateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(directory, PrivateMode);
    }

    /// <summary>
    /// Rewrites a Playwright <c>trace.zip</c> archive in place (via temp file + atomic move),
    /// scrubbing text entries while keeping binary resources (e.g. screenshots and fonts) intact.
    /// </summary>
    internal static void ScrubTraceArchive(string tracePath, IReadOnlyList<string>? extraSecrets = null)
    {
        var fullPath = Path.GetFullPath(tracePath);
        var directory = Path.GetDirectoryName(fullPath)!;
        var fileName = Path.GetFileName(fullPath);
        var tempFileName = $".{fileName}.{Guid.NewGuid():N}.tmp";
        var tempPath = Path.Combine(path1: directory, path2: tempFileName);
        var streamOptions = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            streamOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        try
        {
            using (var sourceStream = File.OpenRead(fullPath))
            {
                using (var sourceArchive = new ZipArchive(sourceStream, ZipArchiveMode.Read))
                {
                    using (var destStream = new FileStream(tempPath, streamOptions))
                    {
                        using (var destArchive = new ZipArchive(destStream, ZipArchiveMode.Create))
                        {
                            foreach (var sourceEntry in sourceArchive.Entries)
                            {
                                CopyAndScrubEntry(sourceEntry, destArchive, extraSecrets);
                            }
                        }
                    }
                }
            }
            File.Move(sourceFileName: tempPath, destFileName: fullPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            // Never leave an unscrubbed trace archive on disk if scrubbing failed.
            TryDeleteFile(fullPath);
            throw;
        }
    }

    private static void CopyAndScrubEntry(
        ZipArchiveEntry sourceEntry,
        ZipArchive destArchive,
        IReadOnlyList<string>? extraSecrets)
    {
        var destEntry = destArchive.CreateEntry(sourceEntry.FullName, CompressionLevel.Optimal);
        destEntry.LastWriteTime = sourceEntry.LastWriteTime;
        if (sourceEntry.FullName.EndsWith('/'))
        {
            if (sourceEntry.Length == 0)
            {
                return;
            }
        }
        var extension = Path.GetExtension(sourceEntry.FullName);
        if (BinaryExtensions.Contains(extension))
        {
            using var source = sourceEntry.Open();
            using var dest = destEntry.Open();
            source.CopyTo(dest);
            return;
        }
        if (TextExtensions.Contains(extension))
        {
            using var source = sourceEntry.Open();
            using var reader = new StreamReader(source, Utf8WithoutBom);
            var text = reader.ReadToEnd();
            var scrubbed = Scrub(text, extraSecrets);
            using var dest = destEntry.Open();
            using var writer = new StreamWriter(dest, Utf8WithoutBom);
            writer.Write(scrubbed);
            return;
        }
        var bytes = ReadEntryBytes(sourceEntry);
        if (IsBinaryPayload(bytes, out var decodedText))
        {
            using var dest = destEntry.Open();
            dest.Write(bytes);
            return;
        }
        var scrubbedText = Scrub(decodedText, extraSecrets);
        using (var dest = destEntry.Open())
        {
            using (var writer = new StreamWriter(dest, Utf8WithoutBom))
            {
                writer.Write(scrubbedText);
            }
        }
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry)
    {
        using var source = entry.Open();
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static bool IsBinaryPayload(byte[] bytes, out string text)
    {
        text = "";
        if (bytes.Length == 0)
        {
            return false;
        }
        var nulIndex = Array.IndexOf(bytes, (byte) 0);
        if (nulIndex >= 0)
        {
            return true;
        }
        if (HasBinaryMagicHeader(bytes))
        {
            return true;
        }
        try
        {
            text = StrictUtf8.GetString(bytes);
            return false;
        }
        catch (DecoderFallbackException)
        {
            return true;
        }
    }

    private static bool HasBinaryMagicHeader(byte[] bytes)
    {
        ReadOnlySpan<byte> span = bytes;
        if (span.StartsWith((ReadOnlySpan<byte>) [0x89, 0x50, 0x4E, 0x47])) // PNG
        {
            return true;
        }
        if (span.StartsWith((ReadOnlySpan<byte>) [0xFF, 0xD8, 0xFF])) // JPEG
        {
            return true;
        }
        if (span.StartsWith("GIF8"u8))
        {
            return true;
        }
        if (span.StartsWith((ReadOnlySpan<byte>) [0x1F, 0x8B])) // GZIP
        {
            return true;
        }
        if (span.StartsWith((ReadOnlySpan<byte>) [0x50, 0x4B, 0x03, 0x04])) // ZIP
        {
            return true;
        }
        if (span.StartsWith("wOF"u8)) // WOFF / WOFF2
        {
            return true;
        }
        if (span.StartsWith("%PDF"u8))
        {
            return true;
        }
        return false;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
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
                var htmlEncoded = WebUtility.HtmlEncode(secret);
                var uriEncoded = Uri.EscapeDataString(secret);
                var formEncoded = WebUtility.UrlEncode(secret);
                var jsonEncoded = JsonEncodedText.Encode(secret);
                result = ReplaceSecretVariant(text: result, variant: secret);
                result = ReplaceSecretVariant(text: result, variant: htmlEncoded);
                result = ReplaceSecretVariant(text: result, variant: uriEncoded);
                result = ReplaceSecretVariant(text: result, variant: formEncoded);
                result = ReplaceSecretVariant(text: result, variant: jsonEncoded.ToString());
            }
        }
        result = InputTagPattern()
            .Replace(input: result, evaluator: ScrubSecretInputTag);
        result = SecretPattern()
            .Replace(input: result, replacement: $"$1{Redacted}");
        result = HarHeaderNameFirstPattern()
            .Replace(input: result, replacement: $"$1{Redacted}$3");
        result = HarHeaderValueFirstPattern()
            .Replace(input: result, replacement: $"$1{Redacted}$3");
        result = MoodleSessionCookiePattern()
            .Replace(input: result, replacement: $"$1{Redacted}");
        result = JsonCookiePattern()
            .Replace(input: result, replacement: $"$1{Redacted}$2");
        result = HeaderCookiePattern()
            .Replace(input: result, replacement: $"$1{Redacted}");
        result = JsonAuthorizationPattern()
            .Replace(input: result, replacement: $"$1{Redacted}$2");
        result = HeaderAuthorizationPattern()
            .Replace(input: result, replacement: $"$1{Redacted}");
        return result;
    }

    private static string ReplaceSecretVariant(string text, string variant)
    {
        if (string.IsNullOrEmpty(variant))
        {
            return text;
        }
        return text.Replace(oldValue: variant, newValue: Redacted, comparisonType: StringComparison.Ordinal);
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

    /// <summary>HAR / Playwright trace header or cookie JSON objects with <c>name</c> before <c>value</c>.</summary>
    [GeneratedRegex(
        """("name"\s*:\s*"(?:(?:set-)?cookie|authorization|MoodleSession[A-Za-z0-9_-]*)"\s*,\s*"value"\s*:\s*")((?:[^"\\]|\\.)*)(")""",
        RegexOptions.IgnoreCase)]
    private static partial Regex HarHeaderNameFirstPattern();

    /// <summary>HAR / Playwright trace header or cookie JSON objects with <c>value</c> before <c>name</c>.</summary>
    [GeneratedRegex(
        """("value"\s*:\s*")((?:[^"\\]|\\.)*)("\s*,\s*"name"\s*:\s*"(?:(?:set-)?cookie|authorization|MoodleSession[A-Za-z0-9_-]*)")""",
        RegexOptions.IgnoreCase)]
    private static partial Regex HarHeaderValueFirstPattern();

    /// <summary><c>MoodleSession</c> cookies in HTTP headers, URLs and JSON.</summary>
    [GeneratedRegex(
        """(\bMoodleSession[A-Za-z0-9_-]*(?:\s*=\s*|%3D|(?:%22|["'])?\s*(?::|%3A)\s*(?:%22|["'])?))[^;\s"'&<>]+""",
        RegexOptions.IgnoreCase)]
    private static partial Regex MoodleSessionCookiePattern();

    /// <summary><c>Cookie</c> and <c>Set-Cookie</c> headers serialized as JSON key-value pairs.</summary>
    [GeneratedRegex("""(["'](?:Set-)?Cookie["']\s*:\s*["'])(?:[^"'\\]|\\.)*(["'])""", RegexOptions.IgnoreCase)]
    private static partial Regex JsonCookiePattern();

    /// <summary><c>Cookie: ...</c> and <c>Set-Cookie: ...</c> HTTP header values.</summary>
    [GeneratedRegex("""(\b(?:Set-)?Cookie\s*:\s*)[^\r\n"']+""", RegexOptions.IgnoreCase)]
    private static partial Regex HeaderCookiePattern();

    /// <summary><c>Authorization</c> headers serialized as JSON key-value pairs.</summary>
    [GeneratedRegex("""(["']Authorization["']\s*:\s*["'])[^"']+(["'])""", RegexOptions.IgnoreCase)]
    private static partial Regex JsonAuthorizationPattern();

    /// <summary><c>Authorization: ...</c> HTTP header values.</summary>
    [GeneratedRegex("""(\bAuthorization\s*:\s*)[^\r\n"']+""", RegexOptions.IgnoreCase)]
    private static partial Regex HeaderAuthorizationPattern();
}
