using System.Text.RegularExpressions;

namespace MoodleTestGen.Moodle;

/// <summary>How names that Moodle shows on its pages, such as section, group and quiz names, compare.</summary>
internal static partial class MoodleNames
{
    /// <summary>Trims and collapses runs of whitespace to a single space.</summary>
    public static string Normalize(string value)
    {
        var collapsed = WhitespaceRunPattern().Replace(input: value, replacement: " ");
        return collapsed.Trim();
    }

    /// <summary>Names match case-insensitively after whitespace normalization.</summary>
    public static bool Equal(string first, string second)
    {
        var normalizedFirst = Normalize(first);
        var normalizedSecond = Normalize(second);
        return string.Equals(normalizedFirst, normalizedSecond, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRunPattern();
}
