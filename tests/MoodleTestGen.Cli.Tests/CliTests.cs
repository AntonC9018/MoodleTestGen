using System.IO.Compression;
using System.Xml.Linq;
using CommandDotNet.TestTools;
using MoodleTestGen;
using MoodleTestGen.Cli;
using MoodleTestGen.Moodle;
using MoodleTestGen.Print;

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
        var output = TemporaryDirectoryPath();
        var app = BuildApp();
        var runner = app.CreateRunner();
        var arguments = new[] { "xml", "arithmetic", "--language", "en", "--output", output };
        var result = runner.RunInMem(arguments);
        var fileName = "arithmetic-en.xml";
        var outputPath = Path.Combine(path1: output, path2: fileName);
        var xml = File.ReadAllText(outputPath);
        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "What is 2 + 2?", actualString: xml);
        Directory.Delete(output, recursive: true);
    }

    [Fact]
    public void XmlWithoutLanguageWritesEveryLanguage()
    {
        var output = TemporaryDirectoryPath();
        var app = BuildApp();
        var runner = app.CreateRunner();
        var arguments = new[] { "xml", "arithmetic", "--output", output };
        var result = runner.RunInMem(arguments);
        var englishPath = Path.Combine(path1: output, path2: "arithmetic-en.xml");
        var romanianPath = Path.Combine(path1: output, path2: "arithmetic-ro.xml");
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
        Assert.Throws<ArgumentException>(() => app.AddQuiz("unsafe:name", ConfigureArithmeticQuiz));
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        Assert.Throws<ArgumentException>(() => app.AddQuiz("arithmetic", ConfigureArithmeticQuiz));
    }

    [Fact]
    public void AddQuizRejectsNamesDifferingOnlyByCase()
    {
        var app = MoodleTestGenApp.CreateBuilder(args: []);
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        Assert.Throws<ArgumentException>(() => app.AddQuiz("Arithmetic", ConfigureArithmeticQuiz));
    }

    [Fact]
    public async Task ConfigurationFlagsSupportEqualsForm()
    {
        var output = TemporaryDirectoryPath();
        var outputFlag = $"--output-directory={output}";
        var app = MoodleTestGenApp.CreateBuilder(args: ["xml", "arithmetic", "--language=en", outputFlag]);
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        var exitCode = await app.RunAsync();
        Assert.Equal(expected: 0, actual: exitCode);
        var xmlPath = Path.Combine(path1: output, path2: "arithmetic-en.xml");
        Assert.True(File.Exists(xmlPath));
        Directory.Delete(output, recursive: true);
    }

    [Fact]
    public async Task ConfigurationFlagsAreRemovedBeforeCommandParsing()
    {
        var output = TemporaryDirectoryPath();
        var arguments = new[] { "xml", "arithmetic", "--output-directory", output };
        var app = MoodleTestGenApp.CreateBuilder(args: arguments);
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        var exitCode = await app.RunAsync();
        Assert.Equal(expected: 0, actual: exitCode);
        var xmlPath = Path.Combine(path1: output, path2: "arithmetic-en.xml");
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
        var appB = MoodleTestGenApp.CreateBuilder(args: []);
        appB.AddQuiz("other", quiz =>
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
        var root = TemporaryDirectoryPath();
        Directory.CreateDirectory(root);
        var basePath = Path.Combine(path1: root, path2: "appsettings.json");
        var localPath = Path.Combine(path1: root, path2: "appsettings.Local.json");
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

    [Fact]
    public void PrintWithoutLanguageRendersAllQuizLanguages()
    {
        var output = TemporaryDirectoryPath();
        try
        {
            var observedLanguages = new List<Language>();
            var app = MoodleTestGenApp.CreateBuilder(args: []);
            app.AddQuiz(
                name: "arithmetic",
                configure: ConfigureArithmeticQuiz)
                .ConfigurePrint(builder =>
                {
                    observedLanguages.Add(builder.Language);
                });

            var runner = app.CreateRunner();
            var result = runner.RunInMem(["print", "arithmetic", "--output", output]);

            Assert.Equal(expected: 0, actual: result.ExitCode);
            Assert.Equal(expected: new[] { Language.En, Language.Ro }, actual: observedLanguages);
            var expectedEnglish = Path.Combine(path1: output, path2: "arithmetic-en-variant-1.docx");
            var expectedRomanian = Path.Combine(path1: output, path2: "arithmetic-ro-variant-1.docx");
            Assert.True(File.Exists(expectedEnglish));
            Assert.True(File.Exists(expectedRomanian));
            var englishText = ReadDocxText(expectedEnglish);
            var romanianText = ReadDocxText(expectedRomanian);
            Assert.Contains(expectedSubstring: "What is 2 + 2?", actualString: englishText);
            Assert.DoesNotContain(expectedSubstring: "Cât face 2 + 2?", actualString: englishText);
            Assert.Contains(expectedSubstring: "Cât face 2 + 2?", actualString: romanianText);
            Assert.DoesNotContain(expectedSubstring: "What is 2 + 2?", actualString: romanianText);
            var consoleOutput = result.Console.Out.ToString() ?? "";
            Assert.Contains(expectedSubstring: expectedEnglish, actualString: consoleOutput);
            Assert.Contains(expectedSubstring: expectedRomanian, actualString: consoleOutput);
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(path: output, recursive: true);
            }
        }
    }

    [Fact]
    public void PrintLeavesOutputCleanWhenSecondLanguageFails()
    {
        var output = TemporaryDirectoryPath();
        var missingTemplate = Path.Combine(path1: output, path2: "missing.docx");
        try
        {
            var app = MoodleTestGenApp.CreateBuilder(args: []);
            app.AddQuiz(
                name: "arithmetic",
                configure: ConfigureArithmeticQuiz)
                .ConfigurePrint(builder =>
                {
                    if (builder.Language == Language.Ro)
                    {
                        builder.TemplatePath = missingTemplate;
                    }
                });

            var runner = app.CreateRunner();
            Assert.ThrowsAny<Exception>(() => runner.RunInMem(["print", "arithmetic", "--output", output]));
            var publishedFiles = Directory.Exists(output)
                ? Directory.GetFileSystemEntries(output)
                : [];
            Assert.Empty(publishedFiles);
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(path: output, recursive: true);
            }
        }
    }

    [Fact]
    public void PrintRejectsUnconfiguredLanguage()
    {
        var app = BuildApp();
        var runner = app.CreateRunner();
        var error = Assert.Throws<ArgumentException>(() => runner.RunInMem(["print", "arithmetic", "--language", "ru"]));
        Assert.Contains(expectedSubstring: "not configured", actualString: error.Message);
    }

    [Fact]
    public void PrintAppliesPrecedenceConfigThenAppThenQuizThenCliOverrides()
    {
        var workspace = TemporaryDirectoryPath();
        Directory.CreateDirectory(workspace);
        try
        {
            var output = Path.Combine(path1: workspace, path2: "out");
            var configTemplate = Path.Combine(path1: workspace, path2: "config-template.docx");
            var appTemplate = Path.Combine(path1: workspace, path2: "app-template.docx");
            var quizTemplate = Path.Combine(path1: workspace, path2: "quiz-template.docx");
            var cliTemplate = Path.Combine(path1: workspace, path2: "cli-template.docx");
            var flagTemplate = Path.Combine(path1: workspace, path2: "flag-template.docx");
            CreateMarkedTemplate(destinationPath: configTemplate, marker: "TEMPLATE-CONFIG");
            CreateMarkedTemplate(destinationPath: appTemplate, marker: "TEMPLATE-APP");
            CreateMarkedTemplate(destinationPath: quizTemplate, marker: "TEMPLATE-QUIZ");
            CreateMarkedTemplate(destinationPath: cliTemplate, marker: "TEMPLATE-CLI");
            CreateMarkedTemplate(destinationPath: flagTemplate, marker: "TEMPLATE-FLAG");

            var trace = new List<string>();
            string? appSawTemplate = null;
            string? quizSawTemplate = null;
            TimeSpan? quizSawDuration = null;
            PrintExamContext? capturedContext = null;

            var app = MoodleTestGenApp.CreateBuilder(
                args: [],
                environment: new Dictionary<string, string?>
                {
                    ["Print:TemplatePath"] = configTemplate,
                });
            app.ConfigurePrint(builder =>
            {
                trace.Add("app");
                appSawTemplate = builder.TemplatePath;
                builder.TemplatePath = appTemplate;
                builder.Duration = TimeSpan.FromMinutes(90);
                builder.VariantSplitter = new RoundRobinByGrade(variantCount: 2);
            });
            app.AddQuiz(
                name: "Arithmetic",
                configure: ConfigureArithmeticQuiz)
                .ConfigurePrint(builder =>
                {
                    trace.Add("quiz");
                    quizSawTemplate = builder.TemplatePath;
                    quizSawDuration = builder.Duration;
                    builder.TemplatePath = quizTemplate;
                    builder.Duration = TimeSpan.FromMinutes(45);
                    builder.Language = Language.En;
                    builder.UseModel(context =>
                    {
                        capturedContext = context;
                        return DefaultPrintExamModelMapper.Map(context);
                    });
                });

            var runner = app.CreateRunner();
            var result = runner.RunInMem(["print", "arithmetic", "--output", output, "--language", "ro"]);

            Assert.Equal(expected: 0, actual: result.ExitCode);
            Assert.Equal(expected: new[] { "app", "quiz" }, actual: trace);
            Assert.Equal(expected: configTemplate, actual: appSawTemplate);
            Assert.Equal(expected: appTemplate, actual: quizSawTemplate);
            Assert.Equal(expected: TimeSpan.FromMinutes(90), actual: quizSawDuration);
            Assert.NotNull(capturedContext);
            Assert.Equal(expected: TimeSpan.FromMinutes(45), actual: capturedContext.Duration);
            Assert.Equal(expected: Language.Ro, actual: capturedContext.Language);
            var firstVariantPath = Path.Combine(path1: output, path2: "Arithmetic-ro-variant-1.docx");
            var secondVariantPath = Path.Combine(path1: output, path2: "Arithmetic-ro-variant-2.docx");
            Assert.True(File.Exists(firstVariantPath));
            Assert.True(File.Exists(secondVariantPath));
            Assert.Contains(expectedSubstring: "TEMPLATE-QUIZ", actualString: ReadDocxText(firstVariantPath));

            var cliOutput = Path.Combine(path1: workspace, path2: "cli-out");
            var cliOverrideResult = runner.RunInMem([
                "print",
                "arithmetic",
                "--output",
                cliOutput,
                "--language",
                "en",
                "--template",
                cliTemplate,
                "--duration",
                "02:15:00",
            ]);

            Assert.Equal(expected: 0, actual: cliOverrideResult.ExitCode);
            Assert.NotNull(capturedContext);
            Assert.Equal(expected: TimeSpan.FromMinutes(135), actual: capturedContext.Duration);
            Assert.Equal(expected: Language.En, actual: capturedContext.Language);
            var cliVariantPath = Path.Combine(path1: cliOutput, path2: "Arithmetic-en-variant-1.docx");
            Assert.Contains(expectedSubstring: "TEMPLATE-CLI", actualString: ReadDocxText(cliVariantPath));

            var missingCliTemplate = Path.Combine(path1: workspace, path2: "does-not-exist.docx");
            Assert.ThrowsAny<Exception>(() => runner.RunInMem([
                "print",
                "arithmetic",
                "--output",
                cliOutput,
                "--language",
                "en",
                "--template",
                missingCliTemplate,
            ]));

            void ConfigureQuizTemplate(PrintExamPipelineBuilder builder)
            {
                builder.TemplatePath = quizTemplate;
            }

            var flagOverrideOutput = Path.Combine(path1: workspace, path2: "flag-out");
            var flagWinsApp = MoodleTestGenApp.CreateBuilder(
                args: ["print", "arithmetic", "--output", flagOverrideOutput, "--language", "en", "--print-template", flagTemplate],
                contentRoot: workspace);
            flagWinsApp.AddQuiz(
                name: "arithmetic",
                configure: ConfigureArithmeticQuiz)
                .ConfigurePrint(ConfigureQuizTemplate);
            var flagWinsRunner = flagWinsApp.CreateRunner();
            var flagWinsResult = flagWinsRunner.RunInMem([
                "print",
                "arithmetic",
                "--output",
                flagOverrideOutput,
                "--language",
                "en",
            ]);
            Assert.Equal(expected: 0, actual: flagWinsResult.ExitCode);
            var flagVariantPath = Path.Combine(path1: flagOverrideOutput, path2: "arithmetic-en-variant-1.docx");
            Assert.Contains(expectedSubstring: "TEMPLATE-FLAG", actualString: ReadDocxText(flagVariantPath));

            var templateWinsOverFlagApp = MoodleTestGenApp.CreateBuilder(
                args: [
                    "print",
                    "arithmetic",
                    "--output",
                    flagOverrideOutput,
                    "--language",
                    "en",
                    "--print-template",
                    flagTemplate,
                    "--template",
                    cliTemplate,
                ],
                contentRoot: workspace);
            templateWinsOverFlagApp.AddQuiz(
                name: "arithmetic",
                configure: ConfigureArithmeticQuiz)
                .ConfigurePrint(ConfigureQuizTemplate);
            var templateWinsRunner = templateWinsOverFlagApp.CreateRunner();
            var templateWinsResult = templateWinsRunner.RunInMem([
                "print",
                "arithmetic",
                "--output",
                flagOverrideOutput,
                "--language",
                "en",
                "--template",
                cliTemplate,
            ]);
            Assert.Equal(expected: 0, actual: templateWinsResult.ExitCode);
            Assert.Contains(expectedSubstring: "TEMPLATE-CLI", actualString: ReadDocxText(flagVariantPath));
        }
        finally
        {
            Directory.Delete(path: workspace, recursive: true);
        }
    }

    [Fact]
    public void ConfigurationDiscoveryLayersBaseDirectoryThenCurrentDirectory()
    {
        var workspace = TemporaryDirectoryPath();
        var baseDir = Path.Combine(path1: workspace, path2: "bin");
        var currentDir = Path.Combine(path1: workspace, path2: "cwd");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(currentDir);
        try
        {
            File.WriteAllText(
                path: Path.Combine(path1: baseDir, path2: "appsettings.json"),
                contents: """{"Moodle":{"BaseUrl":"https://base.example","SectionName":"BaseSection","Username":"base-user"}}""");
            File.WriteAllText(
                path: Path.Combine(path1: baseDir, path2: "appsettings.Local.json"),
                contents: """{"Moodle":{"Username":"base-local-user","QuestionBank":"BaseBank"}}""");
            File.WriteAllText(
                path: Path.Combine(path1: currentDir, path2: "appsettings.Local.json"),
                contents: """{"Moodle":{"Username":"cwd-local-user"}}""");

            var merged = MoodleTestGenApp.CreateBuilder(
                args: [],
                driverAssembly: typeof(CliTests).Assembly,
                contentRoot: null,
                environment: null,
                currentDirectory: currentDir,
                baseDirectory: baseDir);

            Assert.Equal(expected: "https://base.example", actual: merged.Configuration["Moodle:BaseUrl"]);
            Assert.Equal(expected: "BaseSection", actual: merged.Configuration["Moodle:SectionName"]);
            Assert.Equal(expected: "BaseBank", actual: merged.Configuration["Moodle:QuestionBank"]);
            Assert.Equal(expected: "cwd-local-user", actual: merged.Configuration["Moodle:Username"]);

            File.WriteAllText(
                path: Path.Combine(path1: currentDir, path2: "appsettings.json"),
                contents: """{"Moodle":{"BaseUrl":"https://cwd.example","QuestionBank":"CwdBank"}}""");

            var cwdWins = MoodleTestGenApp.CreateBuilder(
                args: [],
                driverAssembly: typeof(CliTests).Assembly,
                contentRoot: null,
                environment: null,
                currentDirectory: currentDir,
                baseDirectory: baseDir);

            Assert.Equal(expected: "https://cwd.example", actual: cwdWins.Configuration["Moodle:BaseUrl"]);
            Assert.Equal(expected: "BaseSection", actual: cwdWins.Configuration["Moodle:SectionName"]);
            Assert.Equal(expected: "CwdBank", actual: cwdWins.Configuration["Moodle:QuestionBank"]);
            Assert.Equal(expected: "cwd-local-user", actual: cwdWins.Configuration["Moodle:Username"]);

            var sameDirectory = MoodleTestGenApp.CreateBuilder(
                args: [],
                driverAssembly: typeof(CliTests).Assembly,
                contentRoot: null,
                environment: null,
                currentDirectory: currentDir,
                baseDirectory: currentDir + Path.DirectorySeparatorChar);

            Assert.Equal(expected: "https://cwd.example", actual: sameDirectory.Configuration["Moodle:BaseUrl"]);
            Assert.Equal(expected: "cwd-local-user", actual: sameDirectory.Configuration["Moodle:Username"]);
            Assert.Null(sameDirectory.Configuration["Moodle:SectionName"]);

            var missingBase = Path.Combine(path1: workspace, path2: "does-not-exist");
            var missingBaseApp = MoodleTestGenApp.CreateBuilder(
                args: [],
                driverAssembly: typeof(CliTests).Assembly,
                contentRoot: null,
                environment: null,
                currentDirectory: currentDir,
                baseDirectory: missingBase);

            Assert.Equal(expected: "https://cwd.example", actual: missingBaseApp.Configuration["Moodle:BaseUrl"]);
        }
        finally
        {
            Directory.Delete(path: workspace, recursive: true);
        }
    }

    [Fact]
    public void QuizRegistrationBuilderChainsMultiplePrintConfiguratorsInOrder()
    {
        var output = TemporaryDirectoryPath();
        try
        {
            var trace = new List<string>();
            var app = MoodleTestGenApp.CreateBuilder(args: []);
            app.AddQuiz(name: "arithmetic", configure: ConfigureArithmeticQuiz)
                .ConfigurePrint(builder =>
                {
                    trace.Add("first");
                    builder.Duration = TimeSpan.FromMinutes(30);
                })
                .ConfigurePrint(builder =>
                {
                    trace.Add($"second:{builder.Duration.TotalMinutes}");
                    builder.Duration = TimeSpan.FromMinutes(75);
                });

            var result = app.CreateRunner()
                .RunInMem(["print", "arithmetic", "--language", "en", "--output", output]);

            Assert.Equal(expected: 0, actual: result.ExitCode);
            Assert.Equal(expected: new[] { "first", "second:30" }, actual: trace);
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(path: output, recursive: true);
            }
        }
    }

    private static MoodleTestGenApp BuildApp()
    {
        var app = MoodleTestGenApp.CreateBuilder(args: []);
        app.AddQuiz("arithmetic", ConfigureArithmeticQuiz);
        return app;
    }

    private static string TemporaryDirectoryPath()
    {
        var tempDirectory = Path.GetTempPath();
        var uniqueId = Guid.NewGuid();
        var uniqueName = uniqueId.ToString("N");
        return Path.Combine(path1: tempDirectory, path2: uniqueName);
    }

    private static void CreateMarkedTemplate(string destinationPath, string marker)
    {
        var sampleTemplate = PrintTemplates.GetSampleTemplatePath();
        File.Copy(sourceFileName: sampleTemplate, destFileName: destinationPath, overwrite: true);
        using var archive = ZipFile.Open(destinationPath, ZipArchiveMode.Update);
        var entry = archive.GetEntry("word/document.xml")!;
        string xml;
        using (var reader = new StreamReader(entry.Open()))
        {
            xml = reader.ReadToEnd();
        }
        var updatedXml = xml.Replace(
            oldValue: "Sample print exam:",
            newValue: $"{marker}:",
            comparisonType: StringComparison.Ordinal);
        entry.Delete();
        var replacementEntry = archive.CreateEntry("word/document.xml");
        using var writer = new StreamWriter(replacementEntry.Open());
        writer.Write(updatedXml);
    }

    private static string ReadDocxText(string docxPath)
    {
        using var archive = ZipFile.OpenRead(docxPath);
        using var documentStream = archive.GetEntry("word/document.xml")!.Open();
        var document = XDocument.Load(documentStream);
        var textNodes = document.Descendants()
            .Where(element => element.Name.LocalName == "t")
            .Select(element => element.Value);
        return string.Concat(values: textNodes);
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
