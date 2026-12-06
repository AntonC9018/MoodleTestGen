using System.Text.Json;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>Lists the Moodle Quizzes of a course from <c>mod/quiz/index.php</c>.</summary>
internal sealed class QuizIndexPage(MoodleBrowserSession session)
{
    public async Task<IReadOnlyList<(MoodleCourseModuleId Id, string Title)>> ReadAsync(MoodleCourseId course)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.QuizIndex(course), expectedPageId: MoodleSelectors.PageIds.QuizIndex);
        var links = session.Page.Locator(MoodleSelectors.QuizIndex.QuizLinks);
        var quizzes = await links.EvaluateAllAsync<JsonElement>(MoodleSelectors.QuizIndex.ReadLinksScript);
        return quizzes.EnumerateArray()
            .Select(quiz => (
                Id: new MoodleCourseModuleId(quiz.GetProperty("cmid").GetInt32()),
                Title: quiz.GetProperty("title").GetString()!))
            .ToArray();
    }
}
