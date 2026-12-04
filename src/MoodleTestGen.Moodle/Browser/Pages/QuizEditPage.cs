using System.Globalization;
using Microsoft.Playwright;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.QuizEdit;

namespace MoodleTestGen.Moodle.Browser.Pages;

internal readonly record struct QuizSlotCounts(int Total, int Random);

/// <summary>The "Questions" page of a Moodle Quiz (<c>mod/quiz/edit.php</c>).</summary>
internal sealed class QuizEditPage(MoodleBrowserSession session)
{
    private IPage Page => session.Page;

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
        IReadOnlyList<MoodleQuestionId> questions)
    {
        await OpenAddMenuAsync(quiz, category);
        await Page.Locator(Selectors.AddFromBank).ClickAsync();
        await Page.Locator(Selectors.BankModalTable).WaitForAsync();
        await session.WaitForIdleAsync();
        foreach (var question in questions)
        {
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
    /// Adds random questions drawn from one category. Moodle 4.3+ shows a filter-based dialog that
    /// starts from the preselected category; 4.1 and 4.2 show a form with a category select.
    /// </summary>
    public async Task AddRandomAsync(MoodleCourseModuleId quiz, MoodleCategoryRef category, RandomQuestionCount count)
    {
        await OpenAddMenuAsync(quiz, category);
        await Page.Locator(Selectors.AddRandom).ClickAsync();
        var countSelect = Page.Locator($"{Selectors.RandomCountDataFilter}, {Selectors.RandomCountClassic}");
        await countSelect.First.WaitForAsync();
        await session.WaitForIdleAsync();
        var countValue = count.Value.ToString(CultureInfo.InvariantCulture);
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
        await checkbox.SetCheckedAsync(shuffle);
        await session.WaitForIdleAsync();
    }

    public async Task SetMaximumGradeAsync(MoodleCourseModuleId quiz, QuizMaximumGrade grade)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.QuizEdit(quiz), expectedPageId: MoodleSelectors.PageIds.QuizEdit);
        var value = grade.Value.ToString(CultureInfo.InvariantCulture);
        await Page.Locator(Selectors.MaximumGrade).FillAsync(value);
        await session.SubmitAsync(Page.Locator(Selectors.SaveMaximumGrade), MoodleSelectors.PageIds.QuizEdit);
    }
}
