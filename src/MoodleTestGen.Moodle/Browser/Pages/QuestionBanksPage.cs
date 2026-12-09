using System.Globalization;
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
    /// <summary>Matches Moodle's <c>core_question\local\bank\question_bank_helper::BANK_NAME_MAX_LENGTH</c>.</summary>
    internal const int MaxBankNameLength = QuestionBankNames.MaxLength;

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
        var items = session.Page.Locator(Selectors.BankItems);
        var payload = await TaskCancellation.AwaitAsync(
            items.EvaluateAllAsync<JsonElement>(Selectors.ReadSharedBanksScript),
            cancellationToken);
        var banks = ParseSharedBanks(payload);
        return new CourseQuestionBanks(Course: course, Banks: banks);
    }

    public async Task CreateAsync(
        MoodleCourseId courseId,
        string name,
        CancellationToken cancellationToken = default)
    {
        ValidateBankNameLength(name);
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

    internal static void ValidateBankNameLength(string name)
    {
        if (name.Length > MaxBankNameLength)
        {
            var detail = string.Create(
                CultureInfo.InvariantCulture,
                $"Question Bank name exceeds Moodle's {MaxBankNameLength}-character limit ({name.Length} characters).");
            throw new MoodleAutomationException(MoodleProblem.MoodleError, detail: detail);
        }
    }

    internal static IReadOnlyList<ExistingQuestionBank> ParseSharedBanks(JsonElement rows)
    {
        var banks = new List<ExistingQuestionBank>();
        var seen = new HashSet<MoodleCourseModuleId>();
        foreach (var row in rows.EnumerateArray())
        {
            var cmidValue = row.GetProperty("cmid").GetInt32();
            if (cmidValue <= 0)
            {
                continue;
            }
            var id = new MoodleCourseModuleId(cmidValue);
            var rawName = row.GetProperty("name").GetString() ?? "";
            var name = QuestionBankNames.Normalize(rawName);
            if (name.Length == 0)
            {
                continue;
            }
            if (!seen.Add(id))
            {
                continue;
            }
            banks.Add(new ExistingQuestionBank(Id: id, Name: name));
        }
        return banks;
    }
}
