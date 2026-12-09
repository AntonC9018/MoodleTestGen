using System.Globalization;
using Anton.Utilities;
using CommandDotNet;
using MoodleTestGen.Moodle;

namespace MoodleTestGen.Cli;

/// <summary>Arguments of <c>moodle apply</c>. Connection settings come from configuration.</summary>
public sealed class MoodleApplyArguments : IArgumentModel
{
    [Operand(Description = "The registered quiz to apply.")]
    public string Quiz { get; set; } = "";

    [Option("course", Description = "Moodle course id; defaults to Moodle:CourseId.")]
    public int? Course { get; set; }

    [Option('l', "language", Description = "Apply one language; defaults to every quiz language.")]
    public string? Language { get; set; }

    [Option("title", Description = "Moodle Quiz title; defaults to the quiz name (plus the language when multilingual).")]
    public string? Title { get; set; }

    [Option("section", Description = "0-based course section number that receives the Moodle Quiz; defaults to 0, the top section.")]
    public int? Section { get; set; }

    [Option("section-id", Description = "Moodle database id of the course section (course_sections.id).")]
    public int? SectionId { get; set; }

    [Option("section-name", Description = "Name of the course section as shown on the course page (case-insensitive).")]
    public string? SectionName { get; set; }

    [Option("duration", Description = "Quiz time limit, e.g. 01:30:00; overrides the registered Moodle settings.")]
    public string? Duration { get; set; }

    [Option("dry-run", Description = "Only read Moodle and print the plan.")]
    public bool DryRun { get; set; }

    [Option("headed", Description = "Show the browser; sign in by hand when no session or password is available.")]
    public bool Headed { get; set; }

    [Option("on-existing-category", Description = "create-new | abort")]
    public string OnExistingCategory { get; set; } = MoodleCommands.AbortValue;

    [Option("on-duplicate-questions", Description = "skip | abort")]
    public string OnDuplicateQuestions { get; set; } = MoodleCommands.AbortValue;

    [Option("on-existing-quiz", Description = "create-new | abort")]
    public string OnExistingQuiz { get; set; } = MoodleCommands.AbortValue;

    [Option("diagnostics", Description = "Directory for failure diagnostics; defaults to Moodle:DiagnosticsDirectory.")]
    public string? Diagnostics { get; set; }
}

[Command("moodle", Description = "Work with a live Moodle site through a browser.")]
public sealed class MoodleCommands(MoodleTestGenApp.AppState state)
{
    public const string AbortValue = "abort";

    public const int SuccessExitCode = 0;
    public const int FailureExitCode = 1;
    public const int UsageExitCode = 2;
    public const int BlockedExitCode = 3;

    private static readonly OneForEachEnumMemberArray<ConflictResolution, string> ResolutionValues =
        OneForEach.Enum<ConflictResolution>()
            .Builder<string>()
            .Set(ConflictResolution.Abort, AbortValue)
            .Set(ConflictResolution.CreateNew, "create-new")
            .Set(ConflictResolution.Skip, "skip")
            .Build();

    private static readonly OneForEachEnumMemberArray<ConflictKind, string> ConflictOptions =
        OneForEach.Enum<ConflictKind>()
            .Builder<string>()
            .Set(ConflictKind.ExistingCategory, "--on-existing-category")
            .Set(ConflictKind.DuplicateQuestions, "--on-duplicate-questions")
            .Set(ConflictKind.ExistingQuiz, "--on-existing-quiz")
            .Build();

    [Command(
        "apply",
        Description = "Import a quiz's questions into a Moodle course and create a new Moodle Quiz.")]
    public async Task<int> Apply(
        MoodleApplyArguments arguments,
        IConsole console,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        var requests = CreateRequests(arguments, errors);
        var options = CreateConnectionOptions(arguments, errors);
        if (errors.Count > 0)
        {
            foreach (var error in errors)
            {
                console.Error.WriteLine(error);
            }
            return UsageExitCode;
        }
        try
        {
            await using var applier = await MoodleQuizApplier.ConnectAsync(options, cancellationToken);
            return await PlanAndApplyAsync(applier, requests, arguments.DryRun, console, cancellationToken);
        }
        catch (MoodleApplyException exception)
        {
            console.Error.WriteLine(exception.Message);
            return FailureExitCode;
        }
        catch (FreshNameUnavailableException exception)
        {
            console.Error.WriteLine(exception.Message);
            return FailureExitCode;
        }
        catch (OperationCanceledException)
        {
            console.Error.WriteLine("Operation canceled.");
            return FailureExitCode;
        }
    }

