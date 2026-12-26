using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System.Collections.Frozen;
using Anton.Utilities.RichText;
using Anton.Utilities.RichText.Html;

namespace MoodleTestGen;

public readonly record struct WithLanguage<T>(Language Language, T Value);

public sealed class PerLanguage<T> where T : class
{
    private readonly Dictionary<Language, T> _values = new();
    private FrozenDictionary<Language, T>? _frozenValues;

    private IReadOnlyDictionary<Language, T> Values => _frozenValues is null ? _values : _frozenValues;
    public bool IsEmpty => Values.Count == 0;
    public int Count => Values.Count;

    /// <summary>Returns the value registered for exactly this language, without the default-language fallback.</summary>
    public T? FindExact(Language language)
    {
        if (Values.TryGetValue(language, out var value))
        {
            return value;
        }
        return null;
    }

    public T? Find(Language language)
    {
        if (Values.TryGetValue(language, out var value))
        {
            return value;
        }
        if (Values.TryGetValue(default, out value))
        {
            return value;
        }
        return null;
    }

    public void AddOrReplace(Language language, T value)
    {
        if (_frozenValues is not null)
        {
            throw new InvalidOperationException("Built quiz text cannot be changed.");
        }
        _values[language] = value;
    }

    internal PerLanguage<T> Snapshot()
    {
        var snapshot = new PerLanguage<T>();
        foreach (var (language, value) in _values)
        {
            snapshot._values.Add(language, value);
        }
        snapshot._frozenValues = snapshot._values.ToFrozenDictionary();
        return snapshot;
    }
}

public sealed class TextInDifferentFormats
{
    public PerLanguage<IRichTextNode> RichTextByLanguage { get; private set; } = new();
    public PerLanguage<string> CodeByLanguage { get; private set; } = new();

    public bool IsNull => RichTextByLanguage.IsEmpty && CodeByLanguage.IsEmpty;
    public TextInDifferentFormats Text(string value, Language language = default)
    {
        var node = new PlainText
        {
            Text = value
        };
        RichTextByLanguage.AddOrReplace(language, node);
        return this;
    }
    // Intentional fluent DSL overload pair: accepts either a prebuilt IRichTextNode or an interpolated rich text string.
#pragma warning disable CR1001
    public TextInDifferentFormats RichText(IRichTextNode value, Language language = default)
    {
        RichTextByLanguage.AddOrReplace(language, value);
        return this;
    }
    public TextInDifferentFormats RichText(RichTextInterpolatedStringHandler value, Language language = default)
    {
        return RichText(value: value.Build(), language: language);
    }
#pragma warning restore CR1001
    public TextInDifferentFormats Code(string value, Language language = default)
    {
        CodeByLanguage.AddOrReplace(language, value);
        return this;
    }

    internal TextInDifferentFormats Snapshot()
    {
        return new TextInDifferentFormats
        {
            RichTextByLanguage = RichTextByLanguage.Snapshot(),
            CodeByLanguage = CodeByLanguage.Snapshot()
        };
    }

    internal bool Has(Language language)
    {
        return RichTextByLanguage.Find(language) is not null || CodeByLanguage.Find(language) is not null;
    }

    internal string ToHtml(Language language, HtmlConverterOptions options)
    {
        var output = new StringBuilder();
        if (RichTextByLanguage.Find(language) is { } text)
        {
            output.Append("<div style=\"overflow-wrap:anywhere;word-break:break-word;\">");
            output.Append(text.ToHtmlString(options));
            output.Append("</div>");
        }
        if (CodeByLanguage.Find(language) is { } code)
        {
            var encodedCode = System.Net.WebUtility.HtmlEncode(code);
            output.Append("<pre>");
            output.Append(encodedCode);
            output.Append("</pre>");
        }
        return output.ToString();
    }
}

public readonly record struct QuestionId(string Value);

public readonly record struct OptionalQuestionId(QuestionId Value, bool HasValue)
{
    public static OptionalQuestionId Null => default;
    public static OptionalQuestionId Some(QuestionId value) => new(value, HasValue: true);
}

public abstract record QuizQuestion(string Name, decimal Grade, OptionalQuestionId IdNumber)
{
    public TextInDifferentFormats QuestionText { get; init; } = new();
    public TextInDifferentFormats GeneralFeedback { get; init; } = new();
}
public enum WrongAnswerPenaltyMode
{
    None,
    EqualSplit,
}

public enum NegativeFractionMode
{
    Absolute,
    Scaled,
}

