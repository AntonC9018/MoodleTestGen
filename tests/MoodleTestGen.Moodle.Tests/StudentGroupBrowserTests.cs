using System.Text.Json;
using MoodleTestGen.Moodle.Browser;
using MoodleTestGen.Moodle.Browser.Pages;

namespace MoodleTestGen.Moodle.Tests;

/// <summary>Parsers and builders of the course group, cohort and access restriction browser steps.</summary>
public sealed class StudentGroupBrowserTests
{
    private const long UnixTime = 1_700_000_000L;

    [Fact]
    public void ParseGroupReadsTheNameAndMemberCount()
    {
        var group = CourseGroupsPage.ParseGroup(id: 12, label: "IA (ro) (27)");

        Assert.Equal(expected: new MoodleGroupId(12), actual: group.Id);
        Assert.Equal(expected: "IA (ro)", actual: group.Name);
        Assert.Equal(expected: 27, actual: group.MemberCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("IA (ro)")]
    [InlineData("IA (many)")]
    public void ParseGroupRejectsLabelsWithoutAMemberCount(string label)
    {
        var error = Assert.Throws<MoodleAutomationException>(() =>
            CourseGroupsPage.ParseGroup(id: 12, label: label));

        Assert.Equal(expected: MoodleProblem.UnrecognizedPage, actual: error.Problem);
    }

    [Fact]
    public void ParseFunctionResultReturnsTheDataOfASuccessfulBatch()
    {
        const string Json = """[{"error": false, "data": {"cohorts": [{"id": 1}]}}]""";

        var data = MoodleAjax.ParseFunctionResult(Json);

        var cohorts = data.GetProperty("cohorts");
        Assert.Equal(expected: 1, actual: cohorts.GetArrayLength());
    }

    [Fact]
    public void ParseFunctionResultThrowsTheMessageOfARejectedCall()
    {
        const string Json = """
            [{"error": true, "exception": {"message": "Invalid parameter value", "errorcode": "invalidparameter"}}]
            """;

        var error = Assert.Throws<MoodleAutomationException>(() => MoodleAjax.ParseFunctionResult(Json));

        Assert.Equal(expected: MoodleProblem.MoodleError, actual: error.Problem);
        Assert.Equal(expected: "Invalid parameter value", actual: error.Detail);
    }

    [Fact]
    public void ParseFunctionResultThrowsTheErrorOfARejectedBatch()
    {
        const string Json = """{"error": "Session key not valid", "errorcode": "servicerequireslogin"}""";

        var error = Assert.Throws<MoodleAutomationException>(() => MoodleAjax.ParseFunctionResult(Json));

        Assert.Equal(expected: MoodleProblem.MoodleError, actual: error.Problem);
        Assert.Equal(expected: "Session key not valid", actual: error.Detail);
    }

    [Fact]
    public void ParseFunctionResultRejectsNonJsonResponses()
    {
        const string Html = "<html><body>Not JSON</body></html>";

        var error = Assert.Throws<MoodleAutomationException>(() => MoodleAjax.ParseFunctionResult(Html));

        Assert.Equal(expected: MoodleProblem.MoodleError, actual: error.Problem);
        Assert.Equal(expected: "The response is not JSON.", actual: error.Detail);
    }

    [Fact]
    public void ParseCohortsDecodesNamesAndDropsDuplicateIds()
    {
        using var document = JsonDocument.Parse("""
            {
                "cohorts": [
                    {"id": 11, "name": "IA &amp; IB", "idnumber": "cohort-ia"},
                    {"id": 11, "name": "IA &amp; IB", "idnumber": "cohort-ia"},
                    {"id": 12, "name": "No idnumber", "idnumber": null}
                ]
            }
            """);

        var cohorts = CourseEnrolment.ParseCohorts(document.RootElement);

        Assert.Equal(expected: 2, actual: cohorts.Count);
        Assert.Equal(expected: new MoodleCohortId(11), actual: cohorts[0].Id);
        Assert.Equal(expected: "IA & IB", actual: cohorts[0].Name);
        Assert.Equal(expected: "cohort-ia", actual: cohorts[0].IdNumber);
        Assert.Equal(expected: new MoodleCohortId(12), actual: cohorts[1].Id);
        Assert.Equal(expected: "", actual: cohorts[1].IdNumber);
    }

    [Fact]
    public void CreateJsonIsEmptyWithoutConditions()
    {
        var json = AccessRestrictions.CreateJson(visibleFrom: null, group: OptionalMoodleGroupId.Null);

        Assert.Equal(expected: "", actual: json);
    }

    [Fact]
    public void CreateJsonAddsADateCondition()
    {
        var json = AccessRestrictions.CreateJson(visibleFrom: UnixTime, group: OptionalMoodleGroupId.Null);
        using var document = JsonDocument.Parse(json);

        var restrictions = document.RootElement;
        var op = restrictions.GetProperty("op");
        Assert.Equal(expected: "&", actual: op.GetString());
        var conditions = restrictions.GetProperty("c");
        Assert.Equal(expected: 1, actual: conditions.GetArrayLength());
        var date = conditions[0];
        var dateType = date.GetProperty("type");
        var comparison = date.GetProperty("d");
        var time = date.GetProperty("t");
        Assert.Equal(expected: "date", actual: dateType.GetString());
        Assert.Equal(expected: ">=", actual: comparison.GetString());
        Assert.Equal(expected: UnixTime, actual: time.GetInt64());
        var shown = restrictions.GetProperty("showc");
        Assert.Equal(expected: 1, actual: shown.GetArrayLength());
        Assert.False(shown[0].GetBoolean());
    }

    [Fact]
    public void CreateJsonAddsAGroupCondition()
    {
        var groupId = new MoodleGroupId(42);
        OptionalMoodleGroupId optionalGroup = groupId;
        var json = AccessRestrictions.CreateJson(visibleFrom: null, group: optionalGroup);
        using var document = JsonDocument.Parse(json);

        var restrictions = document.RootElement;
        var conditions = restrictions.GetProperty("c");
        Assert.Equal(expected: 1, actual: conditions.GetArrayLength());
        var group = conditions[0];
        var groupType = group.GetProperty("type");
        var groupIdElement = group.GetProperty("id");
        Assert.Equal(expected: "group", actual: groupType.GetString());
        Assert.Equal(expected: 42, actual: groupIdElement.GetInt32());
        var shown = restrictions.GetProperty("showc");
        Assert.Equal(expected: 1, actual: shown.GetArrayLength());
        Assert.False(shown[0].GetBoolean());
    }

    [Fact]
    public void CreateJsonAddsDateAndGroupConditionsThatAreNotShownWhenUnmet()
    {
        var groupId = new MoodleGroupId(42);
        OptionalMoodleGroupId optionalGroup = groupId;
        var json = AccessRestrictions.CreateJson(visibleFrom: UnixTime, group: optionalGroup);
        using var document = JsonDocument.Parse(json);

        var restrictions = document.RootElement;
        var op = restrictions.GetProperty("op");
        Assert.Equal(expected: "&", actual: op.GetString());
        var conditions = restrictions.GetProperty("c");
        Assert.Equal(expected: 2, actual: conditions.GetArrayLength());
        var date = conditions[0];
        var group = conditions[1];
        var dateType = date.GetProperty("type");
        var groupType = group.GetProperty("type");
        var groupIdElement = group.GetProperty("id");
        Assert.Equal(expected: "date", actual: dateType.GetString());
        Assert.Equal(expected: "group", actual: groupType.GetString());
        Assert.Equal(expected: 42, actual: groupIdElement.GetInt32());
        var shown = restrictions.GetProperty("showc");
        Assert.Equal(expected: 2, actual: shown.GetArrayLength());
        Assert.False(shown[0].GetBoolean());
        Assert.False(shown[1].GetBoolean());
    }

    [Theory]
    [InlineData(QuizVisibility.Visible, "", "")]
    [InlineData(QuizVisibility.Visible, "1", "1")]
    [InlineData(QuizVisibility.HiddenUntilOpen, "", "1")]
    [InlineData(QuizVisibility.HiddenUntilOpen, "1", "1")]
    [InlineData(QuizVisibility.Hidden, "", "")]
    [InlineData(QuizVisibility.Hidden, "1", "")]
    public void VisibilityToPublishKeepsTheFormDefaultUnlessTheQuizStaysHidden(
        QuizVisibility requested,
        string formVisibility,
        string expectedPublish)
    {
        var actual = QuizSettingsPage.VisibilityToPublish(requested, formVisibility: formVisibility);

        Assert.Equal(expected: expectedPublish, actual: actual);
    }

    [Fact]
    public void VerifyGroupAcceptsUnchangedGroupsWithMembers()
    {
        var name = new MoodleGroupName("IA");
        var groupId = new MoodleGroupId(12);
        var existing = new ExistingGroup(Id: groupId, Name: "IA", MemberCount: 3);
        var plannedExisting = PlannedGroup.Existing(name: name, group: existing);
        var cohortId = new MoodleCohortId(5);
        var cohort = new ExistingCohort(
            Id: cohortId,
            Name: "IA",
            IdNumber: "ia",
            HasEnrolledMembers: true);
        var plannedFromCohort = PlannedGroup.FromCohort(name: name, cohort: cohort);

        MoodleQuizApplier.VerifyGroup(planned: plannedExisting, current: existing);
        MoodleQuizApplier.VerifyGroup(planned: plannedFromCohort, current: existing);
    }

    [Fact]
    public void VerifyGroupRejectsAMissingGroup()
    {
        var name = new MoodleGroupName("IA");
        var planned = PlannedGroup.Unresolved(name);

        var error = Assert.Throws<MoodleAutomationException>(() =>
            MoodleQuizApplier.VerifyGroup(planned: planned, current: null));

        Assert.Equal(expected: MoodleProblem.GroupChanged, actual: error.Problem);
        Assert.Contains(expectedSubstring: "no longer exists", actualString: error.Detail);
    }

    [Fact]
    public void VerifyGroupRejectsAGroupReplacedAfterPreflight()
    {
        var name = new MoodleGroupName("IA");
        var plannedId = new MoodleGroupId(12);
        var currentId = new MoodleGroupId(13);
        var plannedGroup = new ExistingGroup(Id: plannedId, Name: "IA", MemberCount: 3);
        var currentGroup = new ExistingGroup(Id: currentId, Name: "IA", MemberCount: 3);
        var planned = PlannedGroup.Existing(name: name, group: plannedGroup);

        var error = Assert.Throws<MoodleAutomationException>(() =>
            MoodleQuizApplier.VerifyGroup(planned: planned, current: currentGroup));

        Assert.Equal(expected: MoodleProblem.GroupChanged, actual: error.Problem);
        Assert.Contains(expectedSubstring: "was replaced", actualString: error.Detail);
    }

    [Fact]
    public void VerifyGroupRejectsAGroupWithoutMembers()
    {
        var name = new MoodleGroupName("IA");
        var groupId = new MoodleGroupId(12);
        var plannedGroup = new ExistingGroup(Id: groupId, Name: "IA", MemberCount: 3);
        var currentGroup = new ExistingGroup(Id: groupId, Name: "IA", MemberCount: 0);
        var planned = PlannedGroup.Existing(name: name, group: plannedGroup);

        var error = Assert.Throws<MoodleAutomationException>(() =>
            MoodleQuizApplier.VerifyGroup(planned: planned, current: currentGroup));

        Assert.Equal(expected: MoodleProblem.GroupChanged, actual: error.Problem);
        Assert.Contains(expectedSubstring: "has no members", actualString: error.Detail);
    }

    [Fact]
    public void ReadGroupsIsReadOnlyWhileEnrollingAndCreatingGroupsMutate()
    {
        Assert.False(MoodleApplySteps.IsMutating(MoodleApplyStep.ReadGroups));
        Assert.True(MoodleApplySteps.IsMutating(MoodleApplyStep.EnrolStudents));
        Assert.True(MoodleApplySteps.IsMutating(MoodleApplyStep.CreateGroup));
    }

    [Fact]
    public void MissingGroupsSkipsExistingGroupsIgnoringCaseAndDuplicates()
    {
        MoodleQuizTarget[] targets =
        [
            MoodleQuizTarget.ForGroup("IA"),
            MoodleQuizTarget.ForGroup("IB"),
            MoodleQuizTarget.ForGroup("ia"),
            MoodleQuizTarget.ForGroup("IB"),
        ];
        var groupId = new MoodleGroupId(12);
        ExistingGroup[] groups = [new ExistingGroup(Id: groupId, Name: "  ia ", MemberCount: 2)];

        var missing = StudentGroupPlanner.MissingGroups(targets: targets, groups: groups);

        var names = missing.Select(name => name.Value);
        Assert.Equal(expected: ["IB"], actual: names);
    }
}
