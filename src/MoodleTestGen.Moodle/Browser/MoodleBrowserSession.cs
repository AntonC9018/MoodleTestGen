using System.Diagnostics;
using System.Text.Json;
using Microsoft.Playwright;

namespace MoodleTestGen.Moodle.Browser;

/// <summary><c>M.cfg</c> of the current page. The sesskey itself is never read into .NET.</summary>
internal readonly record struct MoodlePageConfig(
    bool HasMoodleConfig,
    bool HasConfigUserId,
    int UserId,
    bool HasSesskey,
    bool HasBody,
    bool HasNotLoggedInClass,
    bool HasLoginPrompt,
    int CourseId,
    OptionalMoodleContextId CourseContextId,
    OptionalMoodleContextId ContextId,
    string Language)
{
    /// <summary>
    /// Moodle 4.3+ populates <c>M.cfg.userId</c> (0 = anonymous, 1 = guest, real accounts start at 2).
    /// Moodle 4.1 to 4.2 omit it and rely on <c>body.notloggedin</c> plus usermenu/logininfo login links
    /// (which appear under <c>autologinguests</c>).
    /// </summary>
    public bool IsSignedIn
    {
        get
        {
            if (!HasMoodleConfig)
            {
                return false;
            }
            if (!HasSesskey)
            {
                return false;
            }
            if (HasConfigUserId)
            {
                if (UserId <= 1)
                {
                    return false;
                }
                return true;
            }
            if (!HasBody)
            {
                return false;
            }
            if (HasNotLoggedInClass)
            {
                return false;
            }
            if (HasLoginPrompt)
            {
                return false;
            }
            return true;
        }
    }

    public static MoodlePageConfig FromJson(JsonElement config)
    {
        var language = config.GetProperty("language").GetString()!;
        var courseContextId = ReadOptionalContextId(config, propertyName: "courseContextId");
        var contextId = ReadOptionalContextId(config, propertyName: "contextId");
        return new MoodlePageConfig(
            HasMoodleConfig: config.GetProperty("hasMoodleConfig").GetBoolean(),
            HasConfigUserId: config.GetProperty("hasConfigUserId").GetBoolean(),
            UserId: config.GetProperty("userId").GetInt32(),
            HasSesskey: config.GetProperty("hasSesskey").GetBoolean(),
            HasBody: config.GetProperty("hasBody").GetBoolean(),
            HasNotLoggedInClass: config.GetProperty("hasNotLoggedInClass").GetBoolean(),
            HasLoginPrompt: config.GetProperty("hasLoginPrompt").GetBoolean(),
            CourseId: config.GetProperty("courseId").GetInt32(),
            CourseContextId: courseContextId,
            ContextId: contextId,
            Language: language);
    }

    private static OptionalMoodleContextId ReadOptionalContextId(JsonElement config, string propertyName)
    {
        if (!config.TryGetProperty(propertyName, out var property))
        {
            return OptionalMoodleContextId.Null;
        }
        if (property.ValueKind != JsonValueKind.Number)
        {
            return OptionalMoodleContextId.Null;
        }
        if (!property.TryGetInt32(out var value))
        {
            return OptionalMoodleContextId.Null;
        }
        if (value <= 0)
        {
            return OptionalMoodleContextId.Null;
        }
        return new MoodleContextId(value);
    }
}

/// <summary>
/// One signed-in browser page plus the navigation rules every page object relies on: each
/// navigation adds <c>lang=en</c>, waits until Moodle's <c>M.util.pending_js</c> queue is empty, and
/// fails on a login redirect, a Moodle error page or an unexpected page.
/// </summary>
internal sealed class MoodleBrowserSession : IAsyncDisposable
{
    private const string StaleDocumentMarker = "__moodleTestGenStaleDocument";
    private const string MissingBrowserMessage = "Executable doesn't exist";

    private readonly IPlaywright _playwright;
    private readonly IBrowser _browser;
    private readonly IBrowserContext _context;
    private bool _isTracing;

    private MoodleBrowserSession(
        MoodleConnectionOptions options,
        IPlaywright playwright,
        IBrowser browser,
        IBrowserContext context,
        IPage page)
    {
        Options = options;
        ExtraSecrets = options.Password.Length > 0 ? [options.Password] : [];
        _playwright = playwright;
        _browser = browser;
        _context = context;
        Page = page;
        Diagnostics = new MoodleDiagnostics(page, ExtraSecrets);
    }

    public MoodleConnectionOptions Options { get; }
    public IReadOnlyList<string> ExtraSecrets { get; }
    public IPage Page { get; }
    public MoodleDiagnostics Diagnostics { get; }

    private float LongTimeoutMilliseconds => (float) Options.LongTimeout.TotalMilliseconds;

