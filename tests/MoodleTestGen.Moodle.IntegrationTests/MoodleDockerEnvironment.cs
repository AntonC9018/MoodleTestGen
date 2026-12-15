using System.Globalization;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace MoodleTestGen.Moodle.IntegrationTests;

/// <summary>
/// The Moodle started by <c>build/moodle-docker/up.sh</c>, described by the environment variables
/// that the script prints. Without <see cref="UrlVariable"/> every test is skipped.
/// </summary>
internal static class MoodleDockerEnvironment
{
    public const string UrlVariable = "MOODLETESTGEN_MOODLE_DOCKER_URL";
    public const string UsernameVariable = "MOODLETESTGEN_MOODLE_DOCKER_USERNAME";
    public const string PasswordVariable = "MOODLETESTGEN_MOODLE_DOCKER_PASSWORD";
    public const string CourseIdVariable = "MOODLETESTGEN_MOODLE_DOCKER_COURSE_ID";

    /// <summary>Optional Chromium executable, for systems where Playwright's bundled build cannot run.</summary>
    public const string BrowserVariable = "MOODLETESTGEN_MOODLE_BROWSER";

    public static bool IsConfigured => Read(UrlVariable).Length > 0;

    public static Uri Url => new(Read(UrlVariable));
    public static string Username => Read(UsernameVariable);
    public static string Password => Read(PasswordVariable);

    public static MoodleCourseId CourseId
    {
        get
        {
            var value = int.Parse(Read(CourseIdVariable), CultureInfo.InvariantCulture);
            return new MoodleCourseId(value);
        }
    }

    public static MoodleConnectionOptions Options(
        TestDirectory directory,
        bool withPassword = true,
        string? username = null)
    {
        return new MoodleConnectionOptions
        {
            BaseUrl = Url,
            Username = username ?? Username,
            Password = withPassword ? Password : "",
            StorageStatePath = Path.Combine(path1: directory.Path, path2: "storage-state.json"),
            DiagnosticsDirectory = Path.Combine(path1: directory.Path, path2: "diagnostics"),
            BrowserExecutablePath = Read(BrowserVariable),
        };
    }

    private static string Read(string variable) => Environment.GetEnvironmentVariable(variable) ?? "";
}

/// <summary>Runs only when the moodle-docker environment variables are set.</summary>
public sealed class MoodleDockerFactAttribute : FactAttribute
{
    public MoodleDockerFactAttribute()
    {
        if (!MoodleDockerEnvironment.IsConfigured)
        {
            Skip = $"Set {MoodleDockerEnvironment.UrlVariable} (see build/moodle-docker/README.md) to run against Moodle.";
        }
    }
}

internal sealed class TestDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("moodletestgen-it-").FullName;

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
