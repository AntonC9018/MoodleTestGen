using System.Diagnostics;
using System.Globalization;
using MoodleTestGen.Moodle.Browser;
using MoodleTestGen.Moodle.Browser.Pages;

namespace MoodleTestGen.Moodle;

/// <summary>What <see cref="MoodleQuizApplier.ApplyAsync"/> created.</summary>
public sealed record MoodleApplyResult(
    MoodleCourseModuleId QuizId,
    Uri QuizUrl,
    string QuizTitle,
    int ImportedQuestions,
    int ReusedQuestions,
    int QuizSlots);

/// <summary>
/// Applies a Quiz to a live Moodle course through the browser: <see cref="PlanAsync"/> only reads
/// (preflight), <see cref="ApplyAsync"/> imports questions and creates a new Moodle Quiz. Any failure
/// stops immediately with a <see cref="MoodleApplyException"/> and a diagnostics bundle.
/// </summary>
public sealed class MoodleQuizApplier : IAsyncDisposable
{
    private readonly MoodleBrowserSession _session;
    private bool _moodleMayBeChanged;

    private MoodleQuizApplier(MoodleBrowserSession session)
    {
        _session = session;
    }

    /// <summary>For integration tests that inspect Moodle after an apply.</summary>
    internal MoodleBrowserSession Session => _session;

    /// <summary>Starts the browser and signs in (stored session, password, or interactive sign-in).</summary>
    public static async Task<MoodleQuizApplier> ConnectAsync(MoodleConnectionOptions options)
    {
        // The applier owns the session from here on and disposes it, also when sign-in fails.
#pragma warning disable CA2000
        var session = await OpenSessionAsync(options);
#pragma warning restore CA2000
        var applier = new MoodleQuizApplier(session);
        try
        {
            var login = new LoginPage(session);
            await applier.RunStepAsync(MoodleApplyStep.Connect, login.EnsureSignedInAsync);
            await session.StartTracingAsync();
            return applier;
        }
        catch
        {
            await applier.DisposeAsync();
            throw;
        }
    }

    /// <summary>Starts the browser; no page exists yet to capture diagnostics from.</summary>
    private static async Task<MoodleBrowserSession> OpenSessionAsync(MoodleConnectionOptions options)
    {
        try
        {
            return await MoodleBrowserSession.OpenAsync(options);
        }
        catch (Exception exception)
        {
            IReadOnlyList<string> extraSecrets = options.Password.Length > 0 ? [options.Password] : [];
            throw new MoodleApplyException(
                step: MoodleApplyStep.Connect,
                moodleMayBeChanged: false,
                diagnosticsDirectory: "",
                innerException: exception,
                extraSecrets: extraSecrets);
        }
    }

    /// <summary>Reads the course without changing it and plans the apply. This is all <c>--dry-run</c> does.</summary>
    public async Task<ApplyPlan> PlanAsync(MoodleApplyRequest request)
    {
        var snapshot = await ReadSnapshotAsync(request);
        return ApplyPlanner.Plan(request, snapshot);
    }

    public async Task<MoodleApplyResult> ApplyAsync(ApplyPlan plan)
    {
        Debug.Assert(plan.IsReady, "Only a plan without blockers can be applied.");
        var request = plan.Request;
        var resolved = await ImportAndResolveAsync(plan);
        var quizId = await RunStepAsync(
            MoodleApplyStep.CreateQuiz,
            () => new QuizSettingsPage(_session).CreateAsync(
                course: request.CourseId,
                section: request.Section,
                title: plan.QuizTitle,
                settings: request.Settings));
        await RunStepAsync(MoodleApplyStep.AddQuestions, () => AddQuestionsAsync(plan, quizId, resolved));
        await RunStepAsync(MoodleApplyStep.ConfigureQuiz, () => ConfigureAsync(request.Settings, quizId));
        var slots = await RunStepAsync(MoodleApplyStep.VerifyQuiz, () => VerifyQuizAsync(plan, quizId));
        await _session.SaveStorageStateAsync();
        var quizPath = string.Create(CultureInfo.InvariantCulture, $"mod/quiz/view.php?id={quizId.Value}");
        var quizUrl = new Uri(_session.Options.BaseUrl, quizPath);
        return new MoodleApplyResult(
            QuizId: quizId,
            QuizUrl: quizUrl,
            QuizTitle: plan.QuizTitle,
            ImportedQuestions: plan.ImportCount,
            ReusedQuestions: plan.ReuseCount,
            QuizSlots: slots);
    }

