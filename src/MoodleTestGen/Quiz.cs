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
    public TextInDifferentFormats RichText(IRichTextNode value, Language language = default)
    {
        RichTextByLanguage.AddOrReplace(language, value);
        return this;
    }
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
        category.Add(Element(name: "text", value: pathText));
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
        var nameText = Element(name: "text", value: question.Name);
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
            var positiveTotal = multi.Answers
                .Where(answer => answer.Fraction > 0)
                .Sum(answer => answer.Fraction);
            foreach (var answer in multi.Answers)
            {
                var answerElement = new XElement(name: "answer");
                var fraction = !multi.Single && answer.Fraction > 0
                    ? answer.Fraction * 100m / positiveTotal
                    : answer.Fraction;
                answerElement.Add(new XAttribute(name: "fraction", value: fraction));
                answerElement.Add(new XAttribute(name: "format", value: "html"));
                var answerText = answer.Text.ToHtml(language, XmlOptions.HtmlConverterOptions);
                answerElement.Add(Element(name: "text", value: answerText));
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
        element.Add(Element(name: "text", value: text));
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

internal static class TextXmlExtensions
{
    public static XElement Formatted(this TextInDifferentFormats text, string element, Language language,
        HtmlConverterOptions options)
    {
        var formatted = new XElement(name: element);
        formatted.Add(new XAttribute(name: "format", value: "html"));
        var html = text.ToHtml(language, options);
        formatted.Add(new XElement(name: "text", content: html));
        return formatted;
    }
}

public sealed class QuizBuilder
{
    private readonly List<QuestionSetBuilder> _sets = new();
    private readonly HashSet<Language> _languages = new();
    private readonly MoodleXmlOptionsBuilder _options = new();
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
    public QuizBuilder QuestionSet(string name, Action<QuestionSetBuilder> configure)
    {
        var set = new QuestionSetBuilder(name);
        configure(set);
        _sets.Add(set);
        return this;
    }
    public QuizBuilder MultiChoice(Action<MultiChoiceBuilder> configure)
    {
        DefaultSet().MultiChoice(configure);
        return this;
    }
    public QuizBuilder Essay(Action<EssayBuilder> configure)
    {
        DefaultSet().Essay(configure);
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

public sealed class QuestionSetBuilder(string name)
{
    private readonly List<QuizQuestion> _questions = new();
    public string Name { get; } = name;
    public QuestionSetBuilder MultiChoice(Action<MultiChoiceBuilder> configure)
    {
        var builder = new MultiChoiceBuilder();
        configure(builder);
        _questions.Add(builder.Build());
        return this;
    }
    public QuestionSetBuilder Essay(Action<EssayBuilder> configure)
    {
        var builder = new EssayBuilder();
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
    private string _name = "question";
    private decimal _grade = 1;
    private OptionalQuestionId _idNumber;
    private readonly List<MultiChoiceAnswer> _answers = new();
    private bool _multipleResponse;
    private readonly TextInDifferentFormats _text = new();
    private readonly TextInDifferentFormats _correct = new();
    private readonly TextInDifferentFormats _partial = new();
    private readonly TextInDifferentFormats _incorrect = new();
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
        return new MultiChoice(
            QuestionName: _name,
            QuestionGrade: _grade,
            Answers: _answers.ToArray(),
            OverrideIdNumber: _idNumber)
        {
            QuestionText = _text,
            ShuffleAnswers = ShuffleAnswers,
            Single = !_multipleResponse && _answers.Count(answer => answer.Fraction > 0) == 1,
            CorrectFeedback = _correct,
            PartiallyCorrectFeedback = _partial,
            IncorrectFeedback = _incorrect
        };
    }
}

public sealed class AnswerBuilder
{
    private readonly TextInDifferentFormats _text = new();
    private readonly TextInDifferentFormats _feedback = new();
    private decimal _fraction;
    public AnswerBuilder Text(string value, Language language = default)
    {
        _text.Text(value, language);
        return this;
    }
    public AnswerBuilder RichText(IRichTextNode value, Language language = default)
    {
        _text.RichText(value, language);
        return this;
    }
    public AnswerBuilder Correct()
    {
        _fraction = 100;
        return this;
    }
    public AnswerBuilder Wrong()
    {
        _fraction = 0;
        return this;
    }
    public AnswerBuilder Fraction(decimal value)
    {
        _fraction = value;
        return this;
    }
    public AnswerBuilder Feedback(string value, Language language = default)
    {
        _feedback.Text(value, language);
        return this;
    }
    internal MultiChoiceAnswer Build()
    {
        return new MultiChoiceAnswer(Text: _text, Fraction: _fraction, Feedback: _feedback);
    }
}

public sealed class EssayBuilder
{
    private string _name = "question";
    private decimal _grade = 1;
    private OptionalQuestionId _idNumber;
    private readonly TextInDifferentFormats _text = new();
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
