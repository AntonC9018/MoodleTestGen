using System.Text.Json;
using Microsoft.Playwright;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.QuizIndex;

namespace MoodleTestGen.Moodle.Browser.Pages;

internal readonly record struct ListedQuiz(MoodleCourseModuleId Id, string Title);

/// <summary>
/// Lists the Moodle Quizzes of a course from <c>mod/quiz/index.php</c> (Moodle 4.1–5.0) or
/// <c>course/overview.php</c> (when Moodle 5.0+ redirects quiz index to the course overview).
/// </summary>
internal sealed class QuizIndexPage(MoodleBrowserSession session)
{
    private static readonly string[] ExpectedPageIds =
    [
        MoodleSelectors.PageIds.QuizIndex,
        MoodleSelectors.PageIds.CourseOverview,
    ];

    public async Task<IReadOnlyList<ListedQuiz>> ReadAsync(
        MoodleCourseId course,
        CancellationToken cancellationToken = default)
    {
        var bodyId = await session.GotoAnyAsync(
            relativeUrl: MoodleUrls.QuizIndex(course),
            expectedPageIds: ExpectedPageIds,
            cancellationToken: cancellationToken);
        return await ReadFromCurrentPageAsync(bodyId, cancellationToken);
    }

    internal async Task<IReadOnlyList<ListedQuiz>> ReadFromCurrentPageAsync(
        string bodyId,
        CancellationToken cancellationToken = default)
    {
        string linkSelector;
        if (bodyId == MoodleSelectors.PageIds.CourseOverview)
        {
            var overviewPage = session.Page.Locator(Selectors.OverviewPage);
            if (await TaskCancellation.AwaitAsync(overviewPage.CountAsync(), cancellationToken) == 0)
            {
                throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Course overview");
            }
            var quizSection = session.Page.Locator(Selectors.OverviewQuizSection);
            if (await TaskCancellation.AwaitAsync(quizSection.CountAsync(), cancellationToken) == 0)
            {
                return [];
            }
            var collapsedToggle = session.Page.Locator(Selectors.OverviewQuizCollapsedToggle);
            if (await TaskCancellation.AwaitAsync(collapsedToggle.CountAsync(), cancellationToken) > 0)
            {
                await TaskCancellation.AwaitAsync(collapsedToggle.First.ClickAsync(), cancellationToken);
                await session.WaitForIdleAsync(cancellationToken);
            }
            var loading = session.Page.Locator(Selectors.OverviewQuizLoading);
            if (await TaskCancellation.AwaitAsync(loading.CountAsync(), cancellationToken) > 0)
            {
                var detachOptions = new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Detached,
                    Timeout = (float) session.Options.LongTimeout.TotalMilliseconds,
                };
                await TaskCancellation.AwaitAsync(loading.First.WaitForAsync(detachOptions), cancellationToken);
                await session.WaitForIdleAsync(cancellationToken);
            }
            var table = session.Page.Locator(Selectors.OverviewQuizTable);
            if (await TaskCancellation.AwaitAsync(table.CountAsync(), cancellationToken) == 0)
            {
                throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Quiz overview table");
            }
            linkSelector = Selectors.OverviewQuizLinks;
        }
        else
        {
            linkSelector = Selectors.QuizLinks;
        }
        var links = session.Page.Locator(linkSelector);
        var quizzes = await TaskCancellation.AwaitAsync(
            links.EvaluateAllAsync<JsonElement>(Selectors.ReadLinksScript),
            cancellationToken);
        return ParseQuizzes(quizzes);
    }

    internal static IReadOnlyList<ListedQuiz> ParseQuizzes(JsonElement rows)
    {
        var result = new List<ListedQuiz>();
        var seen = new HashSet<MoodleCourseModuleId>();
        foreach (var row in rows.EnumerateArray())
        {
            var cmidValue = row.GetProperty("cmid").GetInt32();
            if (cmidValue <= 0)
            {
                continue;
            }
            var id = new MoodleCourseModuleId(cmidValue);
            var title = row.GetProperty("title").GetString() ?? "";
            if (title.Length == 0)
            {
                continue;
            }
            if (!seen.Add(id))
            {
                continue;
            }
            result.Add(new ListedQuiz(Id: id, Title: title));
        }
        return result;
    }
}
