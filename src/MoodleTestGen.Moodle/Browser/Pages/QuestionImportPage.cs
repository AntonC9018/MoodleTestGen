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

    public async Task ImportAsync(
        QuestionBankLocation location,
        string xmlFilePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await session.GotoAsync(
            relativeUrl: MoodleUrls.Import(location),
            expectedPageId: MoodleSelectors.PageIds.Import,
            cancellationToken: cancellationToken);
        var expandAll = Page.Locator(MoodleSelectors.Page.ExpandAll);
        if (await TaskCancellation.AwaitAsync(expandAll.CountAsync(), cancellationToken) > 0)
        {
            await TaskCancellation.AwaitAsync(expandAll.First.ClickAsync(), cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        await TaskCancellation.AwaitAsync(
            Page.Locator(Selectors.FormatXml).CheckAsync(),
            cancellationToken);
        await TaskCancellation.AwaitAsync(
            Page.Locator(Selectors.CategoryFromFile).CheckAsync(),
            cancellationToken);
        var contextFromFile = Page.Locator(Selectors.ContextFromFile);
        if (location.Kind == QuestionBankLocationKind.Course)
        {
            await TaskCancellation.AwaitAsync(contextFromFile.CheckAsync(), cancellationToken);
        }
        else
        {
            await TaskCancellation.AwaitAsync(contextFromFile.UncheckAsync(), cancellationToken);
        }
        await TaskCancellation.AwaitAsync(
            Page.Locator(Selectors.MatchGrades).SelectOptionAsync(MatchGradesError),
            cancellationToken);
        await TaskCancellation.AwaitAsync(
            Page.Locator(Selectors.StopOnError).SelectOptionAsync(StopOnError),
            cancellationToken);
        await UploadAsync(xmlFilePath, cancellationToken);

        var longTimeout = (float) session.Options.LongTimeout.TotalMilliseconds;
        await session.ClickAndWaitForNavigationAsync(Page.Locator(Selectors.Submit), cancellationToken);
        await session.ExpectPageAsync(MoodleSelectors.PageIds.Import, cancellationToken);
        var errors = Page.Locator(Selectors.Errors);
        if (await TaskCancellation.AwaitAsync(errors.CountAsync(), cancellationToken) > 0)
        {
            var message = await TaskCancellation.AwaitAsync(errors.First.InnerTextAsync(), cancellationToken);
            throw new MoodleAutomationException(MoodleProblem.ImportFailed, detail: message.Trim());
        }
        var formErrors = Page.Locator(Selectors.FormValidationErrors);
        if (await TaskCancellation.AwaitAsync(formErrors.CountAsync(), cancellationToken) > 0)
        {
            var message = await TaskCancellation.AwaitAsync(formErrors.First.InnerTextAsync(), cancellationToken);
            throw new MoodleAutomationException(MoodleProblem.ImportFailed, detail: message.Trim());
        }
        var success = Page.Locator(Selectors.SuccessContinue);
        var waitOptions = new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Attached,
            Timeout = longTimeout,
        };
        await TaskCancellation.AwaitAsync(success.WaitForAsync(waitOptions), cancellationToken);
    }

    /// <summary>Uploads through the file picker's "Upload a file" repository.</summary>
    private async Task UploadAsync(string xmlFilePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await TaskCancellation.AwaitAsync(
            Page.Locator(Selectors.ChooseFile).ClickAsync(),
            cancellationToken);
        var dialog = Page.Locator(Selectors.FilePickerDialog);
        await TaskCancellation.AwaitAsync(dialog.WaitForAsync(), cancellationToken);
        var uploadForm = Page.Locator(Selectors.UploadForm);
        if (!await TaskCancellation.AwaitAsync(uploadForm.IsVisibleAsync(), cancellationToken))
        {
            await TaskCancellation.AwaitAsync(
                Page.Locator(Selectors.UploadRepository).ClickAsync(),
                cancellationToken);
            await TaskCancellation.AwaitAsync(uploadForm.WaitForAsync(), cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        await TaskCancellation.AwaitAsync(
            Page.Locator(Selectors.UploadInput).SetInputFilesAsync(xmlFilePath),
            cancellationToken);
        await TaskCancellation.AwaitAsync(
            Page.Locator(Selectors.UploadButton).ClickAsync(),
            cancellationToken);
        var fileName = Path.GetFileName(xmlFilePath);
        var chosenFileFilter = new LocatorFilterOptions
        {
            HasText = fileName,
        };
        var chosenFile = Page.Locator(Selectors.ChosenFileName)
            .Filter(chosenFileFilter);
        await TaskCancellation.AwaitAsync(chosenFile.WaitForAsync(), cancellationToken);
        await session.WaitForIdleAsync(cancellationToken);
    }
}
