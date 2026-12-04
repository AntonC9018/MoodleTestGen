# MoodleTestGen.Abstractions

Shared value types for MoodleTestGen packages. `Language` stores a two-letter lowercase ASCII
code in two bytes. `Degree`, `Specialty`, and `AttendanceMode` are open string wrappers. Add
application-specific values for those wrappers using C# 14 extension blocks:

```csharp
extension(Degree)
{
    public static Degree Example => new("Example");
}
```

Language codes are normalized to lowercase. Add additional codes with an extension block:

```csharp
extension(Language)
{
    public static Language De => Language.Parse("de");
}
```

`BaseCategoryPath` and `FullCategoryPath` hold slash-separated Moodle category paths.
