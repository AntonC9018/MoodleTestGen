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

    [Option("question-bank", Description = "Moodle 5.0+ shared Question Bank name; defaults to the requested quiz title.")]
    public string? QuestionBank { get; set; }

    [Option("duration", Description = "Quiz time limit, e.g. 01:30:00; overrides the registered Moodle settings.")]
    public string? Duration { get; set; }

    [Option("group", Description = "Create a quiz only for this course group or cohort; repeatable. Defaults to the configured targets.")]
    public IEnumerable<string>? Groups { get; set; }

    [Option("enrol-students", Description = "Enrol the students of the target cohorts who are not in the course yet.")]
    public bool EnrolStudents { get; set; }

    [Option("visibility", Description = "visible | hidden-until-open | hidden; defaults to the registered Moodle settings.")]
    public string? Visibility { get; set; }

    [Option("dry-run", Description = "Only read Moodle and print the plan.")]
    public bool DryRun { get; set; }

    [Option("headed", Description = "Show the browser; omitting it preserves the configured Headed setting.")]
    public bool Headed { get; set; }

    [Option("on-existing-category", Description = "create-new | abort")]
    public string? OnExistingCategory { get; set; }

    [Option("on-duplicate-questions", Description = "skip | abort")]
    public string? OnDuplicateQuestions { get; set; }

    [Option("on-existing-quiz", Description = "create-new | abort")]
    public string? OnExistingQuiz { get; set; }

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

    private static readonly OneForEachEnumMemberArray<QuizVisibility, string> VisibilityValues =
        OneForEach.Enum<QuizVisibility>()
            .Builder<string>()
            .Set(QuizVisibility.Visible, "visible")
            .Set(QuizVisibility.HiddenUntilOpen, "hidden-until-open")
            .Set(QuizVisibility.Hidden, "hidden")
            .Build();

    [Command(
        "apply",
        Description = "Import a quiz's questions into a Moodle course and create new Moodle Quizzes.")]
    public async Task<int> Apply(
        MoodleApplyArguments arguments,
        IConsole console,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        var (requests, options) = CreateApplyInputs(arguments, errors);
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
            foreach (var quiz in result.Quizzes)
            {
                var audience = quiz.Group is null
                    ? ""
                    : $" for group '{quiz.Group.Name}' ({quiz.Group.MemberCount} members)";
                var summary = $"Created Moodle Quiz '{quiz.Title}'{audience} with {quiz.Slots} slot(s) ({questions})";
                console.Out.WriteLine($"{summary}: {quiz.Url}");
            }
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

    internal readonly record struct ApplyInputs(
        List<MoodleApplyRequest> Requests,
        MoodleConnectionOptions Options);

    private readonly record struct ConfiguredSeedErrors(string? CourseIdError, string? SectionError);

    internal ApplyInputs CreateApplyInputs(
        MoodleApplyArguments arguments,
        List<string> errors)
    {
        var requests = new List<MoodleApplyRequest>();
        if (!state.Quizzes.TryGetValue(arguments.Quiz, out var quiz))
        {
            errors.Add($"Unknown quiz '{arguments.Quiz}'. Run 'list' to see the registered quizzes.");
            return new ApplyInputs(Requests: requests, Options: PlaceholderConnectionOptions());
        }

        var builder = new MoodleApplyBuilder();
        var seedErrors = SeedFromConfiguration(builder);
        builder.ResetOverrideTracking();

        foreach (var configureMoodle in state.MoodleConfigurators)
        {
            configureMoodle(builder);
        }
        if (state.QuizMoodleConfigurators.TryGetValue(arguments.Quiz, out var quizMoodleConfigurators))
        {
            foreach (var configureQuizMoodle in quizMoodleConfigurators)
            {
                configureQuizMoodle(builder);
            }
        }

        var titleFromCli = arguments.Title is not null;
        var questionBankFromCli = arguments.QuestionBank is not null;
        var hasCliCourseOption = arguments.Course is not null;
        var hasCliSectionOption =
            arguments.Section is not null || arguments.SectionId is not null || arguments.SectionName is not null;
        ApplyCliOverrides(
            builder: builder,
            arguments: arguments,
            errors: errors);

        var courseIdWasOverridden = builder.CourseIdWasAssigned || hasCliCourseOption;
        if (seedErrors.CourseIdError is not null && !courseIdWasOverridden)
        {
            errors.Add(seedErrors.CourseIdError);
        }
        else if (builder.CourseId is null && !hasCliCourseOption)
        {
            errors.Add("Set the Moodle course id with --course or Moodle:CourseId (or ConfigureMoodle).");
        }

        var sectionWasOverridden = builder.SectionWasAssigned || hasCliSectionOption;
        if (seedErrors.SectionError is not null && !sectionWasOverridden)
        {
            errors.Add(seedErrors.SectionError);
        }

        var options = BuildConnectionOptions(builder, errors);

        if (builder.QuestionBank is not null && string.IsNullOrWhiteSpace(builder.QuestionBank))
        {
            string questionBankError;
            if (questionBankFromCli)
            {
                questionBankError = "--question-bank must not be empty or whitespace.";
            }
            else if (builder.QuestionBankWasAssigned)
            {
                questionBankError = "QuestionBank must not be empty or whitespace.";
            }
            else
            {
                questionBankError = "Moodle:QuestionBank must not be empty or whitespace.";
            }
            errors.Add(questionBankError);
        }

        var languages = Languages(arguments, quiz, errors);
        var resolvedTitles = ResolveTitles(
            builder: builder,
            quiz: quiz,
            languages: languages,
            titleFromCli: titleFromCli,
            errors: errors);

        if (errors.Count > 0)
        {
            return new ApplyInputs(Requests: requests, Options: options);
        }

        var courseId = new MoodleCourseId(builder.CourseId!.Value);
        for (var index = 0; index < languages.Count; index++)
        {
            requests.Add(new MoodleApplyRequest
            {
                Quiz = quiz,
                Language = languages[index],
                CourseId = courseId,
                QuizTitle = resolvedTitles[index],
                Section = builder.Section,
                QuestionBankName = builder.QuestionBank,
                Settings = builder.QuizSettings,
                ConflictPolicy = builder.ConflictPolicy,
                Targets = builder.Targets,
                EnrolStudents = builder.EnrolStudents,
            });
        }
        return new ApplyInputs(Requests: requests, Options: options);
    }

    private ConfiguredSeedErrors SeedFromConfiguration(MoodleApplyBuilder builder)
    {
        var configuration = state.Configuration;
        builder.BaseUrl = NonEmpty(configuration["Moodle:BaseUrl"]);
        builder.Username = NonEmpty(configuration["Moodle:Username"]);
        builder.Password = NonEmpty(configuration["Moodle:Password"]);
        builder.StorageStatePath = NonEmpty(configuration["Moodle:StorageStatePath"]);
        builder.DiagnosticsDirectory = NonEmpty(configuration["Moodle:DiagnosticsDirectory"]);
        builder.BrowserExecutablePath = NonEmpty(configuration["Moodle:BrowserExecutablePath"]);
        if (configuration["Moodle:QuestionBank"] is { } configuredQuestionBank)
        {
            builder.QuestionBank = configuredQuestionBank;
        }
        string? courseIdError = null;
        var configuredCourseId = configuration["Moodle:CourseId"];
        if (!string.IsNullOrWhiteSpace(configuredCourseId))
        {
            var parsed = int.TryParse(
                s: configuredCourseId,
                style: NumberStyles.Integer,
                provider: CultureInfo.InvariantCulture,
                result: out var courseId);
            if (!parsed || courseId <= 1)
            {
                courseIdError = "Moodle:CourseId must be an integer greater than 1.";
            }
            else
            {
                builder.CourseId = courseId;
            }
        }
        builder.Section = ResolveConfiguredSectionSelector(out var sectionError);
        return new ConfiguredSeedErrors(CourseIdError: courseIdError, SectionError: sectionError);
    }

    private void ApplyCliOverrides(
        MoodleApplyBuilder builder,
        MoodleApplyArguments arguments,
        List<string> errors)
    {
        if (state.MoodleBaseUrlOverride is not null)
        {
            builder.BaseUrl = state.MoodleBaseUrlOverride;
        }
        if (state.MoodleUsernameOverride is not null)
        {
            builder.Username = state.MoodleUsernameOverride;
        }
        if (state.MoodleStorageStatePathOverride is not null)
        {
            builder.StorageStatePath = state.MoodleStorageStatePathOverride;
        }

        if (arguments.Course is not null)
        {
            if (arguments.Course <= 1)
            {
                errors.Add("--course must be an integer greater than 1.");
            }
            else
            {
                builder.CourseId = arguments.Course.Value;
            }
        }

        var cliSection = TryResolveCliSectionSelector(arguments, errors);
        if (cliSection.HasValue)
        {
            builder.Section = cliSection.Value;
        }

        if (arguments.QuestionBank is not null)
        {
            builder.QuestionBank = arguments.QuestionBank;
        }

        if (arguments.Title is not null)
        {
            builder.Title = arguments.Title;
        }

        if (arguments.Duration is not null)
        {
            var parsed = TimeSpan.TryParse(arguments.Duration, CultureInfo.InvariantCulture, out var duration);
            if (!parsed || !QuizTimeLimit.IsValid(duration))
            {
                errors.Add("--duration must be a positive time span in whole seconds, e.g. 01:30:00.");
            }
            else
            {
                builder.QuizSettings = builder.QuizSettings with
                {
                    TimeLimit = new QuizTimeLimit(duration),
                };
            }
        }

        if (arguments.Groups is not null)
        {
            builder.Targets = ResolveCliTargets(arguments.Groups, configured: builder.Targets, errors);
        }
        if (arguments.EnrolStudents)
        {
            builder.EnrolStudents = true;
        }
        if (arguments.Visibility is not null)
        {
            if (TryParseVisibility(arguments.Visibility, out var visibility))
            {
                builder.QuizSettings = builder.QuizSettings with
                {
                    Visibility = visibility,
                };
            }
            else
            {
                errors.Add("--visibility must be one of: visible, hidden-until-open, hidden.");
            }
        }

        if (arguments.Headed)
        {
            builder.Headed = true;
        }

        if (arguments.OnExistingCategory is not null)
        {
            builder.ConflictPolicy = WithResolution(
                builder.ConflictPolicy,
                ConflictKind.ExistingCategory,
                arguments.OnExistingCategory,
                errors);
        }
        if (arguments.OnDuplicateQuestions is not null)
        {
            builder.ConflictPolicy = WithResolution(
                builder.ConflictPolicy,
                ConflictKind.DuplicateQuestions,
                arguments.OnDuplicateQuestions,
                errors);
        }
        if (arguments.OnExistingQuiz is not null)
        {
            builder.ConflictPolicy = WithResolution(
                builder.ConflictPolicy,
                ConflictKind.ExistingQuiz,
                arguments.OnExistingQuiz,
                errors);
        }

        if (arguments.Diagnostics is not null)
        {
            builder.DiagnosticsDirectory = arguments.Diagnostics;
        }
    }

    /// <summary>A group that is already a configured target keeps that target's title and times.</summary>
    private static List<MoodleQuizTarget> ResolveCliTargets(
        IEnumerable<string> groups,
        IReadOnlyList<MoodleQuizTarget> configured,
        List<string> errors)
    {
        var targets = new List<MoodleQuizTarget>();
        foreach (var group in groups)
        {
            if (!MoodleGroupName.IsValid(group))
            {
                errors.Add($"--group '{group}' is not a supported Moodle group name.");
                continue;
            }
            var requested = MoodleQuizTarget.ForGroup(group);
            var target = configured.FirstOrDefault(candidate => string.Equals(
                candidate.Group.Value,
                requested.Group.Value,
                StringComparison.OrdinalIgnoreCase));
            targets.Add(target ?? requested);
        }
        return targets;
    }

    private static bool TryParseVisibility(string value, out QuizVisibility visibility)
    {
        var normalized = value.Trim().ToLowerInvariant();
        foreach (var candidate in new EnumMembers<QuizVisibility>())
        {
            if (VisibilityValues[candidate] == normalized)
            {
                visibility = candidate;
                return true;
            }
        }
        visibility = default;
        return false;
    }

    private static List<string> ResolveTitles(
        MoodleApplyBuilder builder,
        Quiz quiz,
        IReadOnlyList<Language> languages,
        bool titleFromCli,
        List<string> errors)
    {
        var titles = new List<string>(languages.Count);
        if (builder.Title is not null)
        {
            if (string.IsNullOrWhiteSpace(builder.Title))
            {
                var blankTitleError = titleFromCli
                    ? "--title must not be empty or whitespace."
                    : "Moodle quiz Title must not be empty or whitespace.";
                errors.Add(blankTitleError);
                return titles;
            }
            if (languages.Count > 1)
            {
                var multilingualTitleError = titleFromCli
                    ? "--title needs --language for a multilingual quiz."
                    : "Static Title cannot be used for a multilingual quiz; use TitleFunc or pass --language.";
                errors.Add(multilingualTitleError);
                return titles;
            }
            foreach (var _ in languages)
            {
                titles.Add(builder.Title);
            }
            return titles;
        }

        if (builder.TitleFunc is not null)
        {
            var hadBlankTitle = false;
            foreach (var language in languages)
            {
                var computed = builder.TitleFunc(quiz, language);
                if (string.IsNullOrWhiteSpace(computed))
                {
                    errors.Add($"TitleFunc returned an empty or whitespace title for language '{language}'.");
                    hadBlankTitle = true;
                    continue;
                }
                titles.Add(computed);
            }
            if (!hadBlankTitle && languages.Count > 1)
            {
                CheckDuplicateTitles(languages: languages, titles: titles, errors: errors);
            }
            return titles;
        }

        foreach (var language in languages)
        {
            titles.Add(MoodleApplyRequest.DefaultQuizTitle(quiz, language));
        }
        return titles;
    }

    private static void CheckDuplicateTitles(
        IReadOnlyList<Language> languages,
        IReadOnlyList<string> titles,
        List<string> errors)
    {
        for (var current = 1; current < languages.Count; current++)
        {
            for (var previous = 0; previous < current; previous++)
            {
                if (ApplyPlanner.TitlesEqual(first: titles[previous], second: titles[current]))
                {
                    var duplicateMessage =
                        $"Languages '{languages[previous]}' and '{languages[current]}' produce the same Moodle Quiz title '{titles[current]}'. Return distinct titles from TitleFunc or pass --language.";
                    errors.Add(duplicateMessage);
                    break;
                }
            }
        }
    }

    private static MoodleSectionSelector? TryResolveCliSectionSelector(
        MoodleApplyArguments arguments,
        List<string> errors)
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
            return null;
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
        }
        return null;
    }

    private MoodleSectionSelector ResolveConfiguredSectionSelector(out string? error)
    {
        error = null;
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
            error = "Configure at most one of Moodle:Section, Moodle:SectionId, or Moodle:SectionName.";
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
                error = "Moodle:Section must be a non-negative integer.";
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
                error = "Moodle:SectionId must be a positive integer.";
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

    private static MoodleConnectionOptions BuildConnectionOptions(MoodleApplyBuilder builder, List<string> errors)
    {
        if (!Uri.TryCreate(builder.BaseUrl, UriKind.Absolute, out var baseUrl)
            || !MoodleConnectionOptions.IsValidBaseUrl(baseUrl))
        {
            errors.Add("Set Moodle:BaseUrl (or --moodle-base-url / ConfigureMoodle) to an http(s) Moodle site root without query or fragment.");
            baseUrl = new Uri("https://moodle.example.invalid/");
        }
        var storageStatePath = string.IsNullOrWhiteSpace(builder.StorageStatePath)
            ? DefaultStorageStatePath(baseUrl)
            : builder.StorageStatePath;
        var diagnostics = NonEmpty(builder.DiagnosticsDirectory)
            ?? MoodleConnectionOptions.DefaultDiagnosticsDirectory;
        return new MoodleConnectionOptions
        {
            BaseUrl = baseUrl,
            StorageStatePath = storageStatePath,
            Username = builder.Username ?? "",
            Password = builder.Password ?? "",
            Headed = builder.Headed,
            DiagnosticsDirectory = diagnostics,
            BrowserExecutablePath = builder.BrowserExecutablePath ?? "",
        };
    }

    private static MoodleConnectionOptions PlaceholderConnectionOptions()
    {
        var baseUrl = new Uri("https://moodle.example.invalid/");
        return new MoodleConnectionOptions
        {
            BaseUrl = baseUrl,
            StorageStatePath = DefaultStorageStatePath(baseUrl),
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
