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

internal sealed record ModuleCategories(
    QuestionBankLocation Location,
    IReadOnlyList<ExistingCategory> Categories);

internal sealed class PreflightBankProbe
{
    private readonly CourseCategories? _courseCategories;
    private readonly CourseQuestionBanks? _sharedBanks;

    private PreflightBankProbe(
        QuestionBankMode mode,
        CourseCategories? courseCategories,
        CourseQuestionBanks? sharedBanks)
    {
        Mode = mode;
        _courseCategories = courseCategories;
        _sharedBanks = sharedBanks;
    }

    public QuestionBankMode Mode { get; }

    public CourseCategories CourseCategories
    {
        get
        {
            if (Mode != QuestionBankMode.Course)
            {
                throw new InvalidOperationException("This preflight probe detected shared Question Banks, not a course Question Bank.");
            }
            return _courseCategories!;
        }
    }

    public CourseQuestionBanks SharedBanks
    {
        get
        {
            if (Mode != QuestionBankMode.SharedModule)
            {
                throw new InvalidOperationException("This preflight probe detected a course Question Bank, not shared Question Banks.");
            }
            return _sharedBanks!;
        }
    }

    public static PreflightBankProbe ForCourse(CourseCategories courseCategories)
    {
        return new PreflightBankProbe(
            mode: QuestionBankMode.Course,
            courseCategories: courseCategories,
            sharedBanks: null);
    }

    public static PreflightBankProbe ForSharedBanks(CourseQuestionBanks sharedBanks)
    {
        return new PreflightBankProbe(
            mode: QuestionBankMode.SharedModule,
            courseCategories: null,
            sharedBanks: sharedBanks);
    }
}

/// <summary>
/// Reads Question Bank Categories from the category management page. Moodle 4.5+ renders
/// a reactive list with <c>data-*</c> attributes; 4.1 to 4.4 render nested links. The category
/// <c>select</c>s elsewhere are not used because their labels are ambiguous.
/// </summary>
internal sealed partial class QuestionCategoryPage(MoodleBrowserSession session)
{
    private static readonly string[] CategoryOrQuestionBanksPageIds =
    [
        MoodleSelectors.PageIds.Categories,
        MoodleSelectors.PageIds.QuestionBanks,
    ];

    /// <summary>
    /// Auto-detects Moodle 4.1–4.5 (course Question Bank) vs Moodle 5.0+ (shared <c>mod_qbank</c>
    /// banks) by opening <c>category.php?courseid=</c>, which redirects to <c>question/banks.php</c>
    /// on Moodle 5.0+.
    /// </summary>
    public async Task<PreflightBankProbe> ProbeCourseOrQuestionBanksAsync(
        MoodleCourseId courseId,
        CancellationToken cancellationToken = default)
    {
        var bodyId = await session.GotoAnyAsync(
            relativeUrl: MoodleUrls.Categories(courseId),
            expectedPageIds: CategoryOrQuestionBanksPageIds,
            cancellationToken: cancellationToken);
        if (bodyId == MoodleSelectors.PageIds.QuestionBanks)
        {
            var sharedBanks = await new QuestionBanksPage(session).ReadCurrentPageAsync(courseId, cancellationToken);
            return PreflightBankProbe.ForSharedBanks(sharedBanks);
        }
        var courseCategories = await ReadCourseCategoriesFromCurrentPageAsync(courseId);
        return PreflightBankProbe.ForCourse(courseCategories);
    }

    public async Task<ModuleCategories> ReadModuleAsync(
        MoodleCourseId courseId,
        MoodleCourseModuleId questionBankId,
        CancellationToken cancellationToken = default)
    {
        var location = await ReadModuleContextAsync(courseId, questionBankId, cancellationToken);
        var rows = await ReadRowsAsync();
        var categories = CategoryTree.BuildPaths(rows, location.Context);
        return new ModuleCategories(Location: location, Categories: categories);
    }

    public async Task<QuestionBankLocation> ReadModuleContextAsync(
        MoodleCourseId courseId,
        MoodleCourseModuleId questionBankId,
        CancellationToken cancellationToken = default)
    {
        await session.GotoAsync(
            relativeUrl: MoodleUrls.Categories(questionBankId),
            expectedPageId: MoodleSelectors.PageIds.Categories,
            cancellationToken: cancellationToken);
        var config = await session.ReadConfigAsync();
        if (config.CourseId != courseId.Value)
        {
            throw new MoodleAutomationException(MoodleProblem.CourseMismatch, detail: "");
        }
        if (!config.ContextId.HasValue)
        {
            throw new MoodleAutomationException(
                MoodleProblem.UnexpectedPage,
                detail: "M.cfg.contextid is missing or non-positive.");
        }
        return QuestionBankLocation.ForModule(moduleId: questionBankId, contextId: config.ContextId.ValueOrThrow);
    }

    public async Task<IReadOnlyList<ExistingCategory>> ReadAsync(
        MoodleCourseId courseId,
        QuestionBankLocation location,
        CancellationToken cancellationToken = default)
    {
        await session.GotoAsync(
            relativeUrl: MoodleUrls.Categories(location),
            expectedPageId: MoodleSelectors.PageIds.Categories,
            cancellationToken: cancellationToken);
        var config = await session.ReadConfigAsync();
        if (config.CourseId != courseId.Value)
        {
            throw new MoodleAutomationException(MoodleProblem.CourseMismatch, detail: "");
        }
        var rows = await ReadRowsAsync();
        return CategoryTree.BuildPaths(rows, location.Context);
    }

    private async Task<CourseCategories> ReadCourseCategoriesFromCurrentPageAsync(MoodleCourseId courseId)
    {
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
