using System.Diagnostics;
using Anton.Utilities;

namespace MoodleTestGen.Moodle;

/// <summary>Live Moodle state that collides with what <c>moodle apply</c> would create.</summary>
public enum ConflictKind
{
    /// <summary>A target Question Bank Category already exists in the course.</summary>
    ExistingCategory,

    /// <summary>
    /// Questions with the same <c>idnumber</c> or name already exist in the target categories.
    /// Importing them again would make Moodle silently strip the duplicate <c>idnumber</c>.
    /// </summary>
    DuplicateQuestions,

    /// <summary>A Moodle Quiz with the planned title already exists in the course.</summary>
    ExistingQuiz,
}

/// <summary>
/// How to handle a conflict. v1 never modifies existing Moodle questions, categories or quizzes,
/// so every resolution either creates something new, leaves something out, or stops.
/// </summary>
public enum ConflictResolution
{
    /// <summary>Stop before making any change. This is the default for every conflict.</summary>
    Abort,

    /// <summary>Create a new category or quiz under a fresh name such as <c>"Quiz (2)"</c>.</summary>
    CreateNew,

    /// <summary>
    /// Do not import duplicate questions; the new Moodle Quiz uses the existing bank questions.
    /// </summary>
    Skip,
}

/// <summary>The chosen <see cref="ConflictResolution"/> for each <see cref="ConflictKind"/>.</summary>
public readonly struct ConflictPolicy
{
    private static readonly OneForEachEnumMemberArray<ConflictKind, EnumBitArray<ConflictResolution>> AllowedResolutions =
        OneForEach.Enum<ConflictKind>()
            .Builder<EnumBitArray<ConflictResolution>>()
            .Set(ConflictKind.ExistingCategory, new(ConflictResolution.CreateNew, ConflictResolution.Abort))
            .Set(ConflictKind.DuplicateQuestions, new(ConflictResolution.Skip, ConflictResolution.Abort))
            .Set(ConflictKind.ExistingQuiz, new(ConflictResolution.CreateNew, ConflictResolution.Abort))
            .Build();

    private readonly OneForEachEnumMemberArray<ConflictKind, ConflictResolution> _resolutions;

    private ConflictPolicy(OneForEachEnumMemberArray<ConflictKind, ConflictResolution> resolutions)
    {
        _resolutions = resolutions;
    }

    /// <summary>Aborts on every conflict.</summary>
    public static ConflictPolicy AbortOnAnyConflict
    {
        get
        {
            var resolutions = OneForEach.Enum<ConflictKind>()
                .CreateArray<ConflictResolution>();
            return new(resolutions);
        }
    }

    public ConflictResolution this[ConflictKind kind] => Resolutions[kind];

    private OneForEachEnumMemberArray<ConflictKind, ConflictResolution> Resolutions
    {
        get
        {
            Debug.Assert(_resolutions.Storage is not null, "Use ConflictPolicy.AbortOnAnyConflict instead of default.");
            return _resolutions;
        }
    }

    public static bool IsAllowed(ConflictKind kind, ConflictResolution resolution)
    {
        return AllowedResolutions[kind].IsSet(resolution);
    }

    public static EnumBitArray<ConflictResolution> AllowedFor(ConflictKind kind) => AllowedResolutions[kind];

    public ConflictPolicy With(ConflictKind kind, ConflictResolution resolution)
    {
        Debug.Assert(IsAllowed(kind, resolution), "Check IsAllowed before choosing a resolution.");
        var resolutions = Resolutions.Copy();
        resolutions[kind] = resolution;
        return new(resolutions);
    }
}