public readonly record struct MultiChoiceScoring()
{
    private readonly bool _disableMoodleStandardRounding;

    public WrongAnswerPenaltyMode WrongAnswerPenalty { get; init; } = WrongAnswerPenaltyMode.None;
    public NegativeFractionMode NegativeFractions { get; init; } = NegativeFractionMode.Absolute;
    public bool RoundToMoodleStandardFractions
    {
        get => !_disableMoodleStandardRounding;
        init => _disableMoodleStandardRounding = !value;
    }

    public static MultiChoiceScoring Default => new();
    public static MultiChoiceScoring PenalizeWrong
    {
        get
        {
            return new()
            {
                WrongAnswerPenalty = WrongAnswerPenaltyMode.EqualSplit,
                NegativeFractions = NegativeFractionMode.Scaled,
                RoundToMoodleStandardFractions = true,
            };
        }
    }
}

internal enum AnswerFractionKind
{
    FlexWrong,
    FlexCorrect,
    Explicit,
}

internal readonly record struct AnswerFraction(AnswerFractionKind Kind, decimal Value)
{
    public static AnswerFraction FlexWrong => new(Kind: AnswerFractionKind.FlexWrong, Value: 0m);
    public static AnswerFraction FlexCorrect => new(Kind: AnswerFractionKind.FlexCorrect, Value: 0m);
    public static AnswerFraction Explicit(decimal value) => new(Kind: AnswerFractionKind.Explicit, Value: value);
}

internal readonly record struct QuizDefaults()
{
    public decimal Grade { get; init; } = 1m;
    public bool MultipleResponse { get; init; }
    public bool ShuffleAnswers { get; init; }
    public MultiChoiceScoring Scoring { get; init; } = MultiChoiceScoring.Default;

    public static QuizDefaults Default => new();
}

internal sealed record PendingAnswer(
    TextInDifferentFormats Text,
    AnswerFraction Fraction,
    TextInDifferentFormats Feedback);

public sealed record MultiChoiceAnswer(TextInDifferentFormats Text, decimal Fraction, TextInDifferentFormats Feedback);
public sealed record MultiChoice(string QuestionName, decimal QuestionGrade,
    IReadOnlyList<MultiChoiceAnswer> Answers, OptionalQuestionId OverrideIdNumber = default)
    : QuizQuestion(Name: QuestionName, Grade: QuestionGrade, IdNumber: OverrideIdNumber)
{
    public bool ShuffleAnswers { get; init; }
    public bool Single { get; init; }
    public required TextInDifferentFormats CorrectFeedback { get; init; }
    public required TextInDifferentFormats PartiallyCorrectFeedback { get; init; }
    public required TextInDifferentFormats IncorrectFeedback { get; init; }
    internal bool HasMixedPositiveFractions { get; init; }
    internal bool RequiresFullCreditPositiveSum { get; init; }
}
public sealed record Essay(string QuestionName, decimal QuestionGrade,
    OptionalQuestionId OverrideIdNumber = default)
    : QuizQuestion(Name: QuestionName, Grade: QuestionGrade, IdNumber: OverrideIdNumber);
public sealed record QuestionSet(string Name, IReadOnlyList<QuizQuestion> Questions);
public delegate FullCategoryPath CategoryPathSelector(BaseCategoryPath baseCategory, QuestionSet questionSet);
public static class CategoryPathSelectors
{
    public static FullCategoryPath Flat(BaseCategoryPath baseCategory, QuestionSet questionSet)
    {
        return baseCategory.ToFullPath();
    }
    public static FullCategoryPath SubcategoryPerSet(BaseCategoryPath baseCategory, QuestionSet questionSet)
        => baseCategory.ToFullPath().Append(questionSet.Name);
}

public sealed record MoodleXmlOptions
{
    public required BaseCategoryPath BaseCategory { get; init; }
    public CategoryPathSelector CategoryPathSelector { get; init; } = CategoryPathSelectors.Flat;
    public HtmlConverterOptions HtmlConverterOptions { get; init; }
    public TextInDifferentFormats CorrectFeedback { get; init; } = new TextInDifferentFormats().Text("Your answer is correct.");
    public TextInDifferentFormats PartiallyCorrectFeedback { get; init; } = new TextInDifferentFormats().Text("Your answer is partially correct.");
    public TextInDifferentFormats IncorrectFeedback { get; init; } = new TextInDifferentFormats().Text("Your answer is incorrect.");
    public TextInDifferentFormats CategoryInfo { get; init; } = new TextInDifferentFormats().Text("Shared questions for this quiz.");
}

