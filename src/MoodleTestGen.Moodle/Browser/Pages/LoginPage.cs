using Microsoft.Playwright;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.Login;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>Signs in with the stored session, the login form, or an interactive (headed) browser.</summary>
internal sealed class LoginPage(MoodleBrowserSession session)
{
    private const string SignedInScript = """
        (origin) => location.origin === origin
            && !location.pathname.includes('/login/')
            && (window.M?.cfg?.userId ?? 0) > 0
        """;

    private IPage Page => session.Page;

    public async Task EnsureSignedInAsync()
    {
        await session.NavigateAsync(MoodleUrls.Dashboard);
        if (await session.IsSignedInAsync())
        {
            return;
        }
        var options = session.Options;
        if (options.Password.Length > 0)
        {
            await SignInWithPasswordAsync(username: options.Username, password: options.Password);
        }
        else if (options.Headed)
        {
            await WaitForInteractiveSignInAsync(options.Username);
        }
        else
        {
            throw new MoodleAutomationException(MoodleProblem.NotSignedIn, detail: "");
        }
        await session.SaveStorageStateAsync();
    }

    private async Task SignInWithPasswordAsync(string username, string password)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.Login, expectedPageId: MoodleSelectors.PageIds.Login);
        if (await Page.Locator(Selectors.Captcha).CountAsync() > 0)
        {
            throw new MoodleAutomationException(MoodleProblem.LoginNeedsInteraction, detail: "");
        }
        await Page.Locator(Selectors.Username).FillAsync(username);
        await Page.Locator(Selectors.Password).FillAsync(password);
        var submit = Page.Locator(Selectors.Submit);
        await session.ClickAndWaitForNavigationAsync(submit);
        if (!await session.IsSignedInAsync())
        {
            throw new MoodleAutomationException(MoodleProblem.LoginRejected, detail: "");
        }
    }

    /// <summary>Lets the user sign in by hand, including through SSO pages on other hosts.</summary>
    private async Task WaitForInteractiveSignInAsync(string username)
    {
        await session.NavigateAsync(MoodleUrls.Login);
        var usernameField = Page.Locator(Selectors.Username);
        if (username.Length > 0 && await usernameField.CountAsync() > 0)
        {
            await usernameField.FillAsync(username);
        }
        var origin = session.Options.BaseUrl.GetLeftPart(UriPartial.Authority);
        var options = new PageWaitForFunctionOptions
        {
            Timeout = (float) session.Options.InteractiveLoginTimeout.TotalMilliseconds,
            PollingInterval = 500,
        };
        await Page.WaitForFunctionAsync(SignedInScript, arg: origin, options);
        await session.WaitForSettledAsync();
    }
}
