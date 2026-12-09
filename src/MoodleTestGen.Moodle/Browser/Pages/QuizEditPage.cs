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

    internal const string SelectCategoryOptionScript = """
        (select, categoryId) => {
            const target = String(categoryId);
            const options = Array.from(select.options);
            const match = options.find(option => option.value === target);
            if (!match) {
                return false;
            }
            for (const option of options) {
                option.selected = option === match;
            }
            select.value = target;
            select.dispatchEvent(new Event('change', { bubbles: true }));
            return true;
        }
        """;

    internal const string FilterConditionMatchesCategoryScript = """
        ([selector, categoryId]) => {
            const element = document.querySelector(selector);
            if (!element) {
                return false;
            }
            const raw = element.dataset?.filtercondition;
            if (!raw) {
                return false;
            }
            try {
                const parsed = JSON.parse(raw);
                const categoryFilter = parsed?.filter?.category;
                const values = categoryFilter?.values;
                if (!Array.isArray(values)) {
                    return false;
                }
                const includeSub = categoryFilter?.filteroptions?.includesubcategories;
                if (includeSub === true || includeSub === 1 || includeSub === '1') {
                    return false;
                }
                return values.some(value => String(value) === String(categoryId));
            } catch {
                return false;
            }
        }
        """;

    /// <summary>Adds the given questions of one category through the "from question bank" dialog.</summary>
    public async Task AddFromBankAsync(
        MoodleCourseModuleId quiz,
        QuestionBankLocation bankLocation,
        MoodleCategoryRef category,
        IReadOnlyList<MoodleQuestionId> questions,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var editUrl = BankEditUrl(quiz, bankLocation, category);
        await OpenAddMenuAsync(editUrl, cancellationToken);
        var addFromBank = Page.Locator(Selectors.AddFromBank);
        await TaskCancellation.AwaitAsync(addFromBank.ClickAsync(), cancellationToken);
        if (bankLocation.Kind == QuestionBankLocationKind.Module)
        {
            await SwitchModalBankAndSelectCategoryAsync(
                bankId: bankLocation.ModuleId,
                category: category,
                readySelector: Selectors.BankModalForm,
                cancellationToken: cancellationToken);
            var showAll = Page.Locator(Selectors.ModalShowAll);
            if (await TaskCancellation.AwaitAsync(showAll.CountAsync(), cancellationToken) > 0)
            {
                await TaskCancellation.AwaitAsync(showAll.First.ClickAsync(), cancellationToken);
                await session.WaitForIdleAsync(cancellationToken);
            }
        }
        var modalTable = Page.Locator(Selectors.BankModalTable);
        await TaskCancellation.AwaitAsync(modalTable.WaitForAsync(), cancellationToken);
        await session.WaitForIdleAsync(cancellationToken);
        foreach (var question in questions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var checkbox = Page.Locator(Selectors.BankModalCheckbox(question.Value));
            if (await TaskCancellation.AwaitAsync(checkbox.CountAsync(), cancellationToken) == 0)
            {
                var questionId = question.Value.ToString(CultureInfo.InvariantCulture);
                throw new MoodleAutomationException(MoodleProblem.QuestionNotOffered, detail: questionId);
            }
            await TaskCancellation.AwaitAsync(checkbox.CheckAsync(), cancellationToken);
        }
        await session.SubmitAsync(Page.Locator(Selectors.BankModalAdd), MoodleSelectors.PageIds.QuizEdit, cancellationToken);
    }

    /// <summary>
    /// Adds random questions drawn from one category, splitting counts across multiple dialog
    /// submissions when needed. Moodle 4.3+ shows a filter-based dialog; 4.1 and 4.2 show a form
    /// with a category select. Moodle 5.0+ switches to the target shared <c>mod_qbank</c> first.
    /// </summary>
    public async Task AddRandomAsync(
        MoodleCourseModuleId quiz,
        QuestionBankLocation bankLocation,
        MoodleCategoryRef category,
        RandomQuestionCount count,
        CancellationToken cancellationToken = default)
    {
        foreach (var chunk in SplitRandomCount(count.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await AddRandomChunkAsync(quiz, bankLocation, category, chunk, cancellationToken);
        }
    }

    private async Task AddRandomChunkAsync(
        MoodleCourseModuleId quiz,
        QuestionBankLocation bankLocation,
        MoodleCategoryRef category,
        int count,
        CancellationToken cancellationToken)
    {
        var editUrl = BankEditUrl(quiz, bankLocation, category);
        await OpenAddMenuAsync(editUrl, cancellationToken);
        var addRandom = Page.Locator(Selectors.AddRandom);
        await TaskCancellation.AwaitAsync(addRandom.ClickAsync(), cancellationToken);
        if (bankLocation.Kind == QuestionBankLocationKind.Module)
        {
            await SwitchModalBankAndSelectCategoryAsync(
                bankId: bankLocation.ModuleId,
                category: category,
                readySelector: Selectors.RandomCountDataFilter,
                cancellationToken: cancellationToken);
        }
        var countSelect = Page.Locator($"{Selectors.RandomCountDataFilter}, {Selectors.RandomCountClassic}");
        await TaskCancellation.AwaitAsync(countSelect.First.WaitForAsync(), cancellationToken);
        await session.WaitForIdleAsync(cancellationToken);
        var countValue = count.ToString(CultureInfo.InvariantCulture);
        var dataFilterCount = Page.Locator(Selectors.RandomCountDataFilter);
        if (await TaskCancellation.AwaitAsync(dataFilterCount.CountAsync(), cancellationToken) > 0)
        {
            await TaskCancellation.AwaitAsync(dataFilterCount.SelectOptionAsync(countValue), cancellationToken);
            await session.SubmitAsync(
                Page.Locator(Selectors.RandomSubmitDataFilter),
                MoodleSelectors.PageIds.QuizEdit,
                cancellationToken);
            return;
        }
        var categorySelect = Page.Locator(Selectors.RandomCategoryClassic);
        await TaskCancellation.AwaitAsync(categorySelect.SelectOptionAsync(category.ToQueryValue()), cancellationToken);
        var classicCount = Page.Locator(Selectors.RandomCountClassic);
        await TaskCancellation.AwaitAsync(classicCount.SelectOptionAsync(countValue), cancellationToken);
        await session.SubmitAsync(Page.Locator(Selectors.RandomSubmitClassic), MoodleSelectors.PageIds.QuizEdit, cancellationToken);
    }

    private static string BankEditUrl(
        MoodleCourseModuleId quiz,
        QuestionBankLocation bankLocation,
        MoodleCategoryRef category)
    {
        if (bankLocation.Kind == QuestionBankLocationKind.Course)
        {
            return MoodleUrls.QuizEdit(quiz, category);
        }
        return MoodleUrls.QuizEdit(quiz);
    }

    private async Task SwitchModalBankAndSelectCategoryAsync(
        MoodleCourseModuleId bankId,
        MoodleCategoryRef category,
        string readySelector,
        CancellationToken cancellationToken)
    {
        var switchButton = Page.Locator(Selectors.SwitchBankButton);
        await TaskCancellation.AwaitAsync(switchButton.WaitForAsync(), cancellationToken);
        await session.WaitForIdleAsync(cancellationToken);
        await TaskCancellation.AwaitAsync(switchButton.ClickAsync(), cancellationToken);

        var bankLink = Page.Locator(Selectors.SwitchBankLink(bankId.Value)).First;
        await TaskCancellation.AwaitAsync(bankLink.WaitForAsync(), cancellationToken);
        await session.WaitForIdleAsync(cancellationToken);
        await TaskCancellation.AwaitAsync(bankLink.ClickAsync(), cancellationToken);

        var detachOptions = new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Detached,
            Timeout = (float) session.Options.LongTimeout.TotalMilliseconds,
        };
        await TaskCancellation.AwaitAsync(bankLink.WaitForAsync(detachOptions), cancellationToken);

        var readyElement = Page.Locator(readySelector);
        await TaskCancellation.AwaitAsync(readyElement.WaitForAsync(), cancellationToken);
        var attachedOptions = new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Attached,
            Timeout = (float) session.Options.LongTimeout.TotalMilliseconds,
        };
        var categorySelect = Page.Locator(Selectors.ModalCategoryFilterSelect);
        await TaskCancellation.AwaitAsync(categorySelect.WaitForAsync(attachedOptions), cancellationToken);
        await session.WaitForIdleAsync(cancellationToken);

        var selected = await TaskCancellation.AwaitAsync(
            categorySelect.EvaluateAsync<bool>(SelectCategoryOptionScript, category.Category.Value),
            cancellationToken);
        if (!selected)
        {
            throw new MoodleAutomationException(MoodleProblem.QuestionNotOffered, detail: category.ToQueryValue());
        }

        var includeSubcategories = Page.Locator(Selectors.ModalIncludeSubcategories);
        if (await TaskCancellation.AwaitAsync(includeSubcategories.CountAsync(), cancellationToken) > 0)
        {
            await TaskCancellation.AwaitAsync(includeSubcategories.UncheckAsync(), cancellationToken);
        }

        var applyFilters = Page.Locator(Selectors.ModalApplyFilters);
        await TaskCancellation.AwaitAsync(applyFilters.ClickAsync(), cancellationToken);
        await session.WaitForIdleAsync(cancellationToken);

        var waitOptions = new PageWaitForFunctionOptions
        {
            Timeout = (float) session.Options.LongTimeout.TotalMilliseconds,
            PollingInterval = 50,
        };
        var waitArgs = new object[] { Selectors.RandomFilterCondition, category.Category.Value };
        await TaskCancellation.AwaitAsync(
            Page.WaitForFunctionAsync(FilterConditionMatchesCategoryScript, arg: waitArgs, options: waitOptions),
            cancellationToken);
        await session.WaitForIdleAsync(cancellationToken);
    }

    private async Task OpenAddMenuAsync(string editUrl, CancellationToken cancellationToken)
    {
        await session.GotoAsync(
            relativeUrl: editUrl,
            expectedPageId: MoodleSelectors.PageIds.QuizEdit,
            cancellationToken: cancellationToken);
        var addMenu = Page.Locator(Selectors.AddMenu);
        await TaskCancellation.AwaitAsync(addMenu.ClickAsync(), cancellationToken);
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