public sealed record Quiz(string Name, IReadOnlyList<QuestionSet> QuestionSets,
    IReadOnlyList<Language> Languages, MoodleXmlOptions XmlOptions)
{
    public string ToMoodleXml(Language language)
    {
        if (!Languages.Contains(language))
        {
            throw new ArgumentException("The requested export language is not configured for this quiz.");
        }
        var root = new XElement(name: "quiz");
        foreach (var set in QuestionSets)
        {
            var path = XmlOptions.CategoryPathSelector(XmlOptions.BaseCategory, set);
            root.Add(Category(path, language));
            root.Add(set.Questions.Select(question => Question(question, language)));
        }
        var declaration = new XDeclaration(version: "1.0", encoding: "utf-8", standalone: null);
        var document = new XDocument(declaration: declaration, content: root);
        var xml = document.ToString(SaveOptions.None);
        var normalizedXml = xml.Replace("\r\n", "\n", StringComparison.Ordinal);
        return normalizedXml;
    }
    private XElement Category(FullCategoryPath path, Language language)
    {
        var root = new XElement(name: "question");
        root.Add(new XAttribute(name: "type", value: "category"));
        root.Add(Element(name: "idnumber", value: ""));
        var pathText = $"$course$/top/{path.Value}";
        var category = new XElement(name: "category");
        category.Add(MoodleXmlText.Element(pathText));
        root.Add(category);
        var info = XmlOptions.CategoryInfo.Formatted("info", language, XmlOptions.HtmlConverterOptions);
        root.Add(info);
        return root;
    }
    private XElement Question(QuizQuestion question, Language language)
    {
        var type = question is MultiChoice ? "multichoice" : "essay";
        var root = new XElement(name: "question");
        root.Add(new XAttribute(name: "type", value: type));
        var idNumber = question.IdNumber.HasValue
            ? question.IdNumber.Value.Value
            : DefaultIdNumber(question.Name);
        var nameText = MoodleXmlText.Element(question.Name);
        root.Add(new XElement(name: "name", content: nameText));
        root.Add(Element(name: "idnumber", value: idNumber));
        var questionText = question.QuestionText.Formatted("questiontext", language, XmlOptions.HtmlConverterOptions);
        var generalFeedback = question.GeneralFeedback.Formatted("generalfeedback", language, XmlOptions.HtmlConverterOptions);
        root.Add(questionText);
        root.Add(generalFeedback);
        root.Add(Element(name: "defaultgrade", value: question.Grade));
        var penalty = question is MultiChoice ? "0.3333333" : "0";
        root.Add(Element(name: "penalty", value: penalty));
        root.Add(Element(name: "hidden", value: 0));
        if (question is MultiChoice multi)
        {
            var singleText = multi.Single ? "true" : "false";
            root.Add(Element(name: "single", value: singleText));
            var shuffleAnswers = multi.ShuffleAnswers ? "true" : "false";
            root.Add(Element(name: "shuffleanswers", value: shuffleAnswers));
            root.Add(Element(name: "answernumbering", value: "abc"));
            root.Add(Element(name: "showstandardinstruction", value: 1));
            var correctFeedback = Feedback(
                name: "correctfeedback",
                text: multi.CorrectFeedback,
                fallback: XmlOptions.CorrectFeedback,
                language: language);
            var partialFeedback = Feedback(
                name: "partiallycorrectfeedback",
                text: multi.PartiallyCorrectFeedback,
                fallback: XmlOptions.PartiallyCorrectFeedback,
                language: language);
            var incorrectFeedback = Feedback(
                name: "incorrectfeedback",
                text: multi.IncorrectFeedback,
                fallback: XmlOptions.IncorrectFeedback,
                language: language);
            root.Add(correctFeedback);
            root.Add(partialFeedback);
            root.Add(incorrectFeedback);
            root.Add(new XElement(name: "shownumcorrect"));
            foreach (var answer in multi.Answers)
            {
                var answerElement = new XElement(name: "answer");
                answerElement.Add(new XAttribute(name: "fraction", value: answer.Fraction));
                answerElement.Add(new XAttribute(name: "format", value: "html"));
                var answerText = answer.Text.ToHtml(language, XmlOptions.HtmlConverterOptions);
                answerElement.Add(MoodleXmlText.Element(answerText));
                var answerFeedback = answer.Feedback.Formatted("feedback", language, XmlOptions.HtmlConverterOptions);
                answerElement.Add(answerFeedback);
                root.Add(answerElement);
            }
        }
        else
        {
            root.Add(Element(name: "responseformat", value: "monospaced"));
            root.Add(Element(name: "responserequired", value: 1));
            root.Add(Element(name: "responsefieldlines", value: 40));
            root.Add(Element(name: "minwordlimit", value: ""));
            root.Add(Element(name: "maxwordlimit", value: ""));
            root.Add(Element(name: "attachments", value: 0));
            root.Add(Element(name: "attachmentsrequired", value: 0));
            root.Add(Element(name: "maxbytes", value: 0));
            root.Add(Element(name: "filetypeslist", value: ""));
            root.Add(Formatted(name: "graderinfo", text: "", format: "html"));
            root.Add(Formatted(name: "responsetemplate", text: "", format: "html"));
        }
        return root;
    }
    private XElement Feedback(
        string name,
        TextInDifferentFormats text,
        TextInDifferentFormats fallback,
        Language language)
    {
        var selectedText = text.Has(language) ? text : fallback;
        return selectedText.Formatted(name, language, XmlOptions.HtmlConverterOptions);
    }
    private static XElement Formatted(string name, string text, string format)
    {
        var element = new XElement(name);
        element.Add(new XAttribute("format", format));
        element.Add(MoodleXmlText.Element(text));
        return element;
    }
    private static XElement Element(string name, object value)
    {
        var element = new XElement(name);
        element.Add(value);
        return element;
    }
    internal static string DefaultIdNumber(string name)
    {
        var data = Encoding.UTF8.GetBytes(name);
        var hash = SHA256.HashData(data);
        var hex = Convert.ToHexString(hash);
        var shortHex = hex[..16].ToLowerInvariant();
        return $"q-{shortHex}";
    }
}

