using System.Diagnostics;
using System.Globalization;
using Anton.Utilities;
using Microsoft.Playwright;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.QuizForm;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>
/// Result of creating a quiz activity. The quiz is always created hidden (<c>"0"</c>);
/// <see cref="VisibilityToPublish"/> records the value to set once apply and verification succeed,
/// and is empty when the quiz stays hidden.
/// </summary>
internal readonly record struct CreatedQuiz(MoodleCourseModuleId Id, string VisibilityToPublish)
{
    public bool NeedsPublishing => VisibilityToPublish.Length > 0;
}

/// <summary>Creates and updates a Moodle Quiz activity through <c>course/modedit.php</c>.</summary>
internal sealed class QuizSettingsPage(MoodleBrowserSession session)
{
    private const string OpenTimeField = "timeopen";
    private const string CloseTimeField = "timeclose";
    private const string HiddenVisibility = "0";
    private const string ShownVisibility = "1";
    private const int SecondsPerMinute = 60;
    private const int SecondsUnit = 1;

    /// <summary>The column suffixes of the review options checkboxes (mod/quiz/mod_form.php).</summary>
    private static readonly OneForEachEnumMemberArray<ReviewTime, string> ReviewTimeFields =
        OneForEach.Enum<ReviewTime>()
            .Builder<string>()
            .Set(ReviewTime.During, "during")
            .Set(ReviewTime.Immediately, "immediately")
            .Set(ReviewTime.Open, "open")
            .Set(ReviewTime.Closed, "closed")
            .Build();

    /// <summary>The row prefixes of the review options checkboxes.</summary>
    private static readonly OneForEachEnumMemberArray<ReviewItem, string> ReviewItemFields =
        OneForEach.Enum<ReviewItem>()
            .Builder<string>()
            .Set(ReviewItem.Attempt, "attempt")
            .Set(ReviewItem.MaxMarks, "maxmarks")
            .Set(ReviewItem.Correctness, "correctness")
            .Set(ReviewItem.Marks, "marks")
            .Set(ReviewItem.SpecificFeedback, "specificfeedback")
            .Set(ReviewItem.GeneralFeedback, "generalfeedback")
            .Set(ReviewItem.RightAnswer, "rightanswer")
            .Set(ReviewItem.OverallFeedback, "overallfeedback")
            .Build();

    private IPage Page => session.Page;

