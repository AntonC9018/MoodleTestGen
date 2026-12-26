using System.Diagnostics;
using System.Globalization;
using Anton.Utilities;

namespace MoodleTestGen.Moodle;

/// <summary>Pure planning logic: turns a request and a preflight snapshot into an <see cref="ApplyPlan"/>.</summary>
public static class ApplyPlanner
{
    private const int MaximumCopyNumber = 1000;

    /// <summary>The size of Moodle's <c>quiz.name</c> column.</summary>
    private const int MaximumQuizTitleLength = 255;
    private const int MaximumListedSections = 20;

    private static readonly OneForEachEnumMemberArray<QuizEditability, string> EditabilityDescriptions =
        OneForEach.Enum<QuizEditability>()
            .Builder<string>()
            .Set(QuizEditability.NotInspected, "not inspected")
            .Set(QuizEditability.Editable, "no attempts yet")
            .Set(QuizEditability.LockedByAttempts, "locked by student attempts")
            .Build();

    /// <summary>The categories and quizzes the request targets, before any conflict is resolved.</summary>
    public static ApplyTargets Targets(MoodleApplyRequest request)
    {
        var baseCategory = LanguageBaseCategory(request);
        var sets = TargetSets(request.Quiz, baseCategory);
        var quizzes = RequestedQuizzes(request);
        return new ApplyTargets(BaseCategory: baseCategory, Sets: sets, Quizzes: quizzes);
    }

    private static RequestedQuiz[] RequestedQuizzes(MoodleApplyRequest request)
    {
        if (request.Targets.Count == 0)
        {
            var quiz = new RequestedQuiz(
                Title: request.QuizTitle,
                Settings: request.Settings,
                Group: OptionalMoodleGroupName.Null);
            return [quiz];
        }
        return request.Targets
            .Select(target => new RequestedQuiz(
                Title: target.Title ?? $"{request.QuizTitle} {target.Group.Value}",
                Settings: request.Settings with
                {
                    OpenTime = target.OpenTime.HasValue ? target.OpenTime : request.Settings.OpenTime,
                    CloseTime = target.CloseTime.HasValue ? target.CloseTime : request.Settings.CloseTime,
                },
                Group: target.Group))
            .ToArray();
    }

    public static ApplyPlan Plan(MoodleApplyRequest request, PreflightSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(snapshot);
        ValidateSnapshotForSharedBank(request, snapshot);

        var targets = Targets(request);
        var policy = request.ConflictPolicy;
        var conflicts = new List<DetectedConflict>();
        var existingPaths = snapshot.Categories
            .Select(category => category.Path.Value)
            .ToHashSet(CategoryPaths.Comparer);

        var baseCategory = targets.BaseCategory;
        var existingTargetPaths = ExistingTargetPaths(targets, existingPaths);
        if (existingTargetPaths.Count > 0)
        {
            var resolution = policy[ConflictKind.ExistingCategory];
            conflicts.Add(new DetectedConflict(
                Kind: ConflictKind.ExistingCategory,
                Resolution: resolution,
                Items: existingTargetPaths));
            if (resolution == ConflictResolution.CreateNew)
            {
                baseCategory = FreshBaseCategory(request.Quiz, targets.BaseCategory, existingPaths);
            }
        }

        var questions = PlanQuestions(
            selector: request.Quiz.XmlOptions.CategoryPathSelector,
            targets: targets,
            effectiveBase: baseCategory,
            snapshot: snapshot,
            policy: policy,
            conflicts: conflicts);

        var quizTitles = PlanQuizTitles(
            requested: targets.Quizzes,
            existing: snapshot.Quizzes,
            resolution: policy[ConflictKind.ExistingQuiz],
            conflicts: conflicts);

        var categoriesToCreate = CategoriesToCreate(questions, existingPaths);
        var blockers = Blockers(request, snapshot, conflicts, questions);
        AddQuizBlockers(targets.Quizzes, blockers);
        AddTitleLengthBlockers(quizTitles, blockers);
        var quizzes = targets.Quizzes
            .Select((quiz, index) => new PlannedQuiz(
                Title: quizTitles[index],
                Settings: quiz.Settings,
                Group: PlanGroup(quiz, request, snapshot, blockers)))
            .ToArray();
        var plannedQuestionBank = ResolveQuestionBank(
            request: request,
            snapshot: snapshot,
            blockers: blockers);
        var resolvedSection = ResolveSection(
            selector: request.Section,
            sections: snapshot.Sections,
            blockers: blockers);
        return new ApplyPlan
        {
            Request = request,
            Snapshot = snapshot,
            Conflicts = conflicts,
            Blockers = blockers,
            BaseCategory = baseCategory,
            CategoriesToCreate = categoriesToCreate,
            Questions = questions,
            Quizzes = quizzes,
            Section = resolvedSection,
            QuestionBank = plannedQuestionBank,
        };
    }