internal static class MoodleXmlText
{
    /// <summary>
    /// Writes the text as CDATA, like Moodle's own exporter. Moodle's importer drops every
    /// whitespace-only chunk its parser reports, and escaped text is split into chunks at each
    /// entity, which loses the space in <c>&lt;/i&gt; и</c>.
    /// </summary>
    public static XElement Element(string text)
    {
        return new XElement(name: "text", content: new XCData(text));
    }
}

internal static class TextXmlExtensions
{
    public static XElement Formatted(this TextInDifferentFormats text, string element, Language language,
        HtmlConverterOptions options)
    {
        var formatted = new XElement(name: element);
        formatted.Add(new XAttribute(name: "format", value: "html"));
        var html = text.ToHtml(language, options);
        formatted.Add(MoodleXmlText.Element(html));
        return formatted;
    }
}

public sealed class QuizBuilder
{
    private readonly List<QuestionSetBuilder> _sets = new();
    private readonly HashSet<Language> _languages = new();
    private readonly MoodleXmlOptionsBuilder _options = new();
    private QuizDefaults _defaults = QuizDefaults.Default;
    public QuizBuilder Languages(params Language[] languages)
    {
        _languages.Clear();
        foreach (var language in languages)
        {
            _languages.Add(language);
        }
        return this;
    }
    public QuizBuilder XmlOptions(Action<MoodleXmlOptionsBuilder> configure)
    {
        configure(_options);
        return this;
    }
    public QuizBuilder DefaultGrade(decimal grade)
    {
        _defaults = _defaults with
        {
            Grade = grade,
        };
        return this;
    }
    public QuizBuilder DefaultMultipleResponse(bool enabled = true)
    {
        _defaults = _defaults with
        {
            MultipleResponse = enabled,
        };
        return this;
    }
    public QuizBuilder DefaultShuffleAnswers(bool enabled = true)
    {
        _defaults = _defaults with
        {
            ShuffleAnswers = enabled,
        };
        return this;
    }
    public QuizBuilder DefaultScoring(MultiChoiceScoring scoring)
    {
        _defaults = _defaults with
        {
            Scoring = scoring,
        };
        return this;
    }
    public QuizBuilder QuestionSet(string name, Action<QuestionSetBuilder> configure)
    {
        var set = new QuestionSetBuilder(name: name, defaults: _defaults);
        configure(set);
        _sets.Add(set);
        return this;
    }
    public QuizBuilder MultiChoice(Action<MultiChoiceBuilder> configure)
    {
        DefaultSet().MultiChoice(configure: configure, defaults: _defaults);
        return this;
    }
    public QuizBuilder Essay(Action<EssayBuilder> configure)
    {
        DefaultSet().Essay(configure: configure, defaults: _defaults);
        return this;
    }
    public Quiz Build(string name = "quiz")
    {
        var languagesToBuild = _languages.Count == 0 ? new HashSet<Language> { Language.En } : _languages;
        IReadOnlyList<QuestionSetBuilder> setBuilders = _sets.Count == 0
            ? new[] { new QuestionSetBuilder("Default") }
            : _sets;
        var sets = new List<QuestionSet>(setBuilders.Count);
        foreach (var setBuilder in setBuilders)
        {
            sets.Add(setBuilder.Build());
        }
        var questionCount = sets.Sum(set => set.Questions.Count);
        var currentIndex = 0;
        var renamedSets = new List<QuestionSet>(sets.Count);
        foreach (var set in sets)
        {
            var renamedQuestions = new List<QuizQuestion>(set.Questions.Count);
            foreach (var question in set.Questions)
            {
                var alphabetKey = AlphabetKey(index: currentIndex, totalCount: questionCount);
                currentIndex++;
                var questionName = $"{alphabetKey}_{question.Name}";
                var stableIdName = $"{set.Name}/{question.Name}";
                var snapshottedQuestion = SnapshotQuestion(question);
                var renamedQuestion = snapshottedQuestion with
                {
                    Name = questionName,
                    IdNumber = question.IdNumber.HasValue
                        ? question.IdNumber
                        : OptionalQuestionId.Some(new QuestionId(Quiz.DefaultIdNumber(stableIdName))),
                };
                renamedQuestions.Add(renamedQuestion);
            }
            var renamedSet = set with
            {
                Questions = renamedQuestions.ToArray(),
            };
            renamedSets.Add(renamedSet);
        }
        var allQuestions = renamedSets.SelectMany(set => set.Questions);
        var validationMessages = allQuestions.SelectMany(question => Validate(question, languagesToBuild));
        var errors = validationMessages.ToList();
        foreach (var group in allQuestions.GroupBy(question => question.IdNumber.Value.Value, StringComparer.Ordinal))
        {
            if (group.Count() > 1)
            {
                errors.Add($"Question id '{group.Key}' is used more than once in the quiz.");
            }
        }
        if (errors.Count != 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }
        var languages = languagesToBuild
            .OrderBy(language => language.ToString())
            .ToArray();
        var xmlOptions = _options.Build();
        return new Quiz(name, renamedSets, languages, xmlOptions);
    }
    private QuestionSetBuilder DefaultSet()
    {
        var set = _sets.FirstOrDefault(x => x.Name == "Default");
        if (set is null)
        {
            set = new QuestionSetBuilder("Default");
            _sets.Insert(0, set);
        }
        return set;
    }

