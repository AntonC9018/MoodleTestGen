using Anton.Utilities;

namespace MoodleTestGen.Moodle;

/// <summary>What went wrong in the browser, independently of the step it happened in.</summary>
public enum MoodleProblem
{
    BrowserInstallFailed,
    NotSignedIn,
    LoginRejected,
    LoginNeedsInteraction,
    SessionExpired,
    MoodleError,
    UnexpectedPage,
    CourseMismatch,
    UnrecognizedPage,
    TooManyQuestions,
    QuestionNameColumnMissing,
    AmbiguousCategory,
    ImportFailed,
    ImportIncomplete,
    QuizFormRejected,
    QuizVisibilityUnavailable,
    QuestionNotOffered,
    SlotCountMismatch,
    SectionChanged,
    QuestionBankChanged,
    QuestionBankNotFound,
    AmbiguousQuestionBank,
    GroupChanged,
    GroupNotCreated,
    EnrolmentFailed,
    AccessRestrictionsUnavailable,
}

/// <summary>Moodle showed something the automation cannot continue from.</summary>
public sealed class MoodleAutomationException(MoodleProblem problem, string detail) : Exception
{
    private static readonly OneForEachEnumMemberArray<MoodleProblem, string> Descriptions =
        OneForEach.Enum<MoodleProblem>()
            .Builder<string>()
            .Set(MoodleProblem.BrowserInstallFailed, "Installing Chromium for Playwright failed.")
            .Set(
                MoodleProblem.NotSignedIn,
                "Not signed in to Moodle. Configure Moodle:Password, or run once with --headed to sign in interactively.")
            .Set(MoodleProblem.LoginRejected, "Moodle rejected the configured username or password.")
            .Set(
                MoodleProblem.LoginNeedsInteraction,
                "The Moodle login page requires interaction (e.g. a CAPTCHA). Run once with --headed.")
            .Set(MoodleProblem.SessionExpired, "The Moodle session expired and Moodle redirected to the login page.")
            .Set(MoodleProblem.MoodleError, "Moodle reported an error.")
            .Set(MoodleProblem.UnexpectedPage, "Moodle showed a different page than expected.")
            .Set(MoodleProblem.CourseMismatch, "The course does not exist or the user cannot manage its question bank.")
            .Set(MoodleProblem.UnrecognizedPage, "The page layout is not one of the supported Moodle versions (4.1 to 5.0).")
            .Set(MoodleProblem.TooManyQuestions, "A question bank category has more questions than fit on one page.")
            .Set(
                MoodleProblem.QuestionNameColumnMissing,
                "The question bank view is missing the question name/ID column (qnameidnumbertags). Enable the 'View question name' question bank column in Moodle.")
            .Set(MoodleProblem.AmbiguousCategory, "Multiple Question Bank Categories match the target path.")
            .Set(MoodleProblem.ImportFailed, "Moodle rejected the question import.")
            .Set(MoodleProblem.ImportIncomplete, "The import finished, but not every planned question is in the bank.")
            .Set(MoodleProblem.QuizFormRejected, "Moodle rejected the quiz settings form.")
            .Set(MoodleProblem.QuizVisibilityUnavailable, "Cannot hide the new Moodle Quiz before populating it.")
            .Set(MoodleProblem.SectionChanged, "The planned course section changed after preflight.")
            .Set(MoodleProblem.QuestionBankChanged, "The planned Question Bank changed after preflight.")
            .Set(MoodleProblem.QuestionBankNotFound, "The newly created Question Bank could not be found.")
            .Set(MoodleProblem.AmbiguousQuestionBank, "Multiple shared Question Banks match the requested name.")
            .Set(MoodleProblem.GroupChanged, "The planned course group changed after preflight.")
            .Set(MoodleProblem.GroupNotCreated, "Moodle did not create the course group.")
            .Set(MoodleProblem.EnrolmentFailed, "Moodle did not enrol the cohort's students in the course.")
            .Set(
                MoodleProblem.AccessRestrictionsUnavailable,
                "The quiz form has no access restrictions, so the quiz cannot be limited to a group or hidden until it opens.")
            .Set(MoodleProblem.QuestionNotOffered, "A planned question is missing from the quiz's question bank dialog.")
            .Set(MoodleProblem.SlotCountMismatch, "The Moodle Quiz does not have the expected number of questions.")
            .Build();

    public MoodleProblem Problem { get; } = problem;

    /// <summary>What Moodle showed, or which item was affected. May be empty.</summary>
    public string Detail { get; } = detail;

    public override string Message
    {
        get
        {
            var description = Descriptions[Problem];
            if (Detail.Length == 0)
            {
                return description;
            }
            return $"{description} {Detail}";
        }
    }
}
