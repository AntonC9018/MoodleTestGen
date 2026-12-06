using System.Text.Json;
using System.Text.RegularExpressions;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.Categories;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>
/// One category as listed on the category page. <see cref="ParentValue"/> is the parent's
/// <c>"id,ctx"</c>, or empty for a category listed at the top level.
/// </summary>
internal sealed record CategoryRow(MoodleCategoryRef Ref, string Name, string ParentValue);

internal sealed record CourseCategories(MoodleCourse Course, IReadOnlyList<ExistingCategory> Categories);

/// <summary>
/// Reads the course's Question Bank Categories from the category management page. Moodle 4.5 renders
/// a reactive list with <c>data-*</c> attributes; 4.1 to 4.4 render nested links. The category
/// <c>select</c>s elsewhere are not used because their labels are ambiguous.
/// </summary>
internal sealed partial class QuestionCategoryPage(MoodleBrowserSession session)
{
    public async Task<CourseCategories> ReadAsync(MoodleCourseId courseId)
    {
        await session.GotoAsync(relativeUrl: MoodleUrls.Categories(courseId), expectedPageId: MoodleSelectors.PageIds.Categories);
        var config = await session.ReadConfigAsync();
        if (config.CourseId != courseId.Value)
        {
            throw new MoodleAutomationException(MoodleProblem.CourseMismatch, detail: "");
        }
        if (!config.CourseContextId.HasValue)
        {
            throw new MoodleAutomationException(
                MoodleProblem.UnexpectedPage,
                detail: "M.cfg.courseContextId is missing or non-positive.");
        }
        var context = config.CourseContextId.ValueOrThrow;
        var course = new MoodleCourse(Id: courseId, Context: context);
        var rows = await ReadRowsAsync();
        var categories = CategoryTree.BuildPaths(rows, context);
        return new CourseCategories(Course: course, Categories: categories);
    }

    private async Task<IReadOnlyList<CategoryRow>> ReadRowsAsync()
    {
        var reactiveLists = session.Page.Locator(Selectors.ReactiveCategoryLists);
        JsonElement rows;
        var isClassic = false;
        if (await reactiveLists.CountAsync() > 0)
        {
            var items = session.Page.Locator(Selectors.ReactiveItems);
            rows = await items.EvaluateAllAsync<JsonElement>(Selectors.ReadReactiveScript);
        }
        else
        {
            var links = session.Page.Locator(Selectors.ClassicItemLinks);
            if (await links.CountAsync() == 0)
            {
                throw new MoodleAutomationException(MoodleProblem.UnrecognizedPage, detail: "Question Bank Categories");
            }
            rows = await links.EvaluateAllAsync<JsonElement>(Selectors.ReadClassicScript);
            isClassic = true;
        }
        return rows.EnumerateArray()
            .Select(row => ToCategoryRow(row, isClassic))
            .ToArray();
    }

    private static CategoryRow ToCategoryRow(JsonElement row, bool isClassic)
    {
        var categoryValue = row.GetProperty("cat").GetString()!;
        var categoryRef = MoodleCategoryRef.Parse(categoryValue);
        var rawName = row.GetProperty("name").GetString()!;
        var name = isClassic ? NormalizeClassicCategoryName(rawName) : rawName;
        var parentValue = row.GetProperty("parentCat").GetString()!;
        return new CategoryRow(Ref: categoryRef, Name: name, ParentValue: parentValue);
    }

    /// <summary>
    /// Strips Mustache indentation/newlines and the trailing <c>(N)</c> question count from a
    /// Moodle 4.1–4.4 category link without collapsing internal runs of spaces in the name.
    /// </summary>
    internal static string NormalizeClassicCategoryName(string rawText)
    {
        var trimmed = rawText.Trim();
        return TrailingQuestionCountPattern().Replace(input: trimmed, replacement: "");
    }

    [GeneratedRegex(@"\s*\(\d+\)$")]
    private static partial Regex TrailingQuestionCountPattern();
}

internal static class CategoryTree
{
    /// <summary>
    /// Builds paths relative to the hidden "top" category for the categories of one context.
    /// A category whose parent is not listed is a child of "top". A <c>/</c> inside a name is
    /// written as <c>//</c>, as in Moodle XML.
    /// </summary>
    public static IReadOnlyList<ExistingCategory> BuildPaths(IReadOnlyList<CategoryRow> rows, MoodleContextId context)
    {
        var contextRows = rows
            .Where(row => row.Ref.Context == context)
            .ToDictionary(keySelector: row => row.Ref.ToQueryValue(), elementSelector: row => row);
        var paths = new Dictionary<string, string>();
        var result = new List<ExistingCategory>();
        foreach (var row in contextRows.Values)
        {
            var path = PathOf(row, contextRows, paths);
            var fullPath = new FullCategoryPath(path);
            result.Add(new ExistingCategory(Ref: row.Ref, Path: fullPath));
        }
        return result;
    }

    private static string PathOf(
        CategoryRow row,
        Dictionary<string, CategoryRow> rows,
        Dictionary<string, string> paths)
    {
        var key = row.Ref.ToQueryValue();
        if (paths.TryGetValue(key: key, value: out var known))
        {
            return known;
        }
        var segment = row.Name.Replace(oldValue: "/", newValue: "//", comparisonType: StringComparison.Ordinal);
        var path = rows.TryGetValue(row.ParentValue, out var parent)
            ? $"{PathOf(parent, rows, paths)}/{segment}"
            : segment;
        paths[key] = path;
        return path;
    }
}
