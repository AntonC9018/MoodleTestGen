namespace MoodleTestGen.Moodle.Tests;

public sealed class ApplyPlannerTests
{
    [Fact]
    public void EmptyCourseImportsEverythingIntoNewBaseCategory()
    {
        var quiz = Fixtures.CreateQuiz(setCount: 2, questionsPerSet: 2);
        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz), new Fixtures().Snapshot());

        Assert.True(plan.IsReady);
        Assert.Empty(plan.Conflicts);
        Assert.Equal(expected: 4, actual: plan.ImportCount);
        Assert.Equal(expected: "Quiz", actual: plan.BaseCategory.Value);
        Assert.Equal(expected: ["Quiz"], actual: plan.CategoriesToCreate.Select(category => category.Path.Value));
        var planQuiz = Assert.Single(plan.Quizzes);
        Assert.Equal(expected: "Exam", actual: planQuiz.Title);
    }

    [Fact]
    public void SubcategoryPerSetCreatesParentsFirst()
    {
        var quiz = Fixtures.CreateQuiz(setCount: 2, subcategories: true);
        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz), new Fixtures().Snapshot());

        var created = plan.CategoriesToCreate.Select(category => category.Path.Value);
        Assert.Equal(expected: ["Quiz", "Quiz/Set1", "Quiz/Set2"], actual: created);
        var questionCategories = plan.QuestionCategories()
            .Select(path => path.Value);
        Assert.Equal(expected: ["Quiz/Set1", "Quiz/Set2"], actual: questionCategories);
    }

    [Fact]
    public void ExistingCategoryAbortsByDefault()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Category("quiz");

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var conflict = Assert.Single(plan.Conflicts);
        Assert.Equal(expected: ConflictKind.ExistingCategory, actual: conflict.Kind);
        Assert.Equal(expected: ConflictResolution.Abort, actual: conflict.Resolution);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.ConflictAborted, actual: blocker.Kind);
    }

    [Fact]
    public void ExistingCategoryWithCreateNewPicksTheFirstFreeCopyName()
    {
        var quiz = Fixtures.CreateQuiz(setCount: 2, subcategories: true);
        var moodle = new Fixtures();
        moodle.Category("Quiz");
        moodle.Category("Quiz (2)");
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: "Quiz (3)", actual: plan.BaseCategory.Value);
        Assert.All(plan.Questions, question => Assert.StartsWith(expectedStartString: "Quiz (3)/", actualString: question.Category.Value));
        var xml = plan.CreateImportQuiz().ToMoodleXml(Language.En);
        Assert.Contains(expectedSubstring: "$course$/top/Quiz (3)/Set1", actualString: xml);
        Assert.DoesNotContain(expectedSubstring: "$course$/top/Quiz/", actualString: xml);
    }

    [Fact]
    public void DuplicatesAreMatchedByIdNumberThenNameOnlyInsideTheTargetTree()
    {
        var quiz = Fixtures.CreateQuiz(questionsPerSet: 3);
        var questions = quiz.QuestionSets[0].Questions;
        var moodle = new Fixtures();
        var target = moodle.Category("Quiz");
        var elsewhere = moodle.Category("Other");
        var byIdNumber = moodle.Question(target, name: "renamed", idNumber: questions[0].IdNumber.Value.Value);
        var byName = moodle.Question(target, name: questions[1].Name);
        moodle.Question(elsewhere, name: questions[2].Name, idNumber: questions[2].IdNumber.Value.Value);
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew, duplicates: ConflictResolution.Skip);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: byIdNumber, actual: plan.Questions[0].ExistingQuestion.ValueOrThrow);
        Assert.Equal(expected: "Quiz", actual: plan.Questions[0].Category.Value);
        Assert.Equal(expected: byName, actual: plan.Questions[1].ExistingQuestion.ValueOrThrow);
        Assert.True(plan.Questions[2].IsImported);
        Assert.Equal(expected: "Quiz (2)", actual: plan.Questions[2].Category.Value);
        var duplicates = plan.Conflicts.Single(conflict => conflict.Kind == ConflictKind.DuplicateQuestions);
        Assert.Equal(expected: 2, actual: duplicates.Items.Count);
        var imported = plan.CreateImportQuiz();
        Assert.Single(imported.QuestionSets.SelectMany(set => set.Questions));
    }

    [Fact]
    public void DuplicatesMatchIdNumberAndNameIgnoringCase()
    {
        var quiz = Fixtures.CreateQuiz(questionsPerSet: 2);
        var questions = quiz.QuestionSets[0].Questions;
        var moodle = new Fixtures();
        var target = moodle.Category("Quiz");
        var byIdNumber = moodle.Question(
            target,
            name: "different",
            idNumber: questions[0].IdNumber.Value.Value.ToUpperInvariant());
        var byName = moodle.Question(
            target,
            name: questions[1].Name.ToUpperInvariant());
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew, duplicates: ConflictResolution.Skip);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: 0, actual: plan.ImportCount);
        Assert.Equal(expected: 2, actual: plan.ReuseCount);
        Assert.Equal(expected: byIdNumber, actual: plan.Questions[0].ExistingQuestion.ValueOrThrow);
        Assert.Equal(expected: byName, actual: plan.Questions[1].ExistingQuestion.ValueOrThrow);
        var duplicates = plan.Conflicts.Single(conflict => conflict.Kind == ConflictKind.DuplicateQuestions);
        Assert.Equal(expected: 2, actual: duplicates.Items.Count);
    }

    [Fact]
    public void RerunWithSkipReusesEveryQuestionAndImportsNothing()
    {
        var quiz = Fixtures.CreateQuiz(questionsPerSet: 2);
        var moodle = new Fixtures();
        moodle.PreviouslyApplied(quiz);
        var policy = Fixtures.Policy(
            category: ConflictResolution.CreateNew,
            duplicates: ConflictResolution.Skip,
            quiz: ConflictResolution.CreateNew);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: 0, actual: plan.ImportCount);
        Assert.Equal(expected: 2, actual: plan.ReuseCount);
        Assert.Empty(plan.CategoriesToCreate);
        var planQuiz = Assert.Single(plan.Quizzes);
        Assert.Equal(expected: "Exam (2)", actual: planQuiz.Title);
        var kinds = plan.Conflicts.Select(conflict => conflict.Kind);
        Assert.Equal(
            expected: [ConflictKind.ExistingCategory, ConflictKind.DuplicateQuestions, ConflictKind.ExistingQuiz],
            actual: kinds);
    }

    [Fact]
    public void DuplicateQuestionsWithAbortBlock()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.PreviouslyApplied(quiz);
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew, quiz: ConflictResolution.CreateNew);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.ConflictAborted, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: nameof(ConflictKind.DuplicateQuestions), actualString: blocker.Message);
    }

    [Fact]
    public void ExistingQuizTitleIsMatchedIgnoringCaseAndSpacesAndRenamedOnCreateNew()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Quiz(" exam ", QuizEditability.LockedByAttempts);
        moodle.Quiz("Exam (2)", QuizEditability.NotInspected);

        var aborted = ApplyPlanner.Plan(Fixtures.Request(quiz), moodle.Snapshot());
        var policy = Fixtures.Policy(quiz: ConflictResolution.CreateNew);
        var renamed = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        Assert.False(aborted.IsReady);
        var conflict = Assert.Single(aborted.Conflicts);
        Assert.Equal(expected: ConflictKind.ExistingQuiz, actual: conflict.Kind);
        Assert.Contains(expectedSubstring: "locked by student attempts", actualString: Assert.Single(conflict.Items));
        Assert.True(renamed.IsReady);
        var renamedQuiz = Assert.Single(renamed.Quizzes);
        Assert.Equal(expected: "Exam (3)", actual: renamedQuiz.Title);
    }

    [Fact]
    public void MultilingualQuizzesUseOneBaseCategoryAndTitlePerLanguage()
    {
        var quiz = Fixtures.CreateQuiz(languages: [Language.Ro, Language.En]);
        var request = Fixtures.Request(quiz) with
        {
            Language = Language.Ro,
            QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, Language.Ro),
        };

        var targets = ApplyPlanner.Targets(request);

        Assert.Equal(expected: "Quiz/ro", actual: targets.BaseCategory.Value);
        var targetsQuiz = Assert.Single(targets.Quizzes);
        Assert.Equal(expected: "Exam (RO)", actual: targetsQuiz.Title);
    }

    [Fact]
    public void CloseTimeMustFollowOpenTime()
    {
        var quiz = Fixtures.CreateQuiz();
        var time = new MoodleWallClockTime(new DateTime(year: 2030, month: 1, day: 1, hour: 9, minute: 0, second: 0));
        var settings = new MoodleQuizSettings
        {
            OpenTime = time,
            CloseTime = time,
        };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, settings: settings), new Fixtures().Snapshot());

        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.InvalidSettings, actual: blocker.Kind);
    }

    [Fact]
    public void RandomSelectionNeedsEnoughNewQuestionsPerCategory()
    {
        var quiz = Fixtures.CreateQuiz(setCount: 2, questionsPerSet: 2, subcategories: true);
        var settings = new MoodleQuizSettings
        {
            RandomQuestionsPerCategory = new RandomQuestionCount(3),
        };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, settings: settings), new Fixtures().Snapshot());

        Assert.Equal(expected: 2, actual: plan.Blockers.Count);
        Assert.All(
            plan.Blockers,
            blocker => Assert.Equal(expected: ApplyBlockerKind.NotEnoughQuestionsForRandomSelection, actual: blocker.Kind));
    }

    [Fact]
    public void RandomSelectionCannotReuseSkippedQuestions()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.PreviouslyApplied(quiz);
        var policy = Fixtures.Policy(
            category: ConflictResolution.CreateNew,
            duplicates: ConflictResolution.Skip,
            quiz: ConflictResolution.CreateNew);
        var settings = new MoodleQuizSettings
        {
            RandomQuestionsPerCategory = new RandomQuestionCount(1),
        };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy, settings), moodle.Snapshot());

        Assert.Contains(plan.Blockers, blocker => blocker.Kind == ApplyBlockerKind.RandomSelectionWithReusedQuestions);
    }

    [Fact]
    public void ExpectedSlotsCountRandomQuestionsPerCategory()
    {
        var quiz = Fixtures.CreateQuiz(setCount: 3, questionsPerSet: 4, subcategories: true);
        var settings = new MoodleQuizSettings
        {
            RandomQuestionsPerCategory = new RandomQuestionCount(2),
        };
        var explicitPlan = ApplyPlanner.Plan(Fixtures.Request(quiz), new Fixtures().Snapshot());
        var randomPlan = ApplyPlanner.Plan(Fixtures.Request(quiz, settings: settings), new Fixtures().Snapshot());

        var explicitSlots = MoodleQuizApplier.ExpectedSlots(explicitPlan);
        var randomSlots = MoodleQuizApplier.ExpectedSlots(randomPlan);

        Assert.Equal(expected: 12, actual: explicitSlots.Total);
        Assert.Equal(expected: 0, actual: explicitSlots.Random);
        Assert.Equal(expected: 6, actual: randomSlots.Total);
        Assert.Equal(expected: 6, actual: randomSlots.Random);
    }

    [Fact]
    public void HiddenDuplicateQuestionIsBlockedOnSkip()
    {
        var quiz = Fixtures.CreateQuiz(questionsPerSet: 2);
        var questions = quiz.QuestionSets[0].Questions;
        var moodle = new Fixtures();
        var category = moodle.Category("Quiz");
        moodle.Question(category, name: questions[0].Name, idNumber: questions[0].IdNumber.Value.Value, isHidden: true);
        moodle.Question(category, name: questions[1].Name, idNumber: questions[1].IdNumber.Value.Value, isHidden: false);
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew, duplicates: ConflictResolution.Skip);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.HiddenQuestionCannotBeReused, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: questions[0].Name, actualString: blocker.Message);
    }

    [Fact]
    public void DuplicateReuseOfSameExistingQuestionIsBlockedOnSkip()
    {
        var quiz = Fixtures.CreateQuiz(questionsPerSet: 2);
        var questions = quiz.QuestionSets[0].Questions;
        var moodle = new Fixtures();
        var category = moodle.Category("Quiz");
        var sharedId = moodle.Question(
            category,
            name: questions[1].Name,
            idNumber: questions[0].IdNumber.Value.Value);
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew, duplicates: ConflictResolution.Skip);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.DuplicateReusedQuestion, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: questions[0].Name, actualString: blocker.Message);
        Assert.Contains(expectedSubstring: questions[1].Name, actualString: blocker.Message);
        Assert.Contains(expectedSubstring: sharedId.Value.ToString(), actualString: blocker.Message);
    }

    [Fact]
    public void EscapedSlashesInCategoryPathsAreKeptInsideSegments()
    {
        var quiz = CreateQuizWithBaseCategory(baseCategory: "A//B", setName: "Set//1");
        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz), new Fixtures().Snapshot());

        var created = plan.CategoriesToCreate
            .Select(category => category.Path.Value)
            .ToArray();
        Assert.Equal(expected: ["A//B", "A//B/Set//1"], actual: created);
    }

    [Fact]
    public void FreshBaseCategoryPreservesEscapedSlashesInSegmentName()
    {
        var quiz = CreateQuizWithBaseCategory(baseCategory: "Parent/A//B", setName: "Set1");
        var moodle = new Fixtures();
        moodle.Category("Parent/A//B");
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: "Parent/A//B (2)", actual: plan.BaseCategory.Value);
    }

    [Theory]
    [InlineData("A", true)]
    [InlineData("A/B", true)]
    [InlineData("a/set1", true)]
    [InlineData("A//B", false)]
    [InlineData("A//B/Set1", false)]
    public void ApplyTargetsContainsDoesNotTreatEscapedSlashAsChild(string candidatePath, bool expected)
    {
        var quiz = CreateQuizWithBaseCategory(baseCategory: "A", setName: "Set1");
        var targets = ApplyPlanner.Targets(Fixtures.Request(quiz));
        var candidate = new FullCategoryPath(candidatePath);

        Assert.Equal(expected: expected, actual: targets.Contains(candidate));
    }

    [Fact]
    public void QuestionCategoriesDeduplicatesCaseInsensitively()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.XmlOptions(options =>
        {
            options.CategoryPathSelector = (_, set) => new FullCategoryPath(set.Name);
        });
        builder.QuestionSet("Quiz/Set1", questions =>
        {
            questions.Essay(question =>
            {
                question.Name("q1");
                question.Question(text => text.Text("First."));
            });
        });
        builder.QuestionSet("quiz/set1", questions =>
        {
            questions.Essay(question =>
            {
                question.Name("q2");
                question.Question(text => text.Text("Second."));
            });
        });
        var quiz = builder.Build("Exam");

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz), new Fixtures().Snapshot());

        var categories = plan.QuestionCategories();
        Assert.Single(categories);
    }

    private static Quiz CreateQuizWithBaseCategory(string baseCategory, string setName)
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath(baseCategory);
            options.CategoryPathSelector = (basePath, set) => new FullCategoryPath($"{basePath.Value}/{set.Name}");
        });
        builder.QuestionSet(setName, questions =>
        {
            questions.Essay(question =>
            {
                question.Name("q1");
                question.Question(text => text.Text("Explain."));
            });
        });
        return builder.Build("Exam");
    }

    [Fact]
    public void FreshNameUnavailableExplainsSelectorRequirementWhenCategoryNeverFrees()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath("Quiz");
            options.CategoryPathSelector = (_, _) => new FullCategoryPath("Fixed");
        });
        builder.QuestionSet("Set1", questions =>
        {
            questions.Essay(question =>
            {
                question.Name("q1");
                question.Question(text => text.Text("Explain."));
            });
        });
        var quiz = builder.Build("Exam");
        var moodle = new Fixtures();
        moodle.Category("Fixed");
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew);

        var error = Assert.Throws<FreshNameUnavailableException>(() =>
            ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot()));

        Assert.Equal(expected: "Quiz", actual: error.OriginalName);
        Assert.Contains(expectedSubstring: "CategoryPathSelector", actualString: error.Message);
    }

    [Fact]
    public void ReportOmitsGradeMethodForSingleAttemptAndShowsItForMultiple()
    {
        var quiz = Fixtures.CreateQuiz();
        var singleAttemptPlan = ApplyPlanner.Plan(Fixtures.Request(quiz), new Fixtures().Snapshot());
        var multiAttemptSettings = new MoodleQuizSettings
        {
            Attempts = new QuizAttemptLimit(3),
            GradeMethod = QuizGradeMethod.Average,
        };
        var multiAttemptPlan = ApplyPlanner.Plan(
            Fixtures.Request(quiz, settings: multiAttemptSettings),
            new Fixtures().Snapshot());

        var singleReport = ApplyPlanReport.Render(singleAttemptPlan);
        var multiReport = ApplyPlanReport.Render(multiAttemptPlan);

        Assert.DoesNotContain(expectedSubstring: "grade method", actualString: singleReport);
        Assert.Contains(expectedSubstring: "attempts: 1", actualString: singleReport);
        Assert.Contains(expectedSubstring: "attempts: 3; grade method: Average", actualString: multiReport);
    }

    [Fact]
    public void ReportListsStatusConflictsAndResolutions()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.PreviouslyApplied(quiz);
        var policy = Fixtures.Policy(category: ConflictResolution.CreateNew, duplicates: ConflictResolution.Skip);

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), moodle.Snapshot());
        var report = ApplyPlanReport.Render(plan);

        Assert.Contains(expectedSubstring: "blocked", actualString: report);
        Assert.Contains(expectedSubstring: "[ExistingCategory] -> create new", actualString: report);
        Assert.Contains(expectedSubstring: "[DuplicateQuestions] -> skip", actualString: report);
        Assert.Contains(expectedSubstring: "[ExistingQuiz] -> abort", actualString: report);
        Assert.Contains(expectedSubstring: "reuse  a_s1q1", actualString: report);
    }

    [Fact]
    public void CrossLanguagePlansWithIndependentCategoriesAndTitlesHaveNoCollisions()
    {
        var quiz = Fixtures.CreateQuiz(setCount: 2, questionsPerSet: 2, subcategories: true, languages: [Language.En, Language.Ro]);
        var snapshot = new Fixtures().Snapshot();
        var plans = quiz.Languages
            .Select(language => ApplyPlanner.Plan(
                Fixtures.Request(quiz) with
                {
                    Language = language,
                    QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, language),
                },
                snapshot))
            .ToArray();

        var collisions = ApplyPlanner.FindCrossLanguageCollisions(plans);

        Assert.Empty(collisions);
    }

    [Fact]
    public void CrossLanguagePlansWithCollidingCustomCategoryPathSelectorAreDetected()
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
        var snapshot = new Fixtures().Snapshot();
        var plans = quiz.Languages
            .Select(language => ApplyPlanner.Plan(
                Fixtures.Request(quiz) with
                {
                    Language = language,
                    QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, language),
                },
                snapshot))
            .ToArray();

        var collisions = ApplyPlanner.FindCrossLanguageCollisions(plans);

        var categoryCollision = Assert.Single(
            collisions,
            message => message.Contains("import questions into category", StringComparison.Ordinal));
        Assert.Contains(expectedSubstring: "en", actualString: categoryCollision);
        Assert.Contains(expectedSubstring: "ro", actualString: categoryCollision);
        Assert.Contains(expectedSubstring: "Shared/Set1", actualString: categoryCollision);
        Assert.Contains(expectedSubstring: "CategoryPathSelector", actualString: categoryCollision);
        var idCollision = Assert.Single(
            collisions,
            message => message.Contains("idnumber", StringComparison.Ordinal));
        Assert.Contains(expectedSubstring: "Shared/Set1", actualString: idCollision);
    }

    [Fact]
    public void CrossLanguagePlansWithCollidingQuizTitlesAreDetected()
    {
        var quiz = Fixtures.CreateQuiz(languages: [Language.En, Language.Ro]);
        var snapshot = new Fixtures().Snapshot();
        var englishPlan = ApplyPlanner.Plan(
            Fixtures.Request(quiz) with
            {
                Language = Language.En,
                QuizTitle = "Final Exam",
            },
            snapshot);
        var romanianPlan = ApplyPlanner.Plan(
            Fixtures.Request(quiz) with
            {
                Language = Language.Ro,
                QuizTitle = "  final exam  ",
            },
            snapshot);

        var collisions = ApplyPlanner.FindCrossLanguageCollisions([englishPlan, romanianPlan]);

        var collision = Assert.Single(collisions);
        Assert.Contains(expectedSubstring: "en", actualString: collision);
        Assert.Contains(expectedSubstring: "ro", actualString: collision);
        Assert.Contains(expectedSubstring: "--title", actualString: collision);
    }

    [Fact]
    public void SectionSelectionResolvesByNumberIdAndName()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        var generalId = moodle.Section(number: 0, name: "General", id: 12);
        var midtermId = moodle.Section(number: 2, name: "Week 2:\u00A0 Midterm  Exam", id: 45);
        var snapshot = moodle.Snapshot();

        var numberRequest = Fixtures.Request(quiz, section: new MoodleCourseSection(0));
        var byNumber = ApplyPlanner.Plan(numberRequest, snapshot);
        var idRequest = Fixtures.Request(quiz, section: midtermId);
        var byId = ApplyPlanner.Plan(idRequest, snapshot);
        var nameSelector = MoodleSectionSelector.ByName("  week 2:   midterm exam ");
        var nameRequest = Fixtures.Request(quiz, section: nameSelector);
        var byName = ApplyPlanner.Plan(nameRequest, snapshot);

        Assert.True(byNumber.IsReady);
        Assert.True(byNumber.Section.HasValue);
        Assert.Equal(expected: 0, actual: byNumber.Section.ValueOrThrow.Number.Value);
        Assert.Equal(expected: generalId, actual: byNumber.Section.ValueOrThrow.Id.ValueOrThrow);
        Assert.Equal(expected: "General", actual: byNumber.Section.ValueOrThrow.Name);

        Assert.True(byId.IsReady);
        Assert.True(byId.Section.HasValue);
        Assert.Equal(expected: 2, actual: byId.Section.ValueOrThrow.Number.Value);
        Assert.Equal(expected: midtermId, actual: byId.Section.ValueOrThrow.Id.ValueOrThrow);
        Assert.Equal(expected: "Week 2: Midterm Exam", actual: byId.Section.ValueOrThrow.Name);

        Assert.True(byName.IsReady);
        Assert.True(byName.Section.HasValue);
        Assert.Equal(expected: 2, actual: byName.Section.ValueOrThrow.Number.Value);
        Assert.Equal(expected: midtermId, actual: byName.Section.ValueOrThrow.Id.ValueOrThrow);
        Assert.Equal(expected: "Week 2: Midterm Exam", actual: byName.Section.ValueOrThrow.Name);
    }

    [Fact]
    public void MissingSectionByNumberIdOrNameBlocksWithAvailableSections()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Section(number: 0, name: "General", id: 12);
        moodle.Section(number: 1, name: "Topic 1", id: 13);
        var snapshot = moodle.Snapshot();

        var missingNumberRequest = Fixtures.Request(quiz, section: new MoodleCourseSection(5));
        var missingNumber = ApplyPlanner.Plan(missingNumberRequest, snapshot);
        var missingIdRequest = Fixtures.Request(quiz, section: new MoodleSectionId(999));
        var missingId = ApplyPlanner.Plan(missingIdRequest, snapshot);
        var missingNameSelector = MoodleSectionSelector.ByName("Final Exam");
        var missingNameRequest = Fixtures.Request(quiz, section: missingNameSelector);
        var missingName = ApplyPlanner.Plan(missingNameRequest, snapshot);

        foreach (var plan in new[] { missingNumber, missingId, missingName })
        {
            Assert.False(plan.IsReady);
            Assert.False(plan.Section.HasValue);
            var blocker = Assert.Single(plan.Blockers);
            Assert.Equal(expected: ApplyBlockerKind.SectionNotFound, actual: blocker.Kind);
            Assert.Contains(expectedSubstring: "0 (id 12, 'General')", actualString: blocker.Message);
            Assert.Contains(expectedSubstring: "1 (id 13, 'Topic 1')", actualString: blocker.Message);
        }
        Assert.Contains(expectedSubstring: "section 5", actualString: missingNumber.Blockers[0].Message);
        Assert.Contains(expectedSubstring: "id 999", actualString: missingId.Blockers[0].Message);
        Assert.Contains(expectedSubstring: "'Final Exam'", actualString: missingName.Blockers[0].Message);
    }

    [Fact]
    public void EmptySnapshotSectionsAllowsByNumberAndBlocksByIdOrName()
    {
        var quiz = Fixtures.CreateQuiz();
        var snapshot = new Fixtures().Snapshot();

        var numberRequest = Fixtures.Request(quiz, section: new MoodleCourseSection(3));
        var byNumber = ApplyPlanner.Plan(numberRequest, snapshot);
        var idRequest = Fixtures.Request(quiz, section: new MoodleSectionId(42));
        var byId = ApplyPlanner.Plan(idRequest, snapshot);
        var nameSelector = MoodleSectionSelector.ByName("General");
        var nameRequest = Fixtures.Request(quiz, section: nameSelector);
        var byName = ApplyPlanner.Plan(nameRequest, snapshot);

        Assert.True(byNumber.IsReady);
        Assert.True(byNumber.Section.HasValue);
        Assert.Equal(expected: 3, actual: byNumber.Section.ValueOrThrow.Number.Value);
        Assert.False(byNumber.Section.ValueOrThrow.Id.HasValue);
        Assert.Equal(expected: "", actual: byNumber.Section.ValueOrThrow.Name);

        foreach (var blocked in new[] { byId, byName })
        {
            Assert.False(blocked.IsReady);
            Assert.False(blocked.Section.HasValue);
            var blocker = Assert.Single(blocked.Blockers);
            Assert.Equal(expected: ApplyBlockerKind.SectionNotFound, actual: blocker.Kind);
            Assert.Contains(expectedSubstring: "no course sections were read", actualString: blocker.Message);
        }
    }

    [Fact]
    public void AmbiguousSectionNameBlocksAndListsMatchingSections()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Section(number: 0, name: "General", id: 12);
        moodle.Section(number: 1, name: "Midterm", id: 13);
        moodle.Section(number: 3, name: "  midterm  ", id: 15);
        var snapshot = moodle.Snapshot();

        var selector = MoodleSectionSelector.ByName("Midterm");
        var request = Fixtures.Request(quiz, section: selector);
        var plan = ApplyPlanner.Plan(request, snapshot);

        Assert.False(plan.IsReady);
        Assert.False(plan.Section.HasValue);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.AmbiguousSectionName, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "1 (id 13, 'Midterm')", actualString: blocker.Message);
        Assert.Contains(expectedSubstring: "3 (id 15, 'midterm')", actualString: blocker.Message);
        Assert.Contains(expectedSubstring: "--section", actualString: blocker.Message);
        Assert.Contains(expectedSubstring: "--section-id", actualString: blocker.Message);
    }

    [Fact]
    public void ReportShowsResolvedAndUnresolvedSections()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Section(number: 0, name: "General", id: 12);
        moodle.Section(number: 2, name: "Midterm", id: 45);
        var snapshot = moodle.Snapshot();

        var resolvedSelector = MoodleSectionSelector.ByName("Midterm");
        var resolvedRequest = Fixtures.Request(quiz, section: resolvedSelector);
        var resolvedPlan = ApplyPlanner.Plan(resolvedRequest, snapshot);
        var unresolvedSelector = MoodleSectionSelector.ByName("Missing");
        var unresolvedRequest = Fixtures.Request(quiz, section: unresolvedSelector);
        var unresolvedPlan = ApplyPlanner.Plan(unresolvedRequest, snapshot);
        var numberOnlyRequest = Fixtures.Request(quiz, section: new MoodleCourseSection(1));
        var numberOnlyPlan = ApplyPlanner.Plan(numberOnlyRequest, new Fixtures().Snapshot());

        var resolvedReport = ApplyPlanReport.Render(resolvedPlan);
        var unresolvedReport = ApplyPlanReport.Render(unresolvedPlan);
        var numberOnlyReport = ApplyPlanReport.Render(numberOnlyPlan);

        Assert.Contains(expectedSubstring: "section: 2 (id 45, 'Midterm')", actualString: resolvedReport);
        Assert.Contains(expectedSubstring: "section: unresolved (section named 'Missing')", actualString: unresolvedReport);
        Assert.Contains(expectedSubstring: "section: 1", actualString: numberOnlyReport);
    }

    [Fact]
    public void SharedQuestionBankPlansCreateReuseOrBlocksWhenAmbiguous()
    {
        var quiz = Fixtures.CreateQuiz();

        // 0 matching shared banks -> WillCreate with normalized quiz title.
        var emptyMoodle = new Fixtures();
        emptyMoodle.UseSharedQuestionBanks();
        var createPlan = ApplyPlanner.Plan(Fixtures.Request(quiz), emptyMoodle.Snapshot());
        Assert.True(createPlan.IsReady);
        Assert.True(createPlan.QuestionBank.HasValue);
        Assert.True(createPlan.QuestionBank.ValueOrThrow.WillCreate);
        Assert.Equal(expected: "Exam", actual: createPlan.QuestionBank.ValueOrThrow.Name);
        Assert.Contains(expectedSubstring: "Question bank: 'Exam' (will create)", actualString: ApplyPlanReport.Render(createPlan));

        // 1 matching shared bank (case-insensitive) -> reuses existing cmid, even when quiz title is renamed on CreateNew.
        var existingMoodle = new Fixtures();
        var bankId = existingMoodle.QuestionBank("  exam  ", id: 234, inspected: true);
        existingMoodle.Quiz("Exam");
        var policy = Fixtures.Policy(quiz: ConflictResolution.CreateNew);
        var reuseBankPlan = ApplyPlanner.Plan(Fixtures.Request(quiz, policy), existingMoodle.Snapshot());
        Assert.True(reuseBankPlan.IsReady);
        var reuseBankPlanQuiz = Assert.Single(reuseBankPlan.Quizzes);
        Assert.Equal(expected: "Exam (2)", actual: reuseBankPlanQuiz.Title);
        Assert.True(reuseBankPlan.QuestionBank.HasValue);
        Assert.False(reuseBankPlan.QuestionBank.ValueOrThrow.WillCreate);
        Assert.Equal(expected: bankId, actual: reuseBankPlan.QuestionBank.ValueOrThrow.ExistingId.ValueOrThrow);
        Assert.Contains(expectedSubstring: "Question bank: 'exam' (existing cmid 234)", actualString: ApplyPlanReport.Render(reuseBankPlan));

        // >1 matching shared banks -> blocks with AmbiguousQuestionBank listing cmids.
        var ambiguousMoodle = new Fixtures();
        ambiguousMoodle.QuestionBank("Shared Bank", id: 301);
        ambiguousMoodle.QuestionBank("shared  bank", id: 302);
        var ambiguousPlan = ApplyPlanner.Plan(
            Fixtures.Request(quiz, questionBankName: "Shared Bank"),
            ambiguousMoodle.Snapshot());
        Assert.False(ambiguousPlan.IsReady);
        Assert.False(ambiguousPlan.QuestionBank.HasValue);
        var blocker = Assert.Single(ambiguousPlan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.AmbiguousQuestionBank, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "cmid 301", actualString: blocker.Message);
        Assert.Contains(expectedSubstring: "cmid 302", actualString: blocker.Message);
        Assert.Contains(expectedSubstring: "Question bank: unresolved ('Shared Bank')", actualString: ApplyPlanReport.Render(ambiguousPlan));
    }

    [Fact]
    public void ReportNotesIgnoredQuestionBankNameOnCourseQuestionBankSites()
    {
        var quiz = Fixtures.CreateQuiz();
        var request = Fixtures.Request(quiz, questionBankName: "Custom Bank");
        var plan = ApplyPlanner.Plan(request, new Fixtures().Snapshot());

        Assert.True(plan.IsReady);
        Assert.False(plan.QuestionBank.HasValue);
        var report = ApplyPlanReport.Render(plan);
        Assert.Contains(expectedSubstring: "Custom Bank", actualString: report);
        Assert.Contains(expectedSubstring: "ignored", actualString: report);
    }

    [Fact]
    public void CrossLanguageCollisionsAreScopedPerSharedQuestionBank()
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
        var collidingSelectorQuiz = builder.Build("Exam");
        var moodle = new Fixtures();
        moodle.UseSharedQuestionBanks();
        var snapshot = moodle.Snapshot();

        // Different shared banks -> same category path does not collide.
        var separateBankPlans = collidingSelectorQuiz.Languages
            .Select(language => ApplyPlanner.Plan(
                Fixtures.Request(collidingSelectorQuiz) with
                {
                    Language = language,
                    QuizTitle = MoodleApplyRequest.DefaultQuizTitle(collidingSelectorQuiz, language),
                },
                snapshot))
            .ToArray();
        Assert.Empty(ApplyPlanner.FindCrossLanguageCollisions(separateBankPlans));

        // Same shared bank with colliding category selector -> detected!
        var sameBankCollidingPlans = collidingSelectorQuiz.Languages
            .Select(language => ApplyPlanner.Plan(
                Fixtures.Request(collidingSelectorQuiz, questionBankName: "Shared Bank") with
                {
                    Language = language,
                    QuizTitle = MoodleApplyRequest.DefaultQuizTitle(collidingSelectorQuiz, language),
                },
                snapshot))
            .ToArray();
        var collisions = ApplyPlanner.FindCrossLanguageCollisions(sameBankCollidingPlans);
        Assert.Contains(collisions, message => message.Contains("Shared Bank", StringComparison.Ordinal));

        // Same shared bank with default language-separated categories -> allowed cleanly!
        var standardMultilingualQuiz = Fixtures.CreateQuiz(
            setCount: 2,
            questionsPerSet: 2,
            subcategories: true,
            languages: [Language.En, Language.Ro]);
        var sharedBankCleanPlans = standardMultilingualQuiz.Languages
            .Select(language => ApplyPlanner.Plan(
                Fixtures.Request(standardMultilingualQuiz, questionBankName: "Shared Bank") with
                {
                    Language = language,
                    QuizTitle = MoodleApplyRequest.DefaultQuizTitle(standardMultilingualQuiz, language),
                },
                snapshot))
            .ToArray();
        Assert.Empty(ApplyPlanner.FindCrossLanguageCollisions(sharedBankCleanPlans));
    }

    [Fact]
    public void CrossLanguageCollisionsUseCategoryPathsComparerAndExistingBankModuleIdentity()
    {
        // Greek lowercase sigma 'σ' and final sigma 'ς' compare equal under OrdinalIgnoreCase,
        // even though ToLowerInvariant() keeps them distinct.
        var sigmaBuilder = new QuizBuilder();
        sigmaBuilder.Languages(Language.En, Language.Ro);
        sigmaBuilder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath("Quiz");
            options.CategoryPathSelector = (baseCategory, _) =>
                baseCategory.Value.EndsWith("/EN", StringComparison.OrdinalIgnoreCase)
                    ? new FullCategoryPath("Shared/σ")
                    : new FullCategoryPath("Shared/ς");
        });
        sigmaBuilder.QuestionSet("Set1", questions =>
        {
            questions.Essay(question =>
            {
                question.Name("explain");
                question.Question(text => text.Text("Explain."));
            });
        });
        var sigmaQuiz = sigmaBuilder.Build("SigmaExam");
        var sharedBankFixtures = new Fixtures();
        sharedBankFixtures.UseSharedQuestionBanks();
        var sigmaSnapshot = sharedBankFixtures.Snapshot();
        var sigmaPlans = sigmaQuiz.Languages
            .Select(language => ApplyPlanner.Plan(
                Fixtures.Request(sigmaQuiz, questionBankName: "Shared Bank") with
                {
                    Language = language,
                    QuizTitle = MoodleApplyRequest.DefaultQuizTitle(sigmaQuiz, language),
                },
                sigmaSnapshot))
            .ToArray();
        var sigmaCollisions = ApplyPlanner.FindCrossLanguageCollisions(sigmaPlans);
        Assert.Contains(sigmaCollisions, message => message.Contains("both import questions into category", StringComparison.Ordinal));
        Assert.Contains(sigmaCollisions, message => message.Contains("both plan question idnumber(s)", StringComparison.Ordinal));

        // Two language plans resolving the same existing mod_qbank cmid under different captured names
        // (e.g., bank renamed between per-language preflights) must still be grouped by module ID.
        var renamedBuilder = new QuizBuilder();
        renamedBuilder.Languages(Language.En, Language.Ro);
        renamedBuilder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath("Quiz");
            options.CategoryPathSelector = (_, set) => new FullCategoryPath($"Shared/{set.Name}");
        });
        renamedBuilder.QuestionSet("Set1", questions =>
        {
            questions.Essay(question =>
            {
                question.Name("explain");
                question.Question(text => text.Text("Explain."));
            });
        });
        var renamedQuiz = renamedBuilder.Build("Exam");

        var enFixtures = new Fixtures();
        enFixtures.QuestionBank(name: "Exam (EN)", id: 55, inspected: true);
        var enPlan = ApplyPlanner.Plan(
            Fixtures.Request(renamedQuiz, questionBankName: "Exam (EN)") with
            {
                Language = Language.En,
                QuizTitle = "Exam (EN)",
            },
            enFixtures.Snapshot());

        var roSameCmidFixtures = new Fixtures();
        roSameCmidFixtures.QuestionBank(name: "Exam (RO)", id: 55, inspected: true);
        var roSameCmidPlan = ApplyPlanner.Plan(
            Fixtures.Request(renamedQuiz, questionBankName: "Exam (RO)") with
            {
                Language = Language.Ro,
                QuizTitle = "Exam (RO)",
            },
            roSameCmidFixtures.Snapshot());

        var sameModuleCollisions = ApplyPlanner.FindCrossLanguageCollisions([enPlan, roSameCmidPlan]);
        Assert.Contains(sameModuleCollisions, message => message.Contains("both import questions into category", StringComparison.Ordinal));
        Assert.Contains(sameModuleCollisions, message => message.Contains("both plan question idnumber(s)", StringComparison.Ordinal));

        // Genuinely separate existing mod_qbank cmids remain independent.
        var roOtherCmidFixtures = new Fixtures();
        roOtherCmidFixtures.QuestionBank(name: "Exam (RO)", id: 56, inspected: true);
        var roOtherCmidPlan = ApplyPlanner.Plan(
            Fixtures.Request(renamedQuiz, questionBankName: "Exam (RO)") with
            {
                Language = Language.Ro,
                QuizTitle = "Exam (RO)",
            },
            roOtherCmidFixtures.Snapshot());

        var separateModuleCollisions = ApplyPlanner.FindCrossLanguageCollisions([enPlan, roOtherCmidPlan]);
        Assert.Empty(separateModuleCollisions);

        // Planned bank (absent in first snapshot) vs existing bank with same normalized name (present in second snapshot).
        var absentBankFixtures = new Fixtures();
        absentBankFixtures.UseSharedQuestionBanks();
        var enPlannedBankPlan = ApplyPlanner.Plan(
            Fixtures.Request(renamedQuiz, questionBankName: "Shared Bank") with
            {
                Language = Language.En,
                QuizTitle = "Exam (EN)",
            },
            absentBankFixtures.Snapshot());

        var presentBankFixtures = new Fixtures();
        presentBankFixtures.QuestionBank(name: "shared   bank", id: 70, inspected: true);
        var roExistingBankPlan = ApplyPlanner.Plan(
            Fixtures.Request(renamedQuiz, questionBankName: "Shared Bank") with
            {
                Language = Language.Ro,
                QuizTitle = "Exam (RO)",
            },
            presentBankFixtures.Snapshot());

        var plannedVsExistingCollisions = ApplyPlanner.FindCrossLanguageCollisions([enPlannedBankPlan, roExistingBankPlan]);
        Assert.Contains(plannedVsExistingCollisions, message => message.Contains("both import questions into category", StringComparison.Ordinal));
        Assert.Contains(plannedVsExistingCollisions, message => message.Contains("both plan question idnumber(s)", StringComparison.Ordinal));
    }

    [Fact]
    public void PlanBlocksSharedQuestionBankNamesLongerThanMoodleLimit()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.UseSharedQuestionBanks();
        var oversizedName = new string(c: 'x', count: QuestionBankNames.MaxLength + 1);

        var plan = ApplyPlanner.Plan(
            Fixtures.Request(quiz, questionBankName: oversizedName),
            moodle.Snapshot());

        Assert.False(plan.IsReady);
        Assert.False(plan.QuestionBank.HasValue);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.InvalidSettings, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "255", actualString: blocker.Message);

        foreach (var markupName in new[] { "Bank <A>", "Bank > B", "{mlang en}Exam{mlang}" })
        {
            var markupPlan = ApplyPlanner.Plan(
                Fixtures.Request(quiz, questionBankName: markupName),
                moodle.Snapshot());
            Assert.False(markupPlan.IsReady);
            Assert.False(markupPlan.QuestionBank.HasValue);
            var markupBlocker = Assert.Single(markupPlan.Blockers);
            Assert.Equal(expected: ApplyBlockerKind.InvalidSettings, actual: markupBlocker.Kind);
            Assert.Contains(expectedSubstring: "markup", actualString: markupBlocker.Message);
        }
    }

    [Fact]
    public void PlanRejectsSharedBankSnapshotInspectedForDifferentBank()
    {
        var quiz = Fixtures.CreateQuiz();

        // Snapshot inspected Bank A (cmid 101), while Bank B (cmid 102) also exists.
        var bankAFixtures = new Fixtures();
        var bankAId = bankAFixtures.QuestionBank(name: "Bank A", id: 101, inspected: true);
        bankAFixtures.QuestionBank(name: "Bank B", id: 102, inspected: false);
        var catA = bankAFixtures.Category("Exam");
        bankAFixtures.Question(catA, name: "s1q1", idNumber: quiz.QuestionSets[0].Questions[0].IdNumber.Value.Value);
        var bankASnapshot = bankAFixtures.Snapshot();

        // Replanning for Bank A (same bank, different ConflictPolicy) succeeds.
        var replanPolicy = Fixtures.Policy(category: ConflictResolution.CreateNew, duplicates: ConflictResolution.Skip);
        var sameBankRequest = Fixtures.Request(quiz, policy: replanPolicy, questionBankName: "Bank A");
        var sameBankPlan = ApplyPlanner.Plan(sameBankRequest, bankASnapshot);
        Assert.True(sameBankPlan.IsReady);
        Assert.Equal(expected: bankAId, actual: sameBankPlan.QuestionBank.ValueOrThrow.ExistingId.ValueOrThrow);

        // Replanning Bank A's snapshot for Bank B (existing, uninspected) is rejected.
        var bankBRequest = Fixtures.Request(quiz, questionBankName: "Bank B");
        Assert.Throws<ArgumentException>(() => ApplyPlanner.Plan(bankBRequest, bankASnapshot));

        // Replanning Bank A's snapshot for absent Bank C (will create) is rejected.
        var bankCRequest = Fixtures.Request(quiz, questionBankName: "Bank C");
        Assert.Throws<ArgumentException>(() => ApplyPlanner.Plan(bankCRequest, bankASnapshot));

        // Replanning an absent-bank snapshot (InspectedQuestionBank == Null) for existing Bank A is rejected.
        var uninspectedFixtures = new Fixtures();
        uninspectedFixtures.QuestionBank(name: "Bank A", id: 101, inspected: false);
        var uninspectedSnapshot = uninspectedFixtures.Snapshot();
        var bankARequest = Fixtures.Request(quiz, questionBankName: "Bank A");
        Assert.Throws<ArgumentException>(() => ApplyPlanner.Plan(bankARequest, uninspectedSnapshot));

        // Replanning Bank A's inspected snapshot for an ambiguous bank name (>1 matches) is also rejected.
        var ambiguousAfterInspectedFixtures = new Fixtures();
        ambiguousAfterInspectedFixtures.QuestionBank(name: "Bank A", id: 101, inspected: true);
        ambiguousAfterInspectedFixtures.QuestionBank(name: "Dup Bank", id: 201, inspected: false);
        ambiguousAfterInspectedFixtures.QuestionBank(name: "dup  bank", id: 202, inspected: false);
        var dupCat = ambiguousAfterInspectedFixtures.Category("Exam");
        ambiguousAfterInspectedFixtures.Question(
            dupCat,
            name: "s1q1",
            idNumber: quiz.QuestionSets[0].Questions[0].IdNumber.Value.Value);
        var ambiguousSnapshot = ambiguousAfterInspectedFixtures.Snapshot();
        var dupRequest = Fixtures.Request(quiz, questionBankName: "Dup Bank");
        Assert.Throws<ArgumentException>(() => ApplyPlanner.Plan(dupRequest, ambiguousSnapshot));
    }
}
