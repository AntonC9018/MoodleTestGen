using System.Diagnostics;
using System.IO.Compression;
using System.Xml.Linq;
using MoodleTestGen;
using MoodleTestGen.Print;
using static Anton.Utilities.RichText.RichTextFactory;

namespace MoodleTestGen.Print.Tests;

public sealed class PrintTests
{
    [Fact]
    public void SingleVariantIncludesAllQuestions()
    {
        var quiz = CreateQuiz();
        var variants = new SingleVariant().Split(quiz);

        Assert.Single(variants);
        Assert.Equal(expected: 3, actual: variants[0].Questions.Count);
    }

    [Fact]
    public void RoundRobinByGradeDistributesEachGradeAcrossVariants()
    {
        var quiz = CreateQuiz();
        var variants = new RoundRobinByGrade(variantCount: 2).Split(quiz);

        Assert.Equal(expected: 2, actual: variants.Count);
        var firstVariantQuestionNames = variants[0].Questions
            .Select(question => question.Name)
            .ToArray();
        var secondVariantQuestionNames = variants[1].Questions
            .Select(question => question.Name)
            .ToArray();
        Assert.Equal(expected: new[] { "a_easy-a", "c_hard-a" }, actual: firstVariantQuestionNames);
        Assert.Equal(expected: new[] { "b_easy-b" }, actual: secondVariantQuestionNames);
    }

    [Fact]
    public void PerQuestionSetProducesOneVariantForEachSet()
    {
        var quiz = CreateQuiz();
        var variants = new PerQuestionSet().Split(quiz);

        Assert.Equal(expected: 2, actual: variants.Count);
        var firstSetQuestionNames = variants[0].Questions
            .Select(question => question.Name)
            .ToArray();
        Assert.Equal(expected: 2, actual: firstSetQuestionNames.Length);
        Assert.EndsWith(expectedEndString: "easy-a", actualString: firstSetQuestionNames[0]);
        Assert.Single(variants[1].Questions);
    }

    [Fact]
    public void GradingScaleMapsInclusivePointRanges()
    {
        var scale = new GradingScale([
            new ScoreRelation(Grade: 2, Points: new PointsRange(From: 0, ToInclusive: 4)),
            new ScoreRelation(Grade: 1, Points: new PointsRange(From: 5, ToInclusive: 10)),
        ]);

        Assert.Equal(expected: 2, actual: scale.GradeFor(0));
        Assert.Equal(expected: 1, actual: scale.GradeFor(10));
        Assert.Null(scale.GradeFor(11));
    }

    [Fact]
    public void PipelineBuilderResolvesDefaultsLazilyAndSupportsCustomModelAndOptions()
    {
        var defaultPipeline = new PrintExamPipelineBuilder().Build();
        var typedDefault = Assert.IsType<PrintExamPipeline<DefaultPrintExamModel>>(defaultPipeline);
        Assert.Equal(expected: PrintTemplates.GetSampleTemplatePath(), actual: typedDefault.Options.TemplatePath);
        Assert.Equal(expected: TimeSpan.FromHours(1), actual: typedDefault.Options.Duration);
        Assert.Equal(expected: Language.En, actual: typedDefault.Options.Language);
        Assert.False(typedDefault.Options.GradingScale.HasValue);
        Assert.IsType<SingleVariant>(typedDefault.Options.VariantSplitter);
        Assert.Equal(expected: TimeSpan.Zero, actual: typedDefault.Options.ProcessTimeout);

        var scale = new GradingScale([
            new ScoreRelation(Grade: 10, Points: new PointsRange(From: 0, ToInclusive: 10)),
        ]);
        var splitter = new RoundRobinByGrade(variantCount: 2);
        var builder = new PrintExamPipelineBuilder
        {
            TemplatePath = "/custom/template.docx",
            Duration = TimeSpan.FromMinutes(90),
            Language = Language.Ro,
            GradingScale = scale,
            VariantSplitter = splitter,
            ProcessTimeout = TimeSpan.FromMinutes(5),
        };
        builder.UseModel(context => new CustomPrintModel(
            QuizName: context.Quiz.Name,
            CustomBanner: "Configured banner",
            Duration: context.Duration.ToString(),
            Questions: []));

        var customPipeline = builder.Build();
        var typedCustom = Assert.IsType<PrintExamPipeline<CustomPrintModel>>(customPipeline);
        Assert.Equal(expected: "/custom/template.docx", actual: typedCustom.Options.TemplatePath);
        Assert.Equal(expected: TimeSpan.FromMinutes(90), actual: typedCustom.Options.Duration);
        Assert.Equal(expected: Language.Ro, actual: typedCustom.Options.Language);
        Assert.True(typedCustom.Options.GradingScale.HasValue);
        Assert.Same(expected: splitter, actual: typedCustom.Options.VariantSplitter);
        Assert.Equal(expected: TimeSpan.FromMinutes(5), actual: typedCustom.Options.ProcessTimeout);
    }

