using System.Diagnostics;
using System.Text.Json;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.QuestionBanks;

namespace MoodleTestGen.Moodle.Browser.Pages;

internal sealed record CourseQuestionBanks(
    MoodleCourse Course,
    IReadOnlyList<ExistingQuestionBank> Banks);

/// <summary>
/// Reads and creates Moodle 5.0+ shared <c>mod_qbank</c> Question Banks via
/// <c>question/banks.php</c> and <c>course/modedit.php?add=qbank</c>.
/// </summary>
internal sealed class QuestionBanksPage(MoodleBrowserSession session)
{
    public async Task<CourseQuestionBanks> ReadAsync(
        MoodleCourseId courseId,
        CancellationToken cancellationToken = default)
    {
        await session.GotoAsync(
            relativeUrl: MoodleUrls.QuestionBanks(courseId),
            expectedPageId: MoodleSelectors.PageIds.QuestionBanks,
            cancellationToken: cancellationToken);
        return await ReadCurrentPageAsync(courseId, cancellationToken);
    }

    public async Task<CourseQuestionBanks> ReadCurrentPageAsync(
        MoodleCourseId courseId,
        CancellationToken cancellationToken = default)
    {
        var config = await session.ReadConfigAsync();
        if (config.CourseId != courseId.Value)
        {
            throw new MoodleAutomationException(MoodleProblem.CourseMismatch, detail: "");
        }
        if (!config.CourseContextId.HasValue)
        {
            throw new MoodleAutomationException(
                MoodleProblem.UnexpectedPage,
                detail: "M.cfg.courseContextId is missing or non-positive.");
        }
        var course = new MoodleCourse(Id: courseId, Context: config.CourseContextId.ValueOrThrow);
        var banks = await ReadBanksFromCurrentDomAsync(cancellationToken);
        return new CourseQuestionBanks(Course: course, Banks: banks);
    }

    internal async Task<IReadOnlyList<ExistingQuestionBank>> ReadBanksFromCurrentDomAsync(
        CancellationToken cancellationToken = default)
    {
        var hasSharedContainer = await TaskCancellation.AwaitAsync(
            session.Page.Locator(Selectors.SharedBanksContainer).CountAsync(),
            cancellationToken) > 0;
        if (!hasSharedContainer)
        {
            var hasEmptyAlert = await TaskCancellation.AwaitAsync(
                session.Page.Locator(Selectors.EmptyBanksAlert).CountAsync(),
                cancellationToken) > 0;
            if (!hasEmptyAlert)
            {
                throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Question Banks page");
            }
            return [];
        }
        var items = session.Page.Locator(Selectors.BankItems);
        var payload = await TaskCancellation.AwaitAsync(
            items.EvaluateAllAsync<JsonElement>(Selectors.ReadSharedBanksScript),
            cancellationToken);
        var banks = ParseSharedBanks(payload);
        if (banks.Count == 0)
        {
            throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Shared Question Banks list");
        }
        return banks;
    }

    public async Task CreateAsync(
        MoodleCourseId courseId,
        string name,
        CancellationToken cancellationToken = default)
    {
        Debug.Assert(
            name.Length <= QuestionBankNames.MaxLength,
            "Planned Question Bank name must not exceed Moodle's 255-character limit.");
        await session.GotoAsync(
            relativeUrl: MoodleUrls.NewQuestionBank(courseId),
            expectedPageId: MoodleSelectors.PageIds.QuestionBankModEdit,
            cancellationToken: cancellationToken);
        await TaskCancellation.AwaitAsync(
            session.Page.Locator(Selectors.Name).FillAsync(name),
            cancellationToken);
        var submit = session.Page.Locator(Selectors.Submit).First;
        await session.ClickAndWaitForNavigationAsync(submit, cancellationToken);
        var bodyId = await TaskCancellation.AwaitAsync(
            session.Page.Locator("body").GetAttributeAsync("id"),
            cancellationToken) ?? "";
        if (bodyId == MoodleSelectors.PageIds.QuestionBankModEdit)
        {
            var errors = await TaskCancellation.AwaitAsync(
                session.Page.Locator(Selectors.ValidationErrors).AllInnerTextsAsync(),
                cancellationToken);
            var messages = errors
                .Select(error => error.Trim())
                .Where(error => error.Length > 0);
            var detail = string.Join(separator: " ", values: messages);
            throw new MoodleAutomationException(MoodleProblem.MoodleError, detail: detail);
        }
        if (session.IsSessionExpiredUrl(session.Page.Url))
        {
            throw new MoodleAutomationException(MoodleProblem.SessionExpired, detail: "");
        }
        var fatalError = session.Page.Locator(MoodleSelectors.Page.FatalError);
        if (await TaskCancellation.AwaitAsync(fatalError.CountAsync(), cancellationToken) > 0)
        {
            var message = await TaskCancellation.AwaitAsync(fatalError.First.InnerTextAsync(), cancellationToken);
            throw new MoodleAutomationException(MoodleProblem.MoodleError, detail: message.Trim());
        }
    }

    internal static IReadOnlyList<ExistingQuestionBank> ParseSharedBanks(JsonElement rows)
    {
        var banks = new List<ExistingQuestionBank>();
        var seen = new HashSet<MoodleCourseModuleId>();
        foreach (var row in rows.EnumerateArray())
        {
            var cmidValue = row.GetProperty("cmid").GetInt32();
            Debug.Assert(cmidValue > 0, "ReadSharedBanksScript only emits positive integer cmids.");
            var id = new MoodleCourseModuleId(cmidValue);
            var rawName = row.GetProperty("name").GetString() ?? "";
            var name = QuestionBankNames.Normalize(rawName);
            Debug.Assert(name.Length > 0, "ReadSharedBanksScript only emits non-empty bank names.");
            if (!seen.Add(id))
            {
                continue;
            }
            banks.Add(new ExistingQuestionBank(Id: id, Name: name));
        }
        return banks;
    }
}
