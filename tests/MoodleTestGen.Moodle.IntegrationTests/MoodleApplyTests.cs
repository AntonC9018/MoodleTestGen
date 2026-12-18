using System.Globalization;
using System.Text.Json;
using Anton.Utilities;
using MoodleTestGen.Cli;
using MoodleTestGen.Moodle.Browser;
using MoodleTestGen.Moodle.Browser.Pages;
using static Anton.Utilities.RichText.RichTextFactory;

namespace MoodleTestGen.Moodle.IntegrationTests;

/// <summary>
/// End-to-end runs against a disposable Moodle (build/moodle-docker). Every test uses a unique
/// category and quiz name, so the tests can run repeatedly against the same site.
/// </summary>
public sealed class MoodleApplyTests
{
    private static readonly ConflictPolicy ReusePolicy = ConflictPolicy.AbortOnAnyConflict
        .With(ConflictKind.ExistingCategory, ConflictResolution.CreateNew)
        .With(ConflictKind.DuplicateQuestions, ConflictResolution.Skip)
        .With(ConflictKind.ExistingQuiz, ConflictResolution.CreateNew);

    [MoodleDockerFact]
    public async Task DryRunPlansWithoutChangingMoodle()
    {
        using var directory = new TestDirectory();
        var options = MoodleDockerEnvironment.Options(directory);
        var name = UniqueName("DryRun");
        var request = CreateRequest(name, setCount: 2, questionsPerSet: 2);

        await using var applier = await MoodleQuizApplier.ConnectAsync(options);
        var before = await applier.PlanAsync(request);
        Assert.True(before.IsReady, ApplyPlanReport.Render(before));

        var cliEnvironment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Moodle:BaseUrl"] = options.BaseUrl.AbsoluteUri,
            ["Moodle:CourseId"] = null,
            ["Moodle:Section"] = null,
            ["Moodle:SectionId"] = null,
            ["Moodle:SectionName"] = null,
            ["Moodle:Username"] = options.Username,
            ["Moodle:Password"] = options.Password,
            ["Moodle:StorageStatePath"] = options.StorageStatePath,
            ["Moodle:DiagnosticsDirectory"] = options.DiagnosticsDirectory,
            ["Moodle:BrowserExecutablePath"] = options.BrowserExecutablePath,
        };
        string[] arguments =
        [
            "moodle",
            "apply",
            name,
            "--course",
            request.CourseId.Value.ToString(CultureInfo.InvariantCulture),
            "--dry-run",
        ];
        var app = MoodleTestGenApp.CreateBuilder(
            args: arguments,
            driverAssembly: typeof(MoodleApplyTests).Assembly,
            contentRoot: directory.Path,
            environment: cliEnvironment);
        app.AddQuiz(name, builder => ConfigureQuiz(builder, name, setCount: 2, questionsPerSet: 2));

        var (exitCode, stdout, stderr) = await CaptureConsoleAsync(app.RunAsync);

        Assert.Equal(expected: MoodleCommands.SuccessExitCode, actual: exitCode);
        Assert.Equal(expected: "", actual: stderr);
        Assert.Contains(expectedSubstring: $"Moodle apply plan for quiz '{name}'", actualString: stdout);
        Assert.Contains(expectedSubstring: "Questions: 4 to import, 0 to reuse", actualString: stdout);
        Assert.Contains(expectedSubstring: $"Base category: {name}", actualString: stdout);
        Assert.Contains(expectedSubstring: "Dry run: nothing was changed.", actualString: stdout);