    public static async Task<MoodleBrowserSession> OpenAsync(
        MoodleConnectionOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var playwright = await Playwright.CreateAsync();
        IBrowser? browser = null;
        IBrowserContext? context = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            browser = await LaunchAsync(playwright, options);
            cancellationToken.ThrowIfCancellationRequested();
            var storageStatePath = File.Exists(options.StorageStatePath) ? options.StorageStatePath : null;
            var viewport = new ViewportSize
            {
                Width = 1366,
                Height = 900,
            };
            var contextOptions = new BrowserNewContextOptions
            {
                Locale = "en-US",
                StorageStatePath = storageStatePath,
                ViewportSize = viewport,
            };
            context = await browser.NewContextAsync(contextOptions);
            context.SetDefaultTimeout((float) options.UiTimeout.TotalMilliseconds);
            context.SetDefaultNavigationTimeout((float) options.LongTimeout.TotalMilliseconds);
            cancellationToken.ThrowIfCancellationRequested();
            var page = await context.NewPageAsync();
            return new MoodleBrowserSession(
                options: options,
                playwright: playwright,
                browser: browser,
                context: context,
                page: page);
        }
        catch
        {
            await DisposeResourcesAsync(context: context, browser: browser, playwright: playwright);
            throw;
        }
    }

    private static async Task<IBrowser> LaunchAsync(IPlaywright playwright, MoodleConnectionOptions options)
    {
        var executablePath = options.BrowserExecutablePath.Length > 0 ? options.BrowserExecutablePath : null;
        var launchOptions = new BrowserTypeLaunchOptions
        {
            Headless = !options.Headed,
            ExecutablePath = executablePath,
        };
        try
        {
            return await playwright.Chromium.LaunchAsync(launchOptions);
        }
        catch (PlaywrightException exception) when (IsBundledBrowserMissing(exception, options))
        {
            InstallChromium();
            return await playwright.Chromium.LaunchAsync(launchOptions);
        }
    }

    private static bool IsBundledBrowserMissing(PlaywrightException exception, MoodleConnectionOptions options)
    {
        if (options.BrowserExecutablePath.Length > 0)
        {
            return false;
        }
        if (!exception.Message.Contains(MissingBrowserMessage, StringComparison.Ordinal))
        {
            return false;
        }
        return true;
    }

    /// <summary>Installs Playwright's Chromium, as <c>playwright install chromium</c> would.</summary>
    private static void InstallChromium()
    {
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        if (exitCode != 0)
        {
            throw new MoodleAutomationException(MoodleProblem.BrowserInstallFailed, detail: "");
        }
    }

    public Uri Resolve(string relativeUrl)
    {
        var separator = relativeUrl.Contains('?') ? '&' : '?';
        return new Uri(Options.BaseUrl, $"{relativeUrl}{separator}lang=en");
    }

    /// <summary>Opens a page without checking which page Moodle showed.</summary>
    public async Task NavigateAsync(string relativeUrl, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var url = Resolve(relativeUrl);
        await TaskCancellation.AwaitAsync(Page.GotoAsync(url.AbsoluteUri), cancellationToken);
        await WaitForSettledAsync(cancellationToken);
    }

    /// <summary>Opens a page and checks that Moodle showed it.</summary>
    public async Task GotoAsync(
        string relativeUrl,
        string expectedPageId,
        CancellationToken cancellationToken = default)
    {
        await NavigateAsync(relativeUrl, cancellationToken);
        await ExpectPageAsync(expectedPageId, cancellationToken);
    }

    /// <summary>Opens a page, checks that Moodle showed one of <paramref name="expectedPageIds"/>, and returns that body id.</summary>
    public async Task<string> GotoAnyAsync(
        string relativeUrl,
        IReadOnlyList<string> expectedPageIds,
        CancellationToken cancellationToken = default)
    {
        await NavigateAsync(relativeUrl, cancellationToken);
        return await ExpectAnyPageAsync(expectedPageIds, cancellationToken);
    }

    /// <summary>Opens a page, verifies that its body id starts with <paramref name="expectedPageIdPrefix"/>, and returns that body id.</summary>
    public async Task<string> GotoPagePrefixAsync(
        string relativeUrl,
        string expectedPageIdPrefix,
        CancellationToken cancellationToken = default)
    {
        await NavigateAsync(relativeUrl, cancellationToken);
        return await ExpectPagePrefixAsync(expectedPageIdPrefix, cancellationToken);
    }

    /// <summary>Clicks something that loads a new document, and waits until it has settled.</summary>
    public async Task ClickAndWaitForNavigationAsync(
        ILocator target,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await TaskCancellation.AwaitAsync(
            Page.EvaluateAsync($"() => {{ window.{StaleDocumentMarker} = true; }}"),
            cancellationToken);
        await TaskCancellation.AwaitAsync(target.ClickAsync(), cancellationToken);
        var options = new PageWaitForFunctionOptions
        {
            Timeout = LongTimeoutMilliseconds,
            PollingInterval = 100,
        };
        await TaskCancellation.AwaitAsync(
            Page.WaitForFunctionAsync($"() => !window.{StaleDocumentMarker}", arg: null, options),
            cancellationToken);
        await WaitForSettledAsync(cancellationToken);
    }

    /// <summary>Submits a form and checks the page Moodle answers with.</summary>
    public async Task SubmitAsync(
        ILocator submitButton,
        string expectedPageId,
        CancellationToken cancellationToken = default)
    {
        await ClickAndWaitForNavigationAsync(submitButton, cancellationToken);
        await ExpectPageAsync(expectedPageId, cancellationToken);
    }

    /// <summary>Waits until the document has loaded and Moodle's pending JavaScript queue is empty.</summary>
    public async Task WaitForSettledAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var loadOptions = new PageWaitForLoadStateOptions
        {
            Timeout = LongTimeoutMilliseconds,
        };
        await TaskCancellation.AwaitAsync(Page.WaitForLoadStateAsync(LoadState.Load, loadOptions), cancellationToken);
        await WaitForIdleAsync(cancellationToken);
    }

    /// <summary>Waits until Moodle's pending JavaScript queue (<c>M.util.pending_js</c>) is empty.</summary>
    public async Task WaitForIdleAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var options = new PageWaitForFunctionOptions
        {
            Timeout = LongTimeoutMilliseconds,
            PollingInterval = 50,
        };
        await TaskCancellation.AwaitAsync(
            Page.WaitForFunctionAsync(MoodleSelectors.Page.IsIdleScript, arg: null, options),
            cancellationToken);
    }

    public async Task ExpectPageAsync(string expectedPageId, CancellationToken cancellationToken = default)
    {
        await ExpectAnyPageAsync([expectedPageId], cancellationToken);
    }

    public async Task<string> ExpectAnyPageAsync(
        IReadOnlyList<string> expectedPageIds,
        CancellationToken cancellationToken = default)
    {
        Debug.Assert(expectedPageIds.Count > 0, "Expected at least one page id.");
        var allowLoginPage = expectedPageIds.Contains(MoodleSelectors.PageIds.Login, StringComparer.Ordinal);
        await EnsureAuthenticatedAndNoFatalErrorAsync(
            allowLoginPage: allowLoginPage,
            cancellationToken: cancellationToken);
        var actualPageId = await TaskCancellation.AwaitAsync(
            Page.Locator("body").GetAttributeAsync("id"),
            cancellationToken) ?? "";
        if (!expectedPageIds.Contains(actualPageId, StringComparer.Ordinal))
        {
            throw new MoodleAutomationException(MoodleProblem.UnexpectedPage, detail: actualPageId);
        }
        return actualPageId;
    }

    public async Task<string> ExpectPagePrefixAsync(
        string expectedPageIdPrefix,
        CancellationToken cancellationToken = default)
    {
        await EnsureAuthenticatedAndNoFatalErrorAsync(allowLoginPage: false, cancellationToken: cancellationToken);
        var actualPageId = await TaskCancellation.AwaitAsync(
            Page.Locator("body").GetAttributeAsync("id"),
            cancellationToken) ?? "";
        if (!actualPageId.StartsWith(expectedPageIdPrefix, StringComparison.Ordinal))
        {
            throw new MoodleAutomationException(MoodleProblem.UnexpectedPage, detail: actualPageId);
        }
        return actualPageId;
    }

    private async Task EnsureAuthenticatedAndNoFatalErrorAsync(
        bool allowLoginPage,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!allowLoginPage && IsSessionExpiredUrl(Page.Url))
        {
            throw new MoodleAutomationException(MoodleProblem.SessionExpired, detail: "");
        }
        var fatalError = Page.Locator(MoodleSelectors.Page.FatalError);
        if (await TaskCancellation.AwaitAsync(fatalError.CountAsync(), cancellationToken) > 0)
        {
            var message = await TaskCancellation.AwaitAsync(fatalError.First.InnerTextAsync(), cancellationToken);
            throw new MoodleAutomationException(MoodleProblem.MoodleError, detail: message.Trim());
        }
    }

    public bool IsLoginUrl(string url)
    {
        var loginUrl = new Uri(Options.BaseUrl, MoodleUrls.Login);
        var loginPath = loginUrl.GetLeftPart(UriPartial.Path);
        return url.StartsWith(loginPath, StringComparison.OrdinalIgnoreCase);
    }

    public bool IsSessionExpiredUrl(string url)
    {
        if (IsLoginUrl(url))
        {
            return true;
        }
        if (!IsSameOrigin(url))
        {
            return true;
        }
        return false;
    }

    public bool IsSameOrigin(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var current))
        {
            return false;
        }
        if (!IsSameOrigin(baseUrl: Options.BaseUrl, currentUrl: current))
        {
            return false;
        }
        return true;
    }

    internal static bool IsSameOrigin(Uri baseUrl, Uri currentUrl)
    {
        if (!string.Equals(baseUrl.Scheme, currentUrl.Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!string.Equals(baseUrl.Host, currentUrl.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (baseUrl.Port != currentUrl.Port)
        {
            return false;
        }
        return true;
    }

    public async Task<MoodlePageConfig> ReadConfigAsync()
    {
        var config = await Page.EvaluateAsync<JsonElement>(MoodleSelectors.Page.ReadConfigScript);
        return MoodlePageConfig.FromJson(config);
    }

    public async Task<bool> IsSignedInAsync()
    {
        if (IsSessionExpiredUrl(Page.Url))
        {
            return false;
        }
        var config = await ReadConfigAsync();
        if (!config.IsSignedIn)
        {
            return false;
        }
        return true;
    }

    /// <summary>Saves the cookies of the signed-in session, readable only by the current user.</summary>
    public async Task SaveStorageStateAsync(CancellationToken cancellationToken = default)
    {
        var json = await _context.StorageStateAsync();
        await WritePrivateFileAsync(path: Options.StorageStatePath, content: json, cancellationToken: cancellationToken);
    }

    internal static async Task WritePrivateFileAsync(
        string path,
        string content,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        MoodleDiagnostics.EnsurePrivateParentDirectory(directory);
        var fileName = Path.GetFileName(fullPath);
        var tempFileName = $".{fileName}.{Guid.NewGuid():N}.tmp";
        var tempPath = Path.Combine(path1: directory, path2: tempFileName);
        var streamOptions = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            streamOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        try
        {
            await using (var stream = new FileStream(tempPath, streamOptions))
            {
                await using (var writer = new StreamWriter(stream))
                {
                    await writer.WriteAsync(content.AsMemory(), cancellationToken);
                    await writer.FlushAsync(cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }
            }
            File.Move(sourceFileName: tempPath, destFileName: fullPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Records a Playwright trace for the diagnostics bundle. Started only after sign-in so that the
    /// trace never contains the typed password.
    /// </summary>
    public async Task StartTracingAsync()
    {
        var options = new TracingStartOptions
        {
            Screenshots = true,
            Snapshots = true,
            Title = "moodle apply",
        };
        await _context.Tracing.StartAsync(options);
        _isTracing = true;
    }

    /// <summary>Stops tracing; writes the trace when <paramref name="path"/> is not empty.</summary>
    public async Task<bool> StopTracingAsync(string path)
    {
        if (!_isTracing)
        {
            return false;
        }
        _isTracing = false;
        var options = new TracingStopOptions
        {
            Path = path.Length > 0 ? path : null,
        };
        await _context.Tracing.StopAsync(options);
        return true;
    }

    public ValueTask DisposeAsync()
    {
        return DisposeResourcesAsync(context: _context, browser: _browser, playwright: _playwright);
    }

    private static async ValueTask DisposeResourcesAsync(
        IBrowserContext? context,
        IBrowser? browser,
        IPlaywright playwright)
    {
        try
        {
            if (context is not null)
            {
                await context.DisposeAsync();
            }
        }
        finally
        {
            try
            {
                if (browser is not null)
                {
                    await browser.DisposeAsync();
                }
            }
            finally
            {
                playwright.Dispose();
            }
        }
    }
}

internal static class TaskCancellation
{
    public static Task AwaitAsync(Task task, CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
        {
            return task;
        }
        return AwaitWithObservationAsync(task, cancellationToken);
    }

    public static Task<T> AwaitAsync<T>(Task<T> task, CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
        {
            return task;
        }
        return AwaitWithObservationAsync(task, cancellationToken);
    }

    private static async Task AwaitWithObservationAsync(Task task, CancellationToken cancellationToken)
    {
        try
        {
            await task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ObserveFault(task);
            throw;
        }
    }

    private static async Task<T> AwaitWithObservationAsync<T>(Task<T> task, CancellationToken cancellationToken)
    {
        try
        {
            return await task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ObserveFault(task);
            throw;
        }
    }

    private static void ObserveFault(Task task)
    {
        _ = task.ContinueWith(
            static faulted => _ = faulted.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