    private async Task<ResolvedIds> ImportAndResolveAsync(ApplyPlan plan)
    {
        if (plan.ImportCount == 0)
        {
            return ResolvedIds.FromSnapshot(plan);
        }
        await RunStepAsync(MoodleApplyStep.ImportQuestions, () => ImportAsync(plan));
        return await RunStepAsync(MoodleApplyStep.VerifyImport, () => VerifyImportAsync(plan));
    }

    private async Task<PreflightSnapshot> ReadSnapshotAsync(MoodleApplyRequest request)
    {
        var categoryPage = new QuestionCategoryPage(_session);
        var categories = await RunStepAsync(
            MoodleApplyStep.ReadCategories,
            () => categoryPage.ReadAsync(request.CourseId));
        var targets = ApplyPlanner.Targets(request);
        var questions = await RunStepAsync(
            MoodleApplyStep.ReadQuestions,
            () => ReadTargetQuestionsAsync(categories, targets));
        var quizzes = await RunStepAsync(
            MoodleApplyStep.ReadQuizzes,
            () => ReadQuizzesAsync(request.CourseId, targets.QuizTitle));
        return new PreflightSnapshot(
            Course: categories.Course,
            Categories: categories.Categories,
            Questions: questions,
            Quizzes: quizzes);
    }

    /// <summary>Only categories that the apply targets are read; questions elsewhere cannot conflict.</summary>
    private async Task<IReadOnlyList<ExistingQuestion>> ReadTargetQuestionsAsync(
        CourseCategories categories,
        ApplyTargets targets)
    {
        var bank = new QuestionBankPage(_session);
        var result = new List<ExistingQuestion>();
        foreach (var category in categories.Categories.Where(category => targets.Contains(category.Path)))
        {
            var questions = await bank.ReadAsync(categories.Course.Id, category.Ref);
            result.AddRange(questions);
        }
        return result;
    }

    /// <summary>Lists every quiz, and checks whether the ones with the planned title are locked.</summary>
    private async Task<IReadOnlyList<ExistingQuiz>> ReadQuizzesAsync(MoodleCourseId course, string title)
    {
        var listed = await new QuizIndexPage(_session).ReadAsync(course);
        var editPage = new QuizEditPage(_session);
        var result = new List<ExistingQuiz>();
        foreach (var (id, quizTitle) in listed)
        {
            var editability = QuizEditability.NotInspected;
            if (ApplyPlanner.TitlesEqual(first: quizTitle, second: title))
            {
                var locked = await editPage.IsLockedByAttemptsAsync(id);
                editability = locked ? QuizEditability.LockedByAttempts : QuizEditability.Editable;
            }
            result.Add(new ExistingQuiz(Id: id, Title: quizTitle, Editability: editability));
        }
        return result;
    }

