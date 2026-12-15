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
                    ["Moodle:QuestionBank"] = "Shared Bank",
                });

            var settings = app.Configuration.BindRuntimeSettings();

            Assert.Equal(expected: 2, actual: settings.Moodle.Section);
            Assert.Equal(expected: 45, actual: settings.Moodle.SectionId);
            Assert.Equal(expected: "Midterm", actual: settings.Moodle.SectionName);
            Assert.Equal(expected: "Shared Bank", actual: settings.Moodle.QuestionBank);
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
            Quizzes: [],
            Sections: []);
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
            Quizzes: [],
            Sections: []);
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

    [Fact]
    public void MoodleApplyBuilderCourseIdFailsFastAndAllowsNull()
    {
        var builder = new MoodleApplyBuilder();
        Assert.Null(builder.CourseId);

        builder.CourseId = 42;
        Assert.Equal(expected: 42, actual: builder.CourseId);

        builder.CourseId = null;
        Assert.Null(builder.CourseId);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            builder.CourseId = 1;
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            builder.CourseId = 0;
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            builder.CourseId = -5;
        });
    }

    [Fact]
    public void MoodleApplyBuilderTitleAndTitleFuncMutuallyClearWithoutRestoring()
    {
        var builder = new MoodleApplyBuilder();
        Func<Quiz, Language, string> titleFunc = (quiz, language) => $"{quiz.Name}-{language}";

        builder.TitleFunc = titleFunc;
        Assert.Same(expected: titleFunc, actual: builder.TitleFunc);
        Assert.Null(builder.Title);

        builder.Title = "Static Title";
        Assert.Equal(expected: "Static Title", actual: builder.Title);
        Assert.Null(builder.TitleFunc);

        builder.Title = null;
        Assert.Null(builder.Title);
        Assert.Null(builder.TitleFunc);

        builder.Title = "Another Title";
        builder.TitleFunc = titleFunc;
        Assert.Same(expected: titleFunc, actual: builder.TitleFunc);
        Assert.Null(builder.Title);

        builder.TitleFunc = null;
        Assert.Null(builder.TitleFunc);
        Assert.Null(builder.Title);
    }

    [Fact]
    public void ConfigureMoodleLayersConfigThenAppThenQuizThenCliAndGlobalFlagsOncePerApply()
    {
        var invocations = new List<string>();
        var config = new Dictionary<string, string?>
        {
            ["Moodle:BaseUrl"] = "https://config.example.edu",
            ["Moodle:Username"] = "config-user",
            ["Moodle:Password"] = "config-pass",
            ["Moodle:StorageStatePath"] = "/tmp/config-state.json",
            ["Moodle:DiagnosticsDirectory"] = "/tmp/config-diag",
            ["Moodle:BrowserExecutablePath"] = "/usr/bin/config-browser",
            ["Moodle:CourseId"] = "10",
            ["Moodle:SectionName"] = "ConfigSection",
            ["Moodle:QuestionBank"] = "ConfigBank",
        };
        var policyFromQuiz = ConflictPolicy.AbortOnAnyConflict
            .With(ConflictKind.ExistingCategory, ConflictResolution.CreateNew)
            .With(ConflictKind.DuplicateQuestions, ConflictResolution.Skip);

        var (requests, options) = CreateApplyInputs(
            configuration: config,
            arguments: new MoodleApplyArguments
            {
                Quiz = "exam",
                Course = 30,
                QuestionBank = "CliBank",
                Duration = "01:15:00",
                OnExistingQuiz = "create-new",
                Diagnostics = "/tmp/cli-diag",
            },
            globalArgs:
            [
                "--moodle-base-url",
                "https://cli.example.edu",
                "--moodle-username",
                "cli-user",
                "--moodle-storage-state-path",
                "/tmp/cli-state.json",
            ],
            languages: [Language.En, Language.Ro],
            appConfigure: app =>
            {
                app.ConfigureMoodle(m =>
                {
                    invocations.Add($"app1:{m.BaseUrl}:{m.CourseId}:{m.QuestionBank}");
                    m.BaseUrl = "https://app.example.edu";
                    m.Username = "app-user";
                    m.CourseId = 20;
                    m.Section = MoodleSectionSelector.ByName("AppSection");
                    m.QuestionBank = "AppBank";
                    m.Headed = true;
                });
                app.ConfigureMoodle(m =>
                {
                    invocations.Add($"app2:{m.CourseId}");
                    m.QuizSettings = new MoodleQuizSettings
                    {
                        TimeLimit = new QuizTimeLimit(TimeSpan.FromMinutes(45)),
                        ShuffleQuestions = true,
                    };
                });
            },
            quizConfigure: registration =>
            {
                registration
                    .ConfigureMoodle(m =>
                    {
                        invocations.Add($"quiz1:{m.CourseId}:{m.Section.Name}");
                        m.CourseId = 25;
                        m.Section = MoodleSectionSelector.ByNumber(new MoodleCourseSection(2));
                        m.TitleFunc = (_, lang) =>
                        {
                            var code = lang.ToString()
                                .ToUpperInvariant();
                            return $"Exam 2026 {code}";
                        };
                        m.ConflictPolicy = policyFromQuiz;
                    })
                    .ConfigureMoodle(m =>
                    {
                        invocations.Add($"quiz2:{m.CourseId}");
                        m.BaseUrl = "https://quiz.example.edu";
                        m.Username = "quiz-user";
                        m.StorageStatePath = "/tmp/quiz-state.json";
                    });
            });

        Assert.Equal(
            expected:
            [
                "app1:https://cli.example.edu:10:ConfigBank",
                "app2:20",
                "quiz1:20:AppSection",
                "quiz2:25",
            ],
            actual: invocations);

        // Global CLI flags override app and quiz ConfigureMoodle.
        Assert.Equal(expected: "https://cli.example.edu/", actual: options.BaseUrl.AbsoluteUri);
        Assert.Equal(expected: "cli-user", actual: options.Username);
        Assert.Equal(expected: "config-pass", actual: options.Password);
        Assert.Equal(expected: "/tmp/cli-state.json", actual: options.StorageStatePath);
        Assert.Equal(expected: "/tmp/cli-diag", actual: options.DiagnosticsDirectory);
        Assert.Equal(expected: "/usr/bin/config-browser", actual: options.BrowserExecutablePath);
        Assert.True(options.Headed);

        Assert.Equal(expected: 2, actual: requests.Count);
        Assert.Equal(expected: new MoodleCourseId(30), actual: requests[0].CourseId);
        var expectedSection = MoodleSectionSelector.ByNumber(new MoodleCourseSection(2));
        Assert.Equal(expected: expectedSection, actual: requests[0].Section);
        Assert.Equal(expected: "CliBank", actual: requests[0].QuestionBankName);
        Assert.Equal(expected: "Exam 2026 EN", actual: requests[0].QuizTitle);
        Assert.Equal(expected: "Exam 2026 RO", actual: requests[1].QuizTitle);
        Assert.Equal(expected: TimeSpan.FromMinutes(75), actual: requests[0].Settings.TimeLimit.ValueOrThrow.Value);
        Assert.True(requests[0].Settings.ShuffleQuestions);
        // Omitting --on-existing-category and --on-duplicate-questions preserves builder ConflictPolicy.
        Assert.Equal(expected: ConflictResolution.CreateNew, actual: requests[0].ConflictPolicy[ConflictKind.ExistingCategory]);
        Assert.Equal(expected: ConflictResolution.Skip, actual: requests[0].ConflictPolicy[ConflictKind.DuplicateQuestions]);
        Assert.Equal(expected: ConflictResolution.CreateNew, actual: requests[0].ConflictPolicy[ConflictKind.ExistingQuiz]);
    }

    [Fact]
    public void ConfigureMoodleClearsInheritedSettingsAndResolvesDefaultStorageStateFromFinalBaseUrl()
    {
        var config = new Dictionary<string, string?>
        {
            ["Moodle:BaseUrl"] = "https://config.example.edu",
            ["Moodle:StorageStatePath"] = "/tmp/inherited-state.json",
            ["Moodle:SectionName"] = "InheritedSection",
            ["Moodle:QuestionBank"] = "InheritedBank",
            ["Moodle:CourseId"] = "10",
        };

        var (requests, options) = CreateApplyInputs(
            configuration: config,
            arguments: new MoodleApplyArguments
            {
                Quiz = "exam",
                Headed = true,
            },
            appConfigure: app =>
            {
                app.ConfigureMoodle(m =>
                {
                    m.BaseUrl = "https://final.example.edu:8443";
                    m.StorageStatePath = null;
                    m.Section = MoodleSectionSelector.Default;
                    m.QuestionBank = null;
                    m.Headed = false;
                });
            });

        var request = Assert.Single(requests);
        Assert.Equal(expected: MoodleSectionSelector.Default, actual: request.Section);
        Assert.Null(request.QuestionBankName);
        Assert.Equal(expected: "https://final.example.edu:8443/", actual: options.BaseUrl.AbsoluteUri);
        var expectedStorageState = MoodleCommands.DefaultStorageStatePath(new Uri("https://final.example.edu:8443/"));
        Assert.Equal(expected: expectedStorageState, actual: options.StorageStatePath);
        Assert.True(options.Headed);
    }

    [Fact]
    public void PreConnectValidationRejectsBlankAndDuplicateTitlesAndBlankQuestionBank()
    {
        var baseArgs = new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
        };

        var staticMulti = TryCreateApplyInputs(
            configuration: [],
            arguments: baseArgs,
            languages: [Language.En, Language.Ro],
            quizConfigure: reg =>
            {
                reg.ConfigureMoodle(m =>
                {
                    m.Title = "Static Exam";
                });
            });
        Assert.Contains(staticMulti.Errors, error => error.Contains("TitleFunc", StringComparison.Ordinal));

        var singleLangArgs = new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
            Language = "ro",
        };
        var singleLang = CreateApplyInputs(
            configuration: [],
            arguments: singleLangArgs,
            languages: [Language.En, Language.Ro],
            quizConfigure: reg =>
            {
                reg.ConfigureMoodle(m =>
                {
                    m.Title = "Static Exam";
                });
            });
        var singleLangRequest = Assert.Single(singleLang.Requests);
        Assert.Equal(expected: "Static Exam", actual: singleLangRequest.QuizTitle);

        var blankTitle = TryCreateApplyInputs(
            configuration: [],
            arguments: baseArgs,
            quizConfigure: reg =>
            {
                reg.ConfigureMoodle(m =>
                {
                    m.Title = "   ";
                });
            });
        Assert.Contains(blankTitle.Errors, error => error.Contains("empty or whitespace", StringComparison.Ordinal));

        static string BlankForRomanian(Quiz _, Language lang) => lang == Language.En ? "Valid" : "   ";
        var blankTitleFunc = TryCreateApplyInputs(
            configuration: [],
            arguments: baseArgs,
            languages: [Language.En, Language.Ro],
            quizConfigure: reg =>
            {
                reg.ConfigureMoodle(m =>
                {
                    m.TitleFunc = BlankForRomanian;
                });
            });
        Assert.Contains(blankTitleFunc.Errors, error => error.Contains("TitleFunc", StringComparison.Ordinal));

        static string DuplicateTitle(Quiz _, Language lang) => lang == Language.En ? "Same Exam" : "  same exam  ";
        var duplicateTitle = TryCreateApplyInputs(
            configuration: [],
            arguments: baseArgs,
            languages: [Language.En, Language.Ro],
            quizConfigure: reg =>
            {
                reg.ConfigureMoodle(m =>
                {
                    m.TitleFunc = DuplicateTitle;
                });
            });
        Assert.Contains(duplicateTitle.Errors, error => error.Contains("same Moodle Quiz title", StringComparison.Ordinal));

        var blankConfigBank = TryCreateApplyInputs(
            configuration: new Dictionary<string, string?>
            {
                ["Moodle:QuestionBank"] = "   ",
            },
            arguments: baseArgs);
        Assert.Contains(blankConfigBank.Errors, error => error.Contains("Moodle:QuestionBank", StringComparison.Ordinal));

        var blankBuilderBank = TryCreateApplyInputs(
            configuration: [],
            arguments: baseArgs,
            quizConfigure: reg =>
            {
                reg.ConfigureMoodle(m =>
                {
                    m.QuestionBank = "";
                });
            });
        Assert.Contains(blankBuilderBank.Errors, error => error.Contains("QuestionBank", StringComparison.Ordinal));

        var blankCliBankArgs = new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
            QuestionBank = "   ",
        };
        var blankCliBank = TryCreateApplyInputs(
            configuration: [],
            arguments: blankCliBankArgs);
        Assert.Contains(blankCliBank.Errors, error => error.Contains("--question-bank", StringComparison.Ordinal));
    }

    [Fact]
    public void CliTitleOverridesTitleFuncForSelectedLanguage()
    {
        static string FuncTitle(Quiz _, Language lang) => $"Func {lang}";
        var inputs = CreateApplyInputs(
            configuration: [],
            arguments: new MoodleApplyArguments
            {
                Quiz = "exam",
                Course = 5,
                Language = "en",
                Title = "CLI Override Title",
            },
            languages: [Language.En, Language.Ro],
            quizConfigure: reg =>
            {
                reg.ConfigureMoodle(m =>
                {
                    m.TitleFunc = FuncTitle;
                });
            });

        var request = Assert.Single(inputs.Requests);
        Assert.Equal(expected: "CLI Override Title", actual: request.QuizTitle);
    }

    [Fact]
    public void ConfigureMoodleTargetsAndEnrolStudentsReachEveryRequest()
    {
        var targets = new[] { MoodleQuizTarget.ForGroup("IA") };
        var inputs = CreateApplyInputs(
            configuration: [],
            arguments: new MoodleApplyArguments
            {
                Quiz = "exam",
                Course = 5,
            },
            quizConfigure: registration =>
            {
                registration.ConfigureMoodle(m =>
                {
                    m.Targets = targets;
                    m.EnrolStudents = true;
                });
            });

        var request = Assert.Single(inputs.Requests);
        var target = Assert.Single(request.Targets);
        Assert.Equal(expected: "IA", actual: target.Group.Value);
        Assert.True(request.EnrolStudents);
    }

    [Fact]
    public void CliGroupsReplaceConfiguredTargetsAndKeepTheMatchingTargetTimes()
    {
        var openValue = new DateTime(year: 2030, month: 1, day: 15, hour: 8, minute: 30, second: 0);
        var closeValue = new DateTime(year: 2030, month: 1, day: 15, hour: 10, minute: 0, second: 0);
        var openTime = new MoodleWallClockTime(openValue);
        var closeTime = new MoodleWallClockTime(closeValue);
        var configured = new[]
        {
            MoodleQuizTarget.ForGroup("IA") with
            {
                Title = "IA Quiz",
                OpenTime = openTime,
                CloseTime = closeTime,
            },
            MoodleQuizTarget.ForGroup("IB"),
        };
        var arguments = new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
            Groups = ["ia", "IC"],
        };

        var inputs = CreateApplyInputs(
            configuration: [],
            arguments: arguments,
            quizConfigure: registration =>
            {
                registration.ConfigureMoodle(m =>
                {
                    m.Targets = configured;
                });
            });

        var request = Assert.Single(inputs.Requests);
        Assert.Equal(expected: 2, actual: request.Targets.Count);
        Assert.Equal(expected: "IA", actual: request.Targets[0].Group.Value);
        Assert.Equal(expected: "IA Quiz", actual: request.Targets[0].Title);
        Assert.Equal(expected: openTime, actual: request.Targets[0].OpenTime.ValueOrThrow);
        Assert.Equal(expected: closeTime, actual: request.Targets[0].CloseTime.ValueOrThrow);
        Assert.Equal(expected: "IC", actual: request.Targets[1].Group.Value);
        Assert.Null(request.Targets[1].Title);
        Assert.False(request.Targets[1].OpenTime.HasValue);
    }

    [Fact]
    public void CliGroupsRejectUnsupportedGroupNames()
    {
        var result = Run("moodle", "apply", "exam", "--course", "5", "--group", "A#");

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        var error = result.Console.Error.ToString();
        var expectedMessage = "--group 'A#' is not a supported Moodle group name.";
        Assert.Contains(expectedSubstring: expectedMessage, actualString: error);
    }

    [Fact]
    public void CliEnrolStudentsReachesTheRequest()
    {
        var arguments = new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
            EnrolStudents = true,
        };

        var inputs = CreateApplyInputs(configuration: [], arguments: arguments);

        var request = Assert.Single(inputs.Requests);
        Assert.True(request.EnrolStudents);
    }

    [Theory]
    [InlineData("visible", QuizVisibility.Visible)]
    [InlineData("hidden-until-open", QuizVisibility.HiddenUntilOpen)]
    [InlineData("hidden", QuizVisibility.Hidden)]
    [InlineData(" Hidden ", QuizVisibility.Hidden)]
    public void CliVisibilityReachesTheRequest(string value, QuizVisibility expected)
    {
        var arguments = new MoodleApplyArguments
        {
            Quiz = "exam",
            Course = 5,
            Visibility = value,
        };

        var inputs = CreateApplyInputs(configuration: [], arguments: arguments);

        var request = Assert.Single(inputs.Requests);
        Assert.Equal(expected: expected, actual: request.Settings.Visibility);
    }

    [Fact]
    public void CliRejectsUnknownVisibility()
    {
        var result = Run("moodle", "apply", "exam", "--course", "5", "--visibility", "never");

        Assert.Equal(expected: MoodleCommands.UsageExitCode, actual: result.ExitCode);
        var error = result.Console.Error.ToString();
        var expectedMessage = "--visibility must be one of: visible, hidden-until-open, hidden.";
        Assert.Contains(expectedSubstring: expectedMessage, actualString: error);
    }

    [Fact]
    public void HigherPriorityOverridesSuppressInvalidConfiguredCourseIdAndSectionErrors()
    {
        var invalidConfig = new Dictionary<string, string?>
        {
            ["Moodle:CourseId"] = "invalid",
            ["Moodle:Section"] = "-2",
        };

        var cliOverridden = CreateApplyInputs(
            configuration: invalidConfig,
            arguments: new MoodleApplyArguments
            {
                Quiz = "exam",
                Course = 5,
                Section = 1,
            });
        var cliRequest = Assert.Single(cliOverridden.Requests);
        Assert.Equal(expected: new MoodleCourseId(5), actual: cliRequest.CourseId);
        var expectedCliSection = MoodleSectionSelector.ByNumber(new MoodleCourseSection(1));
        Assert.Equal(expected: expectedCliSection, actual: cliRequest.Section);

        var builderOverridden = CreateApplyInputs(
            configuration: invalidConfig,
            arguments: new MoodleApplyArguments
            {
                Quiz = "exam",
            },
            appConfigure: app =>
            {
                app.ConfigureMoodle(m =>
                {
                    m.CourseId = 9;
                    m.Section = MoodleSectionSelector.Default;
                });
            });
        var builderRequest = Assert.Single(builderOverridden.Requests);
        Assert.Equal(expected: new MoodleCourseId(9), actual: builderRequest.CourseId);
        Assert.Equal(expected: MoodleSectionSelector.Default, actual: builderRequest.Section);

        var unoverridden = TryCreateApplyInputs(
            configuration: invalidConfig,
            arguments: new MoodleApplyArguments
            {
                Quiz = "exam",
            });
        Assert.Contains(unoverridden.Errors, error => error.Contains("Moodle:CourseId", StringComparison.Ordinal));
        Assert.Contains(unoverridden.Errors, error => error.Contains("Moodle:Section", StringComparison.Ordinal));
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
            ["Moodle:QuestionBank"] = null,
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

    private readonly record struct ApplyInputResult(
        List<MoodleApplyRequest> Requests,
        MoodleConnectionOptions Options,
        List<string> Errors);

    private static List<MoodleApplyRequest> CreateRequests(
        Dictionary<string, string?> configuration,
        MoodleApplyArguments arguments)
    {
        var inputs = CreateApplyInputs(
            configuration: configuration,
            arguments: arguments,
            globalArgs: [],
            languages: [Language.En],
            appConfigure: null,
            quizConfigure: null);
        return inputs.Requests;
    }

    private static MoodleCommands.ApplyInputs CreateApplyInputs(
        Dictionary<string, string?> configuration,
        MoodleApplyArguments arguments,
        string[]? globalArgs = null,
        Language[]? languages = null,
        Action<MoodleTestGenApp>? appConfigure = null,
        Action<QuizRegistrationBuilder>? quizConfigure = null)
    {
        var result = TryCreateApplyInputs(
            configuration: configuration,
            arguments: arguments,
            globalArgs: globalArgs,
            languages: languages,
            appConfigure: appConfigure,
            quizConfigure: quizConfigure);
        Assert.Empty(result.Errors);
        return new MoodleCommands.ApplyInputs(Requests: result.Requests, Options: result.Options);
    }

    private static ApplyInputResult TryCreateApplyInputs(
        Dictionary<string, string?> configuration,
        MoodleApplyArguments arguments,
        string[]? globalArgs = null,
        Language[]? languages = null,
        Action<MoodleTestGenApp>? appConfigure = null,
        Action<QuizRegistrationBuilder>? quizConfigure = null)
    {
        var isolatedConfiguration = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Moodle:BaseUrl"] = "https://moodle.example.edu",
            ["Moodle:CourseId"] = null,
            ["Moodle:Section"] = null,
            ["Moodle:SectionId"] = null,
            ["Moodle:SectionName"] = null,
            ["Moodle:QuestionBank"] = null,
            ["Moodle:Username"] = null,
            ["Moodle:Password"] = null,
            ["Moodle:StorageStatePath"] = null,
            ["Moodle:DiagnosticsDirectory"] = null,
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
                args: globalArgs ?? [],
                driverAssembly: typeof(MoodleCliTests).Assembly,
                contentRoot: root,
                environment: isolatedConfiguration);
            appConfigure?.Invoke(app);
            var quizLanguages = languages ?? [Language.En];
            var registration = app.AddQuiz("exam", quiz =>
            {
                quiz.Languages(quizLanguages);
                quiz.Essay(question =>
                {
                    question.Name("explain");
                    question.Question(text => text.Text("Explain."));
                });
            });
            quizConfigure?.Invoke(registration);

            var commands = new MoodleCommands(app.CreateAppState());
            var errors = new List<string>();
            var inputs = commands.CreateApplyInputs(arguments, errors);
            return new ApplyInputResult(Requests: inputs.Requests, Options: inputs.Options, Errors: errors);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
