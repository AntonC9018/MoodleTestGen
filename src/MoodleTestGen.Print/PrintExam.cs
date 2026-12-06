using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Anton.Utilities.RichText;
using Anton.Utilities.RichText.Docx;
using Anton.Utilities.Wrappers;
using MoodleTestGen;
using static Anton.Utilities.RichText.RichTextFactory;

namespace MoodleTestGen.Print;

public readonly record struct PointsRange(int From, int ToInclusive)
{
    public bool Contains(int points) => points >= From && points <= ToInclusive;
}

public readonly record struct ScoreRelation(int Grade, PointsRange Points);

[Wrapper(OptionalType = typeof(OptionalGradingScale))]
public readonly partial record struct GradingScale(ImmutableArray<ScoreRelation> Value)
{
    public ImmutableArray<ScoreRelation> Value { get; } = Validate(Value);

    public IReadOnlyList<ScoreRelation> Relations => Value;

    public int? GradeFor(int points)
    {
        foreach (var relation in Value)
        {
            if (relation.Points.Contains(points))
            {
                return relation.Grade;
            }
        }
        return null;
    }

    private static ImmutableArray<ScoreRelation> Validate(ImmutableArray<ScoreRelation> relations)
    {
        Debug.Assert(!relations.IsDefaultOrEmpty);
        Debug.Assert(relations.All(relation => relation.Points.From <= relation.Points.ToInclusive));
        for (var relationIndex = 0; relationIndex < relations.Length; relationIndex++)
        {
            for (var otherIndex = relationIndex + 1; otherIndex < relations.Length; otherIndex++)
            {
                Debug.Assert(!RangesOverlap(relations[relationIndex].Points, relations[otherIndex].Points));
            }
        }
        return relations;
    }

    private static bool RangesOverlap(PointsRange first, PointsRange second)
    {
        if (first.From > second.ToInclusive)
        {
            return false;
        }
        if (second.From > first.ToInclusive)
        {
            return false;
        }
        return true;
    }
}

public readonly partial record struct OptionalGradingScale;

public sealed record PrintExamVariant(int Index, IReadOnlyList<QuizQuestion> Questions);

public interface IVariantSplitter
{
    IReadOnlyList<PrintExamVariant> Split(Quiz quiz);
}

public sealed class SingleVariant : IVariantSplitter
{
    public IReadOnlyList<PrintExamVariant> Split(Quiz quiz)
    {
        var questions = quiz.QuestionSets
            .SelectMany(set => set.Questions)
            .ToArray();
        return [new PrintExamVariant(Index: 0, Questions: questions)];
    }
}

public sealed class RoundRobinByGrade(int variantCount) : IVariantSplitter
{
    public IReadOnlyList<PrintExamVariant> Split(Quiz quiz)
    {
        Debug.Assert(variantCount > 0);
        var questions = quiz.QuestionSets
            .SelectMany(set => set.Questions)
            .ToArray();
        var variants = Enumerable.Range(start: 0, count: variantCount)
            .Select(_ => new List<IndexedQuestion>())
            .ToArray();
        var groups = new Dictionary<decimal, List<IndexedQuestion>>();
        for (var index = 0; index < questions.Length; index++)
        {
            var question = questions[index];
            if (!groups.TryGetValue(question.Grade, out var gradeQuestions))
            {
                gradeQuestions = new List<IndexedQuestion>();
                groups.Add(question.Grade, gradeQuestions);
            }
            gradeQuestions.Add(new IndexedQuestion(Question: question, OriginalIndex: index));
        }
        foreach (var gradeQuestions in groups.Values)
        {
            for (var index = 0; index < gradeQuestions.Count; index++)
            {
                variants[index % variantCount].Add(gradeQuestions[index]);
            }
        }
        var result = new List<PrintExamVariant>(variantCount);
        for (var index = 0; index < variants.Length; index++)
        {
            var orderedQuestions = variants[index]
                .OrderBy(item => item.OriginalIndex)
                .Select(item => item.Question)
                .ToArray();
            result.Add(new PrintExamVariant(Index: index, Questions: orderedQuestions));
        }
        return result;
    }

    private readonly record struct IndexedQuestion(QuizQuestion Question, int OriginalIndex);
}

public sealed class PerQuestionSet : IVariantSplitter
{
    public IReadOnlyList<PrintExamVariant> Split(Quiz quiz)
    {
        var variants = new List<PrintExamVariant>(quiz.QuestionSets.Count);
        for (var index = 0; index < quiz.QuestionSets.Count; index++)
        {
            variants.Add(new PrintExamVariant(Index: index, Questions: quiz.QuestionSets[index].Questions));
        }
        return variants;
    }
}

public sealed record PrintExamContext(
    Quiz Quiz,
    PrintExamVariant Variant,
    Language Language,
    TimeSpan Duration,
    OptionalGradingScale GradingScale);