    private static async Task<int> PlanAndApplyAsync(
        MoodleQuizApplier applier,
        IReadOnlyList<MoodleApplyRequest> requests,
        bool dryRun,
        IConsole console,
        CancellationToken cancellationToken)
    {
        var plans = new List<ApplyPlan>();
        foreach (var request in requests)
        {
            var plan = await applier.PlanAsync(request, cancellationToken);
            console.Out.WriteLine(ApplyPlanReport.Render(plan));
            plans.Add(plan);
        }
        if (!CheckPlansReady(plans, console))
        {
            return BlockedExitCode;
        }
        if (dryRun)
        {
            console.Out.WriteLine("Dry run: nothing was changed.");
            return SuccessExitCode;
        }
        foreach (var plan in plans)
        {
            var result = await applier.ApplyAsync(plan, cancellationToken);
            var questions = $"{result.ImportedQuestions} imported, {result.ReusedQuestions} reused";
            var summary = $"Created Moodle Quiz '{result.QuizTitle}' with {result.QuizSlots} slot(s) ({questions})";
            console.Out.WriteLine($"{summary}: {result.QuizUrl}");
        }
        return SuccessExitCode;
    }

    internal static bool CheckPlansReady(IReadOnlyList<ApplyPlan> plans, IConsole console)
    {
        var collisions = ApplyPlanner.FindCrossLanguageCollisions(plans);
        foreach (var collision in collisions)
        {
            console.Error.WriteLine(collision);
        }
        if (plans.Any(plan => !plan.IsReady))
        {
            var hasConflictBlocker = plans.Any(plan =>
                plan.Blockers.Any(blocker => blocker.Kind == ApplyBlockerKind.ConflictAborted));
            var hint = hasConflictBlocker
                ? "Nothing was changed: resolve the blockers above, e.g. with the --on-* options."
                : "Nothing was changed: resolve the blockers above.";
            console.Error.WriteLine(hint);
            return false;
        }
        if (collisions.Count > 0)
        {
            console.Error.WriteLine("Nothing was changed: resolve the cross-language collisions above before applying.");
            return false;
        }
        return true;
    }

    internal List<MoodleApplyRequest> CreateRequests(MoodleApplyArguments arguments, List<string> errors)
    {
        var requests = new List<MoodleApplyRequest>();
        if (!state.Quizzes.TryGetValue(arguments.Quiz, out var quiz))
        {
            errors.Add($"Unknown quiz '{arguments.Quiz}'. Run 'list' to see the registered quizzes.");
            return requests;
        }
        var courseId = ResolveCourseId(arguments, errors);
        var section = ResolveSectionSelector(arguments, errors);
        var policy = ConflictPolicy.AbortOnAnyConflict;
        policy = WithResolution(policy, ConflictKind.ExistingCategory, arguments.OnExistingCategory, errors);
        policy = WithResolution(policy, ConflictKind.DuplicateQuestions, arguments.OnDuplicateQuestions, errors);
        policy = WithResolution(policy, ConflictKind.ExistingQuiz, arguments.OnExistingQuiz, errors);
        var settings = QuizSettings(arguments, errors);
        var languages = Languages(arguments, quiz, errors);
        if (arguments.Title is not null)
        {
            if (string.IsNullOrWhiteSpace(arguments.Title))
            {
                errors.Add("--title must not be empty or whitespace.");
            }
            else if (languages.Count > 1)
            {
                errors.Add("--title needs --language for a multilingual quiz.");
            }
        }
        if (errors.Count > 0)
        {
            return requests;
        }
        foreach (var language in languages)
        {
            var title = arguments.Title ?? MoodleApplyRequest.DefaultQuizTitle(quiz, language);
            requests.Add(new MoodleApplyRequest
            {
                Quiz = quiz,
                Language = language,
                CourseId = new MoodleCourseId(courseId!.Value),
                QuizTitle = title,
                Section = section,
                Settings = settings,
                ConflictPolicy = policy,
            });
        }
        return requests;
    }

