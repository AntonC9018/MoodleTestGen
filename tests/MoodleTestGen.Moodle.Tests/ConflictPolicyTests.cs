using Anton.Utilities;

namespace MoodleTestGen.Moodle.Tests;

public sealed class ConflictPolicyTests
{
    [Fact]
    public void AbortIsTheDefaultForEveryConflict()
    {
        var policy = ConflictPolicy.AbortOnAnyConflict;

        foreach (var kind in new EnumMembers<ConflictKind>())
        {
            Assert.Equal(expected: ConflictResolution.Abort, actual: policy[kind]);
        }
    }

    [Theory]
    [InlineData(ConflictKind.ExistingCategory, ConflictResolution.CreateNew, true)]
    [InlineData(ConflictKind.ExistingCategory, ConflictResolution.Skip, false)]
    [InlineData(ConflictKind.DuplicateQuestions, ConflictResolution.Skip, true)]
    [InlineData(ConflictKind.DuplicateQuestions, ConflictResolution.CreateNew, false)]
    [InlineData(ConflictKind.ExistingQuiz, ConflictResolution.CreateNew, true)]
    [InlineData(ConflictKind.ExistingQuiz, ConflictResolution.Skip, false)]
    [InlineData(ConflictKind.ExistingQuiz, ConflictResolution.Abort, true)]
    public void OnlyNonDestructiveResolutionsAreAllowed(ConflictKind kind, ConflictResolution resolution, bool allowed)
    {
        Assert.Equal(expected: allowed, actual: ConflictPolicy.IsAllowed(kind, resolution));
    }

    [Fact]
    public void WithReturnsAChangedCopy()
    {
        var original = ConflictPolicy.AbortOnAnyConflict;

        var changed = original.With(ConflictKind.ExistingQuiz, ConflictResolution.CreateNew);

        Assert.Equal(expected: ConflictResolution.Abort, actual: original[ConflictKind.ExistingQuiz]);
        Assert.Equal(expected: ConflictResolution.CreateNew, actual: changed[ConflictKind.ExistingQuiz]);
        Assert.Equal(expected: ConflictResolution.Abort, actual: changed[ConflictKind.ExistingCategory]);
    }
}
