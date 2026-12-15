using System.Diagnostics;
using System.Globalization;
using MoodleTestGen.Moodle.Browser;
using MoodleTestGen.Moodle.Browser.Pages;

namespace MoodleTestGen.Moodle;

/// <summary>What <see cref="MoodleQuizApplier.ApplyAsync"/> created.</summary>
/// <param name="Quizzes">One Moodle Quiz for each <see cref="ApplyPlan.Quizzes"/> entry, in order.</param>
public sealed record MoodleApplyResult(
    int ImportedQuestions,
    int ReusedQuestions,
    IReadOnlyList<CreatedMoodleQuiz> Quizzes);

/// <param name="Group">The only students that see the quiz; null for the whole course.</param>
public sealed record CreatedMoodleQuiz(
    MoodleCourseModuleId Id,
    Uri Url,
    string Title,
    int Slots,
    ExistingGroup? Group);

/// <summary>
/// Applies a Quiz to a live Moodle course through the browser: <see cref="PlanAsync"/> only reads
/// (preflight), <see cref="ApplyAsync"/> imports questions and creates new Moodle Quizzes. Any failure
/// stops immediately with a <see cref="MoodleApplyException"/> and a diagnostics bundle.
/// </summary>
public sealed class MoodleQuizApplier : IAsyncDisposable
{
    internal readonly record struct CreatedBankKey(MoodleCourseId CourseId, QuestionBankNameKey Name);

    internal readonly record struct SiteBankKey(
        string Authority,
        string Path,
        MoodleCourseId CourseId,
        QuestionBankNameKey Name)
    {
        public static SiteBankKey From(Uri baseUrl, MoodleCourseId courseId, string name)
        {
            var authority = baseUrl.GetLeftPart(UriPartial.Authority)
                .ToLowerInvariant();
            var path = baseUrl.AbsolutePath.TrimEnd('/');
            var bankNameKey = QuestionBankNameKey.From(name);
            return new SiteBankKey(
                Authority: authority,
                Path: path,
                CourseId: courseId,
                Name: bankNameKey);
        }
    }

    private sealed class BankCreationLockEntry
    {
        public SemaphoreSlim Gate { get; } = new(initialCount: 1, maxCount: 1);
        public int RefCount;
    }

