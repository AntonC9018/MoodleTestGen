using Anton.Utilities;
using MoodleTestGen.Moodle.Browser;

namespace MoodleTestGen.Moodle;

/// <summary>The stages of <c>moodle apply</c>. Failures report the stage they happened in.</summary>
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
    ReadSections,
    ReadQuestionBanks,
    CreateQuestionBank,
    ReadGroups,
    EnrolStudents,
    CreateGroup,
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
            .Set(MoodleApplyStep.ReadSections, "reading the course sections")
            .Set(MoodleApplyStep.ReadQuestionBanks, "reading the course Question Banks")
            .Set(MoodleApplyStep.CreateQuestionBank, "creating the Question Bank")
            .Set(MoodleApplyStep.ReadGroups, "reading the course groups and cohorts")
            .Set(MoodleApplyStep.EnrolStudents, "enrolling a cohort's students in the course")
            .Set(MoodleApplyStep.CreateGroup, "creating a course group")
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
        MoodleApplyStep.EnrolStudents,
        MoodleApplyStep.CreateGroup,
        MoodleApplyStep.CreateQuestionBank,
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
        : base(message: null, innerException: SanitizeInnerException(innerException, extraSecrets))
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

    public override string ToString()
    {
        return MoodleDiagnostics.Scrub(base.ToString(), _extraSecrets);
    }

    private static Exception SanitizeInnerException(Exception exception, IReadOnlyList<string> extraSecrets)
    {
        if (exception is MoodleAutomationException automation)
        {
            var scrubbedDetail = MoodleDiagnostics.Scrub(automation.Detail, extraSecrets);
            var detailUnchanged = string.Equals(scrubbedDetail, automation.Detail, StringComparison.Ordinal);
            if (detailUnchanged && ContainsNoSecrets(automation, extraSecrets))
            {
                return automation;
            }
            return new MoodleAutomationException(automation.Problem, detail: scrubbedDetail);
        }
        if (ContainsNoSecrets(exception, extraSecrets))
        {
            return exception;
        }
        var scrubbedMessage = MoodleDiagnostics.Scrub(exception.Message, extraSecrets);
        var sanitizedInner = exception.InnerException is null
            ? null
            : SanitizeInnerException(exception.InnerException, extraSecrets);
        if (exception is OperationCanceledException)
        {
            return new OperationCanceledException(scrubbedMessage, sanitizedInner);
        }
        var scrubbedStackTrace = exception.StackTrace is null
            ? null
            : MoodleDiagnostics.Scrub(exception.StackTrace, extraSecrets);
        var originalTypeName = exception.GetType().FullName ?? exception.GetType().Name;
        return new SanitizedException(
            originalTypeName: originalTypeName,
            message: scrubbedMessage,
            stackTrace: scrubbedStackTrace,
            innerException: sanitizedInner);
    }

    private static bool ContainsNoSecrets(Exception exception, IReadOnlyList<string> extraSecrets)
    {
        var fullText = exception.ToString();
        var scrubbedFullText = MoodleDiagnostics.Scrub(fullText, extraSecrets);
        if (!string.Equals(fullText, scrubbedFullText, StringComparison.Ordinal))
        {
            return false;
        }
        var message = exception.Message;
        var scrubbedMessage = MoodleDiagnostics.Scrub(message, extraSecrets);
        if (!string.Equals(message, scrubbedMessage, StringComparison.Ordinal))
        {
            return false;
        }
        return true;
    }

    private sealed class SanitizedException(
        string originalTypeName,
        string message,
        string? stackTrace,
        Exception? innerException) : Exception(message, innerException)
    {
        public override string? StackTrace => stackTrace;

        public override string ToString()
        {
            var result = Message.Length > 0 ? $"{originalTypeName}: {Message}" : originalTypeName;
            if (InnerException is not null)
            {
                result = $"{result}{Environment.NewLine} ---> {InnerException}{Environment.NewLine}   --- End of inner exception stack trace ---";
            }
            if (!string.IsNullOrEmpty(stackTrace))
            {
                result = $"{result}{Environment.NewLine}{stackTrace}";
            }
            return result;
        }
    }
}
