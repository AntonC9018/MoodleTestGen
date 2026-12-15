using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MoodleTestGen.Moodle.Browser;

/// <summary>
/// Every Moodle URL the automation opens, relative to the site root so that sites installed under a
/// sub-path work. <see cref="MoodleBrowserSession"/> adds <c>lang=en</c> to each navigation.
/// </summary>
internal static class MoodleUrls
{
    /// <summary>Large enough that a single page lists every question of a category.</summary>
    public const int QuestionsPerPage = 4000;

    public const string Dashboard = "my/";
    public const string Login = "login/index.php";

    public static string Categories(MoodleCourseId course)
    {
        return Format($"question/bank/managecategories/category.php?courseid={course.Value}");
    }

    public static string Categories(MoodleCourseModuleId questionBank)
    {
        return Format($"question/bank/managecategories/category.php?cmid={questionBank.Value}");
    }

    public static string Categories(QuestionBankLocation location)
    {
        var scope = BankScopeQuery(location);
        return Format($"question/bank/managecategories/category.php?{scope}");
    }

    public static string QuestionBanks(MoodleCourseId course)
    {
        return Format($"question/banks.php?courseid={course.Value}");
    }

    public static string NewQuestionBank(MoodleCourseId course)
    {
        return Format($"course/modedit.php?add=qbank&course={course.Value}&section=0&return=0&sr=0");
    }

    /// <summary>
    /// The question bank for exactly one category, including hidden questions. Moodle 4.3+ reads the
    /// <c>filter</c> JSON; 4.1 and 4.2 read <c>cat</c>, <c>recurse</c> and <c>showhidden</c>. Each
    /// version ignores the other's parameters.
    /// </summary>
    public static string QuestionBank(QuestionBankLocation location, MoodleCategoryRef category)
    {
        var categoryId = category.Category.Value.ToString(CultureInfo.InvariantCulture);
        var filter = new JsonObject
        {
            ["category"] = new JsonObject
            {
                ["jointype"] = 1,
                ["values"] = new JsonArray(categoryId),
                ["filteroptions"] = new JsonObject
                {
                    ["includesubcategories"] = false,
                },
            },
            ["hidden"] = new JsonObject
            {
                ["jointype"] = 1,
                ["values"] = new JsonArray(1),
            },
        };
        var filterJson = Uri.EscapeDataString(filter.ToJsonString());
        var cat = Uri.EscapeDataString(category.ToQueryValue());
        var scope = BankScopeQuery(location);
        return Format(
            $"question/edit.php?{scope}&cat={cat}&qperpage={QuestionsPerPage}&recurse=0&showhidden=1&filter={filterJson}");
    }

    public static string Import(QuestionBankLocation location)
    {
        var scope = BankScopeQuery(location);
        return Format($"question/bank/importquestions/import.php?{scope}");
    }

    public static string QuizIndex(MoodleCourseId course) => Format($"mod/quiz/index.php?id={course.Value}");

    public static string CourseView(MoodleCourseId course) => Format($"course/view.php?id={course.Value}");

    public static string Groups(MoodleCourseId course) => Format($"group/index.php?id={course.Value}");

    public static string AutoCreateGroups(MoodleCourseId course) => Format($"group/autogroup.php?courseid={course.Value}");

    public static string Participants(MoodleCourseId course) => Format($"user/index.php?id={course.Value}");

    public static string NewQuiz(MoodleCourseId course, MoodleCourseSection section)
    {
        return Format($"course/modedit.php?add=quiz&course={course.Value}&section={section.Value}&return=0&sr=0");
    }

    public static string EditQuiz(MoodleCourseModuleId quiz)
    {
        return Format($"course/modedit.php?update={quiz.Value}&return=1");
    }

    public static string QuizEdit(MoodleCourseModuleId quiz) => Format($"mod/quiz/edit.php?cmid={quiz.Value}");

    /// <summary>
    /// The quiz edit page with a question bank category preselected. The add-question and
    /// add-random modals build their bank view from <c>window.location.search</c>.
    /// </summary>
    public static string QuizEdit(MoodleCourseModuleId quiz, MoodleCategoryRef category)
    {
        var cat = Uri.EscapeDataString(category.ToQueryValue());
        return Format($"mod/quiz/edit.php?cmid={quiz.Value}&cat={cat}&qperpage={QuestionsPerPage}");
    }

    private static string BankScopeQuery(QuestionBankLocation location)
    {
        return location.Kind switch
        {
            QuestionBankLocationKind.Course => Format($"courseid={location.CourseId.Value}"),
            QuestionBankLocationKind.Module => Format($"cmid={location.ModuleId.Value}"),
            _ => throw new UnreachableException(),
        };
    }

    private static string Format(FormattableString url) => url.ToString(CultureInfo.InvariantCulture);
}
