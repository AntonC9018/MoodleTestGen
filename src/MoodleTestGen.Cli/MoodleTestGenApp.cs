using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using CommandDotNet;
using Microsoft.Extensions.Configuration;
using MoodleTestGen;
using MoodleTestGen.Print;

namespace MoodleTestGen.Cli;

public sealed class MoodleTestGenApp
{
    private readonly string[] _args;
    private readonly List<RegisteredQuiz> _quizzes = new();
    private readonly IConfiguration _configuration;

    private MoodleTestGenApp(string[] args, IConfiguration configuration)
    {
        _args = args;
        _configuration = configuration;
    }

    public static MoodleTestGenApp CreateBuilder(
        string[] args,
        Assembly? driverAssembly = null,
        string? contentRoot = null,
        IDictionary<string, string?>? environment = null)
    {
        var root = contentRoot ?? Directory.GetCurrentDirectory();
        var builder = new ConfigurationBuilder();
        builder.SetBasePath(root);
        builder.AddJsonFile("appsettings.json", optional: true);
        builder.AddJsonFile("appsettings.Local.json", optional: true);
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
        return new MoodleTestGenApp(args, configuration);
    }

    public MoodleTestGenApp AddQuiz(string name, Action<QuizBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var containsInvalidFileNameCharacter = name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.Any(character => character < ' ' || "<>:\"/\\|?*".Contains(character));
        if (containsInvalidFileNameCharacter)
        {
            throw new ArgumentException("Quiz name must be a valid file name.", nameof(name));
        }
        if (name.Contains('/') || name.Contains('\\'))
        {
            throw new ArgumentException("Quiz name must not contain path separators.", nameof(name));
        }
        if (_quizzes.Any(quiz => string.Equals(quiz.Name, name, StringComparison.Ordinal)))
        {
            throw new ArgumentException("A quiz with this name is already registered.", nameof(name));
        }
        var builder = new QuizBuilder();
        configure(builder);
        var quiz = builder.Build(name);
        _quizzes.Add(new RegisteredQuiz(name, quiz));
        return this;
    }

    public IConfiguration Configuration => _configuration;

    public Task<int> RunAsync()
    {
        var runner = CreateRunner();
        var commandArguments = CommandArguments(_args);
        var exitCode = runner.Run(commandArguments);
        return Task.FromResult(exitCode);
    }

    public AppRunner<Commands> CreateRunner()
    {
        var quizDictionary = _quizzes.ToDictionary(
            keySelector: quiz => quiz.Name,
            elementSelector: quiz => quiz.Quiz);
        var state = new AppState(quizDictionary, _configuration);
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

    private sealed record RegisteredQuiz(string Name, Quiz Quiz);

    public sealed record AppState(
        IReadOnlyDictionary<string, Quiz> Quizzes,
        IConfiguration Configuration);

    private sealed class AppStateResolver(AppState state) : CommandDotNet.Builders.IDependencyResolver
    {
        public object Resolve(Type type)
        {
            if (type == typeof(Commands))
            {
                return new Commands(state);
            }
            throw new InvalidOperationException("No service is registered for the requested type.");
        }

        public bool TryResolve(Type type, [NotNullWhen(true)] out object? item)
        {
            item = null;
            return false;
        }
    }

    public sealed class Commands
    {
        private readonly AppState _state;

        public Commands(AppState state) => _state = state;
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
            [Option("duration")] string duration = "01:00:00",
            [Option("pdf")] bool pdf = false,
            IConsole? console = null,
            CancellationToken cancellationToken = default)
        {
            var state = _state;
            var model = state.Quizzes[quiz];
            output ??= state.Configuration["Output:Directory"] ?? "out";
            template ??= state.Configuration["Print:TemplatePath"];
            if (string.IsNullOrWhiteSpace(template))
            {
                template = PrintTemplates.GetSampleTemplatePath();
            }
            var printLanguage = model.Languages[0];
            if (language is not null)
            {
                printLanguage = Language.Parse(language);
            }
            var options = new PrintExamOptions
            {
                TemplatePath = template,
                Duration = TimeSpan.Parse(duration),
                Language = printLanguage,
            };
            IDocxPdfConverter? converter = null;
            try
            {
                if (pdf)
                {
                    converter = await DocxPdfConversion.CreateDefaultAsync(
                        libreOfficePath: state.Configuration["Tools:LibreOfficePath"],
                        cancellationToken: cancellationToken);
                }
                var pipeline = new PrintExamPipeline<DefaultPrintExamModel>(
                    options,
                    DefaultPrintExamModelMapper.Map);
                var generated = await pipeline.PrintAsync(
                    quiz: model,
                    outputDirectory: output,
                    pdfConverter: converter,
                    cancellationToken: cancellationToken);
                var commandConsole = console ?? throw new InvalidOperationException();
                foreach (var file in generated)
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
            }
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
