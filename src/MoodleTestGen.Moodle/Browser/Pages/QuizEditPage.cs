using System.Diagnostics;
using System.Globalization;
using Microsoft.Playwright;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.QuizEdit;

namespace MoodleTestGen.Moodle.Browser.Pages;

internal readonly record struct QuizSlotCounts(int Total, int Random);

/// <summary>The "Questions" page of a Moodle Quiz (<c>mod/quiz/edit.php</c>).</summary>
internal sealed class QuizEditPage(MoodleBrowserSession session)
{
    private static readonly int[] RandomCountChunks = [100, 90, 80, 70, 60, 50, 40, 30, 20, 10];

    private IPage Page => session.Page;

    /// <summary>
    /// Splits any positive random question count into values accepted by Moodle's random count
    /// dropdown (<c>1..10</c> and <c>20, 30, ..., 100</c>).
    /// </summary>
    internal static IReadOnlyList<int> SplitRandomCount(int count)
    {
        Debug.Assert(count > 0, "A random question count must be positive.");
        var chunks = new List<int>();
        var remaining = count;
        foreach (var chunk in RandomCountChunks)
        {
            while (remaining >= chunk)
            {
                chunks.Add(chunk);
                remaining -= chunk;
            }
        }
        if (remaining > 0)
        {
            chunks.Add(remaining);
        }
        return chunks;
    }

    /// <summary>Moodle removes the add menus once students have attempted the quiz.</summary>
    public async Task<bool> IsLockedByAttemptsAsync(MoodleCourseModuleId quiz)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.QuizEdit(quiz), expectedPageId: MoodleSelectors.PageIds.QuizEdit);
        var addMenus = await Page.Locator(Selectors.AddMenu).CountAsync();
        return addMenus == 0;
    }

    /// <summary>Adds the given questions of one category through the "from question bank" dialog.</summary>
    public async Task AddFromBankAsync(
        MoodleCourseModuleId quiz,
        MoodleCategoryRef category,
        IReadOnlyList<MoodleQuestionId> questions,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await OpenAddMenuAsync(quiz, category);
        await Page.Locator(Selectors.AddFromBank).ClickAsync();
        await Page.Locator(Selectors.BankModalTable).WaitForAsync();
        await session.WaitForIdleAsync();
        foreach (var question in questions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var checkbox = Page.Locator(Selectors.BankModalCheckbox(question.Value));
            if (await checkbox.CountAsync() == 0)
            {
                var questionId = question.Value.ToString(CultureInfo.InvariantCulture);
                throw new MoodleAutomationException(MoodleProblem.QuestionNotOffered, detail: questionId);
            }
            await checkbox.CheckAsync();
        }
        await session.SubmitAsync(Page.Locator(Selectors.BankModalAdd), MoodleSelectors.PageIds.QuizEdit);
    }

    /// <summary>
    /// Adds random questions drawn from one category, splitting counts across multiple dialog
    /// submissions when needed. Moodle 4.3+ shows a filter-based dialog that starts from the
    /// preselected category; 4.1 and 4.2 show a form with a category select.
    /// </summary>
    public async Task AddRandomAsync(
        MoodleCourseModuleId quiz,
        MoodleCategoryRef category,
        RandomQuestionCount count,
        CancellationToken cancellationToken = default)
    {
        foreach (var chunk in SplitRandomCount(count.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await AddRandomChunkAsync(quiz, category, chunk);
        }
    }

    private async Task AddRandomChunkAsync(MoodleCourseModuleId quiz, MoodleCategoryRef category, int count)
    {
        await OpenAddMenuAsync(quiz, category);
        await Page.Locator(Selectors.AddRandom).ClickAsync();
        var countSelect = Page.Locator($"{Selectors.RandomCountDataFilter}, {Selectors.RandomCountClassic}");
        await countSelect.First.WaitForAsync();
        await session.WaitForIdleAsync();
        var countValue = count.ToString(CultureInfo.InvariantCulture);
        var dataFilterCount = Page.Locator(Selectors.RandomCountDataFilter);
        if (await dataFilterCount.CountAsync() > 0)
        {
            await dataFilterCount.SelectOptionAsync(countValue);
            await session.SubmitAsync(
                Page.Locator(Selectors.RandomSubmitDataFilter),
                MoodleSelectors.PageIds.QuizEdit);
            return;
        }
        var categorySelect = Page.Locator(Selectors.RandomCategoryClassic);
        await categorySelect.SelectOptionAsync(category.ToQueryValue());
        var classicCount = Page.Locator(Selectors.RandomCountClassic);
        await classicCount.SelectOptionAsync(countValue);
        await session.SubmitAsync(Page.Locator(Selectors.RandomSubmitClassic), MoodleSelectors.PageIds.QuizEdit);
    }

    private async Task OpenAddMenuAsync(MoodleCourseModuleId quiz, MoodleCategoryRef category)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.QuizEdit(quiz, category), expectedPageId: MoodleSelectors.PageIds.QuizEdit);
        await Page.Locator(Selectors.AddMenu).ClickAsync();
    }

    public async Task<QuizSlotCounts> CountSlotsAsync(MoodleCourseModuleId quiz)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.QuizEdit(quiz), expectedPageId: MoodleSelectors.PageIds.QuizEdit);
        var total = await Page.Locator(Selectors.Slots).CountAsync();
        var random = await Page.Locator(Selectors.RandomSlots).CountAsync();
        return new QuizSlotCounts(Total: total, Random: random);
    }

    /// <summary>Sets "Shuffle" for the first quiz section, which holds every question.</summary>
    public async Task SetShuffleQuestionsAsync(MoodleCourseModuleId quiz, bool shuffle)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.QuizEdit(quiz), expectedPageId: MoodleSelectors.PageIds.QuizEdit);
        var checkbox = Page.Locator(Selectors.ShuffleQuestions).First;
        if (await checkbox.IsCheckedAsync() == shuffle)
        {
            return;
        }
        var waitOptions = new PageRunAndWaitForResponseOptions
        {
            Timeout = (float) session.Options.LongTimeout.TotalMilliseconds,
        };
        var response = await Page.RunAndWaitForResponseAsync(
            action: () => checkbox.SetCheckedAsync(shuffle),
            urlOrPredicate: IsShuffleUpdateResponse,
            options: waitOptions);
        if (!response.Ok)
        {
            var detail = string.Create(CultureInfo.InvariantCulture, $"HTTP {response.Status} updating quiz shuffle.");
            throw new MoodleAutomationException(MoodleProblem.MoodleError, detail: detail);
        }
        await session.WaitForIdleAsync();
    }

    private static bool IsShuffleUpdateResponse(IResponse response)
    {
        if (!string.Equals(response.Request.Method, "POST", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (response.Url.Contains("edit_rest.php", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (response.Url.Contains("lib/ajax/service.php", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }

    public async Task SetMaximumGradeAsync(MoodleCourseModuleId quiz, QuizMaximumGrade grade)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.QuizEdit(quiz), expectedPageId: MoodleSelectors.PageIds.QuizEdit);
        var value = grade.Value.ToString(CultureInfo.InvariantCulture);
        await Page.Locator(Selectors.MaximumGrade).FillAsync(value);
        await session.SubmitAsync(Page.Locator(Selectors.SaveMaximumGrade), MoodleSelectors.PageIds.QuizEdit);
    }
}