    private static QuizQuestion SnapshotQuestion(QuizQuestion question)
    {
        var snapshot = question with
        {
            QuestionText = question.QuestionText.Snapshot(),
            GeneralFeedback = question.GeneralFeedback.Snapshot(),
        };
        if (snapshot is MultiChoice multi)
        {
            return multi with
            {
                Answers = multi.Answers
                    .Select(answer => answer with
                    {
                        Text = answer.Text.Snapshot(),
                        Feedback = answer.Feedback.Snapshot(),
                    })
                    .ToArray(),
                CorrectFeedback = multi.CorrectFeedback.Snapshot(),
                PartiallyCorrectFeedback = multi.PartiallyCorrectFeedback.Snapshot(),
                IncorrectFeedback = multi.IncorrectFeedback.Snapshot(),
            };
        }
        return snapshot;
    }
    private static IEnumerable<string> Validate(QuizQuestion question, IEnumerable<Language> languages)
    {
        if (question is MultiChoice multiChoice)
        {
            if (multiChoice.HasMixedPositiveFractions)
            {
                yield return $"Multi-choice question '{question.Name}' cannot mix Correct() with explicit positive Fraction() values.";
            }
            else if (multiChoice.RequiresFullCreditPositiveSum && multiChoice.Answers.Any(answer => answer.Fraction > 0m))
            {
                var positiveSum = multiChoice.Answers
                    .Where(answer => answer.Fraction > 0m)
                    .Sum(answer => answer.Fraction);
                if (Math.Abs(positiveSum - 100m) > 0.001m)
                {
                    yield return $"Multi-choice question '{question.Name}' positive answer fractions sum to {positiveSum} instead of 100 after Moodle standard rounding. Disable RoundToMoodleStandardFractions or use a supported answer distribution.";
                }
            }
        }
        foreach (var language in languages)
        {
            if (!question.QuestionText.Has(language))
            {
                yield return $"Question '{question.Name}' has no text for {language}.";
            }
            if (question is MultiChoice mc)
            {
                if (mc.Answers.Count == 0)
                {
                    yield return $"Multi-choice question '{question.Name}' has no answers.";
                }
                if (!mc.Answers.Any(answer => answer.Fraction > 0))
                {
                    yield return $"Multi-choice question '{question.Name}' has no positive-fraction answer.";
                }
                for (var index = 0; index < mc.Answers.Count; index++)
                {
                    if (!mc.Answers[index].Text.Has(language))
                    {
                        yield return $"Question '{question.Name}' answer {index} has no text for {language}.";
                    }
                }
            }
        }
    }

    private static string AlphabetKey(int index, int totalCount)
    {
        var length = 1;
        var capacity = 26;
        while (capacity < totalCount)
        {
            length++;
            capacity *= 26;
        }
        Span<char> buffer = stackalloc char[length];
        for (var position = length - 1; position >= 0; position--)
        {
            var code = 'a' + index % 26;
            buffer[position] = (char) code;
            index /= 26;
        }
        return new string(buffer);
    }
}