    private static PlannedGroup? PlanGroup(
        RequestedQuiz quiz,
        MoodleApplyRequest request,
        PreflightSnapshot snapshot,
        List<ApplyBlocker> blockers)
    {
        if (!quiz.Group.HasValue)
        {
            return null;
        }
        return StudentGroupPlanner.Plan(
            name: quiz.Group.ValueOrThrow,
            enrolStudents: request.EnrolStudents,
            snapshot: snapshot.StudentGroups,
            blockers: blockers);
    }

    private static string[] PlanQuizTitles(
        IReadOnlyList<RequestedQuiz> requested,
        IReadOnlyList<ExistingQuiz> existing,
        ConflictResolution resolution,
        List<DetectedConflict> conflicts)
    {
        var titles = requested.Select(quiz => quiz.Title).ToArray();
        var conflictItems = new List<string>();
        for (var index = 0; index < titles.Length; index++)
        {
            var title = titles[index];
            var sameTitle = existing
                .Where(quiz => TitlesEqual(first: quiz.Title, second: title))
                .ToArray();
            if (sameTitle.Length == 0)
            {
                continue;
            }
            conflictItems.AddRange(sameTitle.Select(DescribeQuiz));
            if (resolution == ConflictResolution.CreateNew)
            {
                var takenTitles = existing
                    .Select(quiz => quiz.Title)
                    .Concat(titles)
                    .ToArray();
                titles[index] = FreshQuizTitle(title, takenTitles);
            }
        }
        if (conflictItems.Count > 0)
        {
            conflicts.Add(new DetectedConflict(
                Kind: ConflictKind.ExistingQuiz,
                Resolution: resolution,
                Items: conflictItems));
        }
        return titles;
    }

    /// <summary>Resolves the normalized Moodle 5.0+ Question Bank name strictly from the request.</summary>
    internal static string TargetQuestionBankName(MoodleApplyRequest request)
    {
        var raw = request.QuestionBankName ?? request.QuizTitle;
        return QuestionBankNames.Normalize(raw);
    }

    private static void ValidateSnapshotForSharedBank(MoodleApplyRequest request, PreflightSnapshot snapshot)
    {
        if (snapshot.QuestionBankMode != QuestionBankMode.SharedModule)
        {
            return;
        }
        var targetName = TargetQuestionBankName(request);
        var matches = snapshot.QuestionBanks
            .Where(bank => QuestionBankNames.Equal(first: bank.Name, second: targetName))
            .ToArray();
        if (matches.Length != 1)
        {
            if (snapshot.InspectedQuestionBank.HasValue || snapshot.Categories.Count > 0 || snapshot.Questions.Count > 0)
            {
                var mismatchMessage =
                    $"The preflight snapshot inspected a different shared Question Bank than '{targetName}'. Run PlanAsync again to collect a fresh preflight snapshot.";
                throw new ArgumentException(message: mismatchMessage, paramName: nameof(snapshot));
            }
            return;
        }
        var expectedId = matches[0].Id;
        if (!snapshot.InspectedQuestionBank.HasValue || snapshot.InspectedQuestionBank.ValueOrThrow != expectedId)
        {
            var uninspectedMessage = string.Create(
                CultureInfo.InvariantCulture,
                $"The preflight snapshot did not inspect shared Question Bank '{targetName}' (cmid {expectedId.Value}). Run PlanAsync again to collect a fresh preflight snapshot.");
            throw new ArgumentException(message: uninspectedMessage, paramName: nameof(snapshot));
        }
    }

