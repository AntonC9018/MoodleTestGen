using System.Globalization;
using System.Runtime.CompilerServices;

namespace MoodleTestGen.Moodle;

/// <summary>What <c>moodle apply</c> should create for one language of a Quiz.</summary>
public sealed record MoodleApplyRequest
{
    public required Quiz Quiz { get; init; }
    public required Language Language { get; init; }
    public required MoodleCourseId CourseId { get; init; }
    public required string QuizTitle { get; init; }

    /// <summary>The course section selector that receives the new Moodle Quiz; defaults to section 0.</summary>
    public MoodleSectionSelector Section { get; init; } = MoodleSectionSelector.Default;

    /// <summary>
    /// Optional Moodle 5.0+ shared Question Bank name. When <c>null</c>, defaults to <see cref="QuizTitle"/>.
    /// Ignored on Moodle 4.1–4.5 sites that use the course Question Bank.
    /// </summary>
    public string? QuestionBankName
    {
        get;
        init
        {
            if (value is not null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(value);
            }
            field = value;
        }
    }

    public MoodleQuizSettings Settings { get; init; } = new();
    public ConflictPolicy ConflictPolicy { get; init; } = ConflictPolicy.AbortOnAnyConflict;

    /// <summary>
    /// The student groups that each get their own Moodle Quiz with the same questions. Empty creates
    /// one Moodle Quiz for the whole course.
    /// </summary>
    public IReadOnlyList<MoodleQuizTarget> Targets { get; init; } = [];

    /// <summary>
    /// Whether students of a target's cohort who are not in the course yet are enrolled in it.
    /// Otherwise a new course group only gets the students who are already enrolled.
    /// </summary>
    public bool EnrolStudents { get; init; }

    /// <summary>The Quiz name, followed by the language for multilingual quizzes.</summary>
    public static string DefaultQuizTitle(Quiz quiz, Language language)
    {
        if (quiz.Languages.Count == 1)
        {
            return quiz.Name;
        }
        var languageCode = language.ToString().ToUpperInvariant();
        return string.Create(CultureInfo.InvariantCulture, $"{quiz.Name} ({languageCode})");
    }
}

/// <summary>The categories and Moodle Quizzes that a request targets before conflicts are resolved.</summary>
public sealed record ApplyTargets(
    BaseCategoryPath BaseCategory,
    IReadOnlyList<SetTarget> Sets,
    IReadOnlyList<RequestedQuiz> Quizzes)
{
    /// <summary>Whether <paramref name="path"/> is the base category, below it, or a set category.</summary>
    public bool Contains(FullCategoryPath path)
    {
        var basePath = BaseCategory.Value;
        if (CategoryPaths.Equal(first: path.Value, second: basePath))
        {
            return true;
        }
        if (CategoryPaths.IsDescendantOf(candidate: path.Value, ancestor: basePath))
        {
            return true;
        }
        if (Sets.Any(set => CategoryPaths.Equal(first: set.Category.Value, second: path.Value)))
        {
            return true;
        }
        return false;
    }
}

public sealed record SetTarget(QuestionSet Set, FullCategoryPath Category);

/// <summary>One Moodle Quiz of a request, with the settings of its target merged in.</summary>
public sealed record RequestedQuiz(
    string Title,
    MoodleQuizSettings Settings,
    OptionalMoodleGroupName Group);

/// <summary>A conflict found during preflight, with the resolution the plan applies.</summary>
public sealed record DetectedConflict(
    ConflictKind Kind,
    ConflictResolution Resolution,
    IReadOnlyList<string> Items);

