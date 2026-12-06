using CommandDotNet.TestTools;
using MoodleTestGen;
using MoodleTestGen.Cli;
using MoodleTestGen.Moodle;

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
    public void DefaultStorageStateIsPerSchemeAndHost()
    {
        var path = MoodleCommands.DefaultStorageStatePath(new Uri("https://moodle.example.edu/sub/"));

        Assert.True(Path.IsPathRooted(path));
        Assert.EndsWith(expectedEndString: "moodle-session-https-moodle.example.edu.json", actualString: path);
    }

    [Fact]
    public void DefaultStorageStateSeparatesHttpAndHttpsOnDefaultPorts()
    {
        var httpPath = MoodleCommands.DefaultStorageStatePath(new Uri("http://moodle.example.edu/"));
        var httpsPath = MoodleCommands.DefaultStorageStatePath(new Uri("https://moodle.example.edu/"));

        Assert.EndsWith(expectedEndString: "moodle-session-http-moodle.example.edu.json", actualString: httpPath);
        Assert.EndsWith(expectedEndString: "moodle-session-https-moodle.example.edu.json", actualString: httpsPath);
        Assert.NotEqual(expected: httpPath, actual: httpsPath);
    }

    [Fact]
    public void DefaultStorageStateSeparatesNonDefaultPortsAndSanitizesIpv6()
    {
        var first = MoodleCommands.DefaultStorageStatePath(new Uri("http://localhost:8405/"));
        var second = MoodleCommands.DefaultStorageStatePath(new Uri("http://localhost:8401/"));
        var ipv6 = MoodleCommands.DefaultStorageStatePath(new Uri("http://[::1]:8405/"));

        Assert.EndsWith(expectedEndString: "moodle-session-http-localhost-8405.json", actualString: first);
        Assert.EndsWith(expectedEndString: "moodle-session-http-localhost-8401.json", actualString: second);
        Assert.NotEqual(expected: first, actual: second);
        var ipv6FileName = Path.GetFileName(ipv6);
        Assert.DoesNotContain(expectedSubstring: ":", actualString: ipv6FileName);
        Assert.StartsWith(expectedStartString: "moodle-session-http-", actualString: ipv6FileName);
        Assert.EndsWith(expectedEndString: "-8405.json", actualString: ipv6FileName);
    }

    [Fact]
    public void CheckPlansReadyRejectsCrossLanguageCollisionsBeforeApply()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En, Language.Ro);
        builder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath("Quiz");
            options.CategoryPathSelector = (_, set) => new FullCategoryPath($"Shared/{set.Name}");
        });
        builder.QuestionSet("Set1", questions =>
        {
            questions.Essay(question =>
            {
                question.Name("explain");
                question.Question(text => text.Text("Explain."));
            });
        });
        var quiz = builder.Build("Exam");
        var courseId = new MoodleCourseId(5);
        var contextId = new MoodleContextId(50);
        var course = new MoodleCourse(Id: courseId, Context: contextId);
        var snapshot = new PreflightSnapshot(
            Course: course,
            Categories: [],
            Questions: [],
            Quizzes: []);
        var plans = quiz.Languages
            .Select(language =>
            {
                var request = new MoodleApplyRequest
                {
                    Quiz = quiz,
                    Language = language,
                    CourseId = course.Id,
                    QuizTitle = "Same Title",
                };
                return ApplyPlanner.Plan(request, snapshot);
            })
            .ToArray();
        var console = new TestConsole();

        var ready = MoodleCommands.CheckPlansReady(plans, console);

        Assert.False(ready);
        var error = console.Error.ToString();
        Assert.Contains(expectedSubstring: "Shared/Set1", actualString: error);
        Assert.Contains(expectedSubstring: "Same Title", actualString: error);
        Assert.Contains(expectedSubstring: "Nothing was changed", actualString: error);
    }

    [Fact]
    public void CheckPlansReadyAllowsIndependentMultilingualPlans()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En, Language.Ro);
        builder.QuestionSet("Set1", questions =>
        {
            questions.Essay(question =>
            {
                question.Name("explain");
                question.Question(text => text.Text("Explain."));
            });
        });
        var quiz = builder.Build("Exam");
        var courseId = new MoodleCourseId(5);
        var contextId = new MoodleContextId(50);
        var course = new MoodleCourse(Id: courseId, Context: contextId);
        var snapshot = new PreflightSnapshot(
            Course: course,
            Categories: [],
            Questions: [],
            Quizzes: []);
        var plans = quiz.Languages
            .Select(language =>
            {
                var request = new MoodleApplyRequest
                {
                    Quiz = quiz,
                    Language = language,
                    CourseId = course.Id,
                    QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, language),
                };
                return ApplyPlanner.Plan(request, snapshot);
            })
            .ToArray();
        var console = new TestConsole();

        var ready = MoodleCommands.CheckPlansReady(plans, console);

        Assert.True(ready);
        Assert.Equal(expected: "", actual: console.Error.ToString());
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
        var isolatedConfiguration = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Moodle:BaseUrl"] = null,
            ["Moodle:CourseId"] = null,
            ["Moodle:Username"] = null,
            ["Moodle:Password"] = null,
            ["Moodle:StorageStatePath"] = null,
            ["Moodle:DiagnosticsDirectory"] = null,
            ["Moodle:DiagnosticsDir"] = null,
            ["Moodle:BrowserExecutablePath"] = null,
        };
        foreach (var (key, value) in configuration)
        {
            isolatedConfiguration[key] = value;
        }
        var root = Directory.CreateTempSubdirectory("moodletestgen-cli-").FullName;
        try
        {
            var app = MoodleTestGenApp.CreateBuilder(
                args: [],
                driverAssembly: typeof(MoodleCliTests).Assembly,
                contentRoot: root,
                environment: isolatedConfiguration);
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
