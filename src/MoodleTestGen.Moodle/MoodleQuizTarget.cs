using Anton.Utilities.Wrappers;

namespace MoodleTestGen.Moodle;

/// <summary>
/// One group of students that gets its own Moodle Quiz. Every target of a request shares the same
/// questions; only the students of <see cref="Group"/> can see the quiz.
/// </summary>
/// <param name="Group">
/// The course group. When the course has no such group, it is created from the cohort ("global
/// group") with the same name or idnumber.
/// </param>
public sealed record MoodleQuizTarget(MoodleGroupName Group)
{
    /// <summary>The Moodle Quiz title. Null appends the group name to the requested title.</summary>
    public string? Title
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

    /// <summary>Overrides <see cref="MoodleQuizSettings.OpenTime"/> for this group.</summary>
    public OptionalMoodleWallClockTime OpenTime { get; init; }

    /// <summary>Overrides <see cref="MoodleQuizSettings.CloseTime"/> for this group.</summary>
    public OptionalMoodleWallClockTime CloseTime { get; init; }

    public static MoodleQuizTarget ForGroup(string name) => new(new MoodleGroupName(name));
}

/// <summary>The name of a course group, trimmed. Names match case-insensitively.</summary>
[Wrapper(OptionalType = typeof(OptionalMoodleGroupName))]
public readonly partial record struct MoodleGroupName(string Value)
{
    /// <summary>The size of Moodle's <c>groups.name</c> column.</summary>
    public const int MaxLength = 254;

    /// <summary>
    /// Moodle replaces <c>#</c> and <c>@</c> with a counter in the names of automatically created
    /// groups, and strips markup.
    /// </summary>
    private const string UnsupportedCharacters = "#@<>";

    public string Value { get; } = Validate(Value);

    public static bool IsValid(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        if (CourseSectionNames.Normalize(value).Length > MaxLength)
        {
            return false;
        }
        if (value.AsSpan().ContainsAny(UnsupportedCharacters))
        {
            return false;
        }
        return true;
    }

    internal bool Matches(string name) => CourseSectionNames.Equal(first: Value, second: name);

    private static string Validate(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "A Moodle group name must have 1 to 254 characters, and none of #, @, < and >.");
        }
        return CourseSectionNames.Normalize(value);
    }
}

public readonly partial record struct OptionalMoodleGroupName;