public sealed record PrintExamOptions
{
    /// <summary>
    /// Path to the DOCX template.
    /// Templates are trusted code: their embedded expressions are evaluated without a sandbox
    /// and can run arbitrary code as the current user, so never use a template from an untrusted source.
    /// </summary>
    public required string TemplatePath { get; init; }
    public required TimeSpan Duration { get; init; }
    public Language Language { get; init; } = Language.En;
    public OptionalGradingScale GradingScale { get; init; }
    public IVariantSplitter VariantSplitter { get; init; } = new SingleVariant();

    /// <summary>The time limit of the Node.js rendering of each variant; the default value means 10 minutes.</summary>
    public TimeSpan ProcessTimeout { get; init; }
}

public interface IPrintExamPipeline
{
    /// <summary>Renders the DOCX files only; the returned PDF paths are where a conversion would write.</summary>
    Task<IReadOnlyList<DocxPdfFile>> PrintAsync(
        Quiz quiz,
        string outputDirectory,
        CancellationToken cancellationToken = default);

    /// <summary>Renders the DOCX files and converts them to PDF with the given converter.</summary>
    Task<IReadOnlyList<DocxPdfFile>> PrintAsync(
        Quiz quiz,
        string outputDirectory,
        IDocxPdfConverter pdfConverter,
        CancellationToken cancellationToken = default);
}

public sealed class PrintExamPipelineBuilder
{
    private Func<PrintExamOptions, IPrintExamPipeline> _pipelineFactory = CreateDefaultPipeline;

