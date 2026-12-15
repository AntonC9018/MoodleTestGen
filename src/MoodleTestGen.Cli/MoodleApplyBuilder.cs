using MoodleTestGen.Moodle;
using MoodleTestGen.Print;

namespace MoodleTestGen.Cli;

/// <summary>
/// Fluent registration builder returned by <see cref="MoodleTestGenApp.AddQuiz"/> for attaching
/// per-quiz <c>moodle apply</c> and <c>print</c> configurators.
/// </summary>
public sealed class QuizRegistrationBuilder
{
    private readonly List<Action<MoodleApplyBuilder>> _moodleConfigurators;
    private readonly List<Action<PrintExamPipelineBuilder>> _printConfigurators;

    internal QuizRegistrationBuilder(
        List<Action<MoodleApplyBuilder>> moodleConfigurators,
        List<Action<PrintExamPipelineBuilder>> printConfigurators)
    {
        _moodleConfigurators = moodleConfigurators;
        _printConfigurators = printConfigurators;
    }

    /// <summary>Appends per-quiz configuration applied to <c>moodle apply</c>.</summary>
    public QuizRegistrationBuilder ConfigureMoodle(Action<MoodleApplyBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _moodleConfigurators.Add(configure);
        return this;
    }

    /// <summary>Appends per-quiz configuration applied to the <c>print</c> pipeline.</summary>
    public QuizRegistrationBuilder ConfigurePrint(Action<PrintExamPipelineBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _printConfigurators.Add(configure);
        return this;
    }
}

/// <summary>
/// Mutable settings builder for <c>moodle apply</c>, layered from configuration, app-wide
/// <see cref="MoodleTestGenApp.ConfigureMoodle"/>, per-quiz
/// <see cref="QuizRegistrationBuilder.ConfigureMoodle"/>, and explicit CLI flags.
/// </summary>
public sealed class MoodleApplyBuilder
{
    private OptionalMoodleCourseId _courseId;
    private MoodleSectionSelector _section = MoodleSectionSelector.Default;
    private string? _questionBank;
    private string? _title;
    private Func<Quiz, Language, string>? _titleFunc;

    internal bool CourseIdWasAssigned { get; private set; }
    internal bool SectionWasAssigned { get; private set; }
    internal bool QuestionBankWasAssigned { get; private set; }

    internal void ResetOverrideTracking()
    {
        CourseIdWasAssigned = false;
        SectionWasAssigned = false;
        QuestionBankWasAssigned = false;
    }

    /// <summary>The Moodle site root URL, e.g. <c>https://moodle.example.edu</c>.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Username used for password sign-in or to prefill interactive sign-in.</summary>
    public string? Username { get; set; }

    /// <summary>
    /// Password used for sign-in when no valid stored session exists.
    /// Prefer user-secrets or the <c>MOODLETESTGEN__Moodle__Password</c> environment variable
    /// over hardcoding secrets in source code.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Path to the Playwright storage state file. When <c>null</c> or whitespace,
    /// <see cref="MoodleCommands.DefaultStorageStatePath"/> is resolved from the final <see cref="BaseUrl"/>
    /// after all configuration layers have run.
    /// </summary>
    public string? StorageStatePath { get; set; }

    /// <summary>Directory where failure diagnostics bundles are written.</summary>
    public string? DiagnosticsDirectory { get; set; }

    /// <summary>Optional Chromium or Chrome executable path to use instead of Playwright's bundled browser.</summary>
    public string? BrowserExecutablePath { get; set; }

    /// <summary>Shows the browser window when <c>true</c>.</summary>
    public bool Headed { get; set; }

    /// <summary>
    /// Target Moodle course id (must be greater than 1). Set to <c>null</c> to clear an inherited value.
    /// </summary>
    public int? CourseId
    {
        get => _courseId.HasValue ? _courseId.ValueOrThrow.Value : null;
        set
        {
            _courseId = value.HasValue ? new MoodleCourseId(value.Value) : OptionalMoodleCourseId.Null;
            CourseIdWasAssigned = true;
        }
    }

    /// <summary>Target course section selector; defaults to section 0 (<see cref="MoodleSectionSelector.Default"/>).</summary>
    public MoodleSectionSelector Section
    {
        get => _section;
        set
        {
            _section = value;
            SectionWasAssigned = true;
        }
    }

    /// <summary>
    /// Optional Moodle 5.0+ shared Question Bank name. When <c>null</c>, defaults to the requested quiz title.
    /// Ignored on Moodle 4.1–4.5 sites that use the course Question Bank.
    /// </summary>
    public string? QuestionBank
    {
        get => _questionBank;
        set
        {
            _questionBank = value;
            QuestionBankWasAssigned = true;
        }
    }

    /// <summary>
    /// Static Moodle Quiz title. Assigning a non-null value clears <see cref="TitleFunc"/>;
    /// setting <c>Title = null</c> does not restore a previously cleared <see cref="TitleFunc"/>.
    /// </summary>
    public string? Title
    {
        get => _title;
        set
        {
            _title = value;
            if (value is not null)
            {
                _titleFunc = null;
            }
        }
    }

    /// <summary>
    /// Computes the Moodle Quiz title for each language. Assigning a non-null value clears <see cref="Title"/>;
    /// setting <c>TitleFunc = null</c> does not restore a previously cleared <see cref="Title"/>.
    /// </summary>
    public Func<Quiz, Language, string>? TitleFunc
    {
        get => _titleFunc;
        set
        {
            _titleFunc = value;
            if (value is not null)
            {
                _title = null;
            }
        }
    }

    /// <summary>
    /// The student groups that each get their own Moodle Quiz with the same questions. Empty creates
    /// one Moodle Quiz for the whole course.
    /// </summary>
    public IReadOnlyList<MoodleQuizTarget> Targets { get; set; } = [];

    /// <summary>
    /// Whether students of a target's cohort who are not in the course yet are enrolled in it.
    /// Otherwise a new course group only gets the students who are already enrolled.
    /// </summary>
    public bool EnrolStudents { get; set; }

    /// <summary>Settings applied to the created Moodle Quiz activities.</summary>
    public MoodleQuizSettings QuizSettings { get; set; } = new();

    /// <summary>Conflict resolution policy applied during preflight planning.</summary>
    public ConflictPolicy ConflictPolicy { get; set; } = ConflictPolicy.AbortOnAnyConflict;
}
