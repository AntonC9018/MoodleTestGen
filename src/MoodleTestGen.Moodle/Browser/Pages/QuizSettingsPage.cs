using System.Globalization;
using Anton.Utilities;
using Microsoft.Playwright;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.QuizForm;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>Creates a Moodle Quiz activity through <c>course/modedit.php</c>.</summary>
internal sealed class QuizSettingsPage(MoodleBrowserSession session)
{
    private const string OpenTimeField = "timeopen";
    private const string CloseTimeField = "timeclose";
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

    public async Task<MoodleCourseModuleId> CreateAsync(
        MoodleCourseId course,
        MoodleCourseSection section,
        string title,
        MoodleQuizSettings settings)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.NewQuiz(course, section), expectedPageId: MoodleSelectors.PageIds.QuizForm);
        var expandAll = Page.Locator(MoodleSelectors.Page.ExpandAll);
        if (await expandAll.CountAsync() > 0)
        {
            await expandAll.First.ClickAsync();
        }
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

        await session.ClickAndWaitForNavigationAsync(Page.Locator(Selectors.SaveAndDisplay));
        await ThrowOnValidationErrorsAsync();
        await session.ExpectPageAsync(MoodleSelectors.PageIds.QuizView);
        var url = new Uri(Page.Url);
        var id = System.Web.HttpUtility.ParseQueryString(url.Query)["id"]!;
        return new MoodleCourseModuleId(int.Parse(id, CultureInfo.InvariantCulture));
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