        var after = await applier.PlanAsync(request);
        Assert.True(after.IsReady, ApplyPlanReport.Render(after));
        Assert.Empty(after.Conflicts);
        Assert.Equal(expected: 4, actual: after.ImportCount);
        Assert.Equal(expected: before.Snapshot.Categories.Count, actual: after.Snapshot.Categories.Count);
        Assert.Equal(expected: before.Snapshot.Quizzes.Count, actual: after.Snapshot.Quizzes.Count);
    }

    [MoodleDockerFact]
    public async Task ApplyCreatesQuizThenRerunsAreBlockedOrReuseQuestions()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var request = CreateRequest(UniqueName("Apply"), setCount: 2, questionsPerSet: 2) with
        {
            Settings = DetailedSettings(),
        };

        var plan = await applier.PlanAsync(request);
        Assert.True(plan.IsReady, ApplyPlanReport.Render(plan));
        var result = await applier.ApplyAsync(plan);

        var resultQuiz = Assert.Single(result.Quizzes);
        Assert.Equal(expected: 4, actual: resultQuiz.Slots);
        Assert.Equal(expected: 4, actual: result.ImportedQuestions);
        var quizId = resultQuiz.Id;
        await AssertSettingsAsync(applier, quizId);

        var rerun = await applier.PlanAsync(request);
        Assert.False(rerun.IsReady);
        var conflictKinds = rerun.Conflicts.Select(conflict => conflict.Kind).ToArray();
        Assert.Equal(
            expected: [ConflictKind.ExistingCategory, ConflictKind.DuplicateQuestions, ConflictKind.ExistingQuiz],
            actual: conflictKinds);
        var existingQuiz = rerun.Snapshot.Quizzes.Single(quiz => quiz.Id == quizId);
        Assert.Equal(expected: QuizEditability.Editable, actual: existingQuiz.Editability);

        var reuseRequest = request with
        {
            ConflictPolicy = ReusePolicy,
        };
        var reusePlan = await applier.PlanAsync(reuseRequest);
        Assert.True(reusePlan.IsReady, ApplyPlanReport.Render(reusePlan));
        Assert.Equal(expected: 0, actual: reusePlan.ImportCount);
        Assert.Equal(expected: 4, actual: reusePlan.ReuseCount);
        var reusePlanQuiz = Assert.Single(reusePlan.Quizzes);
        Assert.Equal(expected: $"{request.QuizTitle} (2)", actual: reusePlanQuiz.Title);
        var reuseResult = await applier.ApplyAsync(reusePlan);
        var reuseResultQuiz = Assert.Single(reuseResult.Quizzes);
        Assert.Equal(expected: 4, actual: reuseResultQuiz.Slots);
    }

    [MoodleDockerFact]
    public async Task ImportKeepsSpacesAroundStyledText()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var name = UniqueName("Spaces");
        var builder = new QuizBuilder();
        builder.Languages(Language.Ru);
        builder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath(name);
        });
        builder.MultiChoice(question =>
        {
            question.Name("spaces");
            question.Question(text =>
            {
                text.RichText($"Чего {Italic("не дает")} статическая {Bold("фабричная")} {Italic("функция")}?");
            });
            question.Answer(answer =>
            {
                answer.RichText($"Константы {Code("nick_age")} и {Code("steve_age")}");
                answer.Correct();
            });
            question.Answer(answer => answer.Text("Ничего").Wrong());
        });
        var request = new MoodleApplyRequest
        {
            Quiz = builder.Build(name),
            Language = Language.Ru,
            CourseId = MoodleDockerEnvironment.CourseId,
            QuizTitle = name,
        };
        var plan = await applier.PlanAsync(request);
        Assert.True(plan.IsReady, ApplyPlanReport.Render(plan));
        await applier.ApplyAsync(plan);

        var applied = await applier.PlanAsync(request);
        var question = Assert.Single(applied.Snapshot.Questions);
        await applier.Session.GotoAsync(
            relativeUrl: $"question/bank/previewquestion/preview.php?id={question.Id.Value}&courseid={request.CourseId.Value}",
            expectedPageId: "page-question-bank-previewquestion-preview");
        var page = applier.Session.Page;
        var questionText = await page.Locator(".qtext").InnerTextAsync();
        var answers = await page.Locator(".answer").InnerTextAsync();
        Assert.Equal(expected: "Чего не дает статическая фабричная функция?", actual: questionText.Trim());
        Assert.Contains(expectedSubstring: "Константы nick_age и steve_age", actualString: answers);
    }

    [MoodleDockerFact]
    public async Task ApplyAddsRandomQuestionsPerSubcategory()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var settings = new MoodleQuizSettings
        {
            RandomQuestionsPerCategory = new RandomQuestionCount(2),
        };
        var request = CreateRequest(UniqueName("Random"), setCount: 2, questionsPerSet: 3, subcategories: true) with
        {
            Settings = settings,
        };

        var plan = await applier.PlanAsync(request);
        Assert.True(plan.IsReady, ApplyPlanReport.Render(plan));
        Assert.Equal(expected: 3, actual: plan.CategoriesToCreate.Count);
        var result = await applier.ApplyAsync(plan);

        var resultQuiz = Assert.Single(result.Quizzes);
        Assert.Equal(expected: 4, actual: resultQuiz.Slots);
    }

    [MoodleDockerFact]
    public async Task PlanAndApplyResolveSectionByNumberIdAndName()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var baseRequest = CreateRequest(UniqueName("Section"), setCount: 1, questionsPerSet: 1);

        var defaultPlan = await applier.PlanAsync(baseRequest);
        Assert.True(defaultPlan.IsReady, ApplyPlanReport.Render(defaultPlan));
        Assert.True(defaultPlan.Section.HasValue);
        Assert.True(defaultPlan.Snapshot.Sections.Count >= 2);
        var section1 = defaultPlan.Snapshot.Sections.Single(section => section.Number.Value == 1);
        Assert.True(section1.Name.Length > 0);

        var byIdPlan = await applier.PlanAsync(baseRequest with
        {
            Section = section1.Id,
        });
        Assert.True(byIdPlan.IsReady, ApplyPlanReport.Render(byIdPlan));
        Assert.Equal(expected: section1.Number, actual: byIdPlan.Section.ValueOrThrow.Number);
        Assert.Equal(expected: section1.Id, actual: byIdPlan.Section.ValueOrThrow.Id.ValueOrThrow);

        var byNamePlan = await applier.PlanAsync(baseRequest with
        {
            Section = MoodleSectionSelector.ByName($"  {section1.Name.ToUpperInvariant()}  "),
        });
        Assert.True(byNamePlan.IsReady, ApplyPlanReport.Render(byNamePlan));
        Assert.Equal(expected: section1.Number, actual: byNamePlan.Section.ValueOrThrow.Number);
        Assert.Equal(expected: section1.Id, actual: byNamePlan.Section.ValueOrThrow.Id.ValueOrThrow);

        var missingSectionPlan = await applier.PlanAsync(baseRequest with
        {
            Section = MoodleSectionSelector.ByName("Nonexistent Section 999"),
        });
        Assert.False(missingSectionPlan.IsReady);
        Assert.Contains(
            missingSectionPlan.Blockers,
            blocker => blocker.Kind == ApplyBlockerKind.SectionNotFound);

        var result = await applier.ApplyAsync(byNamePlan);
        var resultQuiz = Assert.Single(result.Quizzes);
        Assert.Equal(expected: 1, actual: resultQuiz.Slots);

        var quizId = resultQuiz.Id;
        await applier.Session.GotoPagePrefixAsync(
            relativeUrl: MoodleUrls.CourseView(baseRequest.CourseId),
            expectedPageIdPrefix: MoodleSelectors.PageIds.CourseViewPrefix);
        var placedActivitySelector = string.Create(
            CultureInfo.InvariantCulture,
            $"#region-main li[data-for=\"section\"][data-id=\"{section1.Id.Value}\"] li#module-{quizId.Value}");
        var placedActivity = applier.Session.Page.Locator(placedActivitySelector);
        var placedActivityCount = await placedActivity.CountAsync();
        Assert.Equal(expected: 1, actual: placedActivityCount);
    }

    [MoodleDockerFact]
    public async Task PasswordSignInSavesStorageStateForLaterRuns()
    {
        using var directory = new TestDirectory();
        var withPassword = MoodleDockerEnvironment.Options(directory);
        await using (var _ = await MoodleQuizApplier.ConnectAsync(withPassword))
        {
        }
        Assert.True(File.Exists(withPassword.StorageStatePath));
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(withPassword.StorageStatePath);
            Assert.Equal(expected: UnixFileMode.UserRead | UnixFileMode.UserWrite, actual: mode);
        }

        var withoutPassword = MoodleDockerEnvironment.Options(directory, withPassword: false);
        await using var applier = await MoodleQuizApplier.ConnectAsync(withoutPassword);
        var config = await applier.Session.ReadConfigAsync();
        Assert.True(config.IsSignedIn);
    }

    [MoodleDockerFact]
    public async Task MissingSessionWithoutPasswordFailsBeforeAnyChange()
    {
        using var directory = new TestDirectory();
        var options = MoodleDockerEnvironment.Options(directory, withPassword: false);

        var error = await Assert.ThrowsAsync<MoodleApplyException>(() => MoodleQuizApplier.ConnectAsync(options));

        Assert.Equal(expected: MoodleApplyStep.Connect, actual: error.Step);
        Assert.False(error.MoodleMayBeChanged);
        var cause = Assert.IsType<MoodleAutomationException>(error.InnerException);
        Assert.Equal(expected: MoodleProblem.NotSignedIn, actual: cause.Problem);
    }

    [MoodleDockerFact]
    public async Task FailureWritesRedactedDiagnosticsBundle()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var request = CreateRequest(UniqueName("Missing"), setCount: 1, questionsPerSet: 1) with
        {
            CourseId = new MoodleCourseId(987654),
        };

        var error = await Assert.ThrowsAsync<MoodleApplyException>(() => applier.PlanAsync(request));

        Assert.Equal(expected: MoodleApplyStep.ReadCategories, actual: error.Step);
        Assert.False(error.MoodleMayBeChanged);
        Assert.True(error.HasDiagnostics);
        foreach (var file in new[] { "page.png", "page.html", "trace.zip", "diagnostics.json" })
        {
            var path = Path.Combine(path1: error.DiagnosticsDirectory, path2: file);
            Assert.True(File.Exists(path), file);
        }
        var htmlPath = Path.Combine(path1: error.DiagnosticsDirectory, path2: "page.html");
        var html = await File.ReadAllTextAsync(htmlPath);
        Assert.DoesNotMatch(expectedRegexPattern: "sesskey\":\"(?!REDACTED)", actualString: html);
    }

    [MoodleDockerFact]
    public async Task ApplyMultilingualQuizReusesSharedQuestionBankAcrossLanguages()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var name = UniqueName("Multi");
        var sharedBankName = UniqueName("SharedBank");
        var builder = new QuizBuilder();
        builder.Languages(Language.En, Language.Ro);
        builder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath(name);
        });
        builder.QuestionSet("Set1", questions =>
        {
            questions.MultiChoice(question =>
            {
                question.Name("q1");
                question.Question(text =>
                {
                    text.Text("What is 2 + 2?", Language.En);
                    text.Text("Cat face 2 + 2?", Language.Ro);
                });
                question.Answer(answer =>
                {
                    answer.Text("4", Language.En);
                    answer.Text("4", Language.Ro);
                    answer.Correct();
                });
                question.Answer(answer =>
                {
                    answer.Text("5", Language.En);
                    answer.Text("5", Language.Ro);
                    answer.Wrong();
                });
            });
        });
        var quiz = builder.Build(name);

        var enRequest = new MoodleApplyRequest
        {
            Quiz = quiz,
            Language = Language.En,
            CourseId = MoodleDockerEnvironment.CourseId,
            QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, Language.En),
            QuestionBankName = sharedBankName,
        };
        var roRequest = new MoodleApplyRequest
        {
            Quiz = quiz,
            Language = Language.Ro,
            CourseId = MoodleDockerEnvironment.CourseId,
            QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, Language.Ro),
            QuestionBankName = sharedBankName,
        };

        var enPlan = await applier.PlanAsync(enRequest);
        var roPlan = await applier.PlanAsync(roRequest);
        Assert.True(enPlan.IsReady, ApplyPlanReport.Render(enPlan));
        Assert.True(roPlan.IsReady, ApplyPlanReport.Render(roPlan));
        var collisions = ApplyPlanner.FindCrossLanguageCollisions([enPlan, roPlan]);
        Assert.Empty(collisions);

        if (enPlan.Snapshot.QuestionBankMode == QuestionBankMode.SharedModule)
        {
            Assert.True(enPlan.QuestionBank.HasValue);
            Assert.True(enPlan.QuestionBank.ValueOrThrow.WillCreate);
            Assert.True(roPlan.QuestionBank.HasValue);
            Assert.True(roPlan.QuestionBank.ValueOrThrow.WillCreate);
        }
        else
        {
            Assert.Contains(expectedSubstring: "ignored", actualString: ApplyPlanReport.Render(enPlan));
        }

        var enResult = await applier.ApplyAsync(enPlan);
        var roResult = await applier.ApplyAsync(roPlan);
        var enResultQuiz = Assert.Single(enResult.Quizzes);
        Assert.Equal(expected: 1, actual: enResultQuiz.Slots);
        var roResultQuiz = Assert.Single(roResult.Quizzes);
        Assert.Equal(expected: 1, actual: roResultQuiz.Slots);

        if (enPlan.Snapshot.QuestionBankMode == QuestionBankMode.SharedModule)
        {
            var afterPlan = await applier.PlanAsync(enRequest);
            var matchingBanks = afterPlan.Snapshot.QuestionBanks
                .Where(bank => string.Equals(bank.Name, sharedBankName, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var sharedBank = Assert.Single(matchingBanks);
            Assert.True(afterPlan.QuestionBank.HasValue);
            Assert.False(afterPlan.QuestionBank.ValueOrThrow.WillCreate);
            Assert.Equal(expected: sharedBank.Id, actual: afterPlan.QuestionBank.ValueOrThrow.ExistingId.ValueOrThrow);
        }
    }

    [MoodleDockerFact]
    public async Task LiveCourseOverviewMatchesCoursePageQuizzesOnMoodle50()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var session = applier.Session;

        var probe = await new QuestionCategoryPage(session).ProbeCourseOrQuestionBanksAsync(MoodleDockerEnvironment.CourseId);
        if (probe.Mode != QuestionBankMode.SharedModule)
        {
            return;
        }
        var courseSummary = await new CoursePage(session).ReadCourseAsync(MoodleDockerEnvironment.CourseId);
        var expandedOverviewUrl = string.Create(
            CultureInfo.InvariantCulture,
            $"course/overview.php?id={MoodleDockerEnvironment.CourseId.Value}&expand[]=quiz");
        await session.GotoAsync(relativeUrl: expandedOverviewUrl, expectedPageId: MoodleSelectors.PageIds.CourseOverview);
        var expandedOverviewQuizzes = await new QuizIndexPage(session).ReadFromCurrentPageAsync(
            bodyId: MoodleSelectors.PageIds.CourseOverview,
            expectQuizzes: courseSummary.HasQuizActivities);
        Assert.Equal(expected: courseSummary.HasQuizActivities, actual: expandedOverviewQuizzes.Count > 0);

        // Also exercise Moodle 5.0's collapsed overview expand + in-place AJAX load (without expand[]=quiz).
        var collapsedOverviewUrl = string.Create(
            CultureInfo.InvariantCulture,
            $"course/overview.php?id={MoodleDockerEnvironment.CourseId.Value}");
        await session.GotoAsync(relativeUrl: collapsedOverviewUrl, expectedPageId: MoodleSelectors.PageIds.CourseOverview);
        var collapsedOverviewQuizzes = await new QuizIndexPage(session).ReadFromCurrentPageAsync(
            bodyId: MoodleSelectors.PageIds.CourseOverview,
            expectQuizzes: courseSummary.HasQuizActivities);
        Assert.Equal(expected: expandedOverviewQuizzes.Count, actual: collapsedOverviewQuizzes.Count);
    }

    private static string UniqueName(string prefix) => $"IT {prefix} {Guid.NewGuid():N}"[..20];

    private static MoodleApplyRequest CreateRequest(
        string name,
        int setCount,
        int questionsPerSet,
        bool subcategories = false)
    {
        var builder = new QuizBuilder();
        ConfigureQuiz(builder, name, setCount: setCount, questionsPerSet: questionsPerSet, subcategories: subcategories);
        var quiz = builder.Build(name);
        return new MoodleApplyRequest
        {
            Quiz = quiz,
            Language = Language.En,
            CourseId = MoodleDockerEnvironment.CourseId,
            QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, Language.En),
        };
    }

    private static void ConfigureQuiz(
        QuizBuilder builder,
        string name,
        int setCount,
        int questionsPerSet,
        bool subcategories = false)
    {
        builder.Languages(Language.En);
        builder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath(name);
            if (subcategories)
            {
                options.CategoryPathSelector = CategoryPathSelectors.SubcategoryPerSet;
            }
        });
        for (var set = 0; set < setCount; set++)
        {
            var setName = $"Set{set + 1}";
            var first = set + 1;
            builder.QuestionSet(setName, questions =>
            {
                for (var second = 1; second <= questionsPerSet; second++)
                {
                    AddSumQuestion(questions, first: first, second: second);
                }
            });
        }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> CaptureConsoleAsync(Func<Task<int>> action)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter(CultureInfo.InvariantCulture);
        using var stderr = new StringWriter(CultureInfo.InvariantCulture);
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var exitCode = await action();
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static void AddSumQuestion(QuestionSetBuilder questions, int first, int second)
    {
        var sum = first + second;
        void Configure(MultiChoiceBuilder question)
        {
            question.Name($"sum{first}x{second}");
            question.Question(text => text.Text($"What is {first} + {second}?"));
            question.Answer(answer => answer.Text($"{sum}").Correct());
            question.Answer(answer => answer.Text($"{sum + 1}").Wrong());
        }
        questions.MultiChoice(Configure);
    }

    private static MoodleQuizSettings DetailedSettings()
    {
        var review = OneForEach.Enum<ReviewTime>()
            .CreateArray<EnumBitArray<ReviewItem>>();
        review[ReviewTime.Immediately] = new EnumBitArray<ReviewItem>(ReviewItem.Attempt, ReviewItem.Marks, ReviewItem.MaxMarks);
        review[ReviewTime.Closed] = new EnumBitArray<ReviewItem>(ReviewItem.Attempt, ReviewItem.RightAnswer);
        var openTime = new DateTime(year: 2030, month: 1, day: 15, hour: 9, minute: 30, second: 0);
        var closeTime = new DateTime(year: 2030, month: 1, day: 15, hour: 11, minute: 0, second: 0);
        return new MoodleQuizSettings
        {
            TimeLimit = new QuizTimeLimit(TimeSpan.FromMinutes(45)),
            OpenTime = new MoodleWallClockTime(openTime),
            CloseTime = new MoodleWallClockTime(closeTime),
            Attempts = new QuizAttemptLimit(2),
            GradeMethod = QuizGradeMethod.Average,
            ShuffleAnswers = false,
            ShuffleQuestions = true,
            MaximumGrade = new QuizMaximumGrade(20m),
            ReviewOptions = new QuizReviewOptions(review),
        };
    }

    private static async Task AssertSettingsAsync(MoodleQuizApplier applier, MoodleCourseModuleId quiz)
    {
        var session = applier.Session;
        await session.GotoAsync(
            relativeUrl: $"course/modedit.php?update={quiz.Value}",
            expectedPageId: MoodleSelectors.PageIds.QuizForm);
        var page = session.Page;
        async Task<string> ValueAsync(string selector)
        {
            var field = page.Locator(selector);
            return await field.InputValueAsync();
        }

        Assert.Equal(expected: "45", actual: await ValueAsync("#id_timelimit_number"));
        Assert.Equal(expected: "60", actual: await ValueAsync("#id_timelimit_timeunit"));
        Assert.Equal(expected: "15", actual: await ValueAsync("#id_timeopen_day"));
        Assert.Equal(expected: "9", actual: await ValueAsync("#id_timeopen_hour"));
        Assert.Equal(expected: "30", actual: await ValueAsync("#id_timeopen_minute"));
        Assert.Equal(expected: "11", actual: await ValueAsync("#id_timeclose_hour"));
        Assert.Equal(expected: "2", actual: await ValueAsync("#id_attempts"));
        Assert.Equal(expected: "2", actual: await ValueAsync("#id_grademethod"));
        Assert.Equal(expected: "0", actual: await ValueAsync("#id_shuffleanswers"));
        Assert.Equal(expected: "1", actual: await ValueAsync("#id_visible"));
        Assert.True(await page.Locator("#id_marksimmediately").IsCheckedAsync());
        Assert.False(await page.Locator("#id_correctnessimmediately").IsCheckedAsync());
        Assert.True(await page.Locator("#id_rightanswerclosed").IsCheckedAsync());
        Assert.False(await page.Locator("#id_attemptopen").IsCheckedAsync());

        await session.GotoAsync(relativeUrl: $"mod/quiz/edit.php?cmid={quiz.Value}", expectedPageId: MoodleSelectors.PageIds.QuizEdit);
        var shuffle = page.Locator(MoodleSelectors.QuizEdit.ShuffleQuestions).First;
        Assert.True(await shuffle.IsCheckedAsync());
        var maximumGrade = await ValueAsync(MoodleSelectors.QuizEdit.MaximumGrade);
        Assert.Equal(expected: 20m, actual: decimal.Parse(maximumGrade, System.Globalization.CultureInfo.InvariantCulture));
    }
}
