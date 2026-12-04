using System.Diagnostics;
using Anton.Utilities.Wrappers;

namespace MoodleTestGen;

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

