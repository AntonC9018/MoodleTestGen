namespace MoodleTestGen.Moodle.Tests;

/// <summary>One Moodle Quiz per student group, planned from a fake preflight snapshot.</summary>
public sealed class QuizTargetTests
{
    private static readonly MoodleWallClockTime Morning =
        new(new DateTime(year: 2030, month: 1, day: 15, hour: 8, minute: 30, second: 0));

    private static readonly MoodleWallClockTime Noon =
        new(new DateTime(year: 2030, month: 1, day: 15, hour: 12, minute: 0, second: 0));

    private static readonly MoodleWallClockTime Evening =
        new(new DateTime(year: 2030, month: 1, day: 15, hour: 18, minute: 0, second: 0));

    [Fact]
    public void WithoutTargetsPlansOneQuizForTheWholeCourse()
    {
        var quiz = Fixtures.CreateQuiz();

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz), new Fixtures().Snapshot());

        Assert.True(plan.IsReady);
        var planned = Assert.Single(plan.Quizzes);
        Assert.Equal(expected: "Exam", actual: planned.Title);
        Assert.Null(planned.Group);
    }

    [Fact]
    public void TargetsUseDefaultTitlesAndFallBackToTheSharedSettings()
    {
        var quiz = Fixtures.CreateQuiz();
        var settings = new MoodleQuizSettings
        {
            OpenTime = Morning,
            CloseTime = Evening,
        };
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("IA") with
            {
                OpenTime = Noon,
            },
            MoodleQuizTarget.ForGroup("IB") with
            {
                Title = "Second Sitting",
                CloseTime = Noon,
            },
        };
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        moodle.Group(name: "IB");
        var request = Fixtures.Request(quiz, settings: settings, targets: targets);

        var plan = ApplyPlanner.Plan(request, moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: 2, actual: plan.Quizzes.Count);
        Assert.Equal(expected: "Exam IA", actual: plan.Quizzes[0].Title);
        Assert.Equal(expected: "Second Sitting", actual: plan.Quizzes[1].Title);
        Assert.Equal(expected: Noon, actual: plan.Quizzes[0].Settings.OpenTime.ValueOrThrow);
        Assert.Equal(expected: Evening, actual: plan.Quizzes[0].Settings.CloseTime.ValueOrThrow);
        Assert.Equal(expected: Morning, actual: plan.Quizzes[1].Settings.OpenTime.ValueOrThrow);
        Assert.Equal(expected: Noon, actual: plan.Quizzes[1].Settings.CloseTime.ValueOrThrow);
    }

    [Fact]
    public void ExistingGroupMatchesIgnoringCaseAndWhitespace()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        var groupId = moodle.Group(name: "  ia   (ro) ");
        var targets = new[] { MoodleQuizTarget.ForGroup("IA (ro)") };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.True(plan.IsReady);
        var planned = Assert.Single(plan.Quizzes);
        Assert.Equal(expected: PlannedGroupSource.ExistingGroup, actual: planned.Group!.Source);
        Assert.Equal(expected: groupId, actual: planned.Group!.Group.Id);
    }

    [Fact]
    public void ExistingGroupWithoutMembersBlocksThePlan()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA", memberCount: 0);
        var targets = new[] { MoodleQuizTarget.ForGroup("IA") };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.EmptyGroup, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "has no members", actualString: blocker.Message);
        var planned = Assert.Single(plan.Quizzes);
        Assert.Equal(expected: PlannedGroupSource.Unresolved, actual: planned.Group!.Source);
    }

    [Fact]
    public void TwoExistingGroupsWithTheSameNameAreAmbiguous()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        moodle.Group(name: "IA");
        var targets = new[] { MoodleQuizTarget.ForGroup("IA") };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.AmbiguousGroup, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "2 groups named 'IA'", actualString: blocker.Message);
    }

    [Fact]
    public void CohortMatchesByNameOrIdNumber()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        var byName = moodle.Cohort(name: "IA (ro)", idNumber: "cohort-ia");
        var byIdNumber = moodle.Cohort(name: "Some Cohort", idNumber: "IB");
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("ia (ro)"),
            MoodleQuizTarget.ForGroup("ib"),
        };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: 2, actual: plan.Quizzes.Count);
        Assert.Equal(expected: PlannedGroupSource.Cohort, actual: plan.Quizzes[0].Group!.Source);
        Assert.Equal(expected: byName, actual: plan.Quizzes[0].Group!.Cohort.Id);
        Assert.Equal(expected: PlannedGroupSource.Cohort, actual: plan.Quizzes[1].Group!.Source);
        Assert.Equal(expected: byIdNumber, actual: plan.Quizzes[1].Group!.Cohort.Id);
    }

    [Fact]
    public void TwoCohortsMatchingTheSameNameAreAmbiguous()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Cohort(name: "IA", idNumber: "first");
        moodle.Cohort(name: "Other", idNumber: "IA");
        var targets = new[] { MoodleQuizTarget.ForGroup("IA") };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.AmbiguousGroup, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "Multiple cohorts match 'IA'", actualString: blocker.Message);
    }

    [Fact]
    public void MissingGroupAndCohortIsNotFound()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Cohort(name: "Other");
        var targets = new[] { MoodleQuizTarget.ForGroup("IA") };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.GroupNotFound, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "no visible cohort", actualString: blocker.Message);
    }

    [Fact]
    public void CohortWithoutEnrolledMembersNeedsEnrolStudentsAndAnEnrolmentMethod()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Cohort(name: "IA", hasEnrolledMembers: false);
        var targets = new[] { MoodleQuizTarget.ForGroup("IA") };

        var withoutEnrolment = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());
        Assert.False(withoutEnrolment.IsReady);
        var emptyBlocker = Assert.Single(withoutEnrolment.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.EmptyGroup, actual: emptyBlocker.Kind);

        var request = Fixtures.Request(quiz, targets: targets, enrolStudents: true);
        var unavailable = ApplyPlanner.Plan(request, moodle.Snapshot());
        Assert.False(unavailable.IsReady);
        var enrolmentBlocker = Assert.Single(unavailable.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.EnrolmentUnavailable, actual: enrolmentBlocker.Kind);

        moodle.EnableManualEnrolment();
        var ready = ApplyPlanner.Plan(request, moodle.Snapshot());
        Assert.True(ready.IsReady);
        var planned = Assert.Single(ready.Quizzes);
        Assert.Equal(expected: PlannedGroupSource.Cohort, actual: planned.Group!.Source);
    }

    [Fact]
    public void CohortWithEnrolledMembersNeedsNoEnrolmentMethod()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Cohort(name: "IA");
        var targets = new[] { MoodleQuizTarget.ForGroup("IA") };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.True(plan.IsReady);
        var planned = Assert.Single(plan.Quizzes);
        Assert.Equal(expected: PlannedGroupSource.Cohort, actual: planned.Group!.Source);
    }

    [Fact]
    public void MissingGroupUsedByTwoTargetsReportsOneBlocker()
    {
        var quiz = Fixtures.CreateQuiz();
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("Missing") with
            {
                Title = "First",
            },
            MoodleQuizTarget.ForGroup("Missing") with
            {
                Title = "Second",
            },
        };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), new Fixtures().Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.GroupNotFound, actual: blocker.Kind);
    }

    [Fact]
    public void HiddenUntilOpenRequiresAnOpenTime()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        var settings = new MoodleQuizSettings
        {
            Visibility = QuizVisibility.HiddenUntilOpen,
        };
        var targets = new[] { MoodleQuizTarget.ForGroup("IA") };

        var blocked = ApplyPlanner.Plan(
            Fixtures.Request(quiz, settings: settings, targets: targets),
            moodle.Snapshot());

        Assert.False(blocked.IsReady);
        var blocker = Assert.Single(blocked.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.InvalidSettings, actual: blocker.Kind);
        Assert.Contains(
            expectedSubstring: "hidden until it opens, but has no open time",
            actualString: blocker.Message);

        var timedTargets = new[]
        {
            MoodleQuizTarget.ForGroup("IA") with
            {
                OpenTime = Morning,
            },
        };
        var ready = ApplyPlanner.Plan(
            Fixtures.Request(quiz, settings: settings, targets: timedTargets),
            moodle.Snapshot());
        Assert.True(ready.IsReady);
    }

    [Fact]
    public void CloseTimeBeforeOpenTimeIsInvalid()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("IA") with
            {
                OpenTime = Noon,
                CloseTime = Morning,
            },
        };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.InvalidSettings, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "must be after its open time", actualString: blocker.Message);
    }

    [Fact]
    public void DuplicateTitlesAreInvalid()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        moodle.Group(name: "IB");
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("IA") with
            {
                Title = "Same Exam",
            },
            MoodleQuizTarget.ForGroup("IB") with
            {
                Title = " same  exam ",
            },
        };

        var plan = ApplyPlanner.Plan(Fixtures.Request(quiz, targets: targets), moodle.Snapshot());

        Assert.False(plan.IsReady);
        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.InvalidSettings, actual: blocker.Kind);
        var expectedMessage = "2 targets have the same quiz title 'Same Exam'";
        Assert.Contains(expectedSubstring: expectedMessage, actualString: blocker.Message);
    }

    [Fact]
    public void TitleLongerThanMoodleAllowsIsInvalid()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        var longestTitle = new string(c: 'a', count: 255);
        var request = Fixtures.Request(quiz) with
        {
            QuizTitle = longestTitle,
        };
        var forGroup = request with
        {
            Targets = [MoodleQuizTarget.ForGroup("IA")],
        };

        var ready = ApplyPlanner.Plan(request, moodle.Snapshot());
        var blocked = ApplyPlanner.Plan(forGroup, moodle.Snapshot());

        Assert.True(ready.IsReady);
        var blocker = Assert.Single(blocked.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.InvalidSettings, actual: blocker.Kind);
        Assert.Contains(expectedSubstring: "longer than 255 characters", actualString: blocker.Message);
    }

    [Fact]
    public void ExistingQuizRenamesOnlyTheTargetWhoseTitleExists()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        moodle.Group(name: "IB");
        moodle.Quiz(title: "Exam IA");
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("IA"),
            MoodleQuizTarget.ForGroup("IB"),
        };
        var policy = Fixtures.Policy(quiz: ConflictResolution.CreateNew);

        var request = Fixtures.Request(quiz, policy: policy, targets: targets);
        var plan = ApplyPlanner.Plan(request, moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: "Exam IA (2)", actual: plan.Quizzes[0].Title);
        Assert.Equal(expected: "Exam IB", actual: plan.Quizzes[1].Title);
        var conflict = Assert.Single(plan.Conflicts);
        Assert.Equal(expected: ConflictKind.ExistingQuiz, actual: conflict.Kind);
    }

    [Fact]
    public void FreshTitleAvoidsTheTitlesOfOtherTargets()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        moodle.Group(name: "IB");
        moodle.Quiz(title: "Exam IA");
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("IA"),
            MoodleQuizTarget.ForGroup("IB") with
            {
                Title = "Exam IA (2)",
            },
        };
        var policy = Fixtures.Policy(quiz: ConflictResolution.CreateNew);

        var request = Fixtures.Request(quiz, policy: policy, targets: targets);
        var plan = ApplyPlanner.Plan(request, moodle.Snapshot());

        Assert.True(plan.IsReady);
        Assert.Equal(expected: "Exam IA (3)", actual: plan.Quizzes[0].Title);
        Assert.Equal(expected: "Exam IA (2)", actual: plan.Quizzes[1].Title);
    }

    [Fact]
    public void FindCrossLanguageCollisionsReportsEqualTargetTitles()
    {
        var quiz = Fixtures.CreateQuiz(languages: [Language.En, Language.Ro]);
        var moodle = new Fixtures();
        moodle.Group(name: "IA");
        var snapshot = moodle.Snapshot();
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("IA") with
            {
                Title = "Shared Group Quiz",
            },
        };
        var plans = new List<ApplyPlan>();
        foreach (var language in quiz.Languages)
        {
            var request = Fixtures.Request(quiz, targets: targets) with
            {
                Language = language,
            };
            plans.Add(ApplyPlanner.Plan(request, snapshot));
        }

        var collisions = ApplyPlanner.FindCrossLanguageCollisions(plans);

        var collision = Assert.Single(collisions);
        Assert.Contains(expectedSubstring: "Shared Group Quiz", actualString: collision);
        Assert.Contains(expectedSubstring: "'en'", actualString: collision);
        Assert.Contains(expectedSubstring: "'ro'", actualString: collision);
    }

    [Fact]
    public void ReportMentionsGroupSourceEnrolmentAndVisibility()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Group(name: "IA", memberCount: 3);
        moodle.Cohort(name: "IB");
        moodle.EnableManualEnrolment();
        var settings = new MoodleQuizSettings
        {
            Visibility = QuizVisibility.HiddenUntilOpen,
        };
        var targets = new[]
        {
            MoodleQuizTarget.ForGroup("IA") with
            {
                OpenTime = Morning,
            },
            MoodleQuizTarget.ForGroup("IB") with
            {
                OpenTime = Morning,
            },
        };
        var request = Fixtures.Request(
            quiz,
            settings: settings,
            targets: targets,
            enrolStudents: true);

        var plan = ApplyPlanner.Plan(request, moodle.Snapshot());

        Assert.True(plan.IsReady);
        var report = ApplyPlanReport.Render(plan);
        Assert.Contains(
            expectedSubstring: "existing group, 3 members, used as it is",
            actualString: report);
        Assert.Contains(expectedSubstring: "create from cohort 'IB'", actualString: report);
        Assert.Contains(
            expectedSubstring: "those who are not in the course yet will be enrolled",
            actualString: report);
        Assert.Contains(expectedSubstring: "hidden until it opens", actualString: report);
    }

    [Fact]
    public void MoodleGroupNameTrimsAndCollapsesWhitespace()
    {
        var name = new MoodleGroupName("  IA   (ro)\n");

        Assert.Equal(expected: "IA (ro)", actual: name.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("A#")]
    [InlineData("A@")]
    [InlineData("<b>")]
    public void MoodleGroupNameRejectsUnsupportedNames(string value)
    {
        Assert.False(MoodleGroupName.IsValid(value));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleGroupName(value));
    }

    [Fact]
    public void MoodleGroupNameRejectsNamesOverTheColumnLength()
    {
        var longest = new string(c: 'a', count: MoodleGroupName.MaxLength);
        var tooLong = new string(c: 'a', count: 255);
        var longestName = new MoodleGroupName(longest);
        var longestLength = longestName.Value.Length;

        Assert.Equal(expected: MoodleGroupName.MaxLength, actual: longestLength);
        Assert.False(MoodleGroupName.IsValid(tooLong));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleGroupName(tooLong));
    }
}
