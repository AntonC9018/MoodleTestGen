namespace MoodleTestGen.Moodle.Tests;

/// <summary>Builds quizzes, requests and fake preflight snapshots without a browser.</summary>
internal sealed class Fixtures
{
    public static readonly MoodleCourseId CourseId = new(7);
    public static readonly MoodleContextId CourseContext = new(70);

    private readonly List<ExistingCategory> _categories = [];
    private readonly List<ExistingQuestion> _questions = [];
    private readonly List<ExistingQuiz> _quizzes = [];
    private readonly List<ExistingSection> _sections = [];
    private readonly List<ExistingQuestionBank> _questionBanks = [];
    private readonly List<ExistingGroup> _groups = [];
    private readonly List<ExistingCohort> _cohorts = [];
    private QuestionBankMode _questionBankMode = QuestionBankMode.Course;
    private OptionalMoodleCourseModuleId _inspectedQuestionBank = OptionalMoodleCourseModuleId.Null;
    private ManualEnrolment? _enrolment;
    private int _nextId = 100;

    public static Quiz CreateQuiz(
        int setCount = 1,
        int questionsPerSet = 2,
        bool subcategories = false,
        params Language[] languages)
    {
        var builder = new QuizBuilder();
        Language[] quizLanguages = languages.Length == 0 ? [Language.En] : languages;
        builder.Languages(quizLanguages);
        builder.XmlOptions(options =>
        {
            if (subcategories)
            {
                options.CategoryPathSelector = CategoryPathSelectors.SubcategoryPerSet;
            }
        });
        for (var set = 1; set <= setCount; set++)
        {
            var setNumber = set;
            builder.QuestionSet($"Set{setNumber}", questions =>
            {
                for (var index = 1; index <= questionsPerSet; index++)
                {
                    AddQuestion(questions, name: $"s{setNumber}q{index}");
                }
            });
        }
        return builder.Build("Exam");
    }

    private static void AddQuestion(QuestionSetBuilder questions, string name)
    {
        void Configure(MultiChoiceBuilder question)
        {
            question.Name(name);
            question.Question(text => text.Text("Pick the right one."));
            question.Answer(answer => answer.Text("Right").Correct());
            question.Answer(answer => answer.Text("Wrong").Wrong());
        }
        questions.MultiChoice(Configure);
    }