public sealed class MoodleXmlOptionsBuilder
{
    public BaseCategoryPath BaseCategory { get; set; } = new("Quiz");
    public CategoryPathSelector CategoryPathSelector { get; set; } = CategoryPathSelectors.Flat;
    public HtmlConverterOptions HtmlConverterOptions { get; set; }
    public TextInDifferentFormats CorrectFeedback { get; } = new TextInDifferentFormats().Text("Your answer is correct.");
    public TextInDifferentFormats PartiallyCorrectFeedback { get; } = new TextInDifferentFormats().Text("Your answer is partially correct.");
    public TextInDifferentFormats IncorrectFeedback { get; } = new TextInDifferentFormats().Text("Your answer is incorrect.");
    public TextInDifferentFormats CategoryInfo { get; } = new TextInDifferentFormats().Text("Shared questions for this quiz.");
    internal MoodleXmlOptions Build()
    {
        return new MoodleXmlOptions
        {
            BaseCategory = BaseCategory,
            CategoryPathSelector = CategoryPathSelector,
            HtmlConverterOptions = HtmlConverterOptions,
            CorrectFeedback = CorrectFeedback.Snapshot(),
            PartiallyCorrectFeedback = PartiallyCorrectFeedback.Snapshot(),
            IncorrectFeedback = IncorrectFeedback.Snapshot(),
            CategoryInfo = CategoryInfo.Snapshot()
        };
    }
}

public sealed class QuestionSetBuilder
{
    private readonly List<QuizQuestion> _questions = new();
    private readonly QuizDefaults _defaults;

    public QuestionSetBuilder(string name) : this(name: name, defaults: QuizDefaults.Default)
    {
    }

    internal QuestionSetBuilder(string name, QuizDefaults defaults)
    {
        Name = name;
        _defaults = defaults;
    }

    public string Name { get; }
    public QuestionSetBuilder MultiChoice(Action<MultiChoiceBuilder> configure)
    {
        return MultiChoice(configure: configure, defaults: _defaults);
    }
    internal QuestionSetBuilder MultiChoice(Action<MultiChoiceBuilder> configure, QuizDefaults defaults)
    {
        var builder = new MultiChoiceBuilder(defaults);
        configure(builder);
        _questions.Add(builder.Build());
        return this;
    }
    public QuestionSetBuilder Essay(Action<EssayBuilder> configure)
    {
        return Essay(configure: configure, defaults: _defaults);
    }
    internal QuestionSetBuilder Essay(Action<EssayBuilder> configure, QuizDefaults defaults)
    {
        var builder = new EssayBuilder(defaults);
        configure(builder);
        _questions.Add(builder.Build());
        return this;
    }
    internal QuestionSet Build()
    {
        return new QuestionSet(Name, _questions.ToArray());
    }
}

public sealed class MultiChoiceBuilder
{
    private static readonly decimal[] MoodleStandardFractions =
    [
        100m,
        90m,
        83.3333333m,
        80m,
        75m,
        70m,
        66.6666667m,
        60m,
        50m,
        40m,
        33.3333333m,
        30m,
        25m,
        20m,
        16.6666667m,
        14.2857143m,
        12.5m,
        11.1111111m,
        10m,
        5m,
    ];

    private string _name = "question";
    private decimal _grade;
    private OptionalQuestionId _idNumber;
    private readonly List<PendingAnswer> _answers = new();
    private bool _multipleResponse;
    private MultiChoiceScoring _scoring;
    private readonly TextInDifferentFormats _text = new();
    private readonly TextInDifferentFormats _correct = new();
    private readonly TextInDifferentFormats _partial = new();
    private readonly TextInDifferentFormats _incorrect = new();

    public MultiChoiceBuilder() : this(QuizDefaults.Default)
    {
    }

    internal MultiChoiceBuilder(QuizDefaults defaults)
    {
        _grade = defaults.Grade;
        _multipleResponse = defaults.MultipleResponse;
        ShuffleAnswers = defaults.ShuffleAnswers;
        _scoring = defaults.Scoring;
    }