public enum ApplyBlockerKind
{
    /// <summary>A conflict is resolved with <see cref="ConflictResolution.Abort"/>.</summary>
    ConflictAborted,
    InvalidSettings,
    EmptyQuiz,
    /// <summary>A duplicate question resolved with Skip is hidden, so Moodle's quiz-bank dialog will not offer it.</summary>
    HiddenQuestionCannotBeReused,
    /// <summary>Multiple planned questions matched the same existing Moodle question under Skip.</summary>
    DuplicateReusedQuestion,
    /// <summary>Random selection only draws from the new categories, so it cannot reuse skipped questions.</summary>
    RandomSelectionWithReusedQuestions,
    NotEnoughQuestionsForRandomSelection,
    /// <summary>The requested course section number, id, or name does not exist in the course.</summary>
    SectionNotFound,
    /// <summary>Multiple course sections match the requested section name.</summary>
    AmbiguousSectionName,
    /// <summary>Multiple shared Question Banks match the target bank name on Moodle 5.0+.</summary>
    AmbiguousQuestionBank,
    /// <summary>No course group and no cohort has the name of a target, or the ones that do are unusable.</summary>
    GroupNotFound,
    /// <summary>Multiple course groups or cohorts have the name of a target.</summary>
    AmbiguousGroup,
    /// <summary>The target's course group would have no students.</summary>
    EmptyGroup,
    /// <summary>The user cannot enrol students manually in the course.</summary>
    EnrolmentUnavailable,
}

public sealed record ApplyBlocker(ApplyBlockerKind Kind, string Message);

/// <summary>The target course section resolved during planning.</summary>
public readonly record struct PlannedSection(
    MoodleCourseSection Number,
    OptionalMoodleSectionId Id,
    string Name)
{
    public string Describe()
    {
        if (Id.HasValue && Name.Length > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{Number.Value} (id {Id.ValueOrThrow.Value}, '{Name}')");
        }
        if (Id.HasValue)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{Number.Value} (id {Id.ValueOrThrow.Value})");
        }
        if (Name.Length > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{Number.Value} ('{Name}')");
        }
        return Number.Value.ToString(CultureInfo.InvariantCulture);
    }
}

public readonly record struct OptionalPlannedSection
{
    private readonly PlannedSection _value;

    private OptionalPlannedSection(PlannedSection value, bool hasValue)
    {
        _value = value;
        HasValue = hasValue;
    }

    public bool HasValue { get; }

    public PlannedSection ValueOrThrow
    {
        get
        {
            if (!HasValue)
            {
                throw new InvalidOperationException("No course section was resolved for this plan.");
            }
            return _value;
        }
    }

    public static OptionalPlannedSection Null => default;

    public static OptionalPlannedSection Some(PlannedSection value) => new(value: value, hasValue: true);

    public static implicit operator OptionalPlannedSection(PlannedSection value) => Some(value);
}

/// <summary>The Moodle 5.0+ shared <c>mod_qbank</c> Question Bank resolved or planned for an apply.</summary>
public readonly record struct PlannedQuestionBank(
    string Name,
    OptionalMoodleCourseModuleId ExistingId)
{
    public bool WillCreate => !ExistingId.HasValue;
}

public readonly record struct OptionalPlannedQuestionBank
{
    private readonly PlannedQuestionBank _value;

    private OptionalPlannedQuestionBank(PlannedQuestionBank value, bool hasValue)
    {
        _value = value;
        HasValue = hasValue;
    }

    public bool HasValue { get; }

    public PlannedQuestionBank ValueOrThrow
    {
        get
        {
            if (!HasValue)
            {
                throw new InvalidOperationException("No shared Question Bank was planned for this apply.");
            }
            return _value;
        }
    }

    public static OptionalPlannedQuestionBank Null => default;

    public static OptionalPlannedQuestionBank Some(PlannedQuestionBank value) => new(value: value, hasValue: true);

    public static implicit operator OptionalPlannedQuestionBank(PlannedQuestionBank value) => Some(value);
}

public sealed record PlannedQuestion(
    QuizQuestion Question,
    FullCategoryPath Category,
    OptionalMoodleQuestionId ExistingQuestion)
{
    public bool IsImported => !ExistingQuestion.HasValue;
}

