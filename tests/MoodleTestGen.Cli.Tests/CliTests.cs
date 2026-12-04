using CommandDotNet.TestTools;
using MoodleTestGen;
using MoodleTestGen.Cli;

namespace MoodleTestGen.Cli.Tests;

public sealed class CliTests
{
    [Fact]
    public void ListShowsQuizLanguagesSetsAndQuestionCounts()
    {
        var app = BuildApp();
        var runner = app.CreateRunner();
        var result = runner.RunInMem("list");
        var output = result.Console.Out.ToString();
        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "arithmetic", actualString: output);
        Assert.Contains(expectedSubstring: "Set A", actualString: output);
        Assert.Contains(expectedSubstring: "questions 1", actualString: output);
    }

    [Fact]
    public void XmlWritesSelectedLanguageToOutputDirectory()
    {
        var output = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var app = BuildApp();
        var runner = app.CreateRunner();
        var arguments = new[] { "xml", "arithmetic", "--language", "en", "--output", output };
        var result = runner.RunInMem(arguments);
        var fileName = "arithmetic-en.xml";
        var outputPath = Path.Combine(output, fileName);
        var xml = File.ReadAllText(outputPath);
        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "What is 2 + 2?", actualString: xml);
        Directory.Delete(output, recursive: true);
    }

    [Fact]
    public void XmlWithoutLanguageWritesEveryLanguage()
    {
        var output = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var app = BuildApp();
        var runner = app.CreateRunner();
        var arguments = new[] { "xml", "arithmetic", "--output", output };
        var result = runner.RunInMem(arguments);
        var englishPath = Path.Combine(output, "arithmetic-en.xml");
        var romanianPath = Path.Combine(output, "arithmetic-ro.xml");
        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.True(File.Exists(englishPath));
        Assert.True(File.Exists(romanianPath));
        Assert.Contains(expectedSubstring: "What is 2 + 2?", actualString: File.ReadAllText(englishPath));
        Assert.Contains(expectedSubstring: "C&amp;#226;t face 2 + 2?", actualString: File.ReadAllText(romanianPath));
        Directory.Delete(output, recursive: true);
    }

    [Fact]
    public void MultilingualXmlRequiresLanguageWhenWritingToStandardOutput()
    {
        var runner = BuildApp()
            .CreateRunner();
        var error = Assert.Throws<InvalidOperationException>(() => runner.RunInMem("xml arithmetic"));
        Assert.Contains(expectedSubstring: "Select --language", actualString: error.Message);
    }

    [Fact]
    public void AddQuizRejectsUnsafeAndDuplicateNames()
    {
        var app = MoodleTestGenApp.CreateBuilder(args: []);
        Assert.Throws<ArgumentException>(() => app.AddQuiz("../escape", ConfigureArithmeticQuiz));
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        Assert.Throws<ArgumentException>(() => app.AddQuiz("arithmetic", ConfigureArithmeticQuiz));
    }

    [Fact]
    public async Task ConfigurationFlagsSupportEqualsForm()
    {
        var output = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var outputFlag = $"--output-directory={output}";
        var app = MoodleTestGenApp.CreateBuilder(args: ["xml", "arithmetic", "--language=en", outputFlag]);
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        var exitCode = await app.RunAsync();
        Assert.Equal(expected: 0, actual: exitCode);
        var xmlPath = Path.Combine(output, "arithmetic-en.xml");
        Assert.True(File.Exists(xmlPath));
        Directory.Delete(output, recursive: true);
    }

    [Fact]
    public async Task ConfigurationFlagsAreRemovedBeforeCommandParsing()
    {
        var output = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var arguments = new[] { "xml", "arithmetic", "--output-directory", output };
        var app = MoodleTestGenApp.CreateBuilder(args: arguments);
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        var exitCode = await app.RunAsync();
        Assert.Equal(expected: 0, actual: exitCode);
        var xmlPath = Path.Combine(output, "arithmetic-en.xml");
        Assert.True(File.Exists(xmlPath));
        Directory.Delete(output, recursive: true);
    }

    [Fact]
    public async Task ConfigurationFlagsDoNotChangeRunnerState()
    {
        var appA = MoodleTestGenApp.CreateBuilder(
            args: ["--moodle-base-url", "https://example.test", "list"]);
        appA.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        var runnerA = appA.CreateRunner();
        var appB = MoodleTestGenApp.CreateBuilder(args: [])
            .AddQuiz("other", quiz =>
        {
            quiz.Languages(Language.En);
            quiz.Essay(question =>
            {
                question.Name("different");
                question.Question(text => text.Text("Different quiz."));
            });
        });
        _ = appB.CreateRunner();
        var runResult = runnerA.RunInMem("list");
        Assert.Equal(expected: 0, actual: runResult.ExitCode);
        var exitCode = await appA.RunAsync();
        Assert.Equal(expected: 0, actual: exitCode);
    }

    [Fact]
    public void ConfigurationUsesJsonThenLocalThenEnvironmentThenCliFlags()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var basePath = Path.Combine(root, "appsettings.json");
        var localPath = Path.Combine(root, "appsettings.Local.json");
        File.WriteAllText(path: basePath, contents: "{\"Output\":{\"Directory\":\"base\"}}");
        File.WriteAllText(path: localPath, contents: "{\"Output\":{\"Directory\":\"local\"}}");
        var flags = new[] { "--output-directory", "cli" };
        var environment = new Dictionary<string, string?>
        {
            ["Output:Directory"] = "environment"
        };
        var app = MoodleTestGenApp.CreateBuilder(
            args: flags,
            driverAssembly: typeof(CliTests).Assembly,
            contentRoot: root,
            environment: environment);
        Assert.Equal(expected: "cli", actual: app.Configuration["Output:Directory"]);
        Directory.Delete(root, recursive: true);
    }

    private static MoodleTestGenApp BuildApp()
    {
        var app = MoodleTestGenApp.CreateBuilder(args: []);
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        return app;
    }

    private static void ConfigureArithmeticQuiz(QuizBuilder quiz)
    {
        quiz.Languages(Language.En, Language.Ro);
        quiz.QuestionSet("Set A", ConfigureSetA);
    }

    private static void ConfigureSetA(QuestionSetBuilder set)
    {
        set.Essay(question =>
        {
            question.Name("sum");
            question.Question(text =>
            {
                text.Text("What is 2 + 2?", Language.En);
                text.Text("Cât face 2 + 2?", Language.Ro);
            });
        });
    }
}