    public static MoodleApplyRequest Request(
        Quiz quiz,
        ConflictPolicy? policy = null,
        MoodleQuizSettings? settings = null,
        MoodleSectionSelector? section = null,
        string? questionBankName = null,
        IReadOnlyList<MoodleQuizTarget>? targets = null,
        bool enrolStudents = false)
    {
        var language = quiz.Languages[0];
        return new MoodleApplyRequest
        {
            Quiz = quiz,
            Language = language,
            CourseId = CourseId,
            QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, language),
            Section = section ?? MoodleSectionSelector.Default,
            QuestionBankName = questionBankName,
            ConflictPolicy = policy ?? ConflictPolicy.AbortOnAnyConflict,
            Settings = settings ?? new MoodleQuizSettings(),
            Targets = targets ?? [],
            EnrolStudents = enrolStudents,
        };
    }

    public static ConflictPolicy Policy(
        ConflictResolution category = ConflictResolution.Abort,
        ConflictResolution duplicates = ConflictResolution.Abort,
        ConflictResolution quiz = ConflictResolution.Abort)
    {
        return ConflictPolicy.AbortOnAnyConflict
            .With(ConflictKind.ExistingCategory, category)
            .With(ConflictKind.DuplicateQuestions, duplicates)
            .With(ConflictKind.ExistingQuiz, quiz);
    }

    public MoodleCategoryRef Category(string path)
    {
        var id = new MoodleCategoryId(NextId());
        var categoryRef = new MoodleCategoryRef(Category: id, Context: CourseContext);
        var fullPath = new FullCategoryPath(path);
        _categories.Add(new ExistingCategory(Ref: categoryRef, Path: fullPath));
        return categoryRef;
    }

    public MoodleQuestionId Question(
        MoodleCategoryRef category,
        string name,
        string idNumber = "",
        bool isHidden = false)
    {
        var id = new MoodleQuestionId(NextId());
        var optionalIdNumber = idNumber.Length == 0
            ? OptionalQuestionId.Null
            : OptionalQuestionId.Some(new QuestionId(idNumber));
        _questions.Add(new ExistingQuestion(
            Id: id,
            Name: name,
            IdNumber: optionalIdNumber,
            Category: category,
            IsHidden: isHidden));
        return id;
    }

    public MoodleCourseModuleId Quiz(string title, QuizEditability editability = QuizEditability.Editable)
    {
        var id = new MoodleCourseModuleId(NextId());
        _quizzes.Add(new ExistingQuiz(Id: id, Title: title, Editability: editability));
        return id;
    }

    public MoodleSectionId Section(int number, string name, int? id = null)
    {
        var sectionId = new MoodleSectionId(id ?? NextId());
        var sectionNumber = new MoodleCourseSection(number);
        _sections.Add(new ExistingSection(Number: sectionNumber, Id: sectionId, Name: name));
        return sectionId;
    }

    public void UseSharedQuestionBanks()
    {
        _questionBankMode = QuestionBankMode.SharedModule;
    }

    public MoodleCourseModuleId QuestionBank(string name, int? id = null, bool inspected = false)
    {
        _questionBankMode = QuestionBankMode.SharedModule;
        var bankId = new MoodleCourseModuleId(id ?? NextId());
        _questionBanks.Add(new ExistingQuestionBank(Id: bankId, Name: name));
        if (inspected)
        {
            _inspectedQuestionBank = bankId;
        }
        return bankId;
    }

    /// <summary>Adds a course group. Groups with members are used as they are.</summary>
    public MoodleGroupId Group(string name, int memberCount = 2, int? id = null)
    {
        var groupId = new MoodleGroupId(id ?? NextId());
        _groups.Add(new ExistingGroup(Id: groupId, Name: name, MemberCount: memberCount));
        return groupId;
    }

    /// <summary>Adds a visible cohort, which a missing course group can be created from.</summary>
    public MoodleCohortId Cohort(
        string name,
        string idNumber = "",
        bool hasEnrolledMembers = true,
        int? id = null)
    {
        var cohortId = new MoodleCohortId(id ?? NextId());
        _cohorts.Add(new ExistingCohort(
            Id: cohortId,
            Name: name,
            IdNumber: idNumber,
            HasEnrolledMembers: hasEnrolledMembers));
        return cohortId;
    }

    /// <summary>Lets the user enrol students manually, which <c>EnrolStudents</c> requires.</summary>
    public void EnableManualEnrolment()
    {
        var enrolmentId = new MoodleEnrolmentId(90);
        var roleId = new MoodleRoleId(5);
        _enrolment = new ManualEnrolment(Id: enrolmentId, Role: roleId);
    }

    /// <summary>Adds the base category with every question of the quiz, as a previous apply would.</summary>
    public void PreviouslyApplied(Quiz quiz)
    {
        var category = Category(quiz.XmlOptions.BaseCategory.Value);
        foreach (var question in quiz.QuestionSets.SelectMany(set => set.Questions))
        {
            Question(category, name: question.Name, idNumber: question.IdNumber.Value.Value);
        }
        Quiz(quiz.Name);
    }

    private int NextId()
    {
        _nextId++;
        return _nextId;
    }

    public PreflightSnapshot Snapshot()
    {
        var course = new MoodleCourse(Id: CourseId, Context: CourseContext);
        return new PreflightSnapshot(
            Course: course,
            Categories: _categories.ToArray(),
            Questions: _questions.ToArray(),
            Quizzes: _quizzes.ToArray(),
            Sections: _sections.ToArray())
        {
            QuestionBankMode = _questionBankMode,
            QuestionBanks = _questionBanks.ToArray(),
            InspectedQuestionBank = _inspectedQuestionBank,
            StudentGroups = new StudentGroupsSnapshot(
                Groups: _groups.ToArray(),
                Cohorts: _cohorts.ToArray(),
                Enrolment: _enrolment),
        };
    }
}