public enum PlannedGroupSource
{
    /// <summary>Planning was blocked before it found where the group comes from.</summary>
    Unresolved,
    ExistingGroup,
    Cohort,
}

/// <summary>The course group that a planned Moodle Quiz is restricted to.</summary>
public sealed record PlannedGroup
{
    private readonly ExistingGroup? _group;
    private readonly ExistingCohort? _cohort;

    private PlannedGroup(MoodleGroupName name, ExistingGroup? group = null, ExistingCohort? cohort = null)
    {
        Name = name;
        _group = group;
        _cohort = cohort;
    }

    public MoodleGroupName Name { get; }

    public PlannedGroupSource Source
    {
        get
        {
            if (_group is not null)
            {
                return PlannedGroupSource.ExistingGroup;
            }
            if (_cohort is not null)
            {
                return PlannedGroupSource.Cohort;
            }
            return PlannedGroupSource.Unresolved;
        }
    }

    public ExistingGroup Group =>
        _group ?? throw new InvalidOperationException("The planned group does not exist in the course yet.");

    /// <summary>The cohort whose enrolled students are added to the new course group.</summary>
    public ExistingCohort Cohort =>
        _cohort ?? throw new InvalidOperationException("The planned group is not created from a cohort.");

    public static PlannedGroup Unresolved(MoodleGroupName name) => new(name);

    public static PlannedGroup Existing(MoodleGroupName name, ExistingGroup group) => new(name, group: group);

    public static PlannedGroup FromCohort(MoodleGroupName name, ExistingCohort cohort) => new(name, cohort: cohort);
}

/// <summary>One Moodle Quiz to create.</summary>
/// <param name="Title">The effective title, renamed when an existing one is resolved with CreateNew.</param>
/// <param name="Settings">The requested settings with the overrides of the target.</param>
/// <param name="Group">The only students that see the quiz; null for the whole course.</param>
public sealed record PlannedQuiz(string Title, MoodleQuizSettings Settings, PlannedGroup? Group);

/// <summary>A category that does not exist yet. Listed parents first.</summary>
public sealed record PlannedCategory(FullCategoryPath Path);

/// <summary>The outcome of planning: what to create, and whatever blocks the apply.</summary>
public sealed record ApplyPlan
{
    private static readonly ConditionalWeakTable<ApplyPlan, object> AppliedPlans = new();
    private static readonly object AppliedMarker = new();

    public required MoodleApplyRequest Request { get; init; }
    public required PreflightSnapshot Snapshot { get; init; }
    public required IReadOnlyList<DetectedConflict> Conflicts { get; init; }
    public required IReadOnlyList<ApplyBlocker> Blockers { get; init; }

    /// <summary>The effective base category, renamed when an existing one is resolved with CreateNew.</summary>
    public required BaseCategoryPath BaseCategory { get; init; }

    public required IReadOnlyList<PlannedCategory> CategoriesToCreate { get; init; }
    public required IReadOnlyList<PlannedQuestion> Questions { get; init; }

    /// <summary>The Moodle Quizzes to create: one for each target, or a single one without targets.</summary>
    public required IReadOnlyList<PlannedQuiz> Quizzes { get; init; }

    /// <summary>The resolved course section, or <see cref="OptionalPlannedSection.Null"/> when section resolution blocked the plan.</summary>
    public OptionalPlannedSection Section { get; init; } = OptionalPlannedSection.Null;

    /// <summary>
    /// The planned shared Question Bank on Moodle 5.0+, or <see cref="OptionalPlannedQuestionBank.Null"/>
    /// on Moodle 4.1–4.5 or when bank resolution was blocked by ambiguity.
    /// </summary>
    public OptionalPlannedQuestionBank QuestionBank { get; init; } = OptionalPlannedQuestionBank.Null;

