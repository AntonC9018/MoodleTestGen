using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using CommandDotNet;
using Microsoft.Extensions.Configuration;
using MoodleTestGen;
using MoodleTestGen.Moodle;
using MoodleTestGen.Print;

namespace MoodleTestGen.Cli;

public sealed class MoodleTestGenApp
{
    private readonly string[] _args;
    private readonly List<RegisteredQuiz> _quizzes = new();
    private readonly List<Action<MoodleApplyBuilder>> _moodleConfigurators = new();
    private readonly List<Action<PrintExamPipelineBuilder>> _printConfigurators = new();
    private readonly IConfiguration _configuration;
    private readonly string? _printTemplateOverride;
    private readonly string? _moodleBaseUrlOverride;
    private readonly string? _moodleUsernameOverride;
    private readonly string? _moodleStorageStatePathOverride;

    private MoodleTestGenApp(
        string[] args,
        IConfiguration configuration,
        string? printTemplateOverride,
        string? moodleBaseUrlOverride,
        string? moodleUsernameOverride,
        string? moodleStorageStatePathOverride)
    {
        _args = args;
        _configuration = configuration;
        _printTemplateOverride = printTemplateOverride;
        _moodleBaseUrlOverride = moodleBaseUrlOverride;
        _moodleUsernameOverride = moodleUsernameOverride;
        _moodleStorageStatePathOverride = moodleStorageStatePathOverride;
    }

    public static MoodleTestGenApp CreateBuilder(
        string[] args,
        Assembly? driverAssembly = null,
        string? contentRoot = null,
        IDictionary<string, string?>? environment = null)
    {
        return CreateBuilder(
            args: args,
            driverAssembly: driverAssembly,
            contentRoot: contentRoot,
            environment: environment,
            currentDirectory: Directory.GetCurrentDirectory(),
            baseDirectory: AppContext.BaseDirectory);
    }

    internal static MoodleTestGenApp CreateBuilder(
        string[] args,
        Assembly? driverAssembly,
        string? contentRoot,
        IDictionary<string, string?>? environment,
        string currentDirectory,
        string baseDirectory)
    {
        var builder = new ConfigurationBuilder();
        if (contentRoot is not null)
        {
            builder.SetBasePath(contentRoot);
            builder.AddJsonFile("appsettings.json", optional: true);
            builder.AddJsonFile("appsettings.Local.json", optional: true);
        }
        else
        {
            var normalizedBase = NormalizeDirectoryPath(baseDirectory);
            var normalizedCurrent = NormalizeDirectoryPath(currentDirectory);
            AddAppSettingsFromDirectory(builder, normalizedBase);
            var pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (!string.Equals(normalizedBase, normalizedCurrent, pathComparison))
            {
                AddAppSettingsFromDirectory(builder, normalizedCurrent);
            }
        }
        var assembly = driverAssembly ?? Assembly.GetEntryAssembly() ?? typeof(MoodleTestGenApp).Assembly;
        builder.AddUserSecrets(assembly, optional: true);
        builder.AddEnvironmentVariables(prefix: "MOODLETESTGEN__");
        if (environment is not null)
        {
            builder.AddInMemoryCollection(environment);
        }
        var flagValues = FlagValues(args);
        builder.AddInMemoryCollection(flagValues);
        var configuration = builder.Build();
        var printTemplateOverride = flagValues.TryGetValue("Print:TemplatePath", out var printTemplateFlag)
            && !string.IsNullOrWhiteSpace(printTemplateFlag)
                ? printTemplateFlag
                : null;
        var moodleBaseUrlOverride = flagValues.TryGetValue("Moodle:BaseUrl", out var moodleBaseUrlFlag)
            ? moodleBaseUrlFlag ?? ""
            : null;
        var moodleUsernameOverride = flagValues.TryGetValue("Moodle:Username", out var moodleUsernameFlag)
            ? moodleUsernameFlag ?? ""
            : null;
        var moodleStorageStatePathOverride = flagValues.TryGetValue("Moodle:StorageStatePath", out var moodleStorageStateFlag)
            ? moodleStorageStateFlag ?? ""
            : null;
        return new MoodleTestGenApp(
            args: args,
            configuration: configuration,
            printTemplateOverride: printTemplateOverride,
            moodleBaseUrlOverride: moodleBaseUrlOverride,
            moodleUsernameOverride: moodleUsernameOverride,
            moodleStorageStatePathOverride: moodleStorageStatePathOverride);
    }

