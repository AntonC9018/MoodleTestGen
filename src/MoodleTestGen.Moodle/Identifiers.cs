using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Anton.Utilities.Wrappers;

namespace MoodleTestGen.Moodle;

/// <summary>The database id of a Moodle course (<c>course/view.php?id=</c>).</summary>
[Wrapper(OptionalType = typeof(OptionalMoodleCourseId))]
public readonly partial record struct MoodleCourseId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 1)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Course ids start at 2; id 1 is the site front page.");
        }
        return value;
    }
}

public readonly partial record struct OptionalMoodleCourseId;

/// <summary>The database id of a Moodle context.</summary>
[Wrapper(OptionalType = typeof(OptionalMoodleContextId))]
public readonly partial record struct MoodleContextId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle context ids are positive.");
        }
        return value;
    }
}

public readonly partial record struct OptionalMoodleContextId;

/// <summary>The database id of a Moodle question bank category.</summary>
[Wrapper]
public readonly partial record struct MoodleCategoryId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle category ids are positive.");
        }
        return value;
    }
}

/// <summary>The database id of a Moodle question (one version of a question bank entry).</summary>
[Wrapper(OptionalType = typeof(OptionalMoodleQuestionId))]
public readonly partial record struct MoodleQuestionId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle question ids are positive.");
        }
        return value;
    }
}

public readonly partial record struct OptionalMoodleQuestionId;

/// <summary>The course module id of an activity (<c>mod/quiz/view.php?id=</c>).</summary>
[Wrapper(OptionalType = typeof(OptionalMoodleCourseModuleId))]
public readonly partial record struct MoodleCourseModuleId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle course module ids are positive.");
        }
        return value;
    }
}

public readonly partial record struct OptionalMoodleCourseModuleId;

/// <summary>The database id of a course group.</summary>
[Wrapper(OptionalType = typeof(OptionalMoodleGroupId))]
public readonly partial record struct MoodleGroupId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle group ids are positive.");
        }
        return value;
    }
}

public readonly partial record struct OptionalMoodleGroupId;

/// <summary>The database id of a cohort, which some translations call a global group.</summary>
[Wrapper]
public readonly partial record struct MoodleCohortId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle cohort ids are positive.");
        }
        return value;
    }
}

/// <summary>The database id of a role, e.g. Student.</summary>
[Wrapper]
public readonly partial record struct MoodleRoleId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle role ids are positive.");
        }
        return value;
    }
}

/// <summary>The database id of a course's enrolment method instance (<c>enrol.id</c>).</summary>
[Wrapper]
public readonly partial record struct MoodleEnrolmentId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle enrolment ids are positive.");
        }
        return value;
    }
}

/// <summary>Whether a Question Bank lives in the course context (Moodle 4.1–4.5) or a shared <c>mod_qbank</c> module (Moodle 5.0+).</summary>
public enum QuestionBankLocationKind
{
    Course,
    Module,
}

/// <summary>
/// Identifies a Question Bank and its Moodle context: either the course bank (<c>courseid</c>,
/// Moodle 4.1–4.5) or a shared <c>mod_qbank</c> activity (<c>cmid</c>, Moodle 5.0+).
/// </summary>
public readonly record struct QuestionBankLocation
{
    private readonly QuestionBankLocationKind _kind;
    private readonly int _id;
    private readonly MoodleContextId _context;

    private QuestionBankLocation(QuestionBankLocationKind kind, int id, MoodleContextId context)
    {
        _kind = kind;
        _id = id;
        _context = context;
    }

    public QuestionBankLocationKind Kind
    {
        get
        {
            ThrowIfUninitialized();
            return _kind;
        }
    }

    public MoodleContextId Context
    {
        get
        {
            ThrowIfUninitialized();
            return _context;
        }
    }

    public MoodleCourseId CourseId
    {
        get
        {
            ThrowIfUninitialized();
            if (_kind != QuestionBankLocationKind.Course)
            {
                throw new InvalidOperationException("This question bank location refers to a module bank, not a course bank.");
            }
            return new MoodleCourseId(_id);
        }
    }

    public MoodleCourseModuleId ModuleId
    {
        get
        {
            ThrowIfUninitialized();
            if (_kind != QuestionBankLocationKind.Module)
            {
                throw new InvalidOperationException("This question bank location refers to a course bank, not a module bank.");
            }
            return new MoodleCourseModuleId(_id);
        }
    }

    public static QuestionBankLocation ForCourse(MoodleCourseId courseId, MoodleContextId contextId)
    {
        return new(kind: QuestionBankLocationKind.Course, id: courseId.Value, context: contextId);
    }

    public static QuestionBankLocation ForModule(MoodleCourseModuleId moduleId, MoodleContextId contextId)
    {
        return new(kind: QuestionBankLocationKind.Module, id: moduleId.Value, context: contextId);
    }

    private void ThrowIfUninitialized()
    {
        if (_id == 0)
        {
            throw new InvalidOperationException(
                "QuestionBankLocation is uninitialized. Construct it via ForCourse or ForModule.");
        }
    }
}