    internal MoodleSectionSelector ResolveSectionSelector(MoodleApplyArguments arguments, List<string> errors)
    {
        var cliOptionCount = 0;
        if (arguments.Section is not null)
        {
            cliOptionCount++;
        }
        if (arguments.SectionId is not null)
        {
            cliOptionCount++;
        }
        if (arguments.SectionName is not null)
        {
            cliOptionCount++;
        }
        if (arguments.Section is < 0)
        {
            errors.Add("--section must not be negative.");
        }
        if (arguments.SectionId is <= 0)
        {
            errors.Add("--section-id must be a positive integer.");
        }
        if (arguments.SectionName is not null && string.IsNullOrWhiteSpace(arguments.SectionName))
        {
            errors.Add("--section-name must not be empty or whitespace.");
        }
        if (cliOptionCount > 1)
        {
            errors.Add("Specify at most one of --section, --section-id, or --section-name.");
            return MoodleSectionSelector.Default;
        }
        if (cliOptionCount == 1)
        {
            if (arguments.Section is >= 0)
            {
                return MoodleSectionSelector.ByNumber(new MoodleCourseSection(arguments.Section.Value));
            }
            if (arguments.SectionId is > 0)
            {
                return MoodleSectionSelector.ById(new MoodleSectionId(arguments.SectionId.Value));
            }
            if (!string.IsNullOrWhiteSpace(arguments.SectionName))
            {
                return MoodleSectionSelector.ByName(arguments.SectionName);
            }
            return MoodleSectionSelector.Default;
        }
        return ResolveConfiguredSectionSelector(errors);
    }

    private MoodleSectionSelector ResolveConfiguredSectionSelector(List<string> errors)
    {
        var configuredNumber = NonEmpty(state.Configuration["Moodle:Section"]);
        var configuredId = NonEmpty(state.Configuration["Moodle:SectionId"]);
        var configuredName = NonEmpty(state.Configuration["Moodle:SectionName"]);
        var configuredCount = 0;
        if (configuredNumber is not null)
        {
            configuredCount++;
        }
        if (configuredId is not null)
        {
            configuredCount++;
        }
        if (configuredName is not null)
        {
            configuredCount++;
        }
        if (configuredCount == 0)
        {
            return MoodleSectionSelector.Default;
        }
        if (configuredCount > 1)
        {
            errors.Add("Configure at most one of Moodle:Section, Moodle:SectionId, or Moodle:SectionName.");
            return MoodleSectionSelector.Default;
        }
        if (configuredNumber is not null)
        {
            var parsed = int.TryParse(
                s: configuredNumber,
                style: NumberStyles.Integer,
                provider: CultureInfo.InvariantCulture,
                result: out var sectionNumber);
            if (!parsed || sectionNumber < 0)
            {
                errors.Add("Moodle:Section must be a non-negative integer.");
                return MoodleSectionSelector.Default;
            }
            return MoodleSectionSelector.ByNumber(new MoodleCourseSection(sectionNumber));
        }
        if (configuredId is not null)
        {
            var parsed = int.TryParse(
                s: configuredId,
                style: NumberStyles.Integer,
                provider: CultureInfo.InvariantCulture,
                result: out var sectionId);
            if (!parsed || sectionId <= 0)
            {
                errors.Add("Moodle:SectionId must be a positive integer.");
                return MoodleSectionSelector.Default;
            }
            return MoodleSectionSelector.ById(new MoodleSectionId(sectionId));
        }
        return MoodleSectionSelector.ByName(configuredName!);
    }

    private static ConflictPolicy WithResolution(
        ConflictPolicy policy,
        ConflictKind kind,
        string value,
        List<string> errors)
    {
        if (!TryParseResolution(value, out var resolution) || !ConflictPolicy.IsAllowed(kind, resolution))
        {
            var allowed = ConflictPolicy.AllowedFor(kind)
                .SetValues()
                .Select(allowedResolution => ResolutionValues[allowedResolution]);
            var allowedValues = string.Join(", ", allowed);
            var option = ConflictOptions[kind];
            errors.Add($"{option} must be one of: {allowedValues}.");
            return policy;
        }
        return policy.With(kind, resolution);
    }

    private static bool TryParseResolution(string value, out ConflictResolution resolution)
    {
        var normalized = value.Trim().ToLowerInvariant();
        foreach (var candidate in new EnumMembers<ConflictResolution>())
        {
            if (ResolutionValues[candidate] == normalized)
            {
                resolution = candidate;
                return true;
            }
        }
        resolution = ConflictResolution.Abort;
        return false;
    }

    private int? ResolveCourseId(MoodleApplyArguments arguments, List<string> errors)
    {
        if (arguments.Course is not null)
        {
            if (arguments.Course <= 1)
            {
                errors.Add("--course must be an integer greater than 1.");
                return null;
            }
            return arguments.Course;
        }
        var configured = state.Configuration["Moodle:CourseId"];
        if (string.IsNullOrWhiteSpace(configured))
        {
            errors.Add("Set the Moodle course id with --course or Moodle:CourseId.");
            return null;
        }
        var parsed = int.TryParse(
            s: configured,
            style: NumberStyles.Integer,
            provider: CultureInfo.InvariantCulture,
            result: out var courseId);
        if (!parsed || courseId <= 1)
        {
            errors.Add("Moodle:CourseId must be an integer greater than 1.");
            return null;
        }
        return courseId;
    }

