using System.Globalization;
using System.Net;
using System.Text.Json;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.Participants;

namespace MoodleTestGen.Moodle.Browser.Pages;

internal readonly record struct CohortSummary(MoodleCohortId Id, string Name, string IdNumber);

/// <summary>Finds cohorts and enrols their members, as the "Enrol users" dialog of a course does.</summary>
internal sealed class CourseEnrolment(MoodleBrowserSession session)
{
    /// <summary><c>startdate</c> of enrol/manual/ajax.php: the enrolment is active immediately.</summary>
    private const int StartNow = 4;

    /// <summary>Moodle may send each new student a welcome email before it responds.</summary>
    private static readonly TimeSpan EnrolmentTimeout = TimeSpan.FromMinutes(10);

    private readonly MoodleAjax _ajax = new(session);

    /// <summary>
    /// The cohorts visible from the course that may match the group name. Moodle searches for the exact
    /// text, so the query leaves out the whitespace, which <see cref="MoodleGroupName"/> normalizes.
    /// </summary>
    public async Task<IReadOnlyList<CohortSummary>> SearchCohortsAsync(
        MoodleGroupName group,
        MoodleContextId courseContext,
        CancellationToken cancellationToken)
    {
        var longestWord = group.Value
            .Split(' ')
            .MaxBy(word => word.Length);
        var arguments = new
        {
            query = longestWord,
            context = new
            {
                contextid = courseContext.Value,
            },
            includes = "parents",
            limitfrom = 0,
            limitnum = 0,
        };
        var result = await _ajax.CallFunctionAsync("core_cohort_search_cohorts", arguments, cancellationToken);
        return ParseCohorts(result);
    }

    /// <summary>The course's manual enrolment method, or null when the user cannot enrol through it.</summary>
    public async Task<ManualEnrolment?> ReadManualEnrolmentAsync(
        MoodleCourse course,
        CancellationToken cancellationToken)
    {
        await session.GotoAsync(
            relativeUrl: MoodleUrls.Participants(course.Id),
            expectedPageId: MoodleSelectors.PageIds.Participants,
            cancellationToken: cancellationToken);
        // The page repeats the button above and below the participants.
        var inputs = session.Page.Locator(Selectors.ManualEnrolmentId);
        if (await inputs.CountAsync() == 0)
        {
            return null;
        }
        var value = await inputs.First.InputValueAsync();
        var id = int.Parse(value, CultureInfo.InvariantCulture);
        var enrolmentId = new MoodleEnrolmentId(id);
        var role = await ReadDefaultRoleAsync(course.Context, cancellationToken);
        if (role == 0)
        {
            return null;
        }
        var roleId = new MoodleRoleId(role);
        return new ManualEnrolment(Id: enrolmentId, Role: roleId);
    }

    private async Task<int> ReadDefaultRoleAsync(MoodleContextId courseContext, CancellationToken cancellationToken)
    {
        var arguments = new
        {
            component = "enrol_manual",
            callback = "enrol_users_form",
            contextid = courseContext.Value,
            args = Array.Empty<object>(),
        };
        var fragment = await _ajax.CallFunctionAsync("core_get_fragment", arguments, cancellationToken);
        var html = fragment.GetProperty("html").GetString()!;
        return await TaskCancellation.AwaitAsync(
            session.Page.EvaluateAsync<int>(Selectors.ReadDefaultRoleScript, html),
            cancellationToken);
    }

    /// <summary>Enrols the members of the cohort that are not in the course yet.</summary>
    public async Task EnrolCohortAsync(
        MoodleCourseId course,
        ManualEnrolment enrolment,
        MoodleCohortId cohort,
        CancellationToken cancellationToken)
    {
        KeyValuePair<string, string>[] fields =
        [
            new(key: "action", value: "enrol"),
            MoodleAjax.Field("id", course.Value),
            MoodleAjax.Field("enrolid", enrolment.Id.Value),
            MoodleAjax.Field("roletoassign", enrolment.Role.Value),
            MoodleAjax.Field("cohortlist[]", cohort.Value),
            MoodleAjax.Field("startdate", StartNow),
        ];
        var text = await _ajax.PostAsync(
            path: "enrol/manual/ajax.php",
            fields: fields,
            cancellationToken: cancellationToken,
            timeout: EnrolmentTimeout);
        var outcome = MoodleAjax.ParseJson(text);
        if (!Succeeded(outcome))
        {
            var detail = MoodleAjax.ErrorMessage(outcome);
            throw new MoodleAutomationException(MoodleProblem.EnrolmentFailed, detail: detail);
        }
    }

    private static bool Succeeded(JsonElement outcome)
    {
        if (!outcome.TryGetProperty("success", out var success))
        {
            return false;
        }
        if (success.ValueKind != JsonValueKind.True)
        {
            return false;
        }
        return true;
    }

    /// <summary>Names arrive as HTML. Moodle may list a cohort once per context that shows it.</summary>
    internal static IReadOnlyList<CohortSummary> ParseCohorts(JsonElement result)
    {
        return result.GetProperty("cohorts")
            .EnumerateArray()
            .Select(ParseCohort)
            .DistinctBy(cohort => cohort.Id)
            .ToArray();
    }

    private static CohortSummary ParseCohort(JsonElement cohort)
    {
        var id = cohort.GetProperty("id").GetInt32();
        var htmlName = cohort.GetProperty("name").GetString()!;
        var idNumber = cohort.GetProperty("idnumber").GetString() ?? "";
        var name = WebUtility.HtmlDecode(htmlName);
        return new CohortSummary(Id: new MoodleCohortId(id), Name: name, IdNumber: idNumber);
    }
}