    private sealed class BankCreationLockReleaser(SiteBankKey key, BankCreationLockEntry entry) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            entry.Gate.Release();
            ReleaseBankCreationLockEntry(key, entry);
        }
    }

    private static readonly Lock BankCreationLocksGuard = new();
    private static readonly Dictionary<SiteBankKey, BankCreationLockEntry> BankCreationLocks = new();

    private readonly record struct ResolvedQuestionBank(QuestionBankLocation Location, bool Created);

    private readonly MoodleBrowserSession _session;
    private readonly SemaphoreSlim _operationGate = new(initialCount: 1, maxCount: 1);
    private readonly Dictionary<CreatedBankKey, QuestionBankLocation> _createdBanks = new();
    private bool _moodleMayBeChanged;
    private bool _disposed;

    private MoodleQuizApplier(MoodleBrowserSession session)
    {
        _session = session;
    }

    /// <summary>For integration tests that inspect Moodle after an apply.</summary>
    internal MoodleBrowserSession Session => _session;

    /// <summary>Starts the browser and signs in (stored session, password, or interactive sign-in).</summary>
    public static async Task<MoodleQuizApplier> ConnectAsync(
        MoodleConnectionOptions options,
        CancellationToken cancellationToken = default)
    {
        // The applier owns the session from here on and disposes it, also when sign-in fails.
#pragma warning disable CA2000
        var session = await OpenSessionAsync(options, cancellationToken);
#pragma warning restore CA2000
        var applier = new MoodleQuizApplier(session);
        try
        {
            var login = new LoginPage(session);
            await applier.RunStepAsync(
                MoodleApplyStep.Connect,
                () => login.EnsureSignedInAsync(cancellationToken),
                cancellationToken);
            await applier.RunStepAsync(MoodleApplyStep.Connect, session.StartTracingAsync, cancellationToken);
            return applier;
        }
        catch
        {
            await applier.DisposeAsync();
            throw;
        }
    }

    /// <summary>Starts the browser; no page exists yet to capture diagnostics from.</summary>
    private static async Task<MoodleBrowserSession> OpenSessionAsync(
        MoodleConnectionOptions options,
        CancellationToken cancellationToken)
    {
        try
        {
            return await MoodleBrowserSession.OpenAsync(options, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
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
    public Task<ApplyPlan> PlanAsync(
        MoodleApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunExclusiveAsync(
            gate: _operationGate,
            operation: async () =>
            {
                var snapshot = await ReadSnapshotAsync(request, cancellationToken);
                return ApplyPlanner.Plan(request, snapshot);
            });
    }

    public Task<MoodleApplyResult> ApplyAsync(
        ApplyPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return RunExclusiveAsync(
            gate: _operationGate,
            operation: () => ApplyCoreAsync(plan, cancellationToken));
    }

    private async Task<MoodleApplyResult> ApplyCoreAsync(
        ApplyPlan plan,
        CancellationToken cancellationToken)
    {
        ValidateAndClaimPlanForApply(plan, cancellationToken);
        var request = plan.Request;
        Debug.Assert(plan.Section.HasValue, "A ready ApplyPlan must have a resolved course section.");
        var plannedSection = plan.Section.ValueOrThrow;
        if (plannedSection.Id.HasValue)
        {
            await VerifyPlannedSectionLiveAsync(request.CourseId, plannedSection, cancellationToken);
        }
        var groups = await EnsureGroupsAsync(plan, cancellationToken);
        var resolvedBank = await ResolveOrCreateQuestionBankAsync(plan, cancellationToken);
        var resolved = await ImportAndResolveAsync(plan, resolvedBank.Location, cancellationToken);
        if (plannedSection.Id.HasValue && (plan.ImportCount > 0 || resolvedBank.Created))
        {
            await VerifyPlannedSectionLiveAsync(request.CourseId, plannedSection, cancellationToken);
        }
        var builtQuizzes = new List<BuiltQuiz>();
        for (var index = 0; index < plan.Quizzes.Count; index++)
        {
            var built = await BuildQuizAsync(
                plan: plan,
                quiz: plan.Quizzes[index],
                group: groups[index],
                bankLocation: resolvedBank.Location,
                resolved: resolved,
                cancellationToken: cancellationToken);
            builtQuizzes.Add(built);
        }
        // A quiz that cannot be completed must not leave the quizzes of the other groups visible.
        foreach (var built in builtQuizzes)
        {
            await PublishQuizAsync(built.Form, cancellationToken);
        }
        await RunStepAsync(
            MoodleApplyStep.VerifyQuiz,
            () => _session.SaveStorageStateAsync(cancellationToken),
            cancellationToken);
        return new MoodleApplyResult(
            ImportedQuestions: plan.ImportCount,
            ReusedQuestions: plan.ReuseCount,
            Quizzes: builtQuizzes
                .Select(built => built.Quiz)
                .ToArray());
    }

    private readonly record struct BuiltQuiz(CreatedMoodleQuiz Quiz, CreatedQuiz Form);

    private async Task PublishQuizAsync(CreatedQuiz quiz, CancellationToken cancellationToken)
    {
        if (!quiz.NeedsPublishing)
        {
            return;
        }
        await RunStepAsync(
            MoodleApplyStep.PublishQuiz,
            () => new QuizSettingsPage(_session).SetVisibilityAsync(quiz.Id, quiz.VisibilityToPublish),
            cancellationToken);
    }

    /// <summary>Creates a hidden quiz, fills and verifies it.</summary>
    private async Task<BuiltQuiz> BuildQuizAsync(
        ApplyPlan plan,
        PlannedQuiz quiz,
        ExistingGroup? group,
        QuestionBankLocation bankLocation,
        ResolvedIds resolved,
        CancellationToken cancellationToken)
    {
        var settingsPage = new QuizSettingsPage(_session);
        var created = await RunStepAsync(
            MoodleApplyStep.CreateQuiz,
            async () =>
            {
                var restrictions = await new AccessRestrictions(_session).CreateJsonAsync(
                    settings: quiz.Settings,
                    group: group is null ? OptionalMoodleGroupId.Null : group.Id,
                    cancellationToken: cancellationToken);
                return await settingsPage.CreateAsync(
                    course: plan.Request.CourseId,
                    section: plan.Section.ValueOrThrow.Number,
                    title: quiz.Title,
                    settings: quiz.Settings,
                    accessRestrictions: restrictions);
            },
            cancellationToken);
        var quizId = created.Id;
        await RunStepAsync(
            MoodleApplyStep.AddQuestions,
            () => AddQuestionsAsync(plan, quizId, bankLocation, resolved, cancellationToken),
            cancellationToken);
        await RunStepAsync(
            MoodleApplyStep.ConfigureQuiz,
            () => ConfigureAsync(quiz.Settings, quizId, cancellationToken),
            cancellationToken);
        var slots = await RunStepAsync(
            MoodleApplyStep.VerifyQuiz,
            () => VerifyQuizAsync(plan, quizId),
            cancellationToken);
        var quizPath = string.Create(CultureInfo.InvariantCulture, $"mod/quiz/view.php?id={quizId.Value}");
        var result = new CreatedMoodleQuiz(
            Id: quizId,
            Url: new Uri(_session.Options.BaseUrl, quizPath),
            Title: quiz.Title,
            Slots: slots,
            Group: group);
        return new BuiltQuiz(Quiz: result, Form: created);
    }

    /// <summary>
    /// Finds or creates the course group of every planned quiz. Runs before anything else changes, so
    /// that a missing permission does not leave questions behind.
    /// </summary>
    private async Task<IReadOnlyList<ExistingGroup?>> EnsureGroupsAsync(
        ApplyPlan plan,
        CancellationToken cancellationToken)
    {
        var result = new List<ExistingGroup?>();
        foreach (var quiz in plan.Quizzes)
        {
            var group = quiz.Group is null
                ? null
                : await EnsureGroupAsync(plan, quiz.Group, cancellationToken);
            result.Add(group);
        }
        return result;
    }

    private async Task<ExistingGroup> EnsureGroupAsync(
        ApplyPlan plan,
        PlannedGroup planned,
        CancellationToken cancellationToken)
    {
        var course = plan.Request.CourseId;
        var page = new CourseGroupsPage(_session);

        async Task<ExistingGroup?> FindAsync()
        {
            var groups = await page.ReadAsync(course, cancellationToken);
            return groups.FirstOrDefault(group => planned.Name.Matches(group.Name));
        }

        // A plan for another language may have created the group in the meantime.
        var current = await RunStepAsync(MoodleApplyStep.ReadGroups, FindAsync, cancellationToken);
        if (planned.Source == PlannedGroupSource.ExistingGroup || current is not null)
        {
            VerifyGroup(planned: planned, current: current);
            return current!;
        }
        if (plan.Request.EnrolStudents)
        {
            var enrolment = plan.Snapshot.StudentGroups.Enrolment;
            Debug.Assert(enrolment is not null, "A ready ApplyPlan that enrols students must have an enrolment method.");
            await RunStepAsync(
                MoodleApplyStep.EnrolStudents,
                () => new CourseEnrolment(_session).EnrolCohortAsync(
                    course: course,
                    enrolment: enrolment,
                    cohort: planned.Cohort.Id,
                    cancellationToken: cancellationToken),
                cancellationToken);
        }
        return await RunStepAsync(
            MoodleApplyStep.CreateGroup,
            async () =>
            {
                await page.CreateFromCohortAsync(
                    course: course,
                    name: planned.Name,
                    cohort: planned.Cohort.Id,
                    cancellationToken: cancellationToken);
                var created = await FindAsync();
                if (created is null)
                {
                    throw new MoodleAutomationException(MoodleProblem.GroupNotCreated, detail: planned.Name.Value);
                }
                VerifyGroup(planned: planned, current: created);
                return created;
            },
            cancellationToken);
    }

    internal static void VerifyGroup(PlannedGroup planned, ExistingGroup? current)
    {
        if (current is null)
        {
            var missingDetail = $"Group '{planned.Name.Value}' no longer exists in the course.";
            throw new MoodleAutomationException(MoodleProblem.GroupChanged, detail: missingDetail);
        }
        if (planned.Source == PlannedGroupSource.ExistingGroup && planned.Group.Id != current.Id)
        {
            var replacedDetail = $"Group '{planned.Name.Value}' was replaced by another group.";
            throw new MoodleAutomationException(MoodleProblem.GroupChanged, detail: replacedDetail);
        }
        if (current.MemberCount == 0)
        {
            var emptyDetail = $"Group '{planned.Name.Value}' has no members.";
            throw new MoodleAutomationException(MoodleProblem.GroupChanged, detail: emptyDetail);
        }
    }

    internal static void ValidateAndClaimPlanForApply(ApplyPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.IsReady)
        {
            throw new InvalidOperationException("Cannot apply a plan that has blockers.");
        }
        if (plan.Snapshot.QuestionBankMode == QuestionBankMode.SharedModule)
        {
            if (!plan.QuestionBank.HasValue)
            {
                throw new InvalidOperationException("Cannot apply a SharedModule plan without a planned Question Bank.");
            }
            var plannedBank = plan.QuestionBank.ValueOrThrow;
            if (plannedBank.WillCreate && plannedBank.Name.Length > QuestionBankNames.MaxLength)
            {
                var lengthMessage = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Planned Question Bank name exceeds Moodle's {QuestionBankNames.MaxLength}-character limit ({plannedBank.Name.Length} UTF-16 code units).");
                throw new InvalidOperationException(lengthMessage);
            }
            if (plannedBank.WillCreate && QuestionBankNames.ContainsUnsupportedMarkup(plannedBank.Name))
            {
                var markupMessage =
                    $"Planned Question Bank name '{plannedBank.Name}' contains '<', '>', or '{{mlang' markup that Moodle strips or rewrites when saving.";
                throw new InvalidOperationException(markupMessage);
            }
            var expectedInspected = plannedBank.WillCreate
                ? OptionalMoodleCourseModuleId.Null
                : plannedBank.ExistingId;
            if (plan.Snapshot.InspectedQuestionBank != expectedInspected)
            {
                throw new InvalidOperationException(
                    "The plan's preflight snapshot inspected a different shared Question Bank than the planned bank. Create a fresh plan with PlanAsync before applying.");
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!plan.TryClaimForApply())
        {
            throw new InvalidOperationException(
                "This ApplyPlan has already been applied. Create a new plan with PlanAsync before applying again.");
        }
    }

    private Task VerifyPlannedSectionLiveAsync(
        MoodleCourseId courseId,
        PlannedSection plannedSection,
        CancellationToken cancellationToken)
    {
        return RunStepAsync(
            MoodleApplyStep.ReadSections,
            async () =>
            {
                var currentSections = await new CoursePage(_session).ReadSectionsAsync(courseId, cancellationToken);
                VerifyPlannedSection(planned: plannedSection, currentSections: currentSections);
            },
            cancellationToken);
    }

    internal static void VerifyPlannedSection(
        PlannedSection planned,
        IReadOnlyList<ExistingSection> currentSections)
    {
        if (!planned.Id.HasValue)
        {
            return;
        }
        var targetId = planned.Id.ValueOrThrow;
        var current = currentSections.FirstOrDefault(section => section.Id == targetId);
        if (current is null)
        {
            var detail = string.Create(
                CultureInfo.InvariantCulture,
                $"Planned section id {targetId.Value} (was section {planned.Number.Value}) no longer exists in the course.");
            throw new MoodleAutomationException(MoodleProblem.SectionChanged, detail: detail);
        }
        if (current.Number != planned.Number)
        {
            var detail = string.Create(
                CultureInfo.InvariantCulture,
                $"Planned section id {targetId.Value} moved from section {planned.Number.Value} to section {current.Number.Value}.");
            throw new MoodleAutomationException(MoodleProblem.SectionChanged, detail: detail);
        }
    }

    internal static async Task<T> RunExclusiveAsync<T>(SemaphoreSlim gate, Func<Task<T>> operation)
    {
        if (!await gate.WaitAsync(millisecondsTimeout: 0, CancellationToken.None))
        {
            throw new InvalidOperationException("Another operation is already in progress on this MoodleQuizApplier.");
        }
        try
        {
            return await operation();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<ResolvedQuestionBank> ResolveOrCreateQuestionBankAsync(
        ApplyPlan plan,
        CancellationToken cancellationToken)
    {
        var request = plan.Request;
        if (plan.Snapshot.QuestionBankMode == QuestionBankMode.Course)
        {
            var courseLocation = QuestionBankLocation.ForCourse(
                courseId: request.CourseId,
                contextId: plan.Snapshot.Course.Context);
            return new ResolvedQuestionBank(Location: courseLocation, Created: false);
        }

        Debug.Assert(plan.QuestionBank.HasValue, "A ready SharedModule ApplyPlan must have a planned Question Bank.");
        var plannedBank = plan.QuestionBank.ValueOrThrow;
        var banksPage = new QuestionBanksPage(_session);
        var categoryPage = new QuestionCategoryPage(_session);

        if (!plannedBank.WillCreate)
        {
            var existingId = plannedBank.ExistingId.ValueOrThrow;
            var existingLocation = await RunStepAsync(
                MoodleApplyStep.ReadQuestionBanks,
                async () =>
                {
                    await VerifyBankUnchangedAsync(
                        banksPage: banksPage,
                        courseId: request.CourseId,
                        expectedId: existingId,
                        expectedName: plannedBank.Name,
                        cancellationToken: cancellationToken);
                    return await categoryPage.ReadModuleContextAsync(request.CourseId, existingId, cancellationToken);
                },
                cancellationToken);
            return new ResolvedQuestionBank(Location: existingLocation, Created: false);
        }

        var cacheKey = CreateBankKey(courseId: request.CourseId, name: plannedBank.Name);
        if (_createdBanks.TryGetValue(cacheKey, out var cachedLocation))
        {
            var verifiedLocation = await RunStepAsync(
                MoodleApplyStep.ReadQuestionBanks,
                async () =>
                {
                    try
                    {
                        await VerifyBankUnchangedAsync(
                            banksPage: banksPage,
                            courseId: request.CourseId,
                            expectedId: cachedLocation.ModuleId,
                            expectedName: plannedBank.Name,
                            cancellationToken: cancellationToken);
                    }
                    catch (MoodleAutomationException exception) when (exception.Problem == MoodleProblem.QuestionBankChanged)
                    {
                        _createdBanks.Remove(cacheKey);
                        throw;
                    }
                    return cachedLocation;
                },
                cancellationToken);
            return new ResolvedQuestionBank(Location: verifiedLocation, Created: false);
        }

        var siteBankKey = SiteBankKey.From(
            baseUrl: _session.Options.BaseUrl,
            courseId: request.CourseId,
            name: plannedBank.Name);
        using var bankCreationLock = await AcquireBankCreationLockAsync(siteBankKey, cancellationToken);

        await RunStepAsync(
            MoodleApplyStep.ReadQuestionBanks,
            async () =>
            {
                var current = await banksPage.ReadAsync(request.CourseId, cancellationToken);
                var existing = current.Banks
                    .Where(bank => QuestionBankNames.Equal(first: bank.Name, second: plannedBank.Name))
                    .ToArray();
                if (existing.Length > 0)
                {
                    var detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Question Bank '{plannedBank.Name}' appeared after preflight (cmid {existing[0].Id.Value}).");
                    throw new MoodleAutomationException(MoodleProblem.QuestionBankChanged, detail: detail);
                }
            },
            cancellationToken);

        await RunStepAsync(
            MoodleApplyStep.CreateQuestionBank,
            () => banksPage.CreateAsync(request.CourseId, plannedBank.Name, cancellationToken),
            cancellationToken);

        var createdLocation = await RunStepAsync(
            MoodleApplyStep.ReadQuestionBanks,
            async () =>
            {
                var updated = await banksPage.ReadAsync(request.CourseId, cancellationToken);
                var matches = updated.Banks
                    .Where(bank => QuestionBankNames.Equal(first: bank.Name, second: plannedBank.Name))
                    .ToArray();
                if (matches.Length == 0)
                {
                    throw new MoodleAutomationException(MoodleProblem.QuestionBankNotFound, detail: plannedBank.Name);
                }
                if (matches.Length > 1)
                {
                    var matchingIds = string.Join(
                        separator: ", ",
                        values: matches.Select(bank => string.Create(CultureInfo.InvariantCulture, $"cmid {bank.Id.Value}")));
                    var detail = $"'{plannedBank.Name}' ({matchingIds})";
                    throw new MoodleAutomationException(MoodleProblem.AmbiguousQuestionBank, detail: detail);
                }
                return await categoryPage.ReadModuleContextAsync(request.CourseId, matches[0].Id, cancellationToken);
            },
            cancellationToken);

        _createdBanks[cacheKey] = createdLocation;
        return new ResolvedQuestionBank(Location: createdLocation, Created: true);
    }

    internal static async Task<IDisposable> AcquireBankCreationLockAsync(
        SiteBankKey key,
        CancellationToken cancellationToken)
    {
        BankCreationLockEntry entry;
        lock (BankCreationLocksGuard)
        {
            if (!BankCreationLocks.TryGetValue(key, out entry!))
            {
                entry = new BankCreationLockEntry();
                BankCreationLocks[key] = entry;
            }
            entry.RefCount++;
        }
        try
        {
            await entry.Gate.WaitAsync(cancellationToken);
        }
        catch
        {
            ReleaseBankCreationLockEntry(key, entry);
            throw;
        }
        return new BankCreationLockReleaser(key, entry);
    }

    private static void ReleaseBankCreationLockEntry(SiteBankKey key, BankCreationLockEntry entry)
    {
        var shouldDispose = false;
        lock (BankCreationLocksGuard)
        {
            entry.RefCount--;
            if (entry.RefCount == 0)
            {
                BankCreationLocks.Remove(key);
                shouldDispose = true;
            }
        }
        if (shouldDispose)
        {
            entry.Gate.Dispose();
        }
    }

    private static async Task VerifyBankUnchangedAsync(
        QuestionBanksPage banksPage,
        MoodleCourseId courseId,
        MoodleCourseModuleId expectedId,
        string expectedName,
        CancellationToken cancellationToken)
    {
        var current = await banksPage.ReadAsync(courseId, cancellationToken);
        VerifyBankMatch(banks: current.Banks, expectedId: expectedId, expectedName: expectedName);
    }

    internal static void VerifyBankMatch(
        IReadOnlyList<ExistingQuestionBank> banks,
        MoodleCourseModuleId expectedId,
        string expectedName)
    {
        var match = banks.FirstOrDefault(bank => bank.Id == expectedId);
        if (match is null)
        {
            var missingDetail = string.Create(
                CultureInfo.InvariantCulture,
                $"Planned Question Bank '{expectedName}' (cmid {expectedId.Value}) no longer exists in the course.");
            throw new MoodleAutomationException(MoodleProblem.QuestionBankChanged, detail: missingDetail);
        }
        if (!QuestionBankNames.Equal(first: match.Name, second: expectedName))
        {
            var renamedDetail = string.Create(
                CultureInfo.InvariantCulture,
                $"Planned Question Bank '{expectedName}' (cmid {expectedId.Value}) was renamed to '{match.Name}'.");
            throw new MoodleAutomationException(MoodleProblem.QuestionBankChanged, detail: renamedDetail);
        }
    }

    internal static void PruneCreatedBanks(
        Dictionary<CreatedBankKey, QuestionBankLocation> createdBanks,
        MoodleCourseId courseId,
        IReadOnlyList<ExistingQuestionBank> currentBanks)
    {
        var staleKeys = new List<CreatedBankKey>();
        foreach (var (key, location) in createdBanks)
        {
            if (key.CourseId != courseId)
            {
                continue;
            }
            var stillPresent = currentBanks.Any(bank =>
                bank.Id == location.ModuleId
                && QuestionBankNames.Equal(first: bank.Name, second: key.Name.Normalized));
            if (!stillPresent)
            {
                staleKeys.Add(key);
            }
        }
        foreach (var staleKey in staleKeys)
        {
            createdBanks.Remove(staleKey);
        }
    }

    private static CreatedBankKey CreateBankKey(MoodleCourseId courseId, string name) =>
        new(CourseId: courseId, Name: QuestionBankNameKey.From(name));

    private async Task<ResolvedIds> ImportAndResolveAsync(
        ApplyPlan plan,
        QuestionBankLocation bankLocation,
        CancellationToken cancellationToken)
    {
        if (plan.ImportCount == 0)
        {
            return await RunStepAsync(
                MoodleApplyStep.ReadCategories,
                () => Task.FromResult(ResolvedIds.FromSnapshot(plan)),
                cancellationToken);
        }
        await RunStepAsync(
            MoodleApplyStep.ImportQuestions,
            () => ImportAsync(plan, bankLocation, cancellationToken),
            cancellationToken);
        return await RunStepAsync(
            MoodleApplyStep.VerifyImport,
            () => VerifyImportAsync(plan, bankLocation, cancellationToken),
            cancellationToken);
    }

    private async Task<PreflightSnapshot> ReadSnapshotAsync(
        MoodleApplyRequest request,
        CancellationToken cancellationToken)
    {
        var categoryPage = new QuestionCategoryPage(_session);
        var probe = await RunStepAsync(
            MoodleApplyStep.ReadCategories,
            () => categoryPage.ProbeCourseOrQuestionBanksAsync(request.CourseId, cancellationToken),
            cancellationToken);
        var targets = ApplyPlanner.Targets(request);

        MoodleCourse course;
        IReadOnlyList<ExistingCategory> categories;
        IReadOnlyList<ExistingQuestion> questions;
        IReadOnlyList<ExistingQuestionBank> sharedBanks;
        OptionalMoodleCourseModuleId inspectedQuestionBank;

        if (probe.Mode == QuestionBankMode.Course)
        {
            var courseCategories = probe.CourseCategories;
            course = courseCategories.Course;
            categories = courseCategories.Categories;
            sharedBanks = [];
            inspectedQuestionBank = OptionalMoodleCourseModuleId.Null;
            var bankLocation = QuestionBankLocation.ForCourse(courseId: course.Id, contextId: course.Context);
            questions = await RunStepAsync(
                MoodleApplyStep.ReadQuestions,
                () => ReadTargetQuestionsAsync(bankLocation, categories, targets, cancellationToken),
                cancellationToken);
        }
        else
        {
            var probeSharedBanks = probe.SharedBanks;
            course = probeSharedBanks.Course;
            sharedBanks = probeSharedBanks.Banks;
            PruneCreatedBanks(createdBanks: _createdBanks, courseId: request.CourseId, currentBanks: sharedBanks);
            var targetBankName = ApplyPlanner.TargetQuestionBankName(request);
            var matches = sharedBanks
                .Where(bank => QuestionBankNames.Equal(first: bank.Name, second: targetBankName))
                .ToArray();
            if (matches.Length == 1)
            {
                var matchedId = matches[0].Id;
                inspectedQuestionBank = matchedId;
                var moduleCategories = await RunStepAsync(
                    MoodleApplyStep.ReadCategories,
                    () => categoryPage.ReadModuleAsync(request.CourseId, matchedId, cancellationToken),
                    cancellationToken);
                categories = moduleCategories.Categories;
                questions = await RunStepAsync(
                    MoodleApplyStep.ReadQuestions,
                    () => ReadTargetQuestionsAsync(moduleCategories.Location, categories, targets, cancellationToken),
                    cancellationToken);
            }
            else
            {
                inspectedQuestionBank = OptionalMoodleCourseModuleId.Null;
                categories = [];
                questions = [];
            }
        }

        var courseSummary = await RunStepAsync(
            MoodleApplyStep.ReadSections,
            () => new CoursePage(_session).ReadCourseAsync(request.CourseId, cancellationToken),
            cancellationToken);
        var quizzes = await RunStepAsync(
            MoodleApplyStep.ReadQuizzes,
            () => ReadQuizzesAsync(
                course: request.CourseId,
                titles: targets.Quizzes.Select(quiz => quiz.Title).ToArray(),
                expectQuizzes: courseSummary.HasQuizActivities,
                cancellationToken: cancellationToken),
            cancellationToken);
        var studentGroups = request.Targets.Count == 0
            ? StudentGroupsSnapshot.NotRead
            : await RunStepAsync(
                MoodleApplyStep.ReadGroups,
                () => ReadStudentGroupsAsync(request, course, cancellationToken),
                cancellationToken);
        return new PreflightSnapshot(
            Course: course,
            Categories: categories,
            Questions: questions,
            Quizzes: quizzes,
            Sections: courseSummary.Sections)
        {
            QuestionBankMode = probe.Mode,
            QuestionBanks = sharedBanks,
            InspectedQuestionBank = inspectedQuestionBank,
            StudentGroups = studentGroups,
        };
    }

    /// <summary>Cohorts and enrolment only matter for targets without a course group.</summary>
    private async Task<StudentGroupsSnapshot> ReadStudentGroupsAsync(
        MoodleApplyRequest request,
        MoodleCourse course,
        CancellationToken cancellationToken)
    {
        var groupsPage = new CourseGroupsPage(_session);
        var groups = await groupsPage.ReadAsync(course.Id, cancellationToken);
        var missing = StudentGroupPlanner.MissingGroups(request.Targets, groups);
        if (missing.Count == 0)
        {
            return StudentGroupsSnapshot.NotRead with
            {
                Groups = groups,
            };
        }
        var cohortsWithEnrolledMembers = await groupsPage.ReadCohortsWithEnrolledMembersAsync(course.Id, cancellationToken);
        var enrolment = new CourseEnrolment(_session);
        var cohorts = new Dictionary<MoodleCohortId, ExistingCohort>();
        foreach (var name in missing)
        {
            var found = await enrolment.SearchCohortsAsync(name, course.Context, cancellationToken);
            foreach (var cohort in found)
            {
                cohorts[cohort.Id] = new ExistingCohort(
                    Id: cohort.Id,
                    Name: cohort.Name,
                    IdNumber: cohort.IdNumber,
                    HasEnrolledMembers: cohortsWithEnrolledMembers.Contains(cohort.Id));
            }
        }
        var manualEnrolment = request.EnrolStudents
            ? await enrolment.ReadManualEnrolmentAsync(course, cancellationToken)
            : null;
        return new StudentGroupsSnapshot(
            Groups: groups,
            Cohorts: cohorts.Values.ToArray(),
            Enrolment: manualEnrolment);
    }

    /// <summary>Only categories that the apply targets are read; questions elsewhere cannot conflict.</summary>
    private async Task<IReadOnlyList<ExistingQuestion>> ReadTargetQuestionsAsync(
        QuestionBankLocation bankLocation,
        IReadOnlyList<ExistingCategory> categories,
        ApplyTargets targets,
        CancellationToken cancellationToken)
    {
        var bank = new QuestionBankPage(_session);
        var result = new List<ExistingQuestion>();
        foreach (var category in categories.Where(category => targets.Contains(category.Path)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var questions = await bank.ReadAsync(bankLocation, category.Ref);
            result.AddRange(questions);
        }
        return result;
    }

    /// <summary>Lists every quiz, and checks whether the ones with a planned title are locked.</summary>
    private async Task<IReadOnlyList<ExistingQuiz>> ReadQuizzesAsync(
        MoodleCourseId course,
        IReadOnlyList<string> titles,
        bool expectQuizzes,
        CancellationToken cancellationToken)
    {
        var listed = await new QuizIndexPage(_session).ReadAsync(
            course: course,
            expectQuizzes: expectQuizzes,
            cancellationToken: cancellationToken);
        var editPage = new QuizEditPage(_session);
        var result = new List<ExistingQuiz>();
        foreach (var listedQuiz in listed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var editability = QuizEditability.NotInspected;
            if (titles.Any(title => ApplyPlanner.TitlesEqual(first: listedQuiz.Title, second: title)))
            {
                var locked = await editPage.IsLockedByAttemptsAsync(listedQuiz.Id);
                editability = locked ? QuizEditability.LockedByAttempts : QuizEditability.Editable;
            }
            result.Add(new ExistingQuiz(Id: listedQuiz.Id, Title: listedQuiz.Title, Editability: editability));
        }
        return result;
    }

    private async Task ImportAsync(
        ApplyPlan plan,
        QuestionBankLocation bankLocation,
        CancellationToken cancellationToken)
    {
        var language = plan.Request.Language;
        var xml = plan.CreateImportQuiz().ToMoodleXml(language);
        var directory = Directory.CreateTempSubdirectory("moodletestgen-");
        try
        {
            var fileName = $"moodletestgen-{language}.xml";
            var path = Path.Combine(path1: directory.FullName, path2: fileName);
            await File.WriteAllTextAsync(path: path, contents: xml, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await new QuestionImportPage(_session).ImportAsync(bankLocation, path, cancellationToken);
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }

    private static void TryDeleteDirectory(DirectoryInfo directory)
    {
        try
        {
            if (directory.Exists)
            {
                directory.Delete(recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Re-reads the bank and maps every imported question by idnumber. A missing idnumber means
    /// Moodle created a category elsewhere or stripped a duplicate idnumber.
    /// </summary>
    private async Task<ResolvedIds> VerifyImportAsync(
        ApplyPlan plan,
        QuestionBankLocation bankLocation,
        CancellationToken cancellationToken)
    {
        var categories = await new QuestionCategoryPage(_session).ReadAsync(
            courseId: plan.Request.CourseId,
            location: bankLocation,
            cancellationToken: cancellationToken);
        var neededCategories = plan.QuestionCategories();
        var categoryRefs = ResolveTargetCategories(categories, neededCategories);
        var bank = new QuestionBankPage(_session);
        var importedIds = new Dictionary<string, MoodleQuestionId>(StringComparer.Ordinal);
        var importedCategories = plan.Questions
            .Where(question => question.IsImported)
            .Select(question => question.Category.Value)
            .Distinct(CategoryPaths.Comparer);
        foreach (var path in importedCategories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var categoryRef = categoryRefs[path];
            var questions = await bank.ReadAsync(bankLocation, categoryRef);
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
            Debug.Assert(planned.Question.IdNumber.HasValue, "Planned imported questions must have an idnumber.");
            var idNumber = planned.Question.IdNumber.Value.Value;
            if (!importedIds.TryGetValue(idNumber, out var id))
            {
                throw new MoodleAutomationException(MoodleProblem.ImportIncomplete, detail: idNumber);
            }
            questionIds.Add(id);
        }
        return new ResolvedIds(Categories: categoryRefs, Questions: questionIds);
    }

    internal static Dictionary<string, MoodleCategoryRef> ResolveTargetCategories(
        IReadOnlyList<ExistingCategory> categories,
        IEnumerable<FullCategoryPath> neededPaths)
    {
        var lookup = categories.ToLookup(
            keySelector: category => category.Path.Value,
            elementSelector: category => category.Ref,
            comparer: CategoryPaths.Comparer);
        var resolved = new Dictionary<string, MoodleCategoryRef>(CategoryPaths.Comparer);
        foreach (var path in neededPaths)
        {
            if (resolved.ContainsKey(path.Value))
            {
                continue;
            }
            var matches = lookup[path.Value].ToArray();
            if (matches.Length == 0)
            {
                throw new MoodleAutomationException(MoodleProblem.ImportIncomplete, detail: path.Value);
            }
            if (matches.Length > 1)
            {
                throw new MoodleAutomationException(MoodleProblem.AmbiguousCategory, detail: path.Value);
            }
            resolved[path.Value] = matches[0];
        }
        return resolved;
    }

    private async Task AddQuestionsAsync(
        ApplyPlan plan,
        MoodleCourseModuleId quiz,
        QuestionBankLocation bankLocation,
        ResolvedIds resolved,
        CancellationToken cancellationToken)
    {
        var editPage = new QuizEditPage(_session);
        var randomCount = plan.Request.Settings.RandomQuestionsPerCategory;
        foreach (var category in plan.QuestionCategories())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var categoryRef = resolved.Categories[category.Value];
            if (randomCount.HasValue)
            {
                await editPage.AddRandomAsync(quiz, bankLocation, categoryRef, randomCount.ValueOrThrow, cancellationToken);
                continue;
            }
            var questionIds = plan.Questions
                .Select((question, index) => (question.Category, Id: resolved.Questions[index]))
                .Where(question => CategoryPaths.Equal(first: question.Category.Value, second: category.Value))
                .Select(question => question.Id)
                .ToArray();
            await editPage.AddFromBankAsync(quiz, bankLocation, categoryRef, questionIds, cancellationToken);
        }
    }

    private async Task ConfigureAsync(
        MoodleQuizSettings settings,
        MoodleCourseModuleId quiz,
        CancellationToken cancellationToken)
    {
        var editPage = new QuizEditPage(_session);
        cancellationToken.ThrowIfCancellationRequested();
        await editPage.SetShuffleQuestionsAsync(quiz, shuffle: settings.ShuffleQuestions);
        if (settings.MaximumGrade.HasValue)
        {
            cancellationToken.ThrowIfCancellationRequested();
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

    private async Task RunStepAsync(
        MoodleApplyStep step,
        Func<Task> action,
        CancellationToken cancellationToken)
    {
        await RunStepAsync(
            step,
            async () =>
            {
                await action();
                return true;
            },
            cancellationToken);
    }

    /// <summary>Runs one step; on failure writes diagnostics (best effort) and stops without retrying anything.</summary>
    private Task<T> RunStepAsync<T>(
        MoodleApplyStep step,
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        Task<string> WriteDiagnostics(MoodleApplyStep failedStep, Exception error)
        {
            return _session.Diagnostics.WriteBundleAsync(_session, failedStep, error);
        }
        void MarkMutating()
        {
            _moodleMayBeChanged = true;
        }
        return ExecuteStepAsync(
            step: step,
            action: action,
            writeDiagnosticsAsync: WriteDiagnostics,
            getMoodleMayBeChanged: () => _moodleMayBeChanged,
            markMutating: MarkMutating,
            extraSecrets: _session.ExtraSecrets,
            cancellationToken: cancellationToken);
    }

    internal static async Task<T> ExecuteStepAsync<T>(
        MoodleApplyStep step,
        Func<Task<T>> action,
        Func<MoodleApplyStep, Exception, Task<string>> writeDiagnosticsAsync,
        Func<bool> getMoodleMayBeChanged,
        Action markMutating,
        IReadOnlyList<string> extraSecrets,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (MoodleApplySteps.IsMutating(step))
            {
                markMutating();
            }
            return await action();
        }
        catch (OperationCanceledException exception) when (getMoodleMayBeChanged())
        {
            var diagnostics = await TryWriteDiagnosticsAsync(writeDiagnosticsAsync, step, exception);
            throw new MoodleApplyException(
                step: step,
                moodleMayBeChanged: true,
                diagnosticsDirectory: diagnostics,
                innerException: exception,
                extraSecrets: extraSecrets);
        }
        catch (Exception exception) when (exception is not MoodleApplyException and not OperationCanceledException)
        {
            var diagnostics = await TryWriteDiagnosticsAsync(writeDiagnosticsAsync, step, exception);
            throw new MoodleApplyException(
                step: step,
                moodleMayBeChanged: getMoodleMayBeChanged(),
                diagnosticsDirectory: diagnostics,
                innerException: exception,
                extraSecrets: extraSecrets);
        }
    }

    private static async Task<string> TryWriteDiagnosticsAsync(
        Func<MoodleApplyStep, Exception, Task<string>> writeDiagnosticsAsync,
        MoodleApplyStep step,
        Exception cause)
    {
        try
        {
            return await writeDiagnosticsAsync(step, cause);
        }
        catch
        {
            return "";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        try
        {
            await _session.StopTracingAsync(path: "");
        }
        finally
        {
            try
            {
                await _session.DisposeAsync();
            }
            finally
            {
                _operationGate.Dispose();
            }
        }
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
            var categories = ResolveTargetCategories(plan.Snapshot.Categories, plan.QuestionCategories());
            var questions = plan.Questions
                .Select(question => question.ExistingQuestion.ValueOrThrow)
                .ToArray();
            return new ResolvedIds(Categories: categories, Questions: questions);
        }
    }
}
