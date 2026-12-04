namespace MoodleTestGen.Abstractions.Tests;

public sealed class QuizNameTests
{
    [Theory]
    [InlineData("arithmetic")]
    [InlineData("Synthetic quiz")]
    public void AcceptsPlainFileNames(string value)
    {
        Assert.True(QuizName.IsValid(value));
        var name = new QuizName(value);
        Assert.Equal(expected: value, actual: name.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("../escape")]
    [InlineData("a:b")]
    [InlineData("a\tb")]
    public void RejectsNamesUnsafeForFileNames(string? value)
    {
        Assert.False(QuizName.IsValid(value));
    }
}