    private static string NormalizeDirectoryPath(string path)
    {
        var full = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(full);
    }

    private static void AddAppSettingsFromDirectory(ConfigurationBuilder builder, string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }
        builder.AddJsonFile(
            path: Path.Combine(path1: directory, path2: "appsettings.json"),
            optional: true);
        builder.AddJsonFile(
            path: Path.Combine(path1: directory, path2: "appsettings.Local.json"),
            optional: true);
    }

    /// <summary>Registers app-wide configuration applied to <c>moodle apply</c> for every quiz.</summary>
    public MoodleTestGenApp ConfigureMoodle(Action<MoodleApplyBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _moodleConfigurators.Add(configure);
        return this;
    }

    /// <summary>Registers app-wide configuration applied to the <c>print</c> pipeline for every quiz.</summary>
    public MoodleTestGenApp ConfigurePrint(Action<PrintExamPipelineBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _printConfigurators.Add(configure);
        return this;
    }

    /// <summary>Registers a quiz and returns a builder for per-quiz Moodle and print configuration.</summary>
    public QuizRegistrationBuilder AddQuiz(string name, Action<QuizBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        if (!QuizName.IsValid(name))
        {
            throw new ArgumentException("Quiz name must be a valid file name without path separators.", nameof(name));
        }
        if (_quizzes.Any(quiz => string.Equals(quiz.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("A quiz with this name is already registered.", nameof(name));
        }
        var builder = new QuizBuilder();
        configure(builder);
        var quiz = builder.Build(name);
        var moodleConfigurators = new List<Action<MoodleApplyBuilder>>();
        var printConfigurators = new List<Action<PrintExamPipelineBuilder>>();
        _quizzes.Add(new RegisteredQuiz(
            Name: name,
            Quiz: quiz,
            MoodleConfigurators: moodleConfigurators,
            PrintConfigurators: printConfigurators));
        return new QuizRegistrationBuilder(
            moodleConfigurators: moodleConfigurators,
            printConfigurators: printConfigurators);
    }

    public IConfiguration Configuration => _configuration;

    public Task<int> RunAsync()
    {
        var runner = CreateRunner();
        var commandArguments = CommandArguments(_args);
        var exitCode = runner.Run(commandArguments);
        return Task.FromResult(exitCode);
    }

    internal AppState CreateAppState()
    {
        var quizDictionary = _quizzes.ToDictionary(
            keySelector: quiz => quiz.Name,
            elementSelector: quiz => quiz.Quiz,
            comparer: StringComparer.OrdinalIgnoreCase);
        var quizMoodleConfigurators = _quizzes
            .Where(quiz => quiz.MoodleConfigurators.Count > 0)
            .ToDictionary(
                keySelector: quiz => quiz.Name,
                elementSelector: quiz => (IReadOnlyList<Action<MoodleApplyBuilder>>) quiz.MoodleConfigurators.ToArray(),
                comparer: StringComparer.OrdinalIgnoreCase);
        var quizPrintConfigurators = _quizzes
            .Where(quiz => quiz.PrintConfigurators.Count > 0)
            .ToDictionary(
                keySelector: quiz => quiz.Name,
                elementSelector: quiz => (IReadOnlyList<Action<PrintExamPipelineBuilder>>) quiz.PrintConfigurators.ToArray(),
                comparer: StringComparer.OrdinalIgnoreCase);
        return new AppState(
            Quizzes: quizDictionary,
            Configuration: _configuration)
        {
            MoodleConfigurators = _moodleConfigurators.ToArray(),
            QuizMoodleConfigurators = quizMoodleConfigurators,
            PrintConfigurators = _printConfigurators.ToArray(),
            QuizPrintConfigurators = quizPrintConfigurators,
            PrintTemplateOverride = _printTemplateOverride,
            MoodleBaseUrlOverride = _moodleBaseUrlOverride,
            MoodleUsernameOverride = _moodleUsernameOverride,
            MoodleStorageStatePathOverride = _moodleStorageStatePathOverride,
        };
    }

    public AppRunner<Commands> CreateRunner()
    {
        var state = CreateAppState();
        var runner = new AppRunner<Commands>();
        runner.UseDependencyResolver(new AppStateResolver(state));
        return runner;
    }

    private static IDictionary<string, string?> FlagValues(string[] args)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index++)
        {
            var flagArgument = SplitFlag(args[index]);
            if (FlagKeys.TryGetValue(flagArgument.Flag, out var key))
            {
                if (flagArgument.Value is not null)
                {
                    result[key] = flagArgument.Value;
                }
                else if (index + 1 < args.Length)
                {
                    result[key] = args[index + 1];
                }
            }
        }
        return result;
    }

    private static string[] CommandArguments(string[] args)
    {
        var result = new List<string>(args.Length);
        for (var index = 0; index < args.Length; index++)
        {
            var flagArgument = SplitFlag(args[index]);
            if (FlagKeys.ContainsKey(flagArgument.Flag))
            {
                if (flagArgument.Value is null)
                {
                    index++;
                }
                continue;
            }
            result.Add(args[index]);
        }
        return result.ToArray();
    }

    private readonly record struct FlagArgument(string Flag, string? Value);

    private static FlagArgument SplitFlag(string argument)
    {
        var separator = argument.IndexOf('=');
        if (separator < 0)
        {
            return new FlagArgument(argument, null);
        }
        return new FlagArgument(argument[..separator], argument[(separator + 1)..]);
    }

    private static readonly IReadOnlyDictionary<string, string> FlagKeys =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["--moodle-base-url"] = "Moodle:BaseUrl",
            ["--moodle-username"] = "Moodle:Username",
            ["--moodle-storage-state-path"] = "Moodle:StorageStatePath",
            ["--output-directory"] = "Output:Directory",
            ["--word-path"] = "Tools:WordPath",
            ["--libreoffice-path"] = "Tools:LibreOfficePath",
            ["--print-template"] = "Print:TemplatePath"
        };

    private sealed record RegisteredQuiz(
        string Name,
        Quiz Quiz,
        List<Action<MoodleApplyBuilder>> MoodleConfigurators,
        List<Action<PrintExamPipelineBuilder>> PrintConfigurators);

    public sealed record AppState(
        IReadOnlyDictionary<string, Quiz> Quizzes,
        IConfiguration Configuration)
    {
        public IReadOnlyList<Action<MoodleApplyBuilder>> MoodleConfigurators { get; init; } = [];
        public IReadOnlyDictionary<string, IReadOnlyList<Action<MoodleApplyBuilder>>> QuizMoodleConfigurators { get; init; } =
            new Dictionary<string, IReadOnlyList<Action<MoodleApplyBuilder>>>(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<Action<PrintExamPipelineBuilder>> PrintConfigurators { get; init; } = [];
        public IReadOnlyDictionary<string, IReadOnlyList<Action<PrintExamPipelineBuilder>>> QuizPrintConfigurators { get; init; } =
            new Dictionary<string, IReadOnlyList<Action<PrintExamPipelineBuilder>>>(StringComparer.OrdinalIgnoreCase);
        public string? PrintTemplateOverride { get; init; }
        public string? MoodleBaseUrlOverride { get; init; }
        public string? MoodleUsernameOverride { get; init; }
        public string? MoodleStorageStatePathOverride { get; init; }
    }

    private sealed class AppStateResolver(AppState state) : CommandDotNet.Builders.IDependencyResolver
    {
        public object Resolve(Type type)
        {
            if (TryResolve(type, out var item))
            {
                return item;
            }
            throw new InvalidOperationException("No service is registered for the requested type.");
        }

        public bool TryResolve(Type type, [NotNullWhen(true)] out object? item)
        {
            if (type == typeof(Commands))
            {
                item = new Commands(state);
                return true;
            }
            if (type == typeof(MoodleCommands))
            {
                item = new MoodleCommands(state);
                return true;
            }
            item = null;
            return false;
        }
    }

    public sealed class Commands
    {
        private readonly AppState _state;

        public Commands(AppState state) => _state = state;

        [Subcommand]
        public MoodleCommands? Moodle { get; set; }

        [Command("list")]
        public void List(IConsole console)
        {
            var state = _state;
            foreach (var (name, quiz) in state.Quizzes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var questionSets = quiz.QuestionSets.Select(set => $"{set.Name} ({set.Questions.Count})");
                var sets = string.Join(", ", questionSets);
                var languages = string.Join(",", quiz.Languages);
                var questionCount = quiz.QuestionSets.Sum(set => set.Questions.Count);
                console.WriteLine($"{name}: languages {languages}; sets {sets}; questions {questionCount}");
            }
        }

        [Command("xml")]
        public void Xml(
            [Operand] string quiz,
            [Option('l', "language")] string? language = null,
            [Option('o', "output")] string? output = null,
            IConsole? console = null)
        {
            var state = _state;
            var model = state.Quizzes[quiz];
            output ??= state.Configuration["Output:Directory"];
            var selectedLanguages = language is null
                ? model.Languages
                : new[] { Language.Parse(language) };
            if (output is null && selectedLanguages.Count > 1)
            {
                throw new InvalidOperationException(
                    "Select --language when writing a multilingual quiz to standard output.");
            }
            foreach (var selectedLanguage in selectedLanguages)
            {
                var xml = model.ToMoodleXml(selectedLanguage);
                if (output is null)
                {
                    var commandConsole = console ?? throw new InvalidOperationException();
                    commandConsole.WriteLine(xml);
                }
                else
                {
                    Directory.CreateDirectory(output);
                    var fileName = $"{quiz}-{selectedLanguage}.xml";
                    var outputPath = Path.Combine(path1: output, path2: fileName);
                    var temporaryFileName = $".{fileName}.{Guid.NewGuid():N}.tmp";
                    var temporaryPath = Path.Combine(path1: output, path2: temporaryFileName);
                    try
                    {
                        File.WriteAllText(path: temporaryPath, contents: xml);
                        File.Move(sourceFileName: temporaryPath, destFileName: outputPath, overwrite: true);
                    }
                    finally
                    {
                        if (File.Exists(temporaryPath))
                        {
                            File.Delete(temporaryPath);
                        }
                    }
                }
            }
        }

        [Command("print")]
        public async Task Print(
            [Operand] string quiz,
            [Option('o', "output")] string? output = null,
            [Option('t', "template")] string? template = null,
            [Option('l', "language")] string? language = null,
            [Option("duration")] string? duration = null,
            [Option("pdf")] bool pdf = false,
            IConsole? console = null,
            CancellationToken cancellationToken = default)
        {
            var state = _state;
            var model = state.Quizzes[quiz];
            IReadOnlyList<Language> selectedLanguages;
            if (language is null)
            {
                selectedLanguages = model.Languages;
            }
            else
            {
                var requestedLanguage = Language.Parse(language);
                if (!model.Languages.Contains(requestedLanguage))
                {
                    throw new ArgumentException(
                        message: "The requested print language is not configured for this quiz.",
                        paramName: nameof(language));
                }
                selectedLanguages = [requestedLanguage];
            }
            output ??= state.Configuration["Output:Directory"] ?? "out";
            var configuredTemplate = state.Configuration["Print:TemplatePath"];
            var cliTemplate = string.IsNullOrWhiteSpace(template) ? null : template;
            TimeSpan? cliDuration = duration is null ? null : TimeSpan.Parse(duration);
            var commandConsole = console ?? throw new InvalidOperationException();
            IDocxPdfConverter? converter = null;
            Directory.CreateDirectory(output);
            var batchStagingDirectory = CreateBatchStagingDirectory(output);
            try
            {
                if (pdf)
                {
                    converter = await DocxPdfConversion.CreateDefaultAsync(
                        libreOfficePath: state.Configuration["Tools:LibreOfficePath"],
                        cancellationToken: cancellationToken);
                }
                var stagedFiles = new List<DocxPdfFile>();
                foreach (var selectedLanguage in selectedLanguages)
                {
                    var pipelineBuilder = new PrintExamPipelineBuilder
                    {
                        Language = selectedLanguage,
                        Duration = TimeSpan.FromHours(1),
                    };
                    if (!string.IsNullOrWhiteSpace(configuredTemplate))
                    {
                        pipelineBuilder.TemplatePath = configuredTemplate;
                    }
                    foreach (var configurePrint in state.PrintConfigurators)
                    {
                        configurePrint(pipelineBuilder);
                    }
                    if (state.QuizPrintConfigurators.TryGetValue(quiz, out var quizPrintConfigurators))
                    {
                        foreach (var configureQuizPrint in quizPrintConfigurators)
                        {
                            configureQuizPrint(pipelineBuilder);
                        }
                    }
                    var explicitTemplate = cliTemplate ?? state.PrintTemplateOverride;
                    if (explicitTemplate is not null)
                    {
                        pipelineBuilder.TemplatePath = explicitTemplate;
                    }
                    if (cliDuration is { } explicitDuration)
                    {
                        pipelineBuilder.Duration = explicitDuration;
                    }
                    pipelineBuilder.Language = selectedLanguage;
                    var pipeline = pipelineBuilder.Build();
                    var generated = converter is null
                        ? await pipeline.PrintAsync(
                            quiz: model,
                            outputDirectory: batchStagingDirectory,
                            cancellationToken: cancellationToken)
                        : await pipeline.PrintAsync(
                            quiz: model,
                            outputDirectory: batchStagingDirectory,
                            pdfConverter: converter,
                            cancellationToken: cancellationToken);
                    stagedFiles.AddRange(generated);
                }
                var publishedFiles = new List<DocxPdfFile>(stagedFiles.Count);
                foreach (var stagedFile in stagedFiles)
                {
                    var docxFileName = Path.GetFileName(stagedFile.InputPath);
                    var finalDocxPath = Path.Combine(path1: output, path2: docxFileName);
                    File.Move(sourceFileName: stagedFile.InputPath, destFileName: finalDocxPath, overwrite: true);
                    var pdfFileName = Path.GetFileName(stagedFile.OutputPath);
                    var finalPdfPath = Path.Combine(path1: output, path2: pdfFileName);
                    if (pdf)
                    {
                        File.Move(sourceFileName: stagedFile.OutputPath, destFileName: finalPdfPath, overwrite: true);
                    }
                    publishedFiles.Add(new DocxPdfFile(InputPath: finalDocxPath, OutputPath: finalPdfPath));
                }
                foreach (var file in publishedFiles)
                {
                    commandConsole.WriteLine(file.InputPath);
                    if (pdf)
                    {
                        commandConsole.WriteLine(file.OutputPath);
                    }
                }
            }
            finally
            {
                if (converter is not null)
                {
                    await converter.DisposeAsync();
                }
                if (Directory.Exists(batchStagingDirectory))
                {
                    Directory.Delete(path: batchStagingDirectory, recursive: true);
                }
            }
        }

        private static string CreateBatchStagingDirectory(string outputDirectory)
        {
            var name = $".print-batch-staging-{Guid.NewGuid():N}";
            var path = Path.Combine(path1: outputDirectory, path2: name);
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                var privateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                Directory.CreateDirectory(path: path, unixCreateMode: privateMode);
            }
            return path;
        }

    }
}

public sealed class MoodleRuntimeSettings
{
    public MoodleSettings Moodle { get; set; } = new();
    public OutputSettings Output { get; set; } = new();
    public ToolSettings Tools { get; set; } = new();
}

public sealed class MoodleSettings
{
    public string? BaseUrl { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? StorageStatePath { get; set; }
    public int? CourseId { get; set; }
    public int? Section { get; set; }
    public int? SectionId { get; set; }
    public string? SectionName { get; set; }
    public string? QuestionBank { get; set; }
    public string? DiagnosticsDirectory { get; set; }
    public string? BrowserExecutablePath { get; set; }
}

public sealed class OutputSettings
{
    public string? Directory { get; set; }
}

public sealed class ToolSettings
{
    public string? WordPath { get; set; }
    public string? LibreOfficePath { get; set; }
}
