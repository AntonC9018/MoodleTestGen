using System.Globalization;
using System.Text.Json.Nodes;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>
/// Builds the "Restrict access" conditions of an activity. Students who do not meet them do not see
/// the activity at all.
/// </summary>
internal sealed class AccessRestrictions(MoodleBrowserSession session)
{
    private const string MatchAll = "&";

    /// <summary>Empty when the quiz needs no restrictions.</summary>
    public async Task<string> CreateJsonAsync(
        MoodleQuizSettings settings,
        OptionalMoodleGroupId group,
        CancellationToken cancellationToken)
    {
        long? visibleFrom = null;
        if (settings.Visibility == QuizVisibility.HiddenUntilOpen)
        {
            visibleFrom = await ToUnixTimeAsync(settings.OpenTime.ValueOrThrow, cancellationToken);
        }
        return CreateJson(visibleFrom, group);
    }

    /// <summary>Converts in the timezone of the Moodle user, like the form's own date selectors.</summary>
    private async Task<long> ToUnixTimeAsync(MoodleWallClockTime time, CancellationToken cancellationToken)
    {
        var value = time.Value;
        KeyValuePair<string, string>[] fields =
        [
            new(key: "action", value: "totime"),
            MoodleAjax.Field("year", value.Year),
            MoodleAjax.Field("month", value.Month),
            MoodleAjax.Field("day", value.Day),
            MoodleAjax.Field("hour", value.Hour),
            MoodleAjax.Field("minute", value.Minute),
        ];
        var text = await new MoodleAjax(session).PostAsync(
            path: "availability/condition/date/ajax.php",
            fields: fields,
            cancellationToken: cancellationToken);
        var parsed = long.TryParse(
            s: text.Trim(),
            style: NumberStyles.None,
            provider: CultureInfo.InvariantCulture,
            result: out var unixTime);
        if (!parsed)
        {
            throw new MoodleAutomationException(
                MoodleProblem.AccessRestrictionsUnavailable,
                detail: "Moodle did not convert the open time.");
        }
        return unixTime;
    }

    internal static string CreateJson(long? visibleFrom, OptionalMoodleGroupId group)
    {
        var conditions = new JsonArray();
        if (visibleFrom is not null)
        {
            conditions.Add(new JsonObject
            {
                ["type"] = "date",
                ["d"] = ">=",
                ["t"] = visibleFrom,
            });
        }
        if (group.HasValue)
        {
            conditions.Add(new JsonObject
            {
                ["type"] = "group",
                ["id"] = group.ValueOrThrow.Value,
            });
        }
        if (conditions.Count == 0)
        {
            return "";
        }
        // showc: whether to show the activity greyed out, with the unmet condition as the reason.
        var showUnmet = conditions.Select(_ => (JsonNode) false).ToArray();
        var restrictions = new JsonObject
        {
            ["op"] = MatchAll,
            ["c"] = conditions,
            ["showc"] = new JsonArray(showUnmet),
        };
        return restrictions.ToJsonString();
    }
}
