using CommandDotNet.TestTools;
using MoodleTestGen;
using MoodleTestGen.Cli;

namespace MoodleTestGen.Cli.Tests;

/// <summary>Argument and configuration validation of <c>moodle apply</c>; none of these start a browser.</summary>
public sealed class MoodleCliTests
{
    [Fact]
    public void ApplyRejectsResolutionsThatAConflictDoesNotAllow()
    {
        var result = Run("moodle", "apply", "exam", "--course", "5", "--on-duplicate-questions", "create-new");

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        var error = result.Console.Error.ToString();
        Assert.Contains(expectedSubstring: "--on-duplicate-questions must be one of: abort, skip.", actualString: error);
    }

    [Fact]
    public void ApplyRequiresCourseAndBaseUrl()
    {
        var result = Run(configuration: [], "moodle", "apply", "exam");

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        var error = result.Console.Error.ToString();
        Assert.Contains(expectedSubstring: "--course or Moodle:CourseId", actualString: error);
        Assert.Contains(expectedSubstring: "Moodle:BaseUrl", actualString: error);
    }

    [Fact]
    public void ApplyRejectsUnknownQuizLanguageAndDuration()
    {
        var result = Run("moodle", "apply", "exam", "--course", "5", "--language", "ru", "--duration", "-01:00:00");

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        var error = result.Console.Error.ToString();
        Assert.Contains(expectedSubstring: "--language must be one of the quiz languages: en", actualString: error);
        Assert.Contains(expectedSubstring: "--duration", actualString: error);
    }

    [Fact]
    public void ApplyRejectsUnknownQuiz()
    {
        var result = Run("moodle", "apply", "missing", "--course", "5");

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "Unknown quiz 'missing'", actualString: result.Console.Error.ToString());
    }

    [Theory]
    [InlineData("file:///tmp/moodle")]
    [InlineData("ftp://moodle.example.edu")]
    [InlineData("https://moodle.example.edu/?lang=en")]
    [InlineData("https://moodle.example.edu/#section")]
    public void ApplyRejectsNonHttpOrQueryBaseUrl(string baseUrl)
    {
        var configuration = new Dictionary<string, string?>
        {
            ["Moodle:BaseUrl"] = baseUrl,
        };
        var result = Run(configuration, "moodle", "apply", "exam", "--course", "5");

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "Moodle:BaseUrl", actualString: result.Console.Error.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ApplyRejectsWhitespaceTitle(string title)
    {
        var result = Run("moodle", "apply", "exam", "--course", "5", "--title", title);

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "--title", actualString: result.Console.Error.ToString());
    }

    [Theory]
    [InlineData("not-a-number")]
    [InlineData("1")]
    [InlineData("-5")]
    public void ApplyRejectsInvalidConfiguredCourseId(string configuredCourseId)
    {
        var configuration = new Dictionary<string, string?>
        {
            ["Moodle:BaseUrl"] = "https://moodle.example.edu",
            ["Moodle:CourseId"] = configuredCourseId,
        };
        var result = Run(configuration, "moodle", "apply", "exam");

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "Moodle:CourseId", actualString: result.Console.Error.ToString());
    }

    [Fact]
    public void DefaultStorageStateIsPerHost()
    {
        var path = MoodleCommands.DefaultStorageStatePath(new Uri("https://moodle.example.edu/sub/"));

        Assert.True(Path.IsPathRooted(path));
        Assert.EndsWith(expectedEndString: "moodle-session-moodle.example.edu.json", actualString: path);
    }

    [Fact]
    public void DefaultStorageStateSeparatesNonDefaultPortsAndSanitizesIpv6()
    {
        var first = MoodleCommands.DefaultStorageStatePath(new Uri("http://localhost:8405/"));
        var second = MoodleCommands.DefaultStorageStatePath(new Uri("http://localhost:8401/"));
        var ipv6 = MoodleCommands.DefaultStorageStatePath(new Uri("http://[::1]:8405/"));

        Assert.EndsWith(expectedEndString: "moodle-session-localhost-8405.json", actualString: first);
        Assert.EndsWith(expectedEndString: "moodle-session-localhost-8401.json", actualString: second);
        Assert.NotEqual(expected: first, actual: second);
        var ipv6FileName = Path.GetFileName(ipv6);
        Assert.DoesNotContain(expectedSubstring: ":", actualString: ipv6FileName);
        Assert.EndsWith(expectedEndString: "-8405.json", actualString: ipv6FileName);
    }

    private static AppRunnerResult Run(params string[] arguments)
    {
        var configuration = new Dictionary<string, string?>
        {
            ["Moodle:BaseUrl"] = "https://moodle.example.edu",
        };
        return Run(configuration, arguments);
    }

    private static AppRunnerResult Run(Dictionary<string, string?> configuration, params string[] arguments)
    {
        var root = Directory.CreateTempSubdirectory("moodletestgen-cli-").FullName;
        try
        {
            var app = MoodleTestGenApp.CreateBuilder(
                args: [],
                driverAssembly: typeof(MoodleCliTests).Assembly,
                contentRoot: root,
                environment: configuration);
            app.AddQuiz("exam", quiz =>
            {
                quiz.Languages(Language.En);
                quiz.Essay(question =>
                {
                    question.Name("explain");
                    question.Question(text => text.Text("Explain."));
                });
            });
            return app.CreateRunner()
                .RunInMem(arguments);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
