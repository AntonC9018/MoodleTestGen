using Anton.Utilities;
using MoodleTestGen.Moodle.Browser;

namespace MoodleTestGen.Moodle;

/// <summary>The stages of <c>moodle apply</c>, in order. Failures report the stage they happened in.</summary>
public enum MoodleApplyStep
{
    Connect,
    ReadCategories,
    ReadQuestions,
    ReadQuizzes,
    ImportQuestions,
    VerifyImport,
    CreateQuiz,
    AddQuestions,
    ConfigureQuiz,
    VerifyQuiz,
    PublishQuiz,
}

public static class MoodleApplySteps
{
    private static readonly OneForEachEnumMemberArray<MoodleApplyStep, string> Descriptions =
        OneForEach.Enum<MoodleApplyStep>()
            .Builder<string>()
            .Set(MoodleApplyStep.Connect, "connecting to Moodle and signing in")
            .Set(MoodleApplyStep.ReadCategories, "reading the course Question Bank Categories")
            .Set(MoodleApplyStep.ReadQuestions, "reading existing questions")
            .Set(MoodleApplyStep.ReadQuizzes, "reading existing Moodle Quizzes")
            .Set(MoodleApplyStep.ImportQuestions, "importing questions from Moodle XML")
            .Set(MoodleApplyStep.VerifyImport, "verifying the imported questions")
            .Set(MoodleApplyStep.CreateQuiz, "creating the Moodle Quiz")
            .Set(MoodleApplyStep.AddQuestions, "adding questions to the Moodle Quiz")
            .Set(MoodleApplyStep.ConfigureQuiz, "configuring the Moodle Quiz")
            .Set(MoodleApplyStep.VerifyQuiz, "verifying the Moodle Quiz")
            .Set(MoodleApplyStep.PublishQuiz, "making the Moodle Quiz visible")
            .Build();

    /// <summary>The steps that change Moodle. Every other step only reads.</summary>
    public static EnumBitArray<MoodleApplyStep> Mutating { get; } = new(
        MoodleApplyStep.ImportQuestions,
        MoodleApplyStep.CreateQuiz,
        MoodleApplyStep.AddQuestions,
        MoodleApplyStep.ConfigureQuiz,
        MoodleApplyStep.PublishQuiz);

    public static string Describe(MoodleApplyStep step) => Descriptions[step];

    public static bool IsMutating(MoodleApplyStep step) => Mutating.IsSet(step);
}

/// <summary>
/// <c>moodle apply</c> stopped. Nothing is retried automatically: a blind retry of a mutation could
/// duplicate questions or quizzes, so the user re-runs the command and preflight reports what exists.
/// </summary>
public sealed class MoodleApplyException : Exception
{
    private readonly IReadOnlyList<string> _extraSecrets;

    public MoodleApplyException(
        MoodleApplyStep step,
        bool moodleMayBeChanged,
        string diagnosticsDirectory,
        Exception innerException)
        : this(
            step: step,
            moodleMayBeChanged: moodleMayBeChanged,
            diagnosticsDirectory: diagnosticsDirectory,
            innerException: innerException,
            extraSecrets: [])
    {
    }

    internal MoodleApplyException(
        MoodleApplyStep step,
        bool moodleMayBeChanged,
        string diagnosticsDirectory,
        Exception innerException,
        IReadOnlyList<string> extraSecrets)
        : base(message: null, innerException)
    {
        Step = step;
        MoodleMayBeChanged = moodleMayBeChanged;
        DiagnosticsDirectory = diagnosticsDirectory;
        _extraSecrets = extraSecrets;
    }

    public MoodleApplyStep Step { get; }

    /// <summary>Whether a mutating step had started, so Moodle may hold part of the change.</summary>
    public bool MoodleMayBeChanged { get; }

    /// <summary>Where the screenshot, HTML and trace were written; empty when none could be written.</summary>
    public string DiagnosticsDirectory { get; }

    public bool HasDiagnostics => DiagnosticsDirectory.Length > 0;

    public override string Message
    {
        get
        {
            var step = MoodleApplySteps.Describe(Step);
            // Playwright messages can quote links that carry the session key or typed secrets.
            var cause = MoodleDiagnostics.Scrub(InnerException!.Message, _extraSecrets);
            var next = MoodleMayBeChanged
                ? "Moodle may already contain part of the change; nothing was retried. "
                    + "Re-run `moodle apply` (try --dry-run first): preflight reports what already exists "
                    + "and lets you choose how to handle it."
                : "No changes were made to Moodle. Fix the problem and re-run `moodle apply`.";
            var diagnostics = HasDiagnostics
                ? $" Diagnostics (may contain session data; do not share publicly): {DiagnosticsDirectory}"
                : "";
            return $"Moodle apply failed while {step}: {cause} {next}{diagnostics}";
        }
    }
}
