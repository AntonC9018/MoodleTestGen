using System.Text.Json;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.Course;

namespace MoodleTestGen.Moodle.Browser.Pages;

internal sealed record CoursePageSummary(IReadOnlyList<ExistingSection> Sections, bool HasQuizActivities);

/// <summary>Reads the course's sections (0-based number, database id, and rendered name) from <c>course/view.php</c>.</summary>
internal sealed class CoursePage(MoodleBrowserSession session)
{
    public async Task<IReadOnlyList<ExistingSection>> ReadSectionsAsync(
        MoodleCourseId courseId,
        CancellationToken cancellationToken = default)
    {
        var summary = await ReadCourseAsync(courseId, cancellationToken);
        return summary.Sections;
    }

    public async Task<CoursePageSummary> ReadCourseAsync(
        MoodleCourseId courseId,
        CancellationToken cancellationToken = default)
    {
        var bodyId = await session.GotoPagePrefixAsync(
            relativeUrl: MoodleUrls.CourseView(courseId),
            expectedPageIdPrefix: MoodleSelectors.PageIds.CourseViewPrefix,
            cancellationToken: cancellationToken);
        var config = await session.ReadConfigAsync();
        if (config.CourseId != courseId.Value)
        {
            throw new MoodleAutomationException(MoodleProblem.CourseMismatch, detail: "");
        }
        var items = session.Page.Locator(Selectors.SectionItems);
        if (await TaskCancellation.AwaitAsync(items.CountAsync(), cancellationToken) == 0)
        {
            items = session.Page.Locator(Selectors.FallbackSectionItems);
        }
        var rows = await TaskCancellation.AwaitAsync(
            items.EvaluateAllAsync<JsonElement>(Selectors.ReadSectionsScript),
            cancellationToken);
        var sections = ParseSections(rows);
        if (sections.Count == 0)
        {
            var hasSectionList = await TaskCancellation.AwaitAsync(
                session.Page.Locator(Selectors.SectionListContainer).CountAsync(),
                cancellationToken) > 0;
            if (RequiresNonEmptySections(bodyId: bodyId, hasSectionListContainer: hasSectionList))
            {
                throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Course sections");
            }
        }
        var hasQuizActivities = await TaskCancellation.AwaitAsync(
            session.Page.Locator(Selectors.QuizActivities).CountAsync(),
            cancellationToken) > 0;
        return new CoursePageSummary(Sections: sections, HasQuizActivities: hasQuizActivities);
    }

    internal static bool RequiresNonEmptySections(string bodyId, bool hasSectionListContainer)
    {
        if (hasSectionListContainer)
        {
            return true;
        }
        if (bodyId is MoodleSelectors.PageIds.CourseViewTopics or MoodleSelectors.PageIds.CourseViewWeeks)
        {
            return true;
        }
        return false;
    }

    internal static IReadOnlyList<ExistingSection> ParseSections(JsonElement rows)
    {
        var sections = new List<ExistingSection>();
        var seenById = new Dictionary<MoodleSectionId, MoodleCourseSection>();
        foreach (var row in rows.EnumerateArray())
        {
            var numberValue = row.GetProperty("number").GetInt32();
            var idValue = row.GetProperty("id").GetInt32();
            if (numberValue < 0 || idValue <= 0)
            {
                throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Course sections");
            }
            var number = new MoodleCourseSection(numberValue);
            var id = new MoodleSectionId(idValue);
            var rawName = row.GetProperty("name").GetString() ?? "";
            var name = CourseSectionNames.Normalize(rawName);
            if (seenById.TryGetValue(id, out var existingNumber))
            {
                if (existingNumber != number)
                {
                    throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Course sections");
                }
                continue;
            }
            seenById[id] = number;
            sections.Add(new ExistingSection(Number: number, Id: id, Name: name));
        }
        sections.Sort((left, right) => left.Number.Value.CompareTo(right.Number.Value));
        return sections;
    }
}