/// <summary>
/// A question bank category together with its context, as Moodle encodes it in <c>cat</c> query
/// parameters and category <c>select</c> values: <c>"{categoryId},{contextId}"</c>.
/// </summary>
public readonly record struct MoodleCategoryRef(MoodleCategoryId Category, MoodleContextId Context)
{
    public string ToQueryValue()
    {
        return string.Create(CultureInfo.InvariantCulture, $"{Category.Value},{Context.Value}");
    }

    public static MoodleCategoryRef Parse(string value)
    {
        var parts = value.Split(',');
        if (parts.Length != 2)
        {
            throw new FormatException("Expected a Moodle category value '<categoryId>,<contextId>'.");
        }
        var categoryParsed = int.TryParse(
            s: parts[0],
            style: NumberStyles.Integer,
            provider: CultureInfo.InvariantCulture,
            result: out var category);
        var contextParsed = int.TryParse(
            s: parts[1],
            style: NumberStyles.Integer,
            provider: CultureInfo.InvariantCulture,
            result: out var context);
        if (!categoryParsed || category <= 0)
        {
            throw new FormatException(
                "Expected positive integers in Moodle category value '<categoryId>,<contextId>'.");
        }
        if (!contextParsed || context <= 0)
        {
            throw new FormatException(
                "Expected positive integers in Moodle category value '<categoryId>,<contextId>'.");
        }
        var categoryId = new MoodleCategoryId(category);
        var contextId = new MoodleContextId(context);
        return new(Category: categoryId, Context: contextId);
    }
}

/// <summary>The number of a course section; <c>0</c> is the section at the top of the course page.</summary>
[Wrapper]
public readonly partial record struct MoodleCourseSection(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Course section numbers start at 0.");
        }
        return value;
    }
}

/// <summary>The database id of a Moodle course section (<c>course_sections.id</c>, e.g. <c>course/section.php?id=</c>).</summary>
[Wrapper(OptionalType = typeof(OptionalMoodleSectionId))]
public readonly partial record struct MoodleSectionId(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle section ids are positive.");
        }
        return value;
    }
}

public readonly partial record struct OptionalMoodleSectionId;

/// <summary>How a <see cref="MoodleSectionSelector"/> identifies a target course section.</summary>
public enum MoodleSectionSelectorKind
{
    Number,
    Id,
    Name,
}