    public bool IsReady => Blockers.Count == 0;
    public int ImportCount => Questions.Count(question => question.IsImported);
    public int ReuseCount => Questions.Count - ImportCount;

    /// <summary>Atomically claims this plan instance for a single <see cref="MoodleQuizApplier.ApplyAsync"/> run.</summary>
    internal bool TryClaimForApply() => AppliedPlans.TryAdd(this, AppliedMarker);

    /// <summary>The Quiz reduced to imported questions and moved under the effective base category.</summary>
    public Quiz CreateImportQuiz()
    {
        var importedIds = Questions
            .Where(question => question.IsImported)
            .Select(question => question.Question.IdNumber)
            .ToHashSet();
        var sets = new List<QuestionSet>();
        foreach (var set in Request.Quiz.QuestionSets)
        {
            var questions = set.Questions
                .Where(question => importedIds.Contains(question.IdNumber))
                .ToArray();
            if (questions.Length == 0)
            {
                continue;
            }
            var importedSet = set with
            {
                Questions = questions,
            };
            sets.Add(importedSet);
        }
        var xmlOptions = Request.Quiz.XmlOptions with
        {
            BaseCategory = BaseCategory,
        };
        return Request.Quiz with
        {
            QuestionSets = sets,
            XmlOptions = xmlOptions,
        };
    }

    /// <summary>The distinct categories that the Moodle Quiz draws questions from, in Quiz order.</summary>
    public IReadOnlyList<FullCategoryPath> QuestionCategories()
    {
        return Questions
            .Select(question => question.Category)
            .DistinctBy(keySelector: path => path.Value, comparer: CategoryPaths.Comparer)
            .ToArray();
    }
}

internal static class CategoryPaths
{
    /// <summary>
    /// Category names are compared case-insensitively: on MySQL, Moodle's import matches
    /// existing category names case-insensitively, so treating them as distinct is unsafe.
    /// </summary>
    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    public static bool Equal(string first, string second) => Comparer.Equals(first, second);

    /// <summary>
    /// Splits a Moodle category path on unescaped <c>/</c> separators, keeping escaped <c>//</c>
    /// pairs inside each segment.
    /// </summary>
    public static IReadOnlyList<string> SplitSegments(string path)
    {
        var segments = new List<string>();
        var segmentStart = 0;
        var index = 0;
        while (index < path.Length)
        {
            if (path[index] != '/')
            {
                index++;
                continue;
            }
            if (index + 1 < path.Length && path[index + 1] == '/')
            {
                index += 2;
                continue;
            }
            segments.Add(path[segmentStart..index]);
            index++;
            segmentStart = index;
        }
        segments.Add(path[segmentStart..]);
        return segments;
    }

    /// <summary>
    /// Returns the index of the last unescaped <c>/</c> separator, or <c>-1</c> when the path has a
    /// single segment.
    /// </summary>
    public static int LastUnescapedSeparator(string path)
    {
        var lastSeparator = -1;
        var index = 0;
        while (index < path.Length)
        {
            if (path[index] != '/')
            {
                index++;
                continue;
            }
            if (index + 1 < path.Length && path[index + 1] == '/')
            {
                index += 2;
                continue;
            }
            lastSeparator = index;
            index++;
        }
        return lastSeparator;
    }

    /// <summary>
    /// Whether <paramref name="candidate"/> is strictly below <paramref name="ancestor"/> in the
    /// category hierarchy, respecting escaped <c>//</c> inside segment names.
    /// </summary>
    public static bool IsDescendantOf(string candidate, string ancestor)
    {
        var ancestorSegments = SplitSegments(ancestor);
        var candidateSegments = SplitSegments(candidate);
        if (candidateSegments.Count <= ancestorSegments.Count)
        {
            return false;
        }
        for (var i = 0; i < ancestorSegments.Count; i++)
        {
            if (!Equal(first: candidateSegments[i], second: ancestorSegments[i]))
            {
                return false;
            }
        }
        return true;
    }
}