    private async Task ImportAsync(ApplyPlan plan)
    {
        var language = plan.Request.Language;
        var xml = plan.CreateImportQuiz().ToMoodleXml(language);
        var directory = Directory.CreateTempSubdirectory("moodletestgen-");
        try
        {
            var path = Path.Combine(directory.FullName, $"moodletestgen-{language}.xml");
            await File.WriteAllTextAsync(path: path, contents: xml);
            await new QuestionImportPage(_session).ImportAsync(plan.Request.CourseId, path);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Re-reads the bank and maps every imported question by idnumber. A missing idnumber means
    /// Moodle created a category elsewhere or stripped a duplicate idnumber.
    /// </summary>
    private async Task<ResolvedIds> VerifyImportAsync(ApplyPlan plan)
    {
        var course = plan.Request.CourseId;
        var categories = await new QuestionCategoryPage(_session).ReadAsync(course);
        var categoryRefs = categories.Categories.ToDictionary(
            keySelector: category => category.Path.Value,
            elementSelector: category => category.Ref,
            comparer: CategoryPaths.Comparer);
        var bank = new QuestionBankPage(_session);
        var importedIds = new Dictionary<string, MoodleQuestionId>(StringComparer.Ordinal);
        var importedCategories = plan.Questions
            .Where(question => question.IsImported)
            .Select(question => question.Category.Value)
            .Distinct(CategoryPaths.Comparer);
        foreach (var path in importedCategories)
        {
            if (!categoryRefs.TryGetValue(path, out var categoryRef))
            {
                throw new MoodleAutomationException(MoodleProblem.ImportIncomplete, detail: path);
            }
            var questions = await bank.ReadAsync(course, categoryRef);
            foreach (var question in questions.Where(question => question.IdNumber.HasValue))
            {
                importedIds[question.IdNumber.Value.Value] = question.Id;
            }
        }
        var questionIds = new List<MoodleQuestionId>();
        foreach (var planned in plan.Questions)
        {
            if (!planned.IsImported)
            {
                questionIds.Add(planned.ExistingQuestion.ValueOrThrow);
                continue;
            }
            var idNumber = planned.Question.IdNumber.Value.Value;
            if (!importedIds.TryGetValue(idNumber, out var id))
            {
                throw new MoodleAutomationException(MoodleProblem.ImportIncomplete, detail: idNumber);
            }
            questionIds.Add(id);
        }
        return new ResolvedIds(Categories: categoryRefs, Questions: questionIds);
    }

    private async Task AddQuestionsAsync(ApplyPlan plan, MoodleCourseModuleId quiz, ResolvedIds resolved)
    {
        var editPage = new QuizEditPage(_session);
        var randomCount = plan.Request.Settings.RandomQuestionsPerCategory;
        foreach (var category in plan.QuestionCategories())
        {
            var categoryRef = resolved.Categories[category.Value];
            if (randomCount.HasValue)
            {
                await editPage.AddRandomAsync(quiz, categoryRef, randomCount.ValueOrThrow);
                continue;
            }
            var questionIds = plan.Questions
                .Select((question, index) => (question.Category, Id: resolved.Questions[index]))
                .Where(question => question.Category == category)
                .Select(question => question.Id)
                .ToArray();
            await editPage.AddFromBankAsync(quiz, categoryRef, questionIds);
        }
    }

    private async Task ConfigureAsync(MoodleQuizSettings settings, MoodleCourseModuleId quiz)
    {
        var editPage = new QuizEditPage(_session);
        if (settings.ShuffleQuestions)
        {
            await editPage.SetShuffleQuestionsAsync(quiz, shuffle: true);
        }
        if (settings.MaximumGrade.HasValue)
        {
            await editPage.SetMaximumGradeAsync(quiz, settings.MaximumGrade.ValueOrThrow);
        }
    }

    private async Task<int> VerifyQuizAsync(ApplyPlan plan, MoodleCourseModuleId quiz)
    {
        var slots = await new QuizEditPage(_session).CountSlotsAsync(quiz);
        var expected = ExpectedSlots(plan);
        if (slots != expected)
        {
            var detail = string.Create(
                CultureInfo.InvariantCulture,
                $"Expected {expected.Total} ({expected.Random} random), found {slots.Total} ({slots.Random} random).");
            throw new MoodleAutomationException(MoodleProblem.SlotCountMismatch, detail: detail);
        }
        return slots.Total;
    }

    internal static QuizSlotCounts ExpectedSlots(ApplyPlan plan)
    {
        var randomCount = plan.Request.Settings.RandomQuestionsPerCategory;
        if (!randomCount.HasValue)
        {
            return new QuizSlotCounts(Total: plan.Questions.Count, Random: 0);
        }
        var randomSlots = plan.QuestionCategories().Count * randomCount.ValueOrThrow.Value;
        return new QuizSlotCounts(Total: randomSlots, Random: randomSlots);
    }

    private async Task RunStepAsync(MoodleApplyStep step, Func<Task> action)
    {
        await RunStepAsync(step, async () =>
        {
            await action();
            return true;
        });
    }

    /// <summary>Runs one step; on failure writes diagnostics and stops without retrying anything.</summary>
    private async Task<T> RunStepAsync<T>(MoodleApplyStep step, Func<Task<T>> action)
    {
        if (MoodleApplySteps.IsMutating(step))
        {
            _moodleMayBeChanged = true;
        }
        try
        {
            return await action();
        }
        catch (Exception exception) when (exception is not MoodleApplyException)
        {
            var diagnostics = await _session.Diagnostics.WriteBundleAsync(_session, step, exception);
            throw new MoodleApplyException(
                step: step,
                moodleMayBeChanged: _moodleMayBeChanged,
                diagnosticsDirectory: diagnostics,
                innerException: exception,
                extraSecrets: _session.ExtraSecrets);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _session.StopTracingAsync(path: "");
        await _session.DisposeAsync();
    }

    /// <summary>Moodle ids for the plan: categories by path, and one question id per planned question.</summary>
    private sealed record ResolvedIds(
        IReadOnlyDictionary<string, MoodleCategoryRef> Categories,
        IReadOnlyList<MoodleQuestionId> Questions)
    {
        /// <summary>Without an import, every planned question and category already exists.</summary>
        public static ResolvedIds FromSnapshot(ApplyPlan plan)
        {
            Debug.Assert(plan.ImportCount == 0, "Imported questions get their ids from VerifyImport.");
            var categories = plan.Snapshot.Categories.ToDictionary(
                keySelector: category => category.Path.Value,
                elementSelector: category => category.Ref,
                comparer: CategoryPaths.Comparer);
            var questions = plan.Questions
                .Select(question => question.ExistingQuestion.ValueOrThrow)
                .ToArray();
            return new ResolvedIds(Categories: categories, Questions: questions);
        }
    }
}