    /// <param name="accessRestrictions">
    /// The JSON from <see cref="AccessRestrictions.CreateJsonAsync"/>; empty for none.
    /// </param>
    public async Task<CreatedQuiz> CreateAsync(
        MoodleCourseId course,
        MoodleCourseSection section,
        string title,
        MoodleQuizSettings settings,
        string accessRestrictions)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.NewQuiz(course, section), expectedPageId: MoodleSelectors.PageIds.QuizForm);
        await ExpandAllAsync();
        await Page.Locator(Selectors.Name).FillAsync(title);
        if (settings.OpenTime.HasValue)
        {
            await SetDateAsync(OpenTimeField, settings.OpenTime.ValueOrThrow);
        }
        else
        {
            await Page.Locator(Selectors.DateEnabled(OpenTimeField)).UncheckAsync();
        }
        if (settings.CloseTime.HasValue)
        {
            await SetDateAsync(CloseTimeField, settings.CloseTime.ValueOrThrow);
        }
        else
        {
            await Page.Locator(Selectors.DateEnabled(CloseTimeField)).UncheckAsync();
        }
        if (settings.TimeLimit.HasValue)
        {
            await SetTimeLimitAsync(settings.TimeLimit.ValueOrThrow);
        }
        else
        {
            await Page.Locator(Selectors.TimeLimitEnabled).UncheckAsync();
        }
        await SelectAsync(Selectors.Attempts, settings.Attempts.Value);
        if (settings.Attempts != QuizAttemptLimit.Single)
        {
            await SelectAsync(Selectors.GradeMethod, (int) settings.GradeMethod);
        }
        var shuffleAnswers = settings.ShuffleAnswers ? 1 : 0;
        await SelectAsync(Selectors.ShuffleAnswers, shuffleAnswers);
        if (settings.ReviewOptions.HasValue)
        {
            await SetReviewOptionsAsync(settings.ReviewOptions.ValueOrThrow);
        }

        if (accessRestrictions.Length > 0)
        {
            await SetAccessRestrictionsAsync(accessRestrictions);
        }

        var formVisibility = await HideUntilPublishedAsync();
        var visibilityToPublish = VisibilityToPublish(settings.Visibility, formVisibility: formVisibility);

        await session.ClickAndWaitForNavigationAsync(Page.Locator(Selectors.SaveAndDisplay));
        await ThrowOnValidationErrorsAsync();
        await session.ExpectPageAsync(MoodleSelectors.PageIds.QuizView);
        var url = new Uri(Page.Url);
        var id = System.Web.HttpUtility.ParseQueryString(url.Query)["id"]!;
        var quizId = new MoodleCourseModuleId(int.Parse(id, CultureInfo.InvariantCulture));
        return new CreatedQuiz(Id: quizId, VisibilityToPublish: visibilityToPublish);
    }

    /// <summary>Updates the quiz's course visibility after questions and settings are verified.</summary>
    public async Task SetVisibilityAsync(MoodleCourseModuleId quiz, string visibility)
    {
        Debug.Assert(visibility.Length > 0, "Visibility value must not be empty.");
        await session.GotoAsync(relativeUrl: MoodleUrls.EditQuiz(quiz), expectedPageId: MoodleSelectors.PageIds.QuizForm);
        await ExpandAllAsync();
        await Page.Locator(Selectors.Visible).SelectOptionAsync(visibility);
        await session.ClickAndWaitForNavigationAsync(Page.Locator(Selectors.SaveAndDisplay));
        await ThrowOnValidationErrorsAsync();
        await session.ExpectPageAsync(MoodleSelectors.PageIds.QuizView);
    }

    private async Task ExpandAllAsync()
    {
        var expandAll = Page.Locator(MoodleSelectors.Page.ExpandAll);
        if (await expandAll.CountAsync() > 0)
        {
            await expandAll.First.ClickAsync();
        }
    }

    /// <summary>
    /// The field is hidden behind a JavaScript editor, which keeps the value as long as nobody uses
    /// the editor.
    /// </summary>
    private async Task SetAccessRestrictionsAsync(string restrictions)
    {
        var field = Page.Locator(Selectors.AccessRestrictions);
        if (await field.CountAsync() == 0)
        {
            throw new MoodleAutomationException(MoodleProblem.AccessRestrictionsUnavailable, detail: "");
        }
        await field.EvaluateAsync("(field, value) => { field.value = value; }", restrictions);
    }

    /// <param name="requested">What the settings ask for.</param>
    /// <param name="formVisibility">The default of the form; empty when the course hides new activities.</param>
    internal static string VisibilityToPublish(QuizVisibility requested, string formVisibility)
    {
        switch (requested)
        {
            case QuizVisibility.Visible:
            {
                return formVisibility;
            }
            case QuizVisibility.HiddenUntilOpen:
            {
                // The date restriction is what hides the quiz, so it has to be shown otherwise.
                if (formVisibility.Length == 0)
                {
                    return ShownVisibility;
                }
                return formVisibility;
            }
            case QuizVisibility.Hidden:
            {
                return "";
            }
            default:
            {
                throw new UnreachableException();
            }
        }
    }

    internal static string ResolveVisibilityToRestore(bool isPresent, bool isEnabled, string currentValue)
    {
        if (!isPresent)
        {
            throw new MoodleAutomationException(
                MoodleProblem.QuizVisibilityUnavailable,
                detail: "The quiz visibility field (#id_visible) is not present on the form.");
        }
        if (currentValue == HiddenVisibility)
        {
            return "";
        }
        if (!isEnabled)
        {
            var detail = string.Create(
                CultureInfo.InvariantCulture,
                $"The quiz visibility field (#id_visible) is disabled with value '{currentValue}', so the quiz cannot be created hidden.");
            throw new MoodleAutomationException(MoodleProblem.QuizVisibilityUnavailable, detail: detail);
        }
        return currentValue;
    }

    private async Task<string> HideUntilPublishedAsync()
    {
        var visible = Page.Locator(Selectors.Visible);
        var isPresent = await visible.CountAsync() > 0;
        if (!isPresent)
        {
            return ResolveVisibilityToRestore(isPresent: false, isEnabled: false, currentValue: "");
        }
        var isEnabled = await visible.IsEnabledAsync();
        var currentValue = await visible.InputValueAsync();
        var visibilityToRestore = ResolveVisibilityToRestore(
            isPresent: true,
            isEnabled: isEnabled,
            currentValue: currentValue);
        if (visibilityToRestore.Length > 0)
        {
            await visible.SelectOptionAsync(HiddenVisibility);
        }
        return visibilityToRestore;
    }

    private async Task SetDateAsync(string field, MoodleWallClockTime time)
    {
        await Page.Locator(Selectors.DateEnabled(field)).CheckAsync();
        var value = time.Value;
        await SelectAsync(Selectors.DatePart(field: field, part: "day"), value.Day);
        await SelectAsync(Selectors.DatePart(field: field, part: "month"), value.Month);
        await SelectAsync(Selectors.DatePart(field: field, part: "year"), value.Year);
        await SelectAsync(Selectors.DatePart(field: field, part: "hour"), value.Hour);
        await SelectAsync(Selectors.DatePart(field: field, part: "minute"), value.Minute);
    }

    /// <summary>Uses minutes when the limit is a whole number of minutes, seconds otherwise.</summary>
    private async Task SetTimeLimitAsync(QuizTimeLimit limit)
    {
        await Page.Locator(Selectors.TimeLimitEnabled).CheckAsync();
        var seconds = (long) limit.Value.TotalSeconds;
        var unit = seconds % SecondsPerMinute == 0 ? SecondsPerMinute : SecondsUnit;
        var number = (seconds / unit).ToString(CultureInfo.InvariantCulture);
        await Page.Locator(Selectors.TimeLimitNumber).FillAsync(number);
        await SelectAsync(Selectors.TimeLimitUnit, unit);
    }

    /// <summary>
    /// Sets every enabled review checkbox. Rows are visited in <see cref="ReviewItem"/> order, which
    /// puts the rows that other rows depend on first. Checkboxes that Moodle disables for the chosen
    /// settings (e.g. "after the quiz is closed" without a close time) keep Moodle's value, and
    /// "maximum marks" is skipped on Moodle versions without it.
    /// </summary>
    private async Task SetReviewOptionsAsync(QuizReviewOptions options)
    {
        foreach (var time in new EnumMembers<ReviewTime>())
        {
            foreach (var item in new EnumMembers<ReviewItem>())
            {
                var selector = Selectors.ReviewOption(item: ReviewItemFields[item], time: ReviewTimeFields[time]);
                var checkbox = Page.Locator(selector);
                if (await checkbox.CountAsync() == 0)
                {
                    continue;
                }
                if (await checkbox.IsDisabledAsync())
                {
                    continue;
                }
                await checkbox.SetCheckedAsync(options.IsChecked(time, item));
            }
        }
    }

    private async Task ThrowOnValidationErrorsAsync()
    {
        var formBody = Page.Locator(MoodleSelectors.Page.Body(MoodleSelectors.PageIds.QuizForm));
        if (await formBody.CountAsync() == 0)
        {
            return;
        }
        var errors = await Page.Locator(Selectors.ValidationErrors).AllInnerTextsAsync();
        var messages = errors
            .Select(error => error.Trim())
            .Where(error => error.Length > 0);
        var detail = string.Join(separator: " ", values: messages);
        throw new MoodleAutomationException(MoodleProblem.QuizFormRejected, detail: detail);
    }

    private async Task SelectAsync(string selector, int value)
    {
        var option = value.ToString(CultureInfo.InvariantCulture);
        await Page.Locator(selector).SelectOptionAsync(option);
    }
}
