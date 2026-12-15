using System.Globalization;
using System.Text.Json;

namespace MoodleTestGen.Moodle.Browser;

/// <summary>
/// Calls Moodle's own JavaScript endpoints from the current page, which supplies the session key, so
/// the key is never read into .NET.
/// </summary>
internal sealed class MoodleAjax(MoodleBrowserSession session)
{
    private const string CallFunctionScript = """
        async ({ functionName, argumentsJson, timeout }) => {
            const url = `${M.cfg.wwwroot}/lib/ajax/service.php?sesskey=${M.cfg.sesskey}&info=${functionName}`;
            const response = await fetch(url, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify([{ index: 0, methodname: functionName, args: JSON.parse(argumentsJson) }]),
                signal: AbortSignal.timeout(timeout),
            });
            return await response.text();
        }
        """;

    private const string PostScript = """
        async ({ path, fields, timeout }) => {
            const body = new URLSearchParams(fields);
            body.append('sesskey', M.cfg.sesskey);
            const response = await fetch(`${M.cfg.wwwroot}/${path}`, {
                method: 'POST',
                body,
                signal: AbortSignal.timeout(timeout),
            });
            return await response.text();
        }
        """;

    /// <summary>Calls an external function (<c>lib/db/services.php</c>) and returns its result.</summary>
    public async Task<JsonElement> CallFunctionAsync(
        string functionName,
        object arguments,
        CancellationToken cancellationToken)
    {
        var argumentsJson = JsonSerializer.Serialize(arguments);
        var parameters = new
        {
            functionName,
            argumentsJson,
            timeout = session.Options.LongTimeout.TotalMilliseconds,
        };
        var text = await TaskCancellation.AwaitAsync(
            session.Page.EvaluateAsync<string>(CallFunctionScript, parameters),
            cancellationToken);
        return ParseFunctionResult(text);
    }

    public static KeyValuePair<string, string> Field(string name, int value)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        return new(key: name, value: text);
    }

    /// <summary>
    /// Posts form fields to a script and returns the response body. The timeout defaults to
    /// <see cref="MoodleConnectionOptions.LongTimeout"/>.
    /// </summary>
    public async Task<string> PostAsync(
        string path,
        IReadOnlyList<KeyValuePair<string, string>> fields,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        var requestTimeout = timeout ?? session.Options.LongTimeout;
        var parameters = new
        {
            path,
            fields = fields
                .Select(field => new[] { field.Key, field.Value })
                .ToArray(),
            timeout = requestTimeout.TotalMilliseconds,
        };
        return await TaskCancellation.AwaitAsync(
            session.Page.EvaluateAsync<string>(PostScript, parameters),
            cancellationToken);
    }

    /// <summary>
    /// A completed batch is an array with one <c>{error, data | exception}</c> entry per call. A batch
    /// that Moodle rejects as a whole, e.g. for an expired session, is a single error object.
    /// </summary>
    internal static JsonElement ParseFunctionResult(string text)
    {
        var response = ParseJson(text);
        var result = response.ValueKind == JsonValueKind.Array ? response[0] : response;
        if (result.TryGetProperty("data", out var data))
        {
            return data;
        }
        var source = result.TryGetProperty("exception", out var exception) ? exception : result;
        throw new MoodleAutomationException(MoodleProblem.MoodleError, detail: ErrorMessage(source));
    }

    internal static JsonElement ParseJson(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(text);
        }
        catch (JsonException)
        {
            throw new MoodleAutomationException(MoodleProblem.MoodleError, detail: "The response is not JSON.");
        }
    }

    /// <summary>The message of an exception that Moodle serialized as <c>message</c> or <c>error</c>.</summary>
    internal static string ErrorMessage(JsonElement error)
    {
        foreach (var propertyName in (ReadOnlySpan<string>) ["message", "error"])
        {
            if (!error.TryGetProperty(propertyName, out var message))
            {
                continue;
            }
            if (message.ValueKind == JsonValueKind.String)
            {
                return message.GetString()!;
            }
        }
        return "";
    }
}
