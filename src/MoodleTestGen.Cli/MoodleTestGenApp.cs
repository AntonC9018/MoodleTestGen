using System.Reflection;
using CommandDotNet;
using Microsoft.Extensions.Configuration;
using MoodleTestGen;

namespace MoodleTestGen.Cli;

public sealed class MoodleTestGenApp
{
    private static readonly AsyncLocal<AppState?> Current = new();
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
        try
        {
            var commandArguments = CommandArguments(_args);
            var exitCode = runner.Run(commandArguments);
            return Task.FromResult(exitCode);
        }
        finally
        {
            Current.Value = null;
        }
    }

    public AppRunner<Commands> CreateRunner()
    {
        var quizDictionary = _quizzes.ToDictionary(
            keySelector: quiz => quiz.Name,
            elementSelector: quiz => quiz.Quiz);
        Current.Value = new AppState(quizDictionary, _configuration);
        return new AppRunner<Commands>();
    }

    private static IDictionary<string, string?> FlagValues(string[] args)
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["--moodle-base-url"] = "Moodle:BaseUrl",
            ["--moodle-username"] = "Moodle:Username",
            ["--moodle-password"] = "Moodle:Password",
            ["--moodle-storage-state-path"] = "Moodle:StorageStatePath",
            ["--output-directory"] = "Output:Directory",
            ["--word-path"] = "Tools:WordPath",
            ["--libreoffice-path"] = "Tools:LibreOfficePath"
        };
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (keys.TryGetValue(args[index], out var key))
            {
                result[key] = args[index + 1];
            }
        }
        return result;
    }

    private static string[] CommandArguments(string[] args)
    {
        var flagValues = FlagValues(args);
        var configKeys = flagValues.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(args.Length);
        for (var index = 0; index < args.Length; index++)
        {
            if (configKeys.Contains(args[index]))
            {
                index++;
                continue;
            }
            result.Add(args[index]);
        }
        return result.ToArray();
    }

    private sealed record RegisteredQuiz(string Name, Quiz Quiz);

    private sealed record AppState(
        IReadOnlyDictionary<string, Quiz> Quizzes,
        IConfiguration Configuration);

    public sealed class Commands
    {
        [Command("list")]
        public void List(IConsole console)
        {
            var state = GetState();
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
            var state = GetState();
            var model = state.Quizzes[quiz];
            output ??= state.Configuration["Output:Directory"];
            var selectedLanguages = language is null
                ? model.Languages
                : new[] { Language.Parse(language) };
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
                    var outputPath = Path.Combine(output, fileName);
                    File.WriteAllText(path: outputPath, contents: xml);
                }
            }
        }

        private static AppState GetState()
        {
            return Current.Value ?? throw new InvalidOperationException("No app context is active.");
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