    public bool ShuffleAnswers { get; set; }
    public MultiChoiceBuilder Name(string value)
    {
        _name = value;
        return this;
    }
    public MultiChoiceBuilder Grade(decimal value)
    {
        _grade = value;
        return this;
    }
    public MultiChoiceBuilder IdNumber(string value)
    {
        _idNumber = OptionalQuestionId.Some(new QuestionId(value));
        return this;
    }
    public MultiChoiceBuilder MultipleResponse(bool enabled = true)
    {
        _multipleResponse = enabled;
        return this;
    }
    public MultiChoiceBuilder Scoring(MultiChoiceScoring scoring)
    {
        _scoring = scoring;
        return this;
    }
    public MultiChoiceBuilder Question(Action<TextInDifferentFormats> configure)
    {
        configure(_text);
        return this;
    }
    public MultiChoiceBuilder Feedback(Action<TextInDifferentFormats> correct, Action<TextInDifferentFormats> partial,
        Action<TextInDifferentFormats> incorrect)
    {
        correct(_correct);
        partial(_partial);
        incorrect(_incorrect);
        return this;
    }
    public MultiChoiceBuilder Answer(Action<AnswerBuilder> configure)
    {
        var builder = new AnswerBuilder();
        configure(builder);
        _answers.Add(builder.Build());
        return this;
    }
    internal MultiChoice Build()
    {
        var hasFlexCorrect = false;
        var hasExplicitPositive = false;
        var positiveCount = 0;
        var positiveWeightTotal = 0m;
        var flexWrongCount = 0;
        foreach (var pending in _answers)
        {
            switch (pending.Fraction.Kind)
            {
                case AnswerFractionKind.FlexCorrect:
                {
                    hasFlexCorrect = true;
                    positiveCount++;
                    positiveWeightTotal += 1m;
                    break;
                }
                case AnswerFractionKind.FlexWrong:
                {
                    flexWrongCount++;
                    break;
                }
                case AnswerFractionKind.Explicit:
                {
                    if (pending.Fraction.Value > 0m)
                    {
                        hasExplicitPositive = true;
                        positiveCount++;
                        positiveWeightTotal += pending.Fraction.Value;
                    }
                    break;
                }
                default:
                {
                    Debug.Fail($"Unexpected answer fraction kind: {pending.Fraction.Kind}");
                    break;
                }
            }
        }
        var hasMixedPositiveFractions = hasFlexCorrect && hasExplicitPositive;
        var single = !_multipleResponse && positiveCount == 1;
        var requiresFullCreditPositiveSum = hasFlexCorrect
            || !single
            || _scoring.NegativeFractions == NegativeFractionMode.Scaled;
        var resolvedAnswers = new MultiChoiceAnswer[_answers.Count];
        for (var index = 0; index < _answers.Count; index++)
        {
            var pending = _answers[index];
            var resolvedFraction = ResolveFraction(
                fraction: pending.Fraction,
                scoring: _scoring,
                single: single,
                positiveCount: positiveCount,
                positiveWeightTotal: positiveWeightTotal,
                flexWrongCount: flexWrongCount);
            resolvedAnswers[index] = new MultiChoiceAnswer(
                Text: pending.Text,
                Fraction: resolvedFraction,
                Feedback: pending.Feedback);
        }
        return new MultiChoice(
            QuestionName: _name,
            QuestionGrade: _grade,
            Answers: resolvedAnswers,
            OverrideIdNumber: _idNumber)
        {
            QuestionText = _text,
            ShuffleAnswers = ShuffleAnswers,
            Single = single,
            CorrectFeedback = _correct,
            PartiallyCorrectFeedback = _partial,
            IncorrectFeedback = _incorrect,
            HasMixedPositiveFractions = hasMixedPositiveFractions,
            RequiresFullCreditPositiveSum = requiresFullCreditPositiveSum,
        };
    }

    private static decimal ResolveFraction(
        AnswerFraction fraction,
        MultiChoiceScoring scoring,
        bool single,
        int positiveCount,
        decimal positiveWeightTotal,
        int flexWrongCount)
    {
        decimal MaybeRound(decimal value)
        {
            if (scoring.RoundToMoodleStandardFractions)
            {
                return RoundToMoodleStandard(value);
            }
            return value;
        }

        switch (fraction.Kind)
        {
            case AnswerFractionKind.FlexCorrect:
            {
                Debug.Assert(positiveCount > 0, "FlexCorrect requires at least one positive answer.");
                if (single)
                {
                    return 100m;
                }
                return MaybeRound(100m / positiveCount);
            }
            case AnswerFractionKind.FlexWrong:
            {
                if (scoring.WrongAnswerPenalty == WrongAnswerPenaltyMode.EqualSplit)
                {
                    Debug.Assert(flexWrongCount > 0, "FlexWrong requires at least one wrong answer.");
                    return Math.Max(-100m, MaybeRound(-100m / flexWrongCount));
                }
                return 0m;
            }
            case AnswerFractionKind.Explicit:
            {
                var value = fraction.Value;
                if (value > 0m)
                {
                    if (!single || scoring.NegativeFractions == NegativeFractionMode.Scaled)
                    {
                        Debug.Assert(positiveWeightTotal > 0m, "Positive explicit fraction requires positive weight total.");
                        return MaybeRound(value * 100m / positiveWeightTotal);
                    }
                    return MaybeRound(value);
                }
                if (value < 0m)
                {
                    if (scoring.NegativeFractions == NegativeFractionMode.Scaled)
                    {
                        if (positiveWeightTotal == 0m)
                        {
                            return 0m;
                        }
                        return Math.Max(-100m, MaybeRound(value * 100m / positiveWeightTotal));
                    }
                    return Math.Max(-100m, MaybeRound(value));
                }
                return 0m;
            }
            default:
            {
                Debug.Fail($"Unexpected answer fraction kind: {fraction.Kind}");
                return 0m;
            }
        }
    }

