using Microsoft.Playwright;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.Import;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>
/// Imports a Moodle XML file into the course question bank. Categories come from the file
/// (<c>$course$/top/...</c>), so Moodle creates any missing category during the import.
/// </summary>
internal sealed class QuestionImportPage(MoodleBrowserSession session)
{
    private const string MatchGradesError = "error";
    private const string StopOnError = "1";

    private IPage Page => session.Page;

    public async Task ImportAsync(MoodleCourseId course, string xmlFilePath)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.Import(course), expectedPageId: MoodleSelectors.PageIds.Import);
        var expandAll = Page.Locator(MoodleSelectors.Page.ExpandAll);
        if (await expandAll.CountAsync() > 0)
        {
            await expandAll.First.ClickAsync();
        }
        await Page.Locator(Selectors.FormatXml).CheckAsync();
        await Page.Locator(Selectors.CategoryFromFile).CheckAsync();
        await Page.Locator(Selectors.ContextFromFile).CheckAsync();
        await Page.Locator(Selectors.MatchGrades).SelectOptionAsync(MatchGradesError);
        await Page.Locator(Selectors.StopOnError).SelectOptionAsync(StopOnError);
        await UploadAsync(xmlFilePath);

        var longTimeout = (float) session.Options.LongTimeout.TotalMilliseconds;
        await session.ClickAndWaitForNavigationAsync(Page.Locator(Selectors.Submit));
        await session.ExpectPageAsync(MoodleSelectors.PageIds.Import);
        var errors = Page.Locator(Selectors.Errors);
        if (await errors.CountAsync() > 0)
        {
            var message = await errors.First.InnerTextAsync();
            throw new MoodleAutomationException(MoodleProblem.ImportFailed, detail: message.Trim());
        }
        var formErrors = Page.Locator(Selectors.FormValidationErrors);
        if (await formErrors.CountAsync() > 0)
        {
            var message = await formErrors.First.InnerTextAsync();
            throw new MoodleAutomationException(MoodleProblem.ImportFailed, detail: message.Trim());
        }
        var success = Page.Locator(Selectors.SuccessContinue);
        var waitOptions = new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Attached,
            Timeout = longTimeout,
        };
        await success.WaitForAsync(waitOptions);
    }

    /// <summary>Uploads through the file picker's "Upload a file" repository.</summary>
    private async Task UploadAsync(string xmlFilePath)
    {
        await Page.Locator(Selectors.ChooseFile).ClickAsync();
        var dialog = Page.Locator(Selectors.FilePickerDialog);
        await dialog.WaitForAsync();
        var uploadForm = Page.Locator(Selectors.UploadForm);
        if (!await uploadForm.IsVisibleAsync())
        {
            await Page.Locator(Selectors.UploadRepository).ClickAsync();
            await uploadForm.WaitForAsync();
        }
        await Page.Locator(Selectors.UploadInput).SetInputFilesAsync(xmlFilePath);
        await Page.Locator(Selectors.UploadButton).ClickAsync();
        var fileName = Path.GetFileName(xmlFilePath);
        var chosenFileFilter = new LocatorFilterOptions
        {
            HasText = fileName,
        };
        var chosenFile = Page.Locator(Selectors.ChosenFileName)
            .Filter(chosenFileFilter);
        await chosenFile.WaitForAsync();
        await session.WaitForIdleAsync();
    }
}
