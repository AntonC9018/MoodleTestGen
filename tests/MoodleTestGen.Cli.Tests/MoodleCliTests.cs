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

    [Fact]
    public void DefaultStorageStateIsPerHost()
    {
        var path = MoodleCommands.DefaultStorageStatePath(new Uri("https://moodle.example.edu/sub/"));

        Assert.EndsWith(expectedEndString: "moodle-session-moodle.example.edu.json", actualString: path);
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
        var result = app.CreateRunner()
            .RunInMem(arguments);
        Directory.Delete(root, recursive: true);
        return result;
    }
}
