using System.Globalization;
using MoodleTestGen.Moodle.Browser;

namespace MoodleTestGen.Moodle.IntegrationTests;

/// <summary>
/// Applies one Quiz to several student groups, and checks what the students themselves see. Every
/// test creates its own cohorts, so the tests can run repeatedly against the same site.
/// </summary>
public sealed class StudentGroupTests
{
    private const int StudentsPerCohort = 2;

    [MoodleDockerFact]
    public async Task EachGroupGetsItsOwnQuizFromTheSameQuestions()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var firstCohort = await CreateCohortAsync(applier.Session);
        var secondCohort = await CreateCohortAsync(applier.Session);
        var request = Request() with
        {
            Targets = [MoodleQuizTarget.ForGroup(firstCohort), MoodleQuizTarget.ForGroup(secondCohort)],
        };

        var withoutEnrolment = await applier.PlanAsync(request);
        Assert.Equal(
            expected: [ApplyBlockerKind.EmptyGroup, ApplyBlockerKind.EmptyGroup],
            actual: withoutEnrolment.Blockers.Select(blocker => blocker.Kind));

        var plan = await applier.PlanAsync(request with
        {
            EnrolStudents = true,
        });
        Assert.True(plan.IsReady, ApplyPlanReport.Render(plan));
        var result = await applier.ApplyAsync(plan);

        Assert.Equal(expected: 1, actual: result.ImportedQuestions);
        Assert.Equal(
            expected: [$"{request.QuizTitle} {firstCohort}", $"{request.QuizTitle} {secondCohort}"],
            actual: result.Quizzes.Select(quiz => quiz.Title));
        Assert.All(result.Quizzes, quiz => Assert.Equal(expected: 1, actual: quiz.Slots));
        Assert.All(
            result.Quizzes,
            quiz => Assert.Equal(expected: StudentsPerCohort, actual: quiz.Group!.MemberCount));

        var firstQuiz = result.Quizzes[0];
        var secondQuiz = result.Quizzes[1];
        var seenByFirst = await QuizzesSeenByStudentAsync(firstCohort, result.Quizzes);
        Assert.Equal(expected: [firstQuiz.Id], actual: seenByFirst);
        var seenBySecond = await QuizzesSeenByStudentAsync(secondCohort, result.Quizzes);
        Assert.Equal(expected: [secondQuiz.Id], actual: seenBySecond);

