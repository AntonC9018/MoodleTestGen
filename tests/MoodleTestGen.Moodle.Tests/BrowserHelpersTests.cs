using MoodleTestGen.Moodle.Browser;
using MoodleTestGen.Moodle.Browser.Pages;

namespace MoodleTestGen.Moodle.Tests;

public sealed class BrowserHelpersTests
{
    [Fact]
    public void CategoryTreeBuildsPathsBelowTopForOneContext()
    {
        var course = new MoodleContextId(11);
        var system = new MoodleContextId(1);
        CategoryRow Row(int id, MoodleContextId context, string name, string parent)
        {
            var categoryRef = new MoodleCategoryRef(Category: new MoodleCategoryId(id), Context: context);
            return new CategoryRow(Ref: categoryRef, Name: name, ParentValue: parent);
        }
        var rows = new[]
        {
            Row(id: 3, context: course, name: "Set1", parent: "2,11"),
            Row(id: 2, context: course, name: "Quiz", parent: "1,11"),
            Row(id: 4, context: course, name: "A/B", parent: ""),
            Row(id: 6, context: system, name: "Default for System", parent: "5,1"),
        };

        var paths = CategoryTree.BuildPaths(rows, course)
            .ToDictionary(keySelector: category => category.Ref.Category.Value, elementSelector: category => category.Path.Value);

        Assert.Equal(expected: 3, actual: paths.Count);
        Assert.Equal(expected: "Quiz", actual: paths[2]);
        Assert.Equal(expected: "Quiz/Set1", actual: paths[3]);
        Assert.Equal(expected: "A//B", actual: paths[4]);
    }

    [Theory]
    [InlineData("""<input type="hidden" name="sesskey" value="AbC123xyz9">""")]
    [InlineData("""M.cfg = {"sesskey":"AbC123xyz9","userId":2}""")]
    [InlineData("http://moodle.example.edu/mod/quiz/edit.php?cmid=3&sesskey=AbC123xyz9")]
    [InlineData("""{&quot;sesskey&quot;:&quot;AbC123xyz9&quot;}""")]
    [InlineData("""<input name="logintoken" value="AbC123xyz9">""")]
    public void ScrubRedactsSessionKeys(string text)
    {
        var scrubbed = MoodleDiagnostics.Scrub(text);

        Assert.DoesNotContain(expectedSubstring: "AbC123xyz9", actualString: scrubbed);
        Assert.Contains(expectedSubstring: "REDACTED", actualString: scrubbed);
    }

    [Fact]
    public void QuestionBankUrlSelectsOneCategoryIncludingHiddenQuestions()
    {
        var categoryId = new MoodleCategoryId(12);
        var contextId = new MoodleContextId(11);
        var category = new MoodleCategoryRef(Category: categoryId, Context: contextId);
        var course = new MoodleCourseId(2);

        var escapedUrl = MoodleUrls.QuestionBank(course, category);
        var url = Uri.UnescapeDataString(escapedUrl);

        Assert.StartsWith(expectedStartString: "question/edit.php?courseid=2&cat=12,11&qperpage=4000", actualString: url);
        Assert.Contains(expectedSubstring: "showhidden=1", actualString: url);
        Assert.Contains(expectedSubstring: "\"values\":[\"12\"]", actualString: url);
        Assert.Contains(expectedSubstring: "\"hidden\":{\"jointype\":1,\"values\":[1]}", actualString: url);
        Assert.Contains(expectedSubstring: "\"includesubcategories\":false", actualString: url);
    }

    [Fact]
    public void ConnectionOptionsNormalizeTheBaseUrlToADirectory()
    {
        var options = new MoodleConnectionOptions
        {
            BaseUrl = new Uri("https://moodle.example.edu/moodle"),
            StorageStatePath = "state.json",
        };

        Assert.Equal(expected: "https://moodle.example.edu/moodle/", actual: options.BaseUrl.AbsoluteUri);
    }

    [Fact]
    public void ApplyExceptionExplainsWhetherMoodleMayHaveChanged()
    {
        var cause = new MoodleAutomationException(MoodleProblem.ImportFailed, detail: "Bad file. sesskey=AbC123xyz9");

        var readOnly = new MoodleApplyException(
            step: MoodleApplyStep.ReadQuestions,
            moodleMayBeChanged: false,
            diagnosticsDirectory: "",
            innerException: cause);
        var mutating = new MoodleApplyException(
            step: MoodleApplyStep.ImportQuestions,
            moodleMayBeChanged: true,
            diagnosticsDirectory: "/tmp/bundle",
            innerException: cause);

        Assert.Contains(expectedSubstring: "No changes were made", actualString: readOnly.Message);
        Assert.Contains(expectedSubstring: "nothing was retried", actualString: mutating.Message);
        Assert.Contains(expectedSubstring: "/tmp/bundle", actualString: mutating.Message);
        Assert.DoesNotContain(expectedSubstring: "AbC123xyz9", actualString: mutating.Message);
        Assert.True(MoodleApplySteps.IsMutating(MoodleApplyStep.ImportQuestions));
        Assert.False(MoodleApplySteps.IsMutating(MoodleApplyStep.VerifyImport));
    }
}