    private static decimal RoundToMoodleStandard(decimal value)
    {
        if (value == 0m)
        {
            return 0m;
        }
        var magnitude = Math.Abs(value);
        var closest = MoodleStandardFractions[0];
        var smallestDistance = Math.Abs(magnitude - closest);
        for (var index = 1; index < MoodleStandardFractions.Length; index++)
        {
            var candidate = MoodleStandardFractions[index];
            var distance = Math.Abs(magnitude - candidate);
            if (distance < smallestDistance)
            {
                smallestDistance = distance;
                closest = candidate;
            }
        }
        if (value < 0m)
        {
            return -closest;
        }
        return closest;
    }
}

public sealed class AnswerBuilder
{
    private readonly TextInDifferentFormats _text = new();
    private readonly TextInDifferentFormats _feedback = new();
    private AnswerFraction _fraction = AnswerFraction.FlexWrong;
    public AnswerBuilder Text(string value, Language language = default)
    {
        _text.Text(value, language);
        return this;
    }
    // Intentional fluent DSL overloads accepting alternative rich text/feedback representations with an optional language.
#pragma warning disable CR1001
    public AnswerBuilder RichText(IRichTextNode value, Language language = default)
    {
        _text.RichText(value, language);
        return this;
    }
    public AnswerBuilder RichText(RichTextInterpolatedStringHandler value, Language language = default)
    {
        _text.RichText(value.Build(), language);
        return this;
    }
#pragma warning restore CR1001
    public AnswerBuilder Code(string value, Language language = default)
    {
        _text.Code(value, language);
        return this;
    }
    public AnswerBuilder Content(Action<TextInDifferentFormats> configure)
    {
        configure(_text);
        return this;
    }
    public AnswerBuilder Correct()
    {
        _fraction = AnswerFraction.FlexCorrect;
        return this;
    }
    public AnswerBuilder Wrong()
    {
        _fraction = AnswerFraction.FlexWrong;
        return this;
    }
    public AnswerBuilder Fraction(decimal value)
    {
        _fraction = AnswerFraction.Explicit(value);
        return this;
    }
    // Intentional fluent DSL overloads accepting plain text, prebuilt rich text, or interpolated rich text with an optional language.
#pragma warning disable CR1001
    public AnswerBuilder Feedback(string value, Language language = default)
    {
        _feedback.Text(value, language);
        return this;
    }
    public AnswerBuilder Feedback(IRichTextNode value, Language language = default)
    {
        _feedback.RichText(value, language);
        return this;
    }
    public AnswerBuilder Feedback(RichTextInterpolatedStringHandler value, Language language = default)
    {
        _feedback.RichText(value.Build(), language);
        return this;
    }
#pragma warning restore CR1001
    public AnswerBuilder Feedback(Action<TextInDifferentFormats> configure)
    {
        configure(_feedback);
        return this;
    }
    internal PendingAnswer Build()
    {
        return new PendingAnswer(Text: _text, Fraction: _fraction, Feedback: _feedback);
    }
}

public sealed class EssayBuilder
{
    private string _name = "question";
    private decimal _grade;
    private OptionalQuestionId _idNumber;
    private readonly TextInDifferentFormats _text = new();

    public EssayBuilder() : this(QuizDefaults.Default)
    {
    }

    internal EssayBuilder(QuizDefaults defaults)
    {
        _grade = defaults.Grade;
    }

    public EssayBuilder Name(string value)
    {
        _name = value;
        return this;
    }
    public EssayBuilder Grade(decimal value)
    {
        _grade = value;
        return this;
    }
    public EssayBuilder IdNumber(string value)
    {
        _idNumber = OptionalQuestionId.Some(new QuestionId(value));
        return this;
    }
    public EssayBuilder Question(Action<TextInDifferentFormats> configure)
    {
        configure(_text);
        return this;
    }
    internal Essay Build()
    {
        return new Essay(QuestionName: _name, QuestionGrade: _grade, OverrideIdNumber: _idNumber)
        {
            QuestionText = _text
        };
    }
}
