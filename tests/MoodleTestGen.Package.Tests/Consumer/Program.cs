using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using MoodleTestGen;
using MoodleTestGen.Cli;
using MoodleTestGen.Moodle;
using MoodleTestGen.Print;
using static Anton.Utilities.RichText.RichTextFactory;

static string ExtractDocxText(string docxPath)
{
    using var archive = ZipFile.OpenRead(docxPath);
    var entry = archive.GetEntry("word/document.xml")
        ?? throw new InvalidOperationException($"Missing word/document.xml in {docxPath}");
    using var stream = entry.Open();
    var document = XDocument.Load(stream);
    return string.Concat(document.Descendants()
        .Where(element => element.Name.LocalName == "t")
        .Select(element => element.Value));
}

static void ConfigureSmokeQuiz(QuizBuilder quiz)
{
    quiz.Languages(Language.En);
    quiz.QuestionSet("Arithmetic", set =>
    {
        set.MultiChoice(question =>
        {
            question.Name("addition");
            question.Grade(2);
            question.Question(text => text.Text("What is 2 + 2?"));
            question.Answer(answer =>
            {
                answer.Text("4");
                answer.Correct();
            });
            question.Answer(answer =>
            {
                answer.Text("5");
                answer.Wrong();
            });
        });
        set.Essay(question =>
        {
            question.Name("explain");
            question.Grade(3);
            question.Question(text =>
                text.RichText(Create($"Explain {Bold("addition")} using {Code("2 + 2")}")));
        });
    });
}

// 1. Verify MoodleTestGen.Print embedded resources and bundle SHA-256 directly from loaded assembly.
var printAssembly = typeof(DocxTemplateRenderer).Assembly;
var resourceNames = printAssembly.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
foreach (var expectedResource in new[]
{
    "MoodleTestGen.Print.docx-conversion.cjs",
    "MoodleTestGen.Print.SamplePrintExam.docx",
})
{
    if (!resourceNames.Contains(expectedResource))
    {
        throw new InvalidOperationException($"Missing embedded manifest resource: {expectedResource}");
    }
}

using (var bundleStream = printAssembly.GetManifestResourceStream("MoodleTestGen.Print.docx-conversion.cjs")
    ?? throw new InvalidOperationException("Could not open embedded docx-conversion.cjs stream."))
{
    var actualHash = Convert.ToHexStringLower(SHA256.HashData(bundleStream));
    var expectedHash = args.Single();
    if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Embedded bundle SHA-256 mismatch: expected {expectedHash}, got {actualHash}");
    }
}

// 2. Exercise MoodleTestGen + MoodleTestGen.Abstractions authoring and Moodle XML export.
var builder = new QuizBuilder();
ConfigureSmokeQuiz(builder);
var quiz = builder.Build("smoke-quiz");
var moodleXml = quiz.ToMoodleXml(Language.En);
var xmlDocument = XDocument.Parse(moodleXml);
if (xmlDocument.Root?.Name.LocalName != "quiz"
    || !moodleXml.Contains("What is 2 + 2?", StringComparison.Ordinal)
    || !moodleXml.Contains("multichoice", StringComparison.Ordinal))
{
    throw new InvalidOperationException("Moodle XML export check failed.");
}

