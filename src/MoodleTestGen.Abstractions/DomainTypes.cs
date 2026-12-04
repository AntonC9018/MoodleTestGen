using System.Diagnostics;
using Anton.Utilities.Wrappers;

namespace MoodleTestGen;

/// <summary>A quiz name that is safe to use as a single file name component.</summary>
[Wrapper]
public readonly partial record struct QuizName(string Value)
{
    private const string ForbiddenCharacters = "<>:\"/\\|?*";

    public string Value { get; } = Validate(Value);

    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        if (value is "." or "..")
        {
            return false;
        }
        if (value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }
        if (value.Any(IsForbiddenCharacter))
        {
            return false;
        }
        return true;
    }

    private static bool IsForbiddenCharacter(char character)
    {
        if (character < ' ')
        {
            return true;
        }
        if (ForbiddenCharacters.Contains(character))
        {
            return true;
        }
        return false;
    }

    private static string Validate(string value)
    {
        Debug.Assert(IsValid(value));
        return value;
    }
}

[Wrapper]
public readonly partial record struct Degree(string Value);

[Wrapper]
public readonly partial record struct Specialty(string Value);

[Wrapper]
public readonly partial record struct AttendanceMode(string Value);

[Wrapper]
public readonly partial record struct BaseCategoryPath(string Value)
{
    public FullCategoryPath ToFullPath() => new(Validate(Value));

    private static string Validate(string value)
    {
        Debug.Assert(!string.IsNullOrWhiteSpace(value));
        Debug.Assert(value.Split('/').All(segment => segment.Length > 0));
        return value;
    }
}

[Wrapper]
public readonly partial record struct FullCategoryPath(string Value)
{
    public FullCategoryPath Append(string segment)
    {
        Debug.Assert(!string.IsNullOrWhiteSpace(segment));
        Debug.Assert(!segment.Contains('/'));
        return new($"{Value}/{segment}");
    }
}

