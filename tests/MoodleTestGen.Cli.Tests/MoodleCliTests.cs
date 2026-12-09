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
    public void ApplyRejectsInvalidSectionValues()
    {
        var negativeSection = Run("moodle", "apply", "exam", "--course", "5", "--section", "-1");
        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: negativeSection.ExitCode);
        Assert.Contains(expectedSubstring: "--section must not be negative", actualString: negativeSection.Console.Error.ToString());

        var zeroSectionId = Run("moodle", "apply", "exam", "--course", "5", "--section-id", "0");
        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: zeroSectionId.ExitCode);
        Assert.Contains(expectedSubstring: "--section-id must be a positive integer", actualString: zeroSectionId.Console.Error.ToString());

        var negativeSectionId = Run("moodle", "apply", "exam", "--course", "5", "--section-id", "-3");
        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: negativeSectionId.ExitCode);
        Assert.Contains(expectedSubstring: "--section-id must be a positive integer", actualString: negativeSectionId.Console.Error.ToString());

        var blankSectionName = Run("moodle", "apply", "exam", "--course", "5", "--section-name", "   ");
        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: blankSectionName.ExitCode);
        Assert.Contains(expectedSubstring: "--section-name must not be empty or whitespace", actualString: blankSectionName.Console.Error.ToString());
    }

    [Theory]
    [InlineData("--section", "1", "--section-id", "14")]
    [InlineData("--section", "1", "--section-name", "Topic 1")]
    [InlineData("--section-id", "14", "--section-name", "Topic 1")]
    public void ApplyRejectsMultipleSectionSelectorsOnCli(
        string firstFlag,
        string firstValue,
        string secondFlag,
        string secondValue)
    {
        var result = Run("moodle", "apply", "exam", "--course", "5", firstFlag, firstValue, secondFlag, secondValue);

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        Assert.Contains(
            expectedSubstring: "Specify at most one of --section, --section-id, or --section-name.",
            actualString: result.Console.Error.ToString());
    }

    [Fact]
    public void ApplyRejectsMultipleOrInvalidConfiguredSections()
    {
        var multipleConfigured = Run(
            new Dictionary<string, string?>
            {
                ["Moodle:BaseUrl"] = "https://moodle.example.edu",
                ["Moodle:Section"] = "1",
                ["Moodle:SectionName"] = "Topic 1",
            },
            "moodle",
            "apply",
            "exam",
            "--course",
            "5");
        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: multipleConfigured.ExitCode);
        Assert.Contains(
            expectedSubstring: "Configure at most one of Moodle:Section, Moodle:SectionId, or Moodle:SectionName.",
            actualString: multipleConfigured.Console.Error.ToString());

        var badNumber = Run(
            new Dictionary<string, string?>
            {
                ["Moodle:BaseUrl"] = "https://moodle.example.edu",
                ["Moodle:Section"] = "-2",
            },
            "moodle",
            "apply",
            "exam",
            "--course",
            "5");
        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: badNumber.ExitCode);
        Assert.Contains(expectedSubstring: "Moodle:Section must be a non-negative integer", actualString: badNumber.Console.Error.ToString());

        var badId = Run(
            new Dictionary<string, string?>
            {
                ["Moodle:BaseUrl"] = "https://moodle.example.edu",
                ["Moodle:SectionId"] = "0",
            },
            "moodle",
            "apply",
            "exam",
            "--course",
            "5");
        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: badId.ExitCode);
        Assert.Contains(expectedSubstring: "Moodle:SectionId must be a positive integer", actualString: badId.Console.Error.ToString());
    }

    [Fact]
    public void CreateRequestsResolvesSectionSelectorsFromCliConfigAndDefault()
    {
        var defaultRequests = CreateRequests(configuration: [], new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
        });
        var defaultRequest = Assert.Single(defaultRequests);
        Assert.Equal(expected: MoodleSectionSelector.Default, actual: defaultRequest.Section);

        var byNumberRequests = CreateRequests(configuration: [], new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
            Section = 2,
        });
        var byNumberRequest = Assert.Single(byNumberRequests);
        var expectedNumber = MoodleSectionSelector.ByNumber(new MoodleCourseSection(2));
        Assert.Equal(expected: expectedNumber, actual: byNumberRequest.Section);

        var byIdRequests = CreateRequests(configuration: [], new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
            SectionId = 45,
        });
        var byIdRequest = Assert.Single(byIdRequests);
        var expectedId = MoodleSectionSelector.ById(new MoodleSectionId(45));
        Assert.Equal(expected: expectedId, actual: byIdRequest.Section);

        var byNameRequests = CreateRequests(configuration: [], new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
            SectionName = "  Week  2 ",
        });
        var byNameRequest = Assert.Single(byNameRequests);
        Assert.Equal(expected: MoodleSectionSelector.ByName("Week 2"), actual: byNameRequest.Section);

        var configIdRequests = CreateRequests(
            configuration: new Dictionary<string, string?>
            {
                ["Moodle:SectionId"] = "77",
            },
            new MoodleApplyArguments
            {
                Quiz = "exam",
                Course = 5,
            });
        var fromConfigId = Assert.Single(configIdRequests);
        var expectedConfigId = MoodleSectionSelector.ById(new MoodleSectionId(77));
        Assert.Equal(expected: expectedConfigId, actual: fromConfigId.Section);

        var configNameRequests = CreateRequests(
            configuration: new Dictionary<string, string?>
            {
                ["Moodle:SectionName"] = "Midterm",
            },
            new MoodleApplyArguments
            {
                Quiz = "exam",
                Course = 5,
            });
        var fromConfigName = Assert.Single(configNameRequests);
        Assert.Equal(expected: MoodleSectionSelector.ByName("Midterm"), actual: fromConfigName.Section);

        var cliOverrideRequests = CreateRequests(
            configuration: new Dictionary<string, string?>
            {
                ["Moodle:SectionName"] = "Midterm",
            },
            new MoodleApplyArguments
            {
                Quiz = "exam",
                Course = 5,
                Section = 1,
            });
        var cliOverridesConfig = Assert.Single(cliOverrideRequests);
        var expectedOverride = MoodleSectionSelector.ByNumber(new MoodleCourseSection(1));
        Assert.Equal(expected: expectedOverride, actual: cliOverridesConfig.Section);
    }

    [Fact]
    public void BindRuntimeSettingsBindsMoodleSectionConfiguration()
    {
        var root = Directory.CreateTempSubdirectory("moodletestgen-cli-config-").FullName;
        try
        {
            var app = MoodleTestGenApp.CreateBuilder(
                args: [],
                driverAssembly: typeof(MoodleCliTests).Assembly,
                contentRoot: root,
                environment: new Dictionary<string, string?>
                {
                    ["Moodle:Section"] = "2",
                    ["Moodle:SectionId"] = "45",
                    ["Moodle:SectionName"] = "Midterm",
                });

            var settings = app.Configuration.BindRuntimeSettings();

            Assert.Equal(expected: 2, actual: settings.Moodle.Section);
            Assert.Equal(expected: 45, actual: settings.Moodle.SectionId);
            Assert.Equal(expected: "Midterm", actual: settings.Moodle.SectionName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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
            ["Moodle:Section"] = null,
            ["Moodle:SectionId"] = null,
            ["Moodle:SectionName"] = null,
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

    private static List<MoodleApplyRequest> CreateRequests(
        Dictionary<string, string?> configuration,
        MoodleApplyArguments arguments)
    {
        var isolatedConfiguration = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Moodle:BaseUrl"] = "https://moodle.example.edu",
            ["Moodle:CourseId"] = null,
            ["Moodle:Section"] = null,
            ["Moodle:SectionId"] = null,
            ["Moodle:SectionName"] = null,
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
            var builder = new QuizBuilder();
            builder.Languages(Language.En);
            builder.Essay(question =>
            {
                question.Name("explain");
                question.Question(text => text.Text("Explain."));
            });
            var quiz = builder.Build("exam");
            var quizzes = new Dictionary<string, Quiz>(StringComparer.OrdinalIgnoreCase)
            {
                ["exam"] = quiz,
            };
            var moodleSettings = new Dictionary<string, MoodleQuizSettings>(StringComparer.OrdinalIgnoreCase)
            {
                ["exam"] = new MoodleQuizSettings(),
            };
            var state = new MoodleTestGenApp.AppState(
                Quizzes: quizzes,
                MoodleQuizSettings: moodleSettings,
                Configuration: app.Configuration);
            var commands = new MoodleCommands(state);
            var errors = new List<string>();
            var requests = commands.CreateRequests(arguments, errors);
            Assert.Empty(errors);
            return requests;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