// 3. Exercise MoodleTestGen.Print bundled Node DOCX rendering with zero node_modules and npm blocked.
var workDir = Path.Combine(Path.GetTempPath(), $"moodletestgen-consumer-work-{Guid.NewGuid():N}");
Directory.CreateDirectory(workDir);
try
{
    var pipelineDir = Path.Combine(workDir, "pipeline-out");
    var options = new PrintExamOptions
    {
        TemplatePath = PrintTemplates.GetSampleTemplatePath(),
        Duration = TimeSpan.FromMinutes(45),
        Language = Language.En,
    };
    var pipeline = new PrintExamPipeline<DefaultPrintExamModel>(options, DefaultPrintExamModelMapper.Map);
    var generated = await pipeline.PrintAsync(quiz, pipelineDir);
    if (generated.Count != 1 || !File.Exists(generated[0].InputPath))
    {
        throw new InvalidOperationException("PrintExamPipeline did not produce the expected DOCX file.");
    }
    var pipelineDocxText = ExtractDocxText(generated[0].InputPath);
    if (!pipelineDocxText.Contains("smoke-quiz", StringComparison.Ordinal)
        || !pipelineDocxText.Contains("What is 2 + 2?", StringComparison.Ordinal)
        || !pipelineDocxText.Contains("Explain addition using 2 + 2", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Unexpected rendered DOCX text: {pipelineDocxText}");
    }

    // 4. Exercise MoodleTestGen.Moodle pure planning.
    var courseId = new MoodleCourseId(2);
    var request = new MoodleApplyRequest
    {
        Quiz = quiz,
        Language = Language.En,
        CourseId = courseId,
        QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, Language.En),
    };
    var snapshot = new PreflightSnapshot(
        Course: new MoodleCourse(courseId, new MoodleContextId(10)),
        Categories: [],
        Questions: [],
        Quizzes: [],
        Sections: []);
    var plan = ApplyPlanner.Plan(request, snapshot);
    var report = ApplyPlanReport.Render(plan);
    if (!plan.IsReady || plan.ImportCount != 2 || plan.ReuseCount != 0 || !report.Contains("smoke-quiz", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"ApplyPlanner check failed:\n{report}");
    }

    // 5. Exercise MoodleTestGen.Cli commands: list, xml, and print.
    async Task<int> RunCliAsync(params string[] cliArgs)
    {
        var app = MoodleTestGenApp.CreateBuilder(
            args: cliArgs,
            driverAssembly: typeof(Program).Assembly,
            contentRoot: workDir);
        app.AddQuiz("smoke", ConfigureSmokeQuiz)
            .ConfigureMoodle(m =>
            {
                m.CourseId = 2;
            });
        return await app.RunAsync();
    }

    var listWriter = new StringWriter();
    var originalOut = Console.Out;
    int listExitCode;
    try
    {
        Console.SetOut(listWriter);
        listExitCode = await RunCliAsync("list");
    }
    finally
    {
        Console.SetOut(originalOut);
    }
    var listOutput = listWriter.ToString();
    if (listExitCode != 0
        || !listOutput.Contains("smoke:", StringComparison.Ordinal)
        || !listOutput.Contains("languages en", StringComparison.Ordinal)
        || !listOutput.Contains("questions 2", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"CLI 'list' command output verification failed (exit {listExitCode}):\n{listOutput}");
    }

    var cliXmlDir = Path.Combine(workDir, "cli-xml");
    if (await RunCliAsync("xml", "smoke", "--language", "en", "--output", cliXmlDir) != 0)
    {
        throw new InvalidOperationException("CLI 'xml' command failed.");
    }
    var cliXmlPath = Path.Combine(cliXmlDir, "smoke-en.xml");
    if (!File.Exists(cliXmlPath) || !File.ReadAllText(cliXmlPath).Contains("What is 2 + 2?", StringComparison.Ordinal))
    {
        throw new InvalidOperationException("CLI 'xml' output verification failed.");
    }

    var cliPrintDir = Path.Combine(workDir, "cli-print");
    if (await RunCliAsync("print", "smoke", "--language", "en", "--output", cliPrintDir) != 0)
    {
        throw new InvalidOperationException("CLI 'print' command failed.");
    }
    var cliDocxPath = Path.Combine(cliPrintDir, "smoke-en-variant-1.docx");
    if (!File.Exists(cliDocxPath))
    {
        throw new InvalidOperationException("CLI 'print' did not produce smoke-en-variant-1.docx.");
    }
    var cliDocxText = ExtractDocxText(cliDocxPath);
    if (!cliDocxText.Contains("What is 2 + 2?", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"CLI 'print' DOCX text verification failed: {cliDocxText}");
    }

    Console.WriteLine("OK:ALL_PACKAGES_VERIFIED");
}
finally
{
    Directory.Delete(workDir, recursive: true);
}