    [Fact]
    public async Task PipelineBuilderCustomModelRendersDocxThroughInterface()
    {
        var outputDirectory = CreateTemporaryDirectory();
        var customTemplatePath = Path.Combine(path1: outputDirectory, path2: "custom-template.docx");
        try
        {
            CreatePatchedTemplate(
                destinationPath: customTemplatePath,
                searchText: "Sample print exam: {QuizName}",
                replacementText: "Custom banner: {CustomBanner} ({QuizName})");
            PrintExamContext? captured = null;
            var builder = new PrintExamPipelineBuilder
            {
                TemplatePath = customTemplatePath,
                Duration = TimeSpan.FromMinutes(45),
                Language = Language.En,
            };
            builder.UseModel(context =>
            {
                captured = context;
                var defaultModel = DefaultPrintExamModelMapper.Map(context);
                return new CustomPrintModel(
                    QuizName: defaultModel.QuizName,
                    CustomBanner: "CUSTOM-BANNER-42",
                    Duration: defaultModel.Duration,
                    Questions: defaultModel.Questions);
            });
            IPrintExamPipeline pipeline = builder.Build();
            var quiz = CreateQuiz();
            var files = await pipeline.PrintAsync(quiz: quiz, outputDirectory: outputDirectory);

            Assert.Single(files);
            var generatedPath = files[0].InputPath;
            Assert.True(File.Exists(generatedPath));
            Assert.NotNull(captured);
            Assert.Equal(expected: TimeSpan.FromMinutes(45), actual: captured.Duration);
            Assert.Equal(expected: Language.En, actual: captured.Language);
            var renderedText = ReadDocxText(generatedPath);
            Assert.Contains(expectedSubstring: "CUSTOM-BANNER-42", actualString: renderedText);
            Assert.Contains(expectedSubstring: "Synthetic quiz", actualString: renderedText);
        }
        finally
        {
            Directory.Delete(path: outputDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task DefaultPrintExamModelEscapesDoublePipeInsideRichText()
    {
        var outputDirectory = CreateTemporaryDirectory();
        try
        {
            var builder = new QuizBuilder();
            builder.Languages(Language.En);
            builder.MultiChoice(question =>
            {
                question.Name("logical-or");
                question.Question(text => text.RichText($"Does {Code("a || b")} short-circuit?"));
                question.Answer(answer =>
                {
                    answer.RichText($"Yes, {Code("||")} skips the right operand.");
                    answer.Correct();
                });
            });
            var quiz = builder.Build("Operators");
            var pipelineBuilder = new PrintExamPipelineBuilder
            {
                Language = Language.En,
            };
            var pipeline = pipelineBuilder.Build();

            var files = await pipeline.PrintAsync(quiz: quiz, outputDirectory: outputDirectory);

            Assert.Single(files);
            var renderedText = ReadDocxText(files[0].InputPath);
            Assert.Contains(expectedSubstring: "a || b", actualString: renderedText);
            Assert.Contains(expectedSubstring: "Yes, || skips the right operand.", actualString: renderedText);
        }
        finally
        {
            Directory.Delete(path: outputDirectory, recursive: true);
        }
    }

    private sealed record CustomPrintModel(
        string QuizName,
        string CustomBanner,
        string Duration,
        IReadOnlyList<DefaultPrintQuestionModel> Questions);

    private static void CreatePatchedTemplate(string destinationPath, string searchText, string replacementText)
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
        var updatedXml = xml.Replace(oldValue: searchText, newValue: replacementText, comparisonType: StringComparison.Ordinal);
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

    [Fact]
    public void CachePathUsesXdgCacheHomeOnLinux()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }
        var previous = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var expected = Path.Combine(
            path1: Path.GetTempPath(),
            path2: "moodle-test-gen-test-cache");
        try
        {
            Environment.SetEnvironmentVariable(variable: "XDG_CACHE_HOME", value: expected);
            var expectedRelativePath = $"MoodleTestGen{Path.DirectorySeparatorChar}Print";
            var expectedCachePath = Path.Combine(path1: expected, path2: expectedRelativePath);
            var actualCachePath = EmbeddedResourceCache.SelectCacheDirectory();
            Assert.Equal(expected: expectedCachePath, actual: actualCachePath);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable: "XDG_CACHE_HOME", value: previous);
        }
    }

