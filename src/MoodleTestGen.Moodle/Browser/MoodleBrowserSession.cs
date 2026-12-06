using System.Text.Json;
using Microsoft.Playwright;

namespace MoodleTestGen.Moodle.Browser;

/// <summary><c>M.cfg</c> of the current page. The sesskey itself is never read into .NET.</summary>
internal readonly record struct MoodlePageConfig(
    int UserId,
    bool HasSesskey,
    int CourseId,
    int CourseContextId,
    string Language);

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

    public static async Task<MoodleBrowserSession> OpenAsync(MoodleConnectionOptions options)
    {
        var playwright = await Playwright.CreateAsync();
        try
        {
            var browser = await LaunchAsync(playwright, options);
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
            var context = await browser.NewContextAsync(contextOptions);
            context.SetDefaultTimeout((float) options.UiTimeout.TotalMilliseconds);
            context.SetDefaultNavigationTimeout((float) options.LongTimeout.TotalMilliseconds);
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
            playwright.Dispose();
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
    public async Task NavigateAsync(string relativeUrl)
    {
        var url = Resolve(relativeUrl);
        await Page.GotoAsync(url.AbsoluteUri);
        await WaitForSettledAsync();
    }

    /// <summary>Opens a page and checks that Moodle showed it.</summary>
    public async Task GotoAsync(string relativeUrl, string expectedPageId)
    {
        await NavigateAsync(relativeUrl);
        await ExpectPageAsync(expectedPageId);
    }

    /// <summary>Clicks something that loads a new document, and waits until it has settled.</summary>
    public async Task ClickAndWaitForNavigationAsync(ILocator target)
    {
        await Page.EvaluateAsync($"() => {{ window.{StaleDocumentMarker} = true; }}");
        await target.ClickAsync();
        var options = new PageWaitForFunctionOptions
        {
            Timeout = LongTimeoutMilliseconds,
            PollingInterval = 100,
        };
        await Page.WaitForFunctionAsync($"() => !window.{StaleDocumentMarker}", arg: null, options);
        await WaitForSettledAsync();
    }

    /// <summary>Submits a form and checks the page Moodle answers with.</summary>
    public async Task SubmitAsync(ILocator submitButton, string expectedPageId)
    {
        await ClickAndWaitForNavigationAsync(submitButton);
        await ExpectPageAsync(expectedPageId);
    }

    /// <summary>Waits until the document has loaded and Moodle's pending JavaScript queue is empty.</summary>
    public async Task WaitForSettledAsync()
    {
        var loadOptions = new PageWaitForLoadStateOptions
        {
            Timeout = LongTimeoutMilliseconds,
        };
        await Page.WaitForLoadStateAsync(LoadState.Load, loadOptions);
        await WaitForIdleAsync();
    }

    /// <summary>Waits until Moodle's pending JavaScript queue (<c>M.util.pending_js</c>) is empty.</summary>
    public async Task WaitForIdleAsync()
    {
        var options = new PageWaitForFunctionOptions
        {
            Timeout = LongTimeoutMilliseconds,
            PollingInterval = 50,
        };
        await Page.WaitForFunctionAsync(MoodleSelectors.Page.IsIdleScript, arg: null, options);
    }

    public async Task ExpectPageAsync(string expectedPageId)
    {
        if (expectedPageId != MoodleSelectors.PageIds.Login && IsLoginUrl(Page.Url))
        {
            throw new MoodleAutomationException(MoodleProblem.SessionExpired, detail: "");
        }
        var fatalError = Page.Locator(MoodleSelectors.Page.FatalError);
        if (await fatalError.CountAsync() > 0)
        {
            var message = await fatalError.First.InnerTextAsync();
            throw new MoodleAutomationException(MoodleProblem.MoodleError, detail: message.Trim());
        }
        var bodySelector = MoodleSelectors.Page.Body(expectedPageId);
        var expectedBody = Page.Locator(bodySelector);
        if (await expectedBody.CountAsync() == 0)
        {
            var actualPageId = await Page.Locator("body").GetAttributeAsync("id");
            throw new MoodleAutomationException(MoodleProblem.UnexpectedPage, detail: actualPageId ?? "");
        }
    }

    public bool IsLoginUrl(string url)
    {
        var loginUrl = new Uri(Options.BaseUrl, MoodleUrls.Login);
        return url.StartsWith(loginUrl.GetLeftPart(UriPartial.Path), StringComparison.OrdinalIgnoreCase);
    }

    public async Task<MoodlePageConfig> ReadConfigAsync()
    {
        var config = await Page.EvaluateAsync<JsonElement>(MoodleSelectors.Page.ReadConfigScript);
        var language = config.GetProperty("language").GetString()!;
        return new MoodlePageConfig(
            UserId: config.GetProperty("userId").GetInt32(),
            HasSesskey: config.GetProperty("hasSesskey").GetBoolean(),
            CourseId: config.GetProperty("courseId").GetInt32(),
            CourseContextId: config.GetProperty("courseContextId").GetInt32(),
            Language: language);
    }

    public async Task<bool> IsSignedInAsync()
    {
        if (IsLoginUrl(Page.Url))
        {
            return false;
        }
        var config = await ReadConfigAsync();
        if (config.UserId <= 0)
        {
            return false;
        }
        if (!config.HasSesskey)
        {
            return false;
        }
        return true;
    }

    /// <summary>Saves the cookies of the signed-in session, readable only by the current user.</summary>
    public async Task SaveStorageStateAsync(CancellationToken cancellationToken = default)
    {
        var json = await _context.StorageStateAsync();
        var path = Path.GetFullPath(Options.StorageStatePath);
        var directory = Path.GetDirectoryName(path)!;
        MoodleDiagnostics.CreatePrivateDirectory(directory);
        var fileName = Path.GetFileName(path);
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
                    await writer.WriteAsync(json.AsMemory(), cancellationToken);
                    await writer.FlushAsync(cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }
            }
            File.Move(sourceFileName: tempPath, destFileName: path, overwrite: true);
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

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _browser.DisposeAsync();
        _playwright.Dispose();
    }
}
