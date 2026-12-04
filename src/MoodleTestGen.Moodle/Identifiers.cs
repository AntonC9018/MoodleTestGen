using System.Diagnostics;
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
        Debug.Assert(value > 1, "Course ids start at 2; id 1 is the site front page.");
        return value;
    }
}

/// <summary>The database id of a Moodle context.</summary>
[Wrapper]
public readonly partial record struct MoodleContextId(int Value);

/// <summary>The database id of a Moodle question bank category.</summary>
[Wrapper]
public readonly partial record struct MoodleCategoryId(int Value);

/// <summary>The database id of a Moodle question (one version of a question bank entry).</summary>
[Wrapper(OptionalType = typeof(OptionalMoodleQuestionId))]
public readonly partial record struct MoodleQuestionId(int Value);

public readonly partial record struct OptionalMoodleQuestionId;

/// <summary>The course module id of an activity (<c>mod/quiz/view.php?id=</c>).</summary>
[Wrapper]
public readonly partial record struct MoodleCourseModuleId(int Value);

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
        var category = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var context = int.Parse(parts[1], CultureInfo.InvariantCulture);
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
        Debug.Assert(value >= 0, "Course section numbers start at 0.");
        return value;
    }
}