/// <summary>
/// Selects the course section that receives a new Moodle Quiz, by 0-based section number,
/// database section id (<c>course_sections.id</c>), or rendered section name.
/// </summary>
public readonly record struct MoodleSectionSelector
{
    private readonly int _numberOrId;
    private readonly string? _name;

    private MoodleSectionSelector(MoodleSectionSelectorKind kind, int numberOrId, string? name)
    {
        Kind = kind;
        _numberOrId = numberOrId;
        _name = name;
    }

    public MoodleSectionSelectorKind Kind { get; }

    public MoodleCourseSection Number
    {
        get
        {
            if (Kind != MoodleSectionSelectorKind.Number)
            {
                throw new InvalidOperationException("This section selector does not select by section number.");
            }
            return new MoodleCourseSection(_numberOrId);
        }
    }

    public MoodleSectionId Id
    {
        get
        {
            if (Kind != MoodleSectionSelectorKind.Id)
            {
                throw new InvalidOperationException("This section selector does not select by section id.");
            }
            return new MoodleSectionId(_numberOrId);
        }
    }

    public string Name
    {
        get
        {
            if (Kind != MoodleSectionSelectorKind.Name)
            {
                throw new InvalidOperationException("This section selector does not select by section name.");
            }
            Debug.Assert(_name is not null, "A Name section selector must store a non-null section name.");
            return _name;
        }
    }

    /// <summary>Section 0, the top section of the course page.</summary>
    public static MoodleSectionSelector Default => ByNumber(new MoodleCourseSection(0));

    public static MoodleSectionSelector ByNumber(MoodleCourseSection number)
    {
        return new(kind: MoodleSectionSelectorKind.Number, numberOrId: number.Value, name: null);
    }

    public static MoodleSectionSelector ById(MoodleSectionId id)
    {
        return new(kind: MoodleSectionSelectorKind.Id, numberOrId: id.Value, name: null);
    }

    public static MoodleSectionSelector ByName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var normalized = CourseSectionNames.Normalize(name);
        return new(kind: MoodleSectionSelectorKind.Name, numberOrId: 0, name: normalized);
    }

    public static implicit operator MoodleSectionSelector(MoodleCourseSection number) => ByNumber(number);

    public static implicit operator MoodleSectionSelector(MoodleSectionId id) => ById(id);

    public string Describe()
    {
        return Kind switch
        {
            MoodleSectionSelectorKind.Number => string.Create(CultureInfo.InvariantCulture, $"section {Number.Value}"),
            MoodleSectionSelectorKind.Id => string.Create(CultureInfo.InvariantCulture, $"section id {Id.Value}"),
            MoodleSectionSelectorKind.Name => $"section named '{Name}'",
            _ => throw new UnreachableException(),
        };
    }
}

internal static partial class CourseSectionNames
{
    /// <summary>Trims and collapses runs of whitespace to a single space.</summary>
    public static string Normalize(string value)
    {
        var collapsed = WhitespaceRunPattern().Replace(input: value, replacement: " ");
        return collapsed.Trim();
    }

    /// <summary>Section names match case-insensitively after whitespace normalization.</summary>
    public static bool Equal(string first, string second)
    {
        var normalizedFirst = Normalize(first);
        var normalizedSecond = Normalize(second);
        return string.Equals(normalizedFirst, normalizedSecond, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRunPattern();
}

internal static class QuestionBankNames
{
    /// <summary>
    /// Matches Moodle's <c>core_question\local\bank\question_bank_helper::BANK_NAME_MAX_LENGTH</c>.
    /// Checked against <see cref="string.Length"/> (UTF-16 code units) because Moodle's QuickForm
    /// client-side <c>maxlength</c> rule (<c>HTML_QuickForm_Rule_Range</c>) tests JS <c>.length &gt; 255</c>
    /// before form submission, which is at least as strict as PHP <c>core_text::strlen</c>.
    /// </summary>
    public const int MaxLength = 255;

    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>Trims and collapses runs of whitespace to a single space.</summary>
    public static string Normalize(string value) => CourseSectionNames.Normalize(value);

    /// <summary>Shared Question Bank names match case-insensitively after whitespace normalization.</summary>
    public static bool Equal(string first, string second) => CourseSectionNames.Equal(first: first, second: second);

    /// <summary>
    /// Moodle's <c>mod_qbank</c> form saves names with <c>PARAM_TEXT</c> and renders them via
    /// <c>format_string</c>, which strips HTML tags (<c>&lt;...&gt;</c>) and rewrites <c>{mlang}</c>
    /// filter blocks so the created bank would not match the requested name on read-back.
    /// </summary>
    public static bool ContainsUnsupportedMarkup(string value)
    {
        if (value.Contains('<', StringComparison.Ordinal))
        {
            return true;
        }
        if (value.Contains('>', StringComparison.Ordinal))
        {
            return true;
        }
        if (value.Contains("{mlang", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }
}

/// <summary>Normalized, case-insensitive lookup key for a shared Question Bank name.</summary>
internal readonly record struct QuestionBankNameKey(string Normalized)
{
    public static QuestionBankNameKey Empty { get; } = new("");

    public static QuestionBankNameKey From(string name)
    {
        return new QuestionBankNameKey(QuestionBankNames.Normalize(name));
    }

    public bool Equals(QuestionBankNameKey other)
    {
        return QuestionBankNames.Comparer.Equals(Normalized, other.Normalized);
    }

    public override int GetHashCode()
    {
        return QuestionBankNames.Comparer.GetHashCode(Normalized);
    }
}