    /// <summary>
    /// Path to the DOCX template. When null or whitespace, <see cref="Build"/> resolves the embedded sample template.
    /// </summary>
    public string? TemplatePath { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromHours(1);
    public Language Language { get; set; } = Language.En;
    public OptionalGradingScale GradingScale { get; set; }
    public IVariantSplitter VariantSplitter { get; set; } = new SingleVariant();

    /// <summary>The time limit of the Node.js rendering of each variant; the default value means 10 minutes.</summary>
    public TimeSpan ProcessTimeout { get; set; }

    public PrintExamPipelineBuilder UseModel<TModel>(Func<PrintExamContext, TModel> modelMapper)
    {
        _pipelineFactory = options => new PrintExamPipeline<TModel>(options, modelMapper);
        return this;
    }

    public IPrintExamPipeline Build()
    {
        var templatePath = string.IsNullOrWhiteSpace(TemplatePath)
            ? PrintTemplates.GetSampleTemplatePath()
            : TemplatePath;
        var options = new PrintExamOptions
        {
            TemplatePath = templatePath,
            Duration = Duration,
            Language = Language,
            GradingScale = GradingScale,
            VariantSplitter = VariantSplitter,
            ProcessTimeout = ProcessTimeout,
        };
        return _pipelineFactory(options);
    }

    private static IPrintExamPipeline CreateDefaultPipeline(PrintExamOptions options)
    {
        return new PrintExamPipeline<DefaultPrintExamModel>(options, DefaultPrintExamModelMapper.Map);
    }
}

public sealed class PrintExamPipeline<TModel>(PrintExamOptions options, Func<PrintExamContext, TModel> modelMapper)
    : IPrintExamPipeline
{
    internal PrintExamOptions Options => options;

    /// <summary>Renders the DOCX files only; the returned PDF paths are where a conversion would write.</summary>
    public Task<IReadOnlyList<DocxPdfFile>> PrintAsync(
        Quiz quiz,
        string outputDirectory,
        CancellationToken cancellationToken = default)
    {
        return PrintCoreAsync(
            quiz: quiz,
            outputDirectory: outputDirectory,
            pdfConverter: null,
            cancellationToken: cancellationToken);
    }

    /// <summary>Renders the DOCX files and converts them to PDF with the given converter.</summary>
    public Task<IReadOnlyList<DocxPdfFile>> PrintAsync(
        Quiz quiz,
        string outputDirectory,
        IDocxPdfConverter pdfConverter,
        CancellationToken cancellationToken = default)
    {
        return PrintCoreAsync(
            quiz: quiz,
            outputDirectory: outputDirectory,
            pdfConverter: pdfConverter,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Renders (and converts) everything in a private staging subdirectory of the output directory,
    /// and moves the results to their final names only after every step has succeeded,
    /// so a failed batch publishes nothing.
    /// </summary>
    private async Task<IReadOnlyList<DocxPdfFile>> PrintCoreAsync(
        Quiz quiz,
        string outputDirectory,
        IDocxPdfConverter? pdfConverter,
        CancellationToken cancellationToken)
    {
        Debug.Assert(options.Duration >= TimeSpan.Zero);
        Debug.Assert(quiz.Languages.Contains(options.Language));
        Directory.CreateDirectory(outputDirectory);
        var stagingDirectory = CreateStagingDirectory(outputDirectory);
        try
        {
            var staged = new List<DocxPdfFile>();
            var final = new List<DocxPdfFile>();
            var quizName = new QuizName(quiz.Name);
            foreach (var variant in options.VariantSplitter.Split(quiz))
            {
                var stem = $"{quizName}-{options.Language}-variant-{variant.Index + 1}";
                var context = new PrintExamContext(
                    Quiz: quiz,
                    Variant: variant,
                    Language: options.Language,
                    Duration: options.Duration,
                    GradingScale: options.GradingScale);
                var model = modelMapper(context);
                var docxFileName = $"{stem}.docx";
                var stagedDocxPath = Path.Combine(path1: stagingDirectory, path2: docxFileName);
                await DocxTemplateRenderer.RenderAsync(
                    templatePath: options.TemplatePath,
                    outputPath: stagedDocxPath,
                    model: model,
                    timeout: options.ProcessTimeout,
                    cancellationToken: cancellationToken);
                var stagedPdfPath = Path.ChangeExtension(path: stagedDocxPath, extension: ".pdf");
                staged.Add(new DocxPdfFile(InputPath: stagedDocxPath, OutputPath: stagedPdfPath));
                var finalDocxPath = Path.Combine(path1: outputDirectory, path2: docxFileName);
                var finalPdfPath = Path.ChangeExtension(path: finalDocxPath, extension: ".pdf");
                final.Add(new DocxPdfFile(InputPath: finalDocxPath, OutputPath: finalPdfPath));
            }
            if (pdfConverter is not null)
            {
                await pdfConverter.ConvertAsync(new DocxPdfBatch(Files: staged), cancellationToken);
            }
            for (var index = 0; index < staged.Count; index++)
            {
                MoveReplacing(source: staged[index].InputPath, destination: final[index].InputPath);
                if (pdfConverter is not null)
                {
                    MoveReplacing(source: staged[index].OutputPath, destination: final[index].OutputPath);
                }
            }
            return final;
        }
        finally
        {
            Directory.Delete(path: stagingDirectory, recursive: true);
        }
    }

    private static string CreateStagingDirectory(string outputDirectory)
    {
        var name = $".print-staging-{Guid.NewGuid():N}";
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

    private static void MoveReplacing(string source, string destination)
    {
        File.Move(sourceFileName: source, destFileName: destination, overwrite: true);
    }
}

public sealed record DefaultPrintExamModel(
    string QuizName,
    string Duration,
    IReadOnlyList<DefaultPrintQuestionModel> Questions);

public sealed record DefaultPrintQuestionModel(
    string Number,
    string Name,
    string Text,
    string Points,
    IReadOnlyList<string> Answers,
    bool IsEssay);

public static class DefaultPrintExamModelMapper
{
    public static DefaultPrintExamModel Map(PrintExamContext context)
    {
        var questions = context.Variant.Questions
            .Select((question, index) =>
            {
                var text = TextFor(question.QuestionText, context.Language);
                var answers = Array.Empty<string>();
                if (question is MultiChoice multi)
                {
                    answers = multi.Answers
                        .Select(answer => TextFor(answer.Text, context.Language))
                        .ToArray();
                }
                return new DefaultPrintQuestionModel(
                    Number: (index + 1).ToString(),
                    Name: question.Name,
                    Text: text,
                    Points: question.Grade.ToString(CultureInfo.InvariantCulture),
                    Answers: answers,
                    IsEssay: question is Essay);
            }
            )
            .ToArray();
        return new DefaultPrintExamModel(
            QuizName: context.Quiz.Name,
            Duration: context.Duration.ToString(),
            Questions: questions);
    }

    /// <summary>
    /// Picks the text to print, preferring the requested language over the default language,
    /// and rich text over code within the same language:
    /// exact-language rich text, else exact-language code,
    /// else default-language rich text, else default-language code.
    /// </summary>
    private static string TextFor(TextInDifferentFormats text, Language language)
    {
        var exactRichText = text.RichTextByLanguage.FindExact(language);
        if (exactRichText is not null)
        {
            return RunsPlaceholder(exactRichText);
        }
        var exactCode = text.CodeByLanguage.FindExact(language);
        if (exactCode is not null)
        {
            return RunsPlaceholder(Text(exactCode));
        }
        var defaultRichText = text.RichTextByLanguage.FindExact(default);
        if (defaultRichText is not null)
        {
            return RunsPlaceholder(defaultRichText);
        }
        var defaultCode = text.CodeByLanguage.FindExact(default);
        if (defaultCode is not null)
        {
            return RunsPlaceholder(Text(defaultCode));
        }
        return "";
    }

    private static string RunsPlaceholder(IRichTextNode richText)
    {
        var runs = new StringBuilder();
        richText.ToDocxRunsXml(runs, new());
        var escapedRuns = runs.ToString()
            .Replace(oldValue: "||", newValue: "|&#124;", comparisonType: StringComparison.Ordinal);
        return $"||{escapedRuns}||";
    }
}