        var rerun = await applier.PlanAsync(Request() with
        {
            Targets = [MoodleQuizTarget.ForGroup(firstCohort)],
        });
        Assert.True(rerun.IsReady, ApplyPlanReport.Render(rerun));
        var reusedGroup = Assert.Single(rerun.Quizzes).Group!;
        Assert.Equal(expected: PlannedGroupSource.ExistingGroup, actual: reusedGroup.Source);
        Assert.Equal(expected: firstQuiz.Group!.Id, actual: reusedGroup.Group.Id);
    }

    [MoodleDockerFact]
    public async Task QuizHiddenUntilItOpensAppearsByItself()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var cohort = await CreateCohortAsync(applier.Session);
        var past = new DateTime(year: 2020, month: 1, day: 15, hour: 8, minute: 30, second: 0);
        var future = new DateTime(year: 2035, month: 7, day: 15, hour: 8, minute: 30, second: 0);
        var opened = MoodleQuizTarget.ForGroup(cohort) with
        {
            Title = $"{cohort} opened",
            OpenTime = new MoodleWallClockTime(past),
        };
        var upcoming = MoodleQuizTarget.ForGroup(cohort) with
        {
            Title = $"{cohort} upcoming",
            OpenTime = new MoodleWallClockTime(future),
        };
        var request = Request() with
        {
            Targets = [opened, upcoming],
            EnrolStudents = true,
            Settings = new MoodleQuizSettings
            {
                Visibility = QuizVisibility.HiddenUntilOpen,
            },
        };

        var plan = await applier.PlanAsync(request);
        Assert.True(plan.IsReady, ApplyPlanReport.Render(plan));
        var result = await applier.ApplyAsync(plan);

        var seen = await QuizzesSeenByStudentAsync(cohort, result.Quizzes);
        Assert.Equal(expected: [result.Quizzes[0].Id], actual: seen);
        await AssertRestrictedUntilAsync(applier.Session, result.Quizzes[1].Id, future);
    }

    [MoodleDockerFact]
    public async Task HiddenQuizStaysHidden()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var cohort = await CreateCohortAsync(applier.Session);
        var request = Request() with
        {
            Targets = [MoodleQuizTarget.ForGroup(cohort)],
            EnrolStudents = true,
            Settings = new MoodleQuizSettings
            {
                Visibility = QuizVisibility.Hidden,
            },
        };

        var plan = await applier.PlanAsync(request);
        Assert.True(plan.IsReady, ApplyPlanReport.Render(plan));
        var result = await applier.ApplyAsync(plan);

        var seen = await QuizzesSeenByStudentAsync(cohort, result.Quizzes);
        Assert.Empty(seen);
    }

    [MoodleDockerFact]
    public async Task UnknownGroupBlocksThePlan()
    {
        using var directory = new TestDirectory();
        await using var applier = await MoodleQuizApplier.ConnectAsync(MoodleDockerEnvironment.Options(directory));
        var request = Request() with
        {
            Targets = [MoodleQuizTarget.ForGroup(UniqueName())],
        };

        var plan = await applier.PlanAsync(request);

        var blocker = Assert.Single(plan.Blockers);
        Assert.Equal(expected: ApplyBlockerKind.GroupNotFound, actual: blocker.Kind);
    }

    /// <summary>Runs build/moodle-docker/create-cohort.php as the signed-in admin.</summary>
    private static async Task<string> CreateCohortAsync(MoodleBrowserSession session)
    {
        var name = UniqueName();
        var ajax = new MoodleAjax(session);
        KeyValuePair<string, string>[] fields =
        [
            new(key: "name", value: name),
            MoodleAjax.Field("students", StudentsPerCohort),
            new(key: "password", value: MoodleDockerEnvironment.Password),
        ];
        var response = await ajax.PostAsync(
            path: "moodletestgen-create-cohort.php",
            fields: fields,
            cancellationToken: CancellationToken.None);
        var isCohortId = int.TryParse(response, CultureInfo.InvariantCulture, out _);
        Assert.True(isCohortId, response);
        return name;
    }

    /// <summary>Signs in as the first student of the cohort and opens the course page.</summary>
    private static async Task<IReadOnlyList<MoodleCourseModuleId>> QuizzesSeenByStudentAsync(
        string cohort,
        IReadOnlyList<CreatedMoodleQuiz> quizzes)
    {
        using var directory = new TestDirectory();
        var options = MoodleDockerEnvironment.Options(directory, username: $"{cohort}-1");
        await using var student = await MoodleQuizApplier.ConnectAsync(options);
        await student.Session.GotoPagePrefixAsync(
            relativeUrl: MoodleUrls.CourseView(MoodleDockerEnvironment.CourseId),
            expectedPageIdPrefix: MoodleSelectors.PageIds.CourseViewPrefix);
        var seen = new List<MoodleCourseModuleId>();
        foreach (var quiz in quizzes)
        {
            var activity = student.Session.Page.Locator($"#region-main #module-{quiz.Id.Value}");
            if (await activity.CountAsync() > 0)
            {
                seen.Add(quiz.Id);
            }
        }
        return seen;
    }

    /// <summary>Reads the restriction back through Moodle's own editor, in the user's timezone.</summary>
    private static async Task AssertRestrictedUntilAsync(
        MoodleBrowserSession session,
        MoodleCourseModuleId quiz,
        DateTime expected)
    {
        await session.GotoAsync(
            relativeUrl: MoodleUrls.EditQuiz(quiz),
            expectedPageId: MoodleSelectors.PageIds.QuizForm);
        async Task<int> PartAsync(string part)
        {
            var select = session.Page.Locator($".availability_date select[name=\"x[{part}]\"]");
            var value = await select.EvaluateAsync<string>("select => select.value");
            return int.Parse(value, CultureInfo.InvariantCulture);
        }

        Assert.Equal(expected: expected.Year, actual: await PartAsync("year"));
        Assert.Equal(expected: expected.Month, actual: await PartAsync("month"));
        Assert.Equal(expected: expected.Day, actual: await PartAsync("day"));
        Assert.Equal(expected: expected.Hour, actual: await PartAsync("hour"));
        Assert.Equal(expected: expected.Minute, actual: await PartAsync("minute"));
    }

    /// <summary>Also usable as the prefix of a Moodle username.</summary>
    private static string UniqueName()
    {
        var id = Guid.NewGuid();
        var name = $"it-{id:N}";
        return name[..15];
    }

    private static MoodleApplyRequest Request()
    {
        static void Configure(MultiChoiceBuilder question)
        {
            question.Name("q1");
            question.Question(text => text.Text("What is 2 + 2?"));
            question.Answer(answer => answer.Text("4").Correct());
            question.Answer(answer => answer.Text("5").Wrong());
        }

        var name = UniqueName();
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath(name);
        });
        builder.QuestionSet("Set", questions => questions.MultiChoice(Configure));
        var quiz = builder.Build(name);
        return new MoodleApplyRequest
        {
            Quiz = quiz,
            Language = Language.En,
            CourseId = MoodleDockerEnvironment.CourseId,
            QuizTitle = name,
        };
    }
}
