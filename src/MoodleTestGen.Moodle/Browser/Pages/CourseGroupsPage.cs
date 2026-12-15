using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using FormSelectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.AutoCreateGroups;
using ListSelectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.Groups;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>Reads course groups, and creates one from the enrolled students of a cohort.</summary>
internal sealed partial class CourseGroupsPage(MoodleBrowserSession session)
{
    public async Task<IReadOnlyList<ExistingGroup>> ReadAsync(
        MoodleCourseId course,
        CancellationToken cancellationToken)
    {
        await session.GotoAsync(
            relativeUrl: MoodleUrls.Groups(course),
            expectedPageId: MoodleSelectors.PageIds.Groups,
            cancellationToken: cancellationToken);
        var list = session.Page.Locator(ListSelectors.List);
        var options = await TaskCancellation.AwaitAsync(
            list.EvaluateAsync<JsonElement>(ListSelectors.ReadOptionsScript),
            cancellationToken);
        var groups = new List<ExistingGroup>();
        foreach (var option in options.EnumerateArray())
        {
            var id = option.GetProperty("id").GetInt32();
            var label = option.GetProperty("label").GetString()!;
            groups.Add(ParseGroup(id, label));
        }
        return groups;
    }

    /// <summary>The cohorts that a group can be created from.</summary>
    public async Task<IReadOnlySet<MoodleCohortId>> ReadCohortsWithEnrolledMembersAsync(
        MoodleCourseId course,
        CancellationToken cancellationToken)
    {
        await OpenCreationFormAsync(course, cancellationToken);
        var cohortOptions = session.Page.Locator($"{FormSelectors.Cohort} option");
        var cohortIds = await cohortOptions.EvaluateAllAsync<int[]>(
            "options => options.map(option => Number(option.value))");
        return cohortIds
            .Where(id => id > 0)
            .Select(id => new MoodleCohortId(id))
            .ToHashSet();
    }

    /// <summary>
    /// Creates one group with every enrolled member of the cohort. Moodle preselects the Student role,
    /// which leaves out members that are e.g. teachers in the course.
    /// </summary>
    public async Task CreateFromCohortAsync(
        MoodleCourseId course,
        MoodleGroupName name,
        MoodleCohortId cohort,
        CancellationToken cancellationToken)
    {
        await OpenCreationFormAsync(course, cancellationToken);
        var page = session.Page;
        var cohortId = cohort.Value.ToString(CultureInfo.InvariantCulture);
        var cohortOption = page.Locator($"{FormSelectors.Cohort} option[value=\"{cohortId}\"]");
        if (await cohortOption.CountAsync() == 0)
        {
            var detail = $"No member of the cohort for group '{name.Value}' is enrolled in the course.";
            throw new MoodleAutomationException(MoodleProblem.GroupNotCreated, detail: detail);
        }
        await page.FillAsync(selector: FormSelectors.NamingScheme, value: name.Value);
        await page.SelectOptionAsync(selector: FormSelectors.SplitBy, values: FormSelectors.SplitIntoGroups);
        await page.FillAsync(selector: FormSelectors.Number, value: "1");
        await page.SelectOptionAsync(selector: FormSelectors.Cohort, values: cohortId);
        await page.SelectOptionAsync(selector: FormSelectors.Grouping, values: FormSelectors.NoGrouping);
        await session.ClickAndWaitForNavigationAsync(page.Locator(FormSelectors.Submit), cancellationToken);
        await ThrowOnValidationErrorsAsync();
        await session.ExpectPageAsync(MoodleSelectors.PageIds.Groups, cancellationToken);
    }

    private async Task OpenCreationFormAsync(MoodleCourseId course, CancellationToken cancellationToken)
    {
        await session.GotoAsync(
            relativeUrl: MoodleUrls.AutoCreateGroups(course),
            expectedPageId: MoodleSelectors.PageIds.AutoCreateGroups,
            cancellationToken: cancellationToken);
        var expandAll = session.Page.Locator(MoodleSelectors.Page.ExpandAll);
        if (await expandAll.CountAsync() > 0)
        {
            await expandAll.First.ClickAsync();
        }
    }

    private async Task ThrowOnValidationErrorsAsync()
    {
        var form = session.Page.Locator(MoodleSelectors.Page.Body(MoodleSelectors.PageIds.AutoCreateGroups));
        if (await form.CountAsync() == 0)
        {
            return;
        }
        var errors = session.Page.Locator(FormSelectors.ValidationErrors);
        var texts = await errors.AllInnerTextsAsync();
        var messages = texts.Select(text => text.Trim());
        var detail = string.Join(separator: " ", values: messages);
        throw new MoodleAutomationException(MoodleProblem.GroupNotCreated, detail: detail);
    }

    internal static ExistingGroup ParseGroup(int id, string label)
    {
        var match = LabelPattern().Match(label);
        if (!match.Success)
        {
            throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Course groups list");
        }
        var name = match.Groups["name"].Value;
        var count = int.Parse(match.Groups["count"].ValueSpan, CultureInfo.InvariantCulture);
        return new ExistingGroup(Id: new MoodleGroupId(id), Name: name, MemberCount: count);
    }

    [GeneratedRegex(@"^(?<name>.*) \((?<count>\d+)\)$", RegexOptions.Singleline)]
    private static partial Regex LabelPattern();
}
