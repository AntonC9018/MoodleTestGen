namespace MoodleTestGen.Moodle;

/// <summary>
/// How to reach and sign in to Moodle. A class rather than a record so that the password never
/// appears in a generated <c>ToString</c>.
/// </summary>
public sealed class MoodleConnectionOptions
{
    /// <summary>The Moodle site root, e.g. <c>https://moodle.example.edu/</c>.</summary>
    public required Uri BaseUrl
    {
        get;
        init
        {
            if (!IsValidBaseUrl(value))
            {
                throw new ArgumentException(
                    message: "The Moodle base URL must be an absolute http(s) URL without query or fragment.",
                    paramName: nameof(value));
            }
            var root = value.AbsoluteUri.EndsWith('/') ? value : new Uri($"{value.AbsoluteUri}/");
            field = root;
        }
    }

    public static bool IsValidBaseUrl(Uri? value)
    {
        if (value is null || !value.IsAbsoluteUri)
        {
            return false;
        }
        var isHttp = string.Equals(value.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        var isHttps = string.Equals(value.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        if (!isHttp && !isHttps)
        {
            return false;
        }
        if (value.Query.Length > 0)
        {
            return false;
        }
        if (value.Fragment.Length > 0)
        {
            return false;
        }
        return true;
    }

    /// <summary>
    /// The Playwright storage state (cookies) file. It is read when it exists and rewritten after a
    /// successful sign-in. It holds a live Moodle session: keep it private.
    /// </summary>
    public required string StorageStatePath { get; init; }

    /// <summary>Used for password sign-in and to prefill the interactive login form. Empty when unset.</summary>
    public string Username { get; init; } = "";

    /// <summary>Signs in with the login form when the stored session is missing or expired. Empty when unset.</summary>
    public string Password { get; init; } = "";

    /// <summary>
    /// Shows the browser. When the stored session is invalid and no password is configured, the user
    /// signs in by hand (SSO, CAPTCHA, MFA) and the session is saved for later headless runs.
    /// </summary>
    public bool Headed { get; init; }

    /// <summary>Where diagnostics bundles are written when a step fails.</summary>
    public string DiagnosticsDirectory { get; init; } = DefaultDiagnosticsDirectory;

    /// <summary>
    /// A Chromium or Chrome executable to use instead of Playwright's bundled Chromium, e.g. on
    /// systems where the bundled build cannot run. Empty uses (and if needed installs) the bundled one.
    /// </summary>
    public string BrowserExecutablePath { get; init; } = "";

    /// <summary>The timeout for ordinary page interactions.</summary>
    public TimeSpan UiTimeout
    {
        get;
        init
        {
            if (value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    paramName: nameof(value),
                    actualValue: value,
                    message: "UI timeout must be positive.");
            }
            field = value;
        }
    } = TimeSpan.FromSeconds(15);

    /// <summary>The timeout for slow server work: imports and form submissions.</summary>
    public TimeSpan LongTimeout
    {
        get;
        init
        {
            if (value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    paramName: nameof(value),
                    actualValue: value,
                    message: "Long timeout must be positive.");
            }
            field = value;
        }
    } = TimeSpan.FromSeconds(60);

    /// <summary>How long to wait for the user to finish an interactive (headed) sign-in.</summary>
    public TimeSpan InteractiveLoginTimeout
    {
        get;
        init
        {
            if (value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    paramName: nameof(value),
                    actualValue: value,
                    message: "Interactive login timeout must be positive.");
            }
            field = value;
        }
    } = TimeSpan.FromMinutes(5);

    public const string DefaultDiagnosticsDirectory = ".moodle-artifacts";
}
