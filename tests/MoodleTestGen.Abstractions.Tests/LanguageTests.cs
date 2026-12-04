using System.Runtime.InteropServices;
using MoodleTestGen;

namespace MoodleTestGen.Abstractions.Tests;

public static class LanguageTestExtensions
{
    extension(Language)
    {
        public static Language De => Language.Parse("de");
    }
}

public sealed class LanguageTests
{
    [Fact]
    public void CodeIsTwoBytesAndNormalizesAsciiCase()
    {
        Assert.Equal(expected: 2, actual: Marshal.SizeOf<LanguageCode>());
        Assert.Equal(expected: 2, actual: Marshal.SizeOf<Language>());
        var parsedLanguage = Language.Parse("EN");
        Assert.Equal(expected: "en", actual: parsedLanguage.ToString());
        var germanLanguage = Language.Parse("de");
        Assert.Equal(expected: germanLanguage, actual: Language.De);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("eng")]
    [InlineData("1a")]
    [InlineData("éa")]
    public void TryParseRejectsInvalidCodes(string code)
    {
        var success = Language.TryParse(code, out _);
        Assert.False(condition: success);
    }

    [Fact]
    public void DefaultLanguageCodeIsOptionalSentinel()
    {
        var defaultOptional = default(OptionalLanguage);
        Assert.Equal(expected: defaultOptional, actual: OptionalLanguage.Null);
    }
}
