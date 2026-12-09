namespace MoodleTestGen.Moodle;

/// <summary>Read-only facts gathered from live Moodle before planning an apply.</summary>
public sealed record PreflightSnapshot(
    MoodleCourse Course,
    IReadOnlyList<ExistingCategory> Categories,
    IReadOnlyList<ExistingQuestion> Questions,
    IReadOnlyList<ExistingQuiz> Quizzes,
    IReadOnlyList<ExistingSection> Sections)
{
    public PreflightSnapshot(
        MoodleCourse Course,
        IReadOnlyList<ExistingCategory> Categories,
        IReadOnlyList<ExistingQuestion> Questions,
        IReadOnlyList<ExistingQuiz> Quizzes)
        : this(
            Course: Course,
            Categories: Categories,
            Questions: Questions,
            Quizzes: Quizzes,
            Sections: [])
    {
    }

    public void Deconstruct(
        out MoodleCourse Course,
        out IReadOnlyList<ExistingCategory> Categories,
        out IReadOnlyList<ExistingQuestion> Questions,
        out IReadOnlyList<ExistingQuiz> Quizzes)
    {
        Course = this.Course;
        Categories = this.Categories;
        Questions = this.Questions;
        Quizzes = this.Quizzes;
    }
}

public sealed record MoodleCourse(MoodleCourseId Id, MoodleContextId Context);

/// <summary>A course section found on the Moodle course page.</summary>
public sealed record ExistingSection(MoodleCourseSection Number, MoodleSectionId Id, string Name);

/// <summary>
/// A Question Bank Category in the course context. <see cref="Path"/> is relative to the course's
/// hidden "top" category, matching <see cref="FullCategoryPath"/> in Moodle XML.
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
