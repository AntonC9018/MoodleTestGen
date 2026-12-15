using Anton.Utilities;
using Anton.Utilities.Wrappers;

namespace MoodleTestGen.Moodle;

/// <summary>Settings applied to the new Moodle Quiz activity. Defaults suit a one-attempt exam.</summary>
public sealed record MoodleQuizSettings
{
    /// <summary>The quiz time limit (the exam duration). Null means no time limit.</summary>
    public OptionalQuizTimeLimit TimeLimit { get; init; }

    /// <summary>When the quiz opens. Null leaves the quiz open from creation.</summary>
    public OptionalMoodleWallClockTime OpenTime { get; init; }

    /// <summary>When the quiz closes. Null leaves the quiz open indefinitely.</summary>
    public OptionalMoodleWallClockTime CloseTime { get; init; }

    public QuizAttemptLimit Attempts { get; init; } = QuizAttemptLimit.Single;

    /// <summary>Only applied when more than one attempt is allowed; Moodle hides it otherwise.</summary>
    public QuizGradeMethod GradeMethod { get; init; } = QuizGradeMethod.Highest;

    /// <summary>Shuffle answers within questions that support it.</summary>
    public bool ShuffleAnswers { get; init; } = true;

    /// <summary>Shuffle the order of questions in the quiz.</summary>
    public bool ShuffleQuestions { get; init; }

    /// <summary>The quiz maximum grade. Null keeps Moodle's default.</summary>
    public OptionalQuizMaximumGrade MaximumGrade { get; init; }

    /// <summary>Review options. Null keeps the site defaults.</summary>
    public OptionalQuizReviewOptions ReviewOptions { get; init; }

    /// <summary>
    /// Draw this many random questions from each target Question Bank Category instead of adding
    /// every question. Null adds every question explicitly.
    /// </summary>
    public OptionalRandomQuestionCount RandomQuestionsPerCategory { get; init; }

    /// <summary>When students can see the quiz on the course page.</summary>
    public QuizVisibility Visibility { get; init; } = QuizVisibility.Visible;
}

public enum QuizVisibility
{
    /// <summary>Visible as soon as it is complete, unless the course hides new activities.</summary>
    Visible,

    /// <summary>
    /// Appears by itself at <see cref="MoodleQuizSettings.OpenTime"/>, which must be set. Until then
    /// the course page does not show it to students at all.
    /// </summary>
    HiddenUntilOpen,

    /// <summary>Stays hidden until someone shows it in Moodle.</summary>
    Hidden,
}

public enum QuizGradeMethod
{
    Highest = 1,
    Average = 2,
    First = 3,
    Last = 4,
}

/// <summary>A positive quiz time limit with whole-second precision.</summary>
[Wrapper(OptionalType = typeof(OptionalQuizTimeLimit))]
public readonly partial record struct QuizTimeLimit(TimeSpan Value)
{
    public TimeSpan Value { get; } = Validate(Value);

    public static bool IsValid(TimeSpan value)
    {
        if (value <= TimeSpan.Zero)
        {
            return false;
        }
        var subsecondTicks = value.Ticks % TimeSpan.TicksPerSecond;
        if (subsecondTicks != 0)
        {
            return false;
        }
        return true;
    }

    private static TimeSpan Validate(TimeSpan value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "A time limit must be positive and a whole number of seconds.");
        }
        return value;
    }
}

public readonly partial record struct OptionalQuizTimeLimit;

/// <summary>
/// A date and time as shown in Moodle's date selectors: wall-clock time in the timezone of the
/// Moodle user who applies the quiz, with whole-minute precision.
/// </summary>
[Wrapper(OptionalType = typeof(OptionalMoodleWallClockTime))]
public readonly partial record struct MoodleWallClockTime(DateTime Value)
{
    public DateTime Value { get; } = Validate(Value);

    public static bool IsValid(DateTime value)
    {
        if (value == default)
        {
            return false;
        }
        var subminuteTicks = value.Ticks % TimeSpan.TicksPerMinute;
        if (subminuteTicks != 0)
        {
            return false;
        }
        return true;
    }

    private static DateTime Validate(DateTime value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle date selectors require a non-default time with whole-minute precision.");
        }
        return value;
    }
}

public readonly partial record struct OptionalMoodleWallClockTime;

/// <summary>The number of attempts allowed; <see cref="Unlimited"/> is Moodle's <c>0</c>.</summary>
[Wrapper]
public readonly partial record struct QuizAttemptLimit(int Value)
{
    /// <summary>The largest finite option in Moodle's attempts select (<c>QUIZ_MAX_ATTEMPT_OPTION</c>).</summary>
    public const int MaximumFiniteAttempts = 10;

    public int Value { get; } = Validate(Value);

    public static QuizAttemptLimit Unlimited => new(0);
    public static QuizAttemptLimit Single => new(1);

    public static bool IsValid(int value) => value is >= 0 and <= MaximumFiniteAttempts;

    private static int Validate(int value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "Moodle offers 0 (unlimited) through 10 attempts.");
        }
        return value;
    }
}

[Wrapper(OptionalType = typeof(OptionalQuizMaximumGrade))]
public readonly partial record struct QuizMaximumGrade(decimal Value)
{
    public decimal Value { get; } = Validate(Value);

    private static decimal Validate(decimal value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "A quiz maximum grade must be positive.");
        }
        return value;
    }
}

public readonly partial record struct OptionalQuizMaximumGrade;

[Wrapper(OptionalType = typeof(OptionalRandomQuestionCount))]
public readonly partial record struct RandomQuestionCount(int Value)
{
    public int Value { get; } = Validate(Value);

    private static int Validate(int value)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(Value),
                actualValue: value,
                message: "A random question count must be positive.");
        }
        return value;
    }
}

public readonly partial record struct OptionalRandomQuestionCount;

/// <summary>The columns of Moodle's review options matrix.</summary>
public enum ReviewTime
{
    During,
    Immediately,
    Open,
    Closed,
}

/// <summary>
/// The rows of Moodle's review options matrix. <see cref="Attempt"/> and <see cref="MaxMarks"/>
/// come first because Moodle disables some other rows until they are checked.
/// </summary>
public enum ReviewItem
{
    Attempt,
    /// <summary>Exists on Moodle 4.3 and later; ignored on older versions.</summary>
    MaxMarks,
    Correctness,
    Marks,
    SpecificFeedback,
    GeneralFeedback,
    RightAnswer,
    OverallFeedback,
}

/// <summary>The checked review options for each review time.</summary>
[Wrapper(OptionalType = typeof(OptionalQuizReviewOptions))]
public readonly partial record struct QuizReviewOptions(
    OneForEachEnumMemberArray<ReviewTime, EnumBitArray<ReviewItem>> Value)
{
    public bool IsChecked(ReviewTime time, ReviewItem item) => Value[time].IsSet(item);
}

public readonly partial record struct OptionalQuizReviewOptions;
