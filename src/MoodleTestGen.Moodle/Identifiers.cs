using System.Globalization;
using Anton.Utilities.Wrappers;

namespace MoodleTestGen.Moodle;

/// <summary>The database id of a Moodle course (<c>course/view.php?id=</c>).</summary>
[Wrapper]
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
[Wrapper]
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
