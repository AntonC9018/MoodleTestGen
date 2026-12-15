namespace MoodleTestGen.Moodle;

/// <summary>How the Moodle site organizes course Question Banks.</summary>
public enum QuestionBankMode
{
    /// <summary>Moodle 4.1–4.5: a single course-level Question Bank.</summary>
    Course,

    /// <summary>Moodle 5.0+: shared <c>mod_qbank</c> Question Bank activities.</summary>
    SharedModule,
}

/// <summary>A shared <c>mod_qbank</c> Question Bank activity listed on <c>question/banks.php</c>.</summary>
public sealed record ExistingQuestionBank(MoodleCourseModuleId Id, string Name);

/// <summary>Read-only facts gathered from live Moodle before planning an apply.</summary>
public sealed record PreflightSnapshot(
    MoodleCourse Course,
    IReadOnlyList<ExistingCategory> Categories,
    IReadOnlyList<ExistingQuestion> Questions,
    IReadOnlyList<ExistingQuiz> Quizzes,
    IReadOnlyList<ExistingSection> Sections)
{
    /// <summary>Whether the site uses the course Question Bank (4.1–4.5) or shared <c>mod_qbank</c> modules (5.0+).</summary>
    public QuestionBankMode QuestionBankMode { get; init; } = QuestionBankMode.Course;

    /// <summary>Shared <c>mod_qbank</c> banks read from <c>question/banks.php</c>; empty on Moodle 4.x.</summary>
    public IReadOnlyList<ExistingQuestionBank> QuestionBanks { get; init; } = [];

    /// <summary>
    /// The shared <c>mod_qbank</c> whose categories and questions were read during preflight,
    /// or <see cref="OptionalMoodleCourseModuleId.Null"/> on Moodle 4.x or when creating/unresolved.
    /// </summary>
    public OptionalMoodleCourseModuleId InspectedQuestionBank { get; init; } = OptionalMoodleCourseModuleId.Null;

    /// <summary>Only read when the request has <see cref="MoodleApplyRequest.Targets"/>.</summary>
    public StudentGroupsSnapshot StudentGroups { get; init; } = StudentGroupsSnapshot.NotRead;
}

/// <summary>The course groups, and what is needed to create the missing ones from cohorts.</summary>
/// <param name="Enrolment">
/// Null when the user cannot enrol students in the course, or when the request does not ask for it.
/// </param>
public sealed record StudentGroupsSnapshot(
    IReadOnlyList<ExistingGroup> Groups,
    IReadOnlyList<ExistingCohort> Cohorts,
    ManualEnrolment? Enrolment)
{
    public static StudentGroupsSnapshot NotRead { get; } = new(
        Groups: [],
        Cohorts: [],
        Enrolment: null);
}

/// <summary>The manual enrolment method of a course, and the role it gives by default.</summary>
public sealed record ManualEnrolment(MoodleEnrolmentId Id, MoodleRoleId Role);

/// <summary>A group of the course.</summary>
public sealed record ExistingGroup(MoodleGroupId Id, string Name, int MemberCount);

/// <summary>A site-wide or category-wide cohort ("global group") that the user can see.</summary>
public sealed record ExistingCohort(
    MoodleCohortId Id,
    string Name,
    string IdNumber,
    bool HasEnrolledMembers)
{
    internal bool Matches(MoodleGroupName group)
    {
        if (group.Matches(Name))
        {
            return true;
        }
        if (group.Matches(IdNumber))
        {
            return true;
        }
        return false;
    }
}

public sealed record MoodleCourse(MoodleCourseId Id, MoodleContextId Context);

/// <summary>A course section found on the Moodle course page.</summary>
public sealed record ExistingSection(MoodleCourseSection Number, MoodleSectionId Id, string Name);

/// <summary>
/// A Question Bank Category in the active Question Bank context (the course context under
/// <see cref="QuestionBankMode.Course"/> or the inspected shared <c>mod_qbank</c> module context
/// under <see cref="QuestionBankMode.SharedModule"/>). <see cref="Path"/> is relative to that
/// bank's hidden "top" category, matching <see cref="FullCategoryPath"/> in Moodle XML.
/// </summary>
public sealed record ExistingCategory(MoodleCategoryRef Ref, FullCategoryPath Path);

/// <summary>A question found in one of the inspected target categories.</summary>
public sealed record ExistingQuestion(
    MoodleQuestionId Id,
    string Name,
    OptionalQuestionId IdNumber,
    MoodleCategoryRef Category,
    bool IsHidden = false);

/// <summary>A Moodle Quiz activity in the course.</summary>
public sealed record ExistingQuiz(MoodleCourseModuleId Id, string Title, QuizEditability Editability);

public enum QuizEditability
{
    /// <summary>Only quizzes whose title matches the planned title are inspected.</summary>
    NotInspected,
    Editable,
    /// <summary>Students have started attempts, so Moodle forbids changing its questions.</summary>
    LockedByAttempts,
}