    [Fact]
    public void EmbeddedBundleExtractionIsIdempotent()
    {
        var previous = Environment.GetEnvironmentVariable("DOCX_CONVERSION_IMPL_DIR");
        try
        {
            Environment.SetEnvironmentVariable(variable: "DOCX_CONVERSION_IMPL_DIR", value: null);
            var firstPath = DocxTemplateRenderer.GetBundlePath();
            var secondPath = DocxTemplateRenderer.GetBundlePath();

            Assert.Equal(expected: firstPath, actual: secondPath);
            Assert.True(File.Exists(firstPath));
            var fileName = Path.GetFileName(firstPath);
            Assert.StartsWith(expectedStartString: "docx-conversion-", actualString: fileName);
            Assert.EndsWith(expectedEndString: ".cjs", actualString: firstPath);
            var fileInfo = new FileInfo(firstPath);
            Assert.True(fileInfo.Length > 0);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable: "DOCX_CONVERSION_IMPL_DIR", value: previous);
        }
    }

    [Fact]
    public void ExactLanguageCodeIsPrintedInsteadOfDefaultLanguageRichText()
    {
        var builder = new QuizBuilder();
        builder.Languages(languages: [Language.Ro]);
        builder.QuestionSet(name: "Set", configure: set =>
        {
            set.Essay(question =>
            {
                question.Name("q");
                question.Grade(1);
                question.Question(configure: text =>
                {
                    text.Text(value: "Default rich");
                    text.Code(value: "Romanian code", language: Language.Ro);
                });
            });
        });
        var quiz = builder.Build("Quiz");
        var variant = SingleVariantFor(quiz);
        var context = new PrintExamContext(
            Quiz: quiz,
            Variant: variant,
            Language: Language.Ro,
            Duration: TimeSpan.FromMinutes(value: 1),
            GradingScale: OptionalGradingScale.Null);

        var model = DefaultPrintExamModelMapper.Map(context);

        var printedText = model.Questions[0].Text;
        Assert.Contains(expectedSubstring: "Romanian code", actualString: printedText);
        Assert.DoesNotContain(expectedSubstring: "Default rich", actualString: printedText);
    }

    [Fact]
    public void TamperedCachedBundleIsReplacedBeforeUse()
    {
        var previousOverride = Environment.GetEnvironmentVariable("DOCX_CONVERSION_IMPL_DIR");
        try
        {
            Environment.SetEnvironmentVariable(variable: "DOCX_CONVERSION_IMPL_DIR", value: null);
            var path = DocxTemplateRenderer.GetBundlePath();
            var original = File.ReadAllBytes(path);
            File.WriteAllText(path: path, contents: "process.exit(1);");

            var secondPath = DocxTemplateRenderer.GetBundlePath();

            Assert.Equal(expected: path, actual: secondPath);
            Assert.Equal(expected: original, actual: File.ReadAllBytes(path));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable: "DOCX_CONVERSION_IMPL_DIR", value: previousOverride);
        }
    }

    [Fact]
    public void CacheDirectoryIsPrivateOnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var previousCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var previousOverride = Environment.GetEnvironmentVariable("DOCX_CONVERSION_IMPL_DIR");
        var cacheName = $"moodle-test-gen-private-{Guid.NewGuid():N}";
        var cacheRoot = Path.Combine(path1: Path.GetTempPath(), path2: cacheName);
        try
        {
            Environment.SetEnvironmentVariable(variable: "DOCX_CONVERSION_IMPL_DIR", value: null);
            Environment.SetEnvironmentVariable(variable: "XDG_CACHE_HOME", value: cacheRoot);
            var bundlePath = DocxTemplateRenderer.GetBundlePath();

            var expectedMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            var bundleDirectory = Path.GetDirectoryName(bundlePath)!;
            var directoryMode = File.GetUnixFileMode(bundleDirectory);
            Assert.Equal(expected: expectedMode, actual: directoryMode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable: "XDG_CACHE_HOME", value: previousCache);
            Environment.SetEnvironmentVariable(variable: "DOCX_CONVERSION_IMPL_DIR", value: previousOverride);
            if (Directory.Exists(cacheRoot))
            {
                Directory.Delete(path: cacheRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void ExistingCacheDirectoryWithLoosePermissionsIsMadePrivate()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var previousCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var previousOverride = Environment.GetEnvironmentVariable("DOCX_CONVERSION_IMPL_DIR");
        var cacheName = $"moodle-test-gen-loose-{Guid.NewGuid():N}";
        var cacheRoot = Path.Combine(path1: Path.GetTempPath(), path2: cacheName);
        try
        {
            Environment.SetEnvironmentVariable(variable: "DOCX_CONVERSION_IMPL_DIR", value: null);
            Environment.SetEnvironmentVariable(variable: "XDG_CACHE_HOME", value: cacheRoot);
            var cacheDirectory = EmbeddedResourceCache.SelectCacheDirectory();
            Directory.CreateDirectory(cacheDirectory);
            var looseMode = UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute
                | UnixFileMode.GroupWrite
                | UnixFileMode.OtherWrite;
            File.SetUnixFileMode(path: cacheDirectory, mode: looseMode);

            var bundlePath = DocxTemplateRenderer.GetBundlePath();

            var expectedMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            var bundleDirectory = Path.GetDirectoryName(bundlePath)!;
            var actualMode = File.GetUnixFileMode(bundleDirectory);
            Assert.Equal(expected: expectedMode, actual: actualMode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable: "XDG_CACHE_HOME", value: previousCache);
            Environment.SetEnvironmentVariable(variable: "DOCX_CONVERSION_IMPL_DIR", value: previousOverride);
            if (Directory.Exists(cacheRoot))
            {
                Directory.Delete(path: cacheRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ProcessRunnerKillsAndThrowsTimeoutExceptionOnExpiry()
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "node",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("-e");
        startInfo.ArgumentList.Add("setTimeout(()=>{},60000)");
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() => ProcessRunner.RunAsync(
            startInfo: startInfo,
            writeInputAsync: null,
            timeout: TimeSpan.FromMilliseconds(value: 300),
            cancellationToken: CancellationToken.None));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(value: 30));
    }

    [Fact]
    public async Task FallbackConverterLogsPrimaryFailureWhenFallbackSucceeds()
    {
        var logger = new RecordingLogger();
        var primaryFailure = new InvalidOperationException("word failed");
        await using var primary = new FakePdfConverter(failure: primaryFailure);
        await using var fallback = new FakePdfConverter(failure: null);
        await using var converter = new DocxPdfConversion.FallbackPdfConverter(
            primary: primary,
            fallback: fallback,
            logger: logger);

        await converter.ConvertAsync(new DocxPdfBatch(Files: []));

        Assert.Equal(expected: 1, actual: fallback.CallCount);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(expected: Microsoft.Extensions.Logging.LogLevel.Warning, actual: entry.Level);
        Assert.Same(expected: primaryFailure, actual: entry.Exception);
    }

    [Fact]
    public async Task FailedBatchPublishesNothingAndRemovesStaging()
    {
        var outputDirectory = CreateTemporaryDirectory();
        try
        {
            var pipeline = CreatePipeline(splitter: new PerQuestionSet());
            await using var converter = new FakePdfConverter(failure: new InvalidOperationException("boom"));

            await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.PrintAsync(
                quiz: CreateQuiz(),
                outputDirectory: outputDirectory,
                pdfConverter: converter));

            Assert.Empty(Directory.EnumerateFileSystemEntries(outputDirectory));
        }
        finally
        {
            Directory.Delete(path: outputDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task PrintedFileNamesIncludeQuizAndLanguage()
    {
        var outputDirectory = CreateTemporaryDirectory();
        try
        {
            var pipeline = CreatePipeline(splitter: new PerQuestionSet());
            await using var converter = new FakePdfConverter(failure: null);

            var files = await pipeline.PrintAsync(
                quiz: CreateQuiz(),
                outputDirectory: outputDirectory,
                pdfConverter: converter);

            var docxNames = files
                .Select(file => Path.GetFileName(file.InputPath))
                .ToArray();
            Assert.Equal(
                expected: new[] { "Synthetic quiz-en-variant-1.docx", "Synthetic quiz-en-variant-2.docx" },
                actual: docxNames);
            Assert.All(files, file => Assert.True(File.Exists(file.InputPath)));
            var remaining = Directory.EnumerateFileSystemEntries(outputDirectory).Count();
            Assert.Equal(expected: 4, actual: remaining);
        }
        finally
        {
            Directory.Delete(path: outputDirectory, recursive: true);
        }
    }

    [Fact]
    public void FractionalGradesKeepFullPrecision()
    {
        var builder = new QuizBuilder();
        builder.Languages(languages: [Language.En]);
        builder.QuestionSet(name: "Set", configure: set =>
        {
            set.Essay(question =>
            {
                question.Name("q");
                question.Grade(1.125m);
                question.Question(configure: text => text.Text(value: "Q", language: Language.En));
            });
        });
        var quiz = builder.Build("Quiz");
        var variant = SingleVariantFor(quiz);
        var duration = TimeSpan.FromMinutes(value: 1);
        var context = new PrintExamContext(
            Quiz: quiz,
            Variant: variant,
            Language: Language.En,
            Duration: duration,
            GradingScale: OptionalGradingScale.Null);

        var model = DefaultPrintExamModelMapper.Map(context);

        Assert.Equal(expected: "1.125", actual: model.Questions[0].Points);
    }

    [Fact]
    public void LibreOfficeBatchChunkingHandlesEmptyAndMoreThanTwoHundredFiles()
    {
        var emptyBatch = new DocxPdfBatch(Files: Array.Empty<DocxPdfFile>());
        Assert.Empty(DocxPdfConversion.Chunk(emptyBatch));

        var files = Enumerable.Range(start: 0, count: 401)
            .Select(CreateTestFile)
            .ToArray();
        var batch = new DocxPdfBatch(Files: files);
        var chunks = DocxPdfConversion.Chunk(batch).ToArray();

        var chunkSizes = chunks.Select(chunk => chunk.Length).ToArray();
        Assert.Equal(expected: new[] { 200, 200, 1 }, actual: chunkSizes);
    }

    [Fact]
    public async Task RendersSyntheticTemplateAndContainsModelTextInDocumentXml()
    {
        var outputFileName = $"print-{Guid.NewGuid():N}.docx";
        var outputPath = Path.Combine(path1: Path.GetTempPath(), path2: outputFileName);
        try
        {
            var quiz = CreateQuiz();
            var variant = SingleVariantFor(quiz);
            var duration = TimeSpan.FromMinutes(value: 45);
            var context = new PrintExamContext(
                Quiz: quiz,
                Variant: variant,
                Language: Language.En,
                Duration: duration,
                GradingScale: OptionalGradingScale.Null);
            var model = DefaultPrintExamModelMapper.Map(context);
            await DocxTemplateRenderer.RenderAsync(
                templatePath: PrintTemplates.GetSampleTemplatePath(),
                outputPath: outputPath,
                model: model);

            using var archive = ZipFile.OpenRead(outputPath);
            using var documentStream = archive.GetEntry("word/document.xml")!.Open();
            var document = XDocument.Load(documentStream);
            var textNodes = document.Descendants()
                .Where(element => element.Name.LocalName == "t")
                .Select(element => element.Value);
            var text = string.Concat(values: textNodes);
            Assert.Contains(expectedSubstring: "Synthetic quiz", actualString: text);
            Assert.Contains(expectedSubstring: "easy-a", actualString: text);
            Assert.Contains(expectedSubstring: "Question easy-a", actualString: text);
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }
    }

    [SofficeFact]
    public async Task LibreOfficeCanConvertSyntheticTemplateToPdf()
    {
        var soffice = FindExecutable(name: "soffice");
        Debug.Assert(soffice is not null, "SofficeFact skips when soffice is not on PATH.");
        var directoryName = $"print-pdf-{Guid.NewGuid():N}";
        var directory = Path.Combine(path1: Path.GetTempPath(), path2: directoryName);
        Directory.CreateDirectory(path: directory);
        var docxPath = Path.Combine(path1: directory, path2: "sample.docx");
        var pdfPath = Path.Combine(path1: directory, path2: "sample.pdf");
        try
        {
            var quiz = CreateQuiz();
            var variant = SingleVariantFor(quiz);
            var duration = TimeSpan.FromMinutes(value: 45);
            var context = new PrintExamContext(
                Quiz: quiz,
                Variant: variant,
                Language: Language.En,
                Duration: duration,
                GradingScale: OptionalGradingScale.Null);
            var model = DefaultPrintExamModelMapper.Map(context);
            await DocxTemplateRenderer.RenderAsync(
                templatePath: PrintTemplates.GetSampleTemplatePath(),
                outputPath: docxPath,
                model: model);
            await using var converter = await DocxPdfConversion.CreateDefaultAsync(libreOfficePath: soffice);
            var pdfFile = new DocxPdfFile(InputPath: docxPath, OutputPath: pdfPath);
            var batch = new DocxPdfBatch(Files: [pdfFile]);
            await converter.ConvertAsync(batch);

            Assert.True(File.Exists(pdfPath));
            var pdfInfo = new FileInfo(pdfPath);
            Assert.True(pdfInfo.Length > 0);
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [SofficeFact]
    public async Task LibreOfficeConvertsInputsSharingABaseName()
    {
        var soffice = FindExecutable(name: "soffice");
        Debug.Assert(soffice is not null, "SofficeFact skips when soffice is not on PATH.");
        var directoryName = $"print-collision-{Guid.NewGuid():N}";
        var directory = Path.Combine(path1: Path.GetTempPath(), path2: directoryName);
        var firstDirectory = Path.Combine(path1: directory, path2: "first");
        var secondDirectory = Path.Combine(path1: directory, path2: "second");
        Directory.CreateDirectory(firstDirectory);
        Directory.CreateDirectory(secondDirectory);
        try
        {
            var quiz = CreateQuiz();
            var variant = SingleVariantFor(quiz);
            var duration = TimeSpan.FromMinutes(value: 45);
            var context = new PrintExamContext(
                Quiz: quiz,
                Variant: variant,
                Language: Language.En,
                Duration: duration,
                GradingScale: OptionalGradingScale.Null);
            var model = DefaultPrintExamModelMapper.Map(context);
            var firstDocx = Path.Combine(path1: firstDirectory, path2: "sample.docx");
            await DocxTemplateRenderer.RenderAsync(
                templatePath: PrintTemplates.GetSampleTemplatePath(),
                outputPath: firstDocx,
                model: model);
            var secondDocx = Path.Combine(path1: secondDirectory, path2: "sample.docx");
            File.Copy(sourceFileName: firstDocx, destFileName: secondDocx);
            var firstPdf = Path.Combine(path1: firstDirectory, path2: "sample.pdf");
            var secondPdf = Path.Combine(path1: secondDirectory, path2: "sample.pdf");
            await using var converter = await DocxPdfConversion.CreateDefaultAsync(libreOfficePath: soffice);
            var firstFile = new DocxPdfFile(InputPath: firstDocx, OutputPath: firstPdf);
            var secondFile = new DocxPdfFile(InputPath: secondDocx, OutputPath: secondPdf);
            var batch = new DocxPdfBatch(Files: [firstFile, secondFile]);
            await converter.ConvertAsync(batch);

            var firstLength = new FileInfo(firstPdf).Length;
            var secondLength = new FileInfo(secondPdf).Length;
            Assert.True(firstLength > 0);
            Assert.True(secondLength > 0);
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    private sealed class FakePdfConverter(Exception? failure) : IDocxPdfConverter
    {
        public int CallCount { get; private set; }

        public Task ConvertAsync(DocxPdfBatch batch, CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (failure is not null)
            {
                return Task.FromException(failure);
            }
            foreach (var file in batch.Files)
            {
                File.WriteAllBytes(path: file.OutputPath, bytes: []);
            }
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private readonly record struct LogEntry(Microsoft.Extensions.Logging.LogLevel Level, Exception? Exception);

    private sealed class RecordingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public List<LogEntry> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(Level: logLevel, Exception: exception));
        }
    }

    internal static string? FindExecutable(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator))
        {
            var candidate = Path.Combine(path1: directory, path2: name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static string CreateTemporaryDirectory()
    {
        return Directory.CreateTempSubdirectory(prefix: "print-pipeline-").FullName;
    }

    private static PrintExamPipeline<DefaultPrintExamModel> CreatePipeline(IVariantSplitter splitter)
    {
        var options = new PrintExamOptions
        {
            TemplatePath = PrintTemplates.GetSampleTemplatePath(),
            Duration = TimeSpan.FromMinutes(value: 1),
            VariantSplitter = splitter,
        };
        return new PrintExamPipeline<DefaultPrintExamModel>(options, DefaultPrintExamModelMapper.Map);
    }

    private static DocxPdfFile CreateTestFile(int index)
    {
        var inputPath = $"in-{index}.docx";
        var outputPath = $"out-{index}.pdf";
        return new DocxPdfFile(InputPath: inputPath, OutputPath: outputPath);
    }

    private static PrintExamVariant SingleVariantFor(Quiz quiz)
    {
        var variants = new SingleVariant().Split(quiz);
        return variants[0];
    }

    private static Quiz CreateQuiz()
    {
        var builder = new QuizBuilder();
        builder.Languages(languages: [Language.En]);
        builder.QuestionSet(name: "Set A", configure: set =>
        {
            set.Essay(question =>
            {
                question.Name("easy-a");
                question.Grade(1);
                question.Question(configure: text => text.Text(value: "Question easy-a", language: Language.En));
            });
            set.Essay(question =>
            {
                question.Name("easy-b");
                question.Grade(1);
                question.Question(configure: text => text.Text(value: "Question easy-b", language: Language.En));
            });
        });
        builder.QuestionSet(name: "Set B", configure: set =>
        {
            set.Essay(question =>
            {
                question.Name("hard-a");
                question.Grade(2);
                question.Question(configure: text => text.Text(value: "Question hard-a", language: Language.En));
            });
        });
        return builder.Build("Synthetic quiz");
    }
}

public sealed class SofficeFactAttribute : FactAttribute
{
    public SofficeFactAttribute()
    {
        if (PrintTests.FindExecutable(name: "soffice") is null)
        {
            Skip = "soffice is not on PATH.";
        }
    }
}