    private static OptionalPlannedQuestionBank ResolveQuestionBank(
        MoodleApplyRequest request,
        PreflightSnapshot snapshot,
        List<ApplyBlocker> blockers)
    {
        if (snapshot.QuestionBankMode != QuestionBankMode.SharedModule)
        {
            return OptionalPlannedQuestionBank.Null;
        }
        var targetName = TargetQuestionBankName(request);
        var matches = snapshot.QuestionBanks
            .Where(bank => QuestionBankNames.Equal(first: bank.Name, second: targetName))
            .ToArray();
        if (matches.Length == 0)
        {
            if (targetName.Length > QuestionBankNames.MaxLength)
            {
                var lengthMessage = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Target shared Question Bank name exceeds Moodle's {QuestionBankNames.MaxLength}-character limit ({targetName.Length} UTF-16 code units). Specify a shorter name with --question-bank or QuestionBank.");
                blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.InvalidSettings, Message: lengthMessage));
                return OptionalPlannedQuestionBank.Null;
            }
            if (QuestionBankNames.ContainsUnsupportedMarkup(targetName))
            {
                var markupMessage =
                    $"Target shared Question Bank name '{targetName}' contains '<', '>', or '{{mlang' markup that Moodle strips or rewrites when saving. Specify a plain-text bank name with --question-bank or QuestionBank.";
                blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.InvalidSettings, Message: markupMessage));
                return OptionalPlannedQuestionBank.Null;
            }
            return new PlannedQuestionBank(Name: targetName, ExistingId: OptionalMoodleCourseModuleId.Null);
        }
        if (matches.Length == 1)
        {
            var matchedName = QuestionBankNames.Normalize(matches[0].Name);
            return new PlannedQuestionBank(Name: matchedName, ExistingId: matches[0].Id);
        }
        var matchingIds = string.Join(
            separator: ", ",
            values: matches.Select(bank => string.Create(CultureInfo.InvariantCulture, $"cmid {bank.Id.Value}")));
        var message =
            $"Multiple shared Question Banks match '{targetName}' ({matchingIds}). Specify a unique bank name with --question-bank or QuestionBank.";
        blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.AmbiguousQuestionBank, Message: message));
        return OptionalPlannedQuestionBank.Null;
    }

    /// <summary>
    /// Checks multiple language plans together before mutating Moodle. Returns human-readable error
    /// messages for cross-language collisions (overlapping effective import categories, quiz titles,
    /// or planned question idnumbers in the same effective category).
    /// </summary>
    public static IReadOnlyList<string> FindCrossLanguageCollisions(IReadOnlyList<ApplyPlan> plans)
    {
        if (plans.Count <= 1)
        {
            return [];
        }
        var collisions = new List<string>();
        var importCategoryOwners = new Dictionary<BankCategoryKey, Language>(BankCategoryKeyComparer.Instance);
        var quizTitleOwners = new Dictionary<string, Language>(StringComparer.OrdinalIgnoreCase);
        var categoryIdOwners = new Dictionary<BankCategoryKey, Dictionary<string, Language>>(BankCategoryKeyComparer.Instance);

        foreach (var plan in plans)
        {
            var language = plan.Request.Language;
            var bankScopes = BankScopesFor(plan);
            var importCategories = plan.Questions
                .Where(question => question.IsImported)
                .Select(question => question.Category.Value)
                .Distinct(CategoryPaths.Comparer);
            foreach (var category in importCategories)
            {
                var hasExistingOwner = TryFindCategoryOwner(
                    owners: importCategoryOwners,
                    bankScopes: bankScopes,
                    category: category,
                    firstLanguage: out var firstLanguage);
                if (hasExistingOwner)
                {
                    const string hint =
                        "Ensure CategoryPathSelector incorporates the base category, or apply one language at a time with --language.";
                    var bankSuffix = BankScopeSuffix(plan);
                    var message = $"Languages '{firstLanguage}' and '{language}' both import questions into category '{category}'{bankSuffix}. {hint}";
                    collisions.Add(message);
                }
                RegisterCategoryOwner(
                    owners: importCategoryOwners,
                    bankScopes: bankScopes,
                    category: category,
                    language: language);
            }

            foreach (var quiz in plan.Quizzes)
            {
                var normalizedTitle = MoodleNames.Normalize(quiz.Title);
                // Equal titles within one language are a blocker of that plan.
                if (quizTitleOwners.TryGetValue(normalizedTitle, out var firstTitleLanguage)
                    && firstTitleLanguage != language)
                {
                    const string hint =
                        "Use distinct quiz titles (e.g. default multilingual titles or --language with --title).";
                    var message = $"Languages '{firstTitleLanguage}' and '{language}' both target Moodle Quiz title '{quiz.Title}'. {hint}";
                    collisions.Add(message);
                }
                else
                {
                    quizTitleOwners[normalizedTitle] = language;
                }
            }

            var duplicateIdsByTarget = new Dictionary<LanguageCategoryKey, List<string>>(LanguageCategoryKeyComparer.Instance);
            var seenInPlan = new HashSet<CategoryIdKey>(CategoryIdKeyComparer.Instance);
            foreach (var planned in plan.Questions)
            {
                Debug.Assert(planned.Question.IdNumber.HasValue, "Built quiz questions always have an idnumber.");
                var category = planned.Category.Value;
                var idNumber = planned.Question.IdNumber.Value.Value;
                var categoryIdKey = new CategoryIdKey(Category: category, IdNumber: idNumber);
                if (!seenInPlan.Add(categoryIdKey))
                {
                    continue;
                }
                var hasExistingIdOwner = TryFindQuestionIdOwner(
                    categoryIdOwners: categoryIdOwners,
                    bankScopes: bankScopes,
                    category: category,
                    idNumber: idNumber,
                    firstLanguage: out var firstIdLanguage);
                if (hasExistingIdOwner)
                {
                    var key = new LanguageCategoryKey(FirstLanguage: firstIdLanguage, Category: category);
                    if (!duplicateIdsByTarget.TryGetValue(key, out var ids))
                    {
                        ids = [];
                        duplicateIdsByTarget[key] = ids;
                    }
                    ids.Add(idNumber);
                }
                RegisterQuestionIdOwner(
                    categoryIdOwners: categoryIdOwners,
                    bankScopes: bankScopes,
                    category: category,
                    idNumber: idNumber,
                    language: language);
            }
            foreach (var (targetKey, ids) in duplicateIdsByTarget)
            {
                var idList = string.Join(separator: ", ", values: ids);
                const string hint =
                    "Ensure CategoryPathSelector separates languages, or apply one language at a time with --language.";
                var bankSuffix = BankScopeSuffix(plan);
                var message = $"Languages '{targetKey.FirstLanguage}' and '{language}' both plan question idnumber(s) ({idList}) in category '{targetKey.Category}'{bankSuffix}. {hint}";
                collisions.Add(message);
            }
        }
        return collisions;
    }

    private enum BankScopeKind
    {
        Course,
        ExistingModule,
        PlannedModule,
    }

    private readonly record struct BankScope(
        BankScopeKind Kind,
        MoodleCourseId CourseId,
        OptionalMoodleCourseModuleId ModuleId,
        QuestionBankNameKey PlannedName);

    private readonly record struct BankCategoryKey(BankScope BankScope, string Category);

    private readonly record struct CategoryIdKey(string Category, string IdNumber);

    private readonly record struct LanguageCategoryKey(Language FirstLanguage, string Category);

    private sealed class BankCategoryKeyComparer : IEqualityComparer<BankCategoryKey>
    {
        public static readonly BankCategoryKeyComparer Instance = new();

        public bool Equals(BankCategoryKey x, BankCategoryKey y)
        {
            return x.BankScope == y.BankScope
                && CategoryPaths.Comparer.Equals(x.Category, y.Category);
        }

        public int GetHashCode(BankCategoryKey obj)
        {
            var hash = new HashCode();
            hash.Add(obj.BankScope);
            hash.Add(obj.Category, CategoryPaths.Comparer);
            return hash.ToHashCode();
        }
    }

    private sealed class CategoryIdKeyComparer : IEqualityComparer<CategoryIdKey>
    {
        public static readonly CategoryIdKeyComparer Instance = new();

        public bool Equals(CategoryIdKey x, CategoryIdKey y)
        {
            return CategoryPaths.Comparer.Equals(x.Category, y.Category)
                && StringComparer.OrdinalIgnoreCase.Equals(x.IdNumber, y.IdNumber);
        }

        public int GetHashCode(CategoryIdKey obj)
        {
            var hash = new HashCode();
            hash.Add(obj.Category, CategoryPaths.Comparer);
            hash.Add(obj.IdNumber, StringComparer.OrdinalIgnoreCase);
            return hash.ToHashCode();
        }
    }

    private sealed class LanguageCategoryKeyComparer : IEqualityComparer<LanguageCategoryKey>
    {
        public static readonly LanguageCategoryKeyComparer Instance = new();

        public bool Equals(LanguageCategoryKey x, LanguageCategoryKey y)
        {
            return x.FirstLanguage == y.FirstLanguage
                && CategoryPaths.Comparer.Equals(x.Category, y.Category);
        }

        public int GetHashCode(LanguageCategoryKey obj)
        {
            var hash = new HashCode();
            hash.Add(obj.FirstLanguage);
            hash.Add(obj.Category, CategoryPaths.Comparer);
            return hash.ToHashCode();
        }
    }

    private static bool TryFindCategoryOwner(
        Dictionary<BankCategoryKey, Language> owners,
        IReadOnlyList<BankScope> bankScopes,
        string category,
        out Language firstLanguage)
    {
        foreach (var bankScope in bankScopes)
        {
            var scopeKey = new BankCategoryKey(BankScope: bankScope, Category: category);
            if (owners.TryGetValue(scopeKey, out firstLanguage))
            {
                return true;
            }
        }
        firstLanguage = default;
        return false;
    }

    private static void RegisterCategoryOwner(
        Dictionary<BankCategoryKey, Language> owners,
        IReadOnlyList<BankScope> bankScopes,
        string category,
        Language language)
    {
        foreach (var bankScope in bankScopes)
        {
            var scopeKey = new BankCategoryKey(BankScope: bankScope, Category: category);
            owners.TryAdd(scopeKey, language);
        }
    }

    private static bool TryFindQuestionIdOwner(
        Dictionary<BankCategoryKey, Dictionary<string, Language>> categoryIdOwners,
        IReadOnlyList<BankScope> bankScopes,
        string category,
        string idNumber,
        out Language firstLanguage)
    {
        foreach (var bankScope in bankScopes)
        {
            var scopeKey = new BankCategoryKey(BankScope: bankScope, Category: category);
            if (categoryIdOwners.TryGetValue(scopeKey, out var idOwners)
                && idOwners.TryGetValue(idNumber, out firstLanguage))
            {
                return true;
            }
        }
        firstLanguage = default;
        return false;
    }

    private static void RegisterQuestionIdOwner(
        Dictionary<BankCategoryKey, Dictionary<string, Language>> categoryIdOwners,
        IReadOnlyList<BankScope> bankScopes,
        string category,
        string idNumber,
        Language language)
    {
        foreach (var bankScope in bankScopes)
        {
            var scopeKey = new BankCategoryKey(BankScope: bankScope, Category: category);
            if (!categoryIdOwners.TryGetValue(scopeKey, out var idOwners))
            {
                idOwners = new Dictionary<string, Language>(StringComparer.OrdinalIgnoreCase);
                categoryIdOwners[scopeKey] = idOwners;
            }
            idOwners.TryAdd(idNumber, language);
        }
    }

    private static BankScope[] BankScopesFor(ApplyPlan plan)
    {
        if (plan.Snapshot.QuestionBankMode != QuestionBankMode.SharedModule)
        {
            var courseScope = new BankScope(
                Kind: BankScopeKind.Course,
                CourseId: plan.Request.CourseId,
                ModuleId: OptionalMoodleCourseModuleId.Null,
                PlannedName: QuestionBankNameKey.Empty);
            return [courseScope];
        }
        var bankName = plan.QuestionBank.HasValue
            ? plan.QuestionBank.ValueOrThrow.Name
            : TargetQuestionBankName(plan.Request);
        var nameKey = QuestionBankNameKey.From(bankName);
        var nameScope = new BankScope(
            Kind: BankScopeKind.PlannedModule,
            CourseId: plan.Request.CourseId,
            ModuleId: OptionalMoodleCourseModuleId.Null,
            PlannedName: nameKey);
        if (plan.QuestionBank.HasValue && !plan.QuestionBank.ValueOrThrow.WillCreate)
        {
            var moduleScope = new BankScope(
                Kind: BankScopeKind.ExistingModule,
                CourseId: plan.Request.CourseId,
                ModuleId: plan.QuestionBank.ValueOrThrow.ExistingId,
                PlannedName: QuestionBankNameKey.Empty);
            return [moduleScope, nameScope];
        }
        return [nameScope];
    }

    private static string BankScopeSuffix(ApplyPlan plan)
    {
        if (plan.Snapshot.QuestionBankMode != QuestionBankMode.SharedModule)
        {
            return "";
        }
        var bankName = plan.QuestionBank.HasValue
            ? plan.QuestionBank.ValueOrThrow.Name
            : TargetQuestionBankName(plan.Request);
        return $" in Question Bank '{bankName}'";
    }

    private static BaseCategoryPath LanguageBaseCategory(MoodleApplyRequest request)
    {
        var configured = request.Quiz.XmlOptions.BaseCategory;
        if (request.Quiz.Languages.Count == 1)
        {
            return configured;
        }
        // Question ids are shared between languages, so each language needs its own categories.
        return new BaseCategoryPath($"{configured.Value}/{request.Language}");
    }

    private static SetTarget[] TargetSets(Quiz quiz, BaseCategoryPath baseCategory)
    {
        var selector = quiz.XmlOptions.CategoryPathSelector;
        return quiz.QuestionSets
            .Select(set => new SetTarget(Set: set, Category: selector(baseCategory, set)))
            .ToArray();
    }

    private static List<string> ExistingTargetPaths(ApplyTargets targets, HashSet<string> existingPaths)
    {
        var result = new List<string>();
        var candidates = targets.Sets
            .Select(set => set.Category.Value)
            .Prepend(targets.BaseCategory.Value)
            .Distinct(CategoryPaths.Comparer);
        foreach (var candidate in candidates)
        {
            if (existingPaths.Contains(candidate))
            {
                result.Add(candidate);
            }
        }
        return result;
    }

    private static BaseCategoryPath FreshBaseCategory(
        Quiz quiz,
        BaseCategoryPath original,
        HashSet<string> existingPaths)
    {
        var separator = CategoryPaths.LastUnescapedSeparator(original.Value);
        var parent = separator < 0 ? "" : original.Value[..(separator + 1)];
        var name = original.Value[(separator + 1)..];
        for (var copyNumber = 2; copyNumber <= MaximumCopyNumber; copyNumber++)
        {
            var copyName = CopyName(name: name, copyNumber: copyNumber);
            var candidate = new BaseCategoryPath($"{parent}{copyName}");
            var sets = TargetSets(quiz, candidate);
            var targets = new ApplyTargets(BaseCategory: candidate, Sets: sets, Quizzes: []);
            var collisions = ExistingTargetPaths(targets, existingPaths);
            if (collisions.Count == 0)
            {
                return candidate;
            }
        }
        throw new FreshNameUnavailableException(original.Value);
    }

    private static List<PlannedQuestion> PlanQuestions(
        CategoryPathSelector selector,
        ApplyTargets targets,
        BaseCategoryPath effectiveBase,
        PreflightSnapshot snapshot,
        ConflictPolicy policy,
        List<DetectedConflict> conflicts)
    {
        var categoryPaths = snapshot.Categories.ToDictionary(
            keySelector: category => category.Ref,
            elementSelector: category => category.Path);
        var candidates = snapshot.Questions
            .Where(question => targets.Contains(categoryPaths[question.Category]))
            .ToArray();
        var result = new List<PlannedQuestion>();
        var duplicates = new List<string>();
        var skipDuplicates = policy[ConflictKind.DuplicateQuestions] == ConflictResolution.Skip;
        foreach (var setTarget in targets.Sets)
        {
            // The XML export re-runs the selector against the effective base, so the plan does too.
            var effectiveCategory = selector(effectiveBase, setTarget.Set);
            foreach (var question in setTarget.Set.Questions)
            {
                var duplicate = FindDuplicate(question, candidates);
                if (duplicate is null)
                {
                    result.Add(new PlannedQuestion(
                        Question: question,
                        Category: effectiveCategory,
                        ExistingQuestion: OptionalMoodleQuestionId.Null));
                    continue;
                }
                var existingPath = categoryPaths[duplicate.Category];
                Debug.Assert(question.IdNumber.HasValue, "Built quiz questions always have an idnumber.");
                var idNumber = question.IdNumber.Value.Value;
                var hiddenSuffix = duplicate.IsHidden ? " [hidden]" : "";
                var existingQuestion = $"question {duplicate.Id.Value} '{duplicate.Name}'{hiddenSuffix} in '{existingPath.Value}'";
                var description = $"{question.Name} ({idNumber}) matches {existingQuestion}";
                duplicates.Add(description);
                if (skipDuplicates)
                {
                    result.Add(new PlannedQuestion(
                        Question: question,
                        Category: existingPath,
                        ExistingQuestion: duplicate.Id));
                    continue;
                }
                result.Add(new PlannedQuestion(
                    Question: question,
                    Category: effectiveCategory,
                    ExistingQuestion: OptionalMoodleQuestionId.Null));
            }
        }
        if (duplicates.Count > 0)
        {
            conflicts.Add(new DetectedConflict(
                Kind: ConflictKind.DuplicateQuestions,
                Resolution: policy[ConflictKind.DuplicateQuestions],
                Items: duplicates));
        }
        return result;
    }

    private static ExistingQuestion? FindDuplicate(QuizQuestion question, ExistingQuestion[] candidates)
    {
        Debug.Assert(question.IdNumber.HasValue, "Built quiz questions always have an idnumber.");
        var idNumber = question.IdNumber.Value.Value;
        var byIdNumber = candidates.FirstOrDefault(existing =>
        {
            if (!existing.IdNumber.HasValue)
            {
                return false;
            }
            var existingIdNumber = existing.IdNumber.Value.Value;
            if (!string.Equals(existingIdNumber, idNumber, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        });
        if (byIdNumber is not null)
        {
            return byIdNumber;
        }
        var byName = candidates.FirstOrDefault(
            existing => string.Equals(existing.Name, question.Name, StringComparison.OrdinalIgnoreCase));
        return byName;
    }

    private static List<PlannedCategory> CategoriesToCreate(
        List<PlannedQuestion> questions,
        HashSet<string> existingPaths)
    {
        var result = new List<PlannedCategory>();
        var planned = new HashSet<string>(CategoryPaths.Comparer);
        var importedCategories = questions
            .Where(question => question.IsImported)
            .Select(question => question.Category);
        foreach (var category in importedCategories)
        {
            var segments = CategoryPaths.SplitSegments(category.Value);
            for (var length = 1; length <= segments.Count; length++)
            {
                var path = string.Join(separator: "/", values: segments.Take(length));
                if (existingPaths.Contains(path))
                {
                    continue;
                }
                if (!planned.Add(path))
                {
                    continue;
                }
                var fullPath = new FullCategoryPath(path);
                result.Add(new PlannedCategory(fullPath));
            }
        }
        return result;
    }

    private static List<ApplyBlocker> Blockers(
        MoodleApplyRequest request,
        PreflightSnapshot snapshot,
        List<DetectedConflict> conflicts,
        List<PlannedQuestion> questions)
    {
        var blockers = new List<ApplyBlocker>();
        foreach (var conflict in conflicts)
        {
            if (conflict.Resolution != ConflictResolution.Abort)
            {
                continue;
            }
            blockers.Add(new ApplyBlocker(
                Kind: ApplyBlockerKind.ConflictAborted,
                Message: $"{conflict.Kind} conflict is resolved with Abort."));
        }
        var existingById = snapshot.Questions.ToDictionary(
            keySelector: question => question.Id,
            elementSelector: question => question);
        var reused = questions.Where(question => !question.IsImported).ToArray();
        foreach (var planned in reused)
        {
            var existing = existingById[planned.ExistingQuestion.ValueOrThrow];
            if (!existing.IsHidden)
            {
                continue;
            }
            blockers.Add(new ApplyBlocker(
                Kind: ApplyBlockerKind.HiddenQuestionCannotBeReused,
                Message: $"Existing question {existing.Id.Value} '{existing.Name}' is hidden and cannot be reused in a quiz."));
        }
        foreach (var group in reused.GroupBy(planned => planned.ExistingQuestion.ValueOrThrow))
        {
            var matched = group.ToArray();
            if (matched.Length <= 1)
            {
                continue;
            }
            var existing = existingById[group.Key];
            var names = string.Join(
                separator: ", ",
                values: matched.Select(planned => $"'{planned.Question.Name}'"));
            blockers.Add(new ApplyBlocker(
                Kind: ApplyBlockerKind.DuplicateReusedQuestion,
                Message: $"Multiple planned questions ({names}) match the same existing question {existing.Id.Value} '{existing.Name}'; Moodle cannot add the same question twice."));
        }
        if (questions.Count == 0)
        {
            blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.EmptyQuiz, Message: "The quiz has no questions."));
        }
        var settings = request.Settings;
        if (settings.RandomQuestionsPerCategory.HasValue)
        {
            AddRandomSelectionBlockers(
                count: settings.RandomQuestionsPerCategory.ValueOrThrow,
                questions: questions,
                blockers: blockers);
        }
        return blockers;
    }

    private static void AddQuizBlockers(IReadOnlyList<RequestedQuiz> quizzes, List<ApplyBlocker> blockers)
    {
        void AddInvalidSettings(string message)
        {
            blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.InvalidSettings, Message: message));
        }

        foreach (var quiz in quizzes)
        {
            var openTime = quiz.Settings.OpenTime;
            var closeTime = quiz.Settings.CloseTime;
            if (openTime.HasValue && closeTime.HasValue)
            {
                if (closeTime.ValueOrThrow.Value <= openTime.ValueOrThrow.Value)
                {
                    AddInvalidSettings($"The close time of quiz '{quiz.Title}' must be after its open time.");
                }
            }
            if (quiz.Settings.Visibility == QuizVisibility.HiddenUntilOpen && !openTime.HasValue)
            {
                AddInvalidSettings($"Quiz '{quiz.Title}' is hidden until it opens, but has no open time.");
            }
        }
        var duplicateTitles = quizzes
            .GroupBy(quiz => MoodleNames.Normalize(quiz.Title), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1);
        foreach (var group in duplicateTitles)
        {
            var count = group.Count();
            AddInvalidSettings($"{count} targets have the same quiz title '{group.Key}'.");
        }
    }

    private static void AddTitleLengthBlockers(IReadOnlyList<string> titles, List<ApplyBlocker> blockers)
    {
        foreach (var title in titles)
        {
            if (title.Length <= MaximumQuizTitleLength)
            {
                continue;
            }
            blockers.Add(new ApplyBlocker(
                Kind: ApplyBlockerKind.InvalidSettings,
                Message: $"Quiz title '{title}' is longer than {MaximumQuizTitleLength} characters."));
        }
    }

    private static void AddRandomSelectionBlockers(
        RandomQuestionCount count,
        List<PlannedQuestion> questions,
        List<ApplyBlocker> blockers)
    {
        if (questions.Any(question => !question.IsImported))
        {
            blockers.Add(new ApplyBlocker(
                Kind: ApplyBlockerKind.RandomSelectionWithReusedQuestions,
                Message: "Random selection draws only from new categories; it cannot reuse skipped questions."));
        }
        var categorySizes = questions
            .Where(question => question.IsImported)
            .GroupBy(question => question.Category.Value, CategoryPaths.Comparer);
        foreach (var category in categorySizes)
        {
            var size = category.Count();
            if (size >= count.Value)
            {
                continue;
            }
            blockers.Add(new ApplyBlocker(
                Kind: ApplyBlockerKind.NotEnoughQuestionsForRandomSelection,
                Message: $"Category '{category.Key}' has {size} question(s); cannot draw {count.Value} at random."));
        }
    }

    private static string FreshQuizTitle(string title, IReadOnlyList<string> takenTitles)
    {
        for (var copyNumber = 2; copyNumber <= MaximumCopyNumber; copyNumber++)
        {
            var candidate = CopyName(name: title, copyNumber: copyNumber);
            if (!takenTitles.Any(taken => TitlesEqual(first: taken, second: candidate)))
            {
                return candidate;
            }
        }
        throw new FreshNameUnavailableException(title);
    }

    private static string CopyName(string name, int copyNumber)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{name} ({copyNumber})");
    }

    /// <summary>Moodle Quiz titles match ignoring case and repeated or surrounding whitespace.</summary>
    public static bool TitlesEqual(string first, string second) => MoodleNames.Equal(first: first, second: second);

    private static string DescribeQuiz(ExistingQuiz quiz)
    {
        var editability = EditabilityDescriptions[quiz.Editability];
        return $"'{quiz.Title}' (cmid {quiz.Id.Value}, {editability})";
    }

    private static OptionalPlannedSection ResolveSection(
        MoodleSectionSelector selector,
        IReadOnlyList<ExistingSection> sections,
        List<ApplyBlocker> blockers)
    {
        if (sections.Count == 0)
        {
            if (selector.Kind == MoodleSectionSelectorKind.Number)
            {
                return new PlannedSection(
                    Number: selector.Number,
                    Id: OptionalMoodleSectionId.Null,
                    Name: "");
            }
            var requested = selector.Describe();
            var message = $"Course {requested} could not be resolved because no course sections were read from the course page.";
            blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.SectionNotFound, Message: message));
            return OptionalPlannedSection.Null;
        }
        switch (selector.Kind)
        {
            case MoodleSectionSelectorKind.Number:
                {
                    var match = sections.FirstOrDefault(section => section.Number == selector.Number);
                    if (match is not null)
                    {
                        return ToPlannedSection(match);
                    }
                    var available = FormatSections(sections);
                    var message = $"Course section {selector.Number.Value} was not found. Available sections: {available}.";
                    blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.SectionNotFound, Message: message));
                    return OptionalPlannedSection.Null;
                }
            case MoodleSectionSelectorKind.Id:
                {
                    var match = sections.FirstOrDefault(section => section.Id == selector.Id);
                    if (match is not null)
                    {
                        return ToPlannedSection(match);
                    }
                    var available = FormatSections(sections);
                    var message = $"Course section with id {selector.Id.Value} was not found. Available sections: {available}.";
                    blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.SectionNotFound, Message: message));
                    return OptionalPlannedSection.Null;
                }
            case MoodleSectionSelectorKind.Name:
                {
                    var matches = sections
                        .Where(section => MoodleNames.Equal(first: section.Name, second: selector.Name))
                        .ToArray();
                    if (matches.Length == 1)
                    {
                        return ToPlannedSection(matches[0]);
                    }
                    if (matches.Length == 0)
                    {
                        var available = FormatSections(sections);
                        var message = $"Course section named '{selector.Name}' was not found. Available sections: {available}.";
                        blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.SectionNotFound, Message: message));
                        return OptionalPlannedSection.Null;
                    }
                    var matching = FormatSections(matches);
                    var ambiguousMessage =
                        $"Multiple course sections match name '{selector.Name}': {matching}. Select one by number (--section) or id (--section-id).";
                    blockers.Add(new ApplyBlocker(Kind: ApplyBlockerKind.AmbiguousSectionName, Message: ambiguousMessage));
                    return OptionalPlannedSection.Null;
                }
            default:
            {
                throw new UnreachableException();
            }
        }
    }

    private static PlannedSection ToPlannedSection(ExistingSection section)
    {
        return new PlannedSection(
            Number: section.Number,
            Id: section.Id,
            Name: MoodleNames.Normalize(section.Name));
    }

    private static string FormatSections(IReadOnlyList<ExistingSection> sections)
    {
        var shown = sections
            .Take(MaximumListedSections)
            .Select(section => ToPlannedSection(section).Describe());
        var list = string.Join(separator: ", ", values: shown);
        if (sections.Count > MaximumListedSections)
        {
            var remaining = sections.Count - MaximumListedSections;
            return string.Create(CultureInfo.InvariantCulture, $"{list}, and {remaining} more");
        }
        return list;
    }
}

/// <summary>Every "name (n)" copy name up to a sanity limit is already taken.</summary>
public sealed class FreshNameUnavailableException(string originalName) : InvalidOperationException
{
    public string OriginalName { get; } = originalName;

    public override string Message
    {
        get
        {
            const string SelectorHint =
                "For categories, check that the quiz's CategoryPathSelector places Question Sets inside the base category.";
            return $"Could not find a free copy name for '{OriginalName}'. {SelectorHint}";
        }
    }
}