    private MoodleQuizSettings QuizSettings(MoodleApplyArguments arguments, List<string> errors)
    {
        var settings = state.MoodleQuizSettings[arguments.Quiz];
        if (arguments.Duration is null)
        {
            return settings;
        }
        var parsed = TimeSpan.TryParse(arguments.Duration, CultureInfo.InvariantCulture, out var duration);
        if (!parsed || !QuizTimeLimit.IsValid(duration))
        {
            errors.Add("--duration must be a positive time span in whole seconds, e.g. 01:30:00.");
            return settings;
        }
        return settings with
        {
            TimeLimit = new QuizTimeLimit(duration),
        };
    }

    private static IReadOnlyList<Language> Languages(MoodleApplyArguments arguments, Quiz quiz, List<string> errors)
    {
        if (arguments.Language is null)
        {
            return quiz.Languages;
        }
        if (!Language.TryParse(arguments.Language, out var language) || !quiz.Languages.Contains(language))
        {
            var quizLanguages = string.Join(", ", quiz.Languages);
            errors.Add($"--language must be one of the quiz languages: {quizLanguages}.");
            return [];
        }
        return [language];
    }

    private MoodleConnectionOptions CreateConnectionOptions(MoodleApplyArguments arguments, List<string> errors)
    {
        var configuration = state.Configuration;
        var configuredBaseUrl = configuration["Moodle:BaseUrl"];
        if (!Uri.TryCreate(configuredBaseUrl, UriKind.Absolute, out var baseUrl)
            || !MoodleConnectionOptions.IsValidBaseUrl(baseUrl))
        {
            errors.Add("Set Moodle:BaseUrl (or --moodle-base-url) to an http(s) Moodle site root without query or fragment.");
            baseUrl = new Uri("https://moodle.example.invalid/");
        }
        var configuredStorageStatePath = configuration["Moodle:StorageStatePath"];
        var storageStatePath = string.IsNullOrWhiteSpace(configuredStorageStatePath)
            ? DefaultStorageStatePath(baseUrl)
            : configuredStorageStatePath;
        var diagnostics = arguments.Diagnostics
            ?? NonEmpty(configuration["Moodle:DiagnosticsDirectory"])
            ?? MoodleConnectionOptions.DefaultDiagnosticsDirectory;
        return new MoodleConnectionOptions
        {
            BaseUrl = baseUrl,
            StorageStatePath = storageStatePath,
            Username = configuration["Moodle:Username"] ?? "",
            Password = configuration["Moodle:Password"] ?? "",
            Headed = arguments.Headed,
            DiagnosticsDirectory = diagnostics,
            BrowserExecutablePath = configuration["Moodle:BrowserExecutablePath"] ?? "",
        };
    }

    /// <summary>One session file per Moodle scheme, host (and non-default port), in the user's local application data.</summary>
    public static string DefaultStorageStatePath(Uri baseUrl)
    {
        var root = ResolveUserDataRoot();
        var hostKey = baseUrl.IsDefaultPort
            ? $"{baseUrl.Scheme}-{baseUrl.Host}"
            : string.Create(CultureInfo.InvariantCulture, $"{baseUrl.Scheme}-{baseUrl.Host}-{baseUrl.Port}");
        var sanitizedHost = SanitizeFileNameSegment(hostKey);
        var fileName = $"moodle-session-{sanitizedHost}.json";
        var directory = Path.Combine(path1: root, path2: "MoodleTestGen");
        return Path.Combine(path1: directory, path2: fileName);
    }

    private static string ResolveUserDataRoot()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return localAppData;
        }
        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgDataHome))
        {
            return xdgDataHome;
        }
        var xdgConfigHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdgConfigHome))
        {
            return xdgConfigHome;
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Environment.GetEnvironmentVariable("HOME") ?? "";
        }
        if (!string.IsNullOrWhiteSpace(home))
        {
            var localDirectory = Path.Combine(path1: home, path2: ".local");
            return Path.Combine(path1: localDirectory, path2: "share");
        }
        return Path.GetTempPath();
    }

    private static string SanitizeFileNameSegment(string value)
    {
        var characters = new char[value.Length];
        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            var isSafe = char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_';
            characters[i] = isSafe ? character : '_';
        }
        return new string(characters);
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
