using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Anton.Utilities.RichText;
using Anton.Utilities.RichText.Html;

namespace MoodleTestGen;

public readonly record struct WithLanguage<T>(Language Language, T Value);

public sealed class PerLanguage<T> where T : class
{
    private readonly Dictionary<Language, T> _values = new();

    public bool IsEmpty => _values.Count == 0;
    public int Count => _values.Count;

    public T? Find(Language language)
    {
        if (_values.TryGetValue(language, out var value))
        {
            return value;
        }
        if (_values.TryGetValue(default, out value))
        {
            return value;
        }
        return null;
    }

    public void AddOrReplace(Language language, T value)
    {
        _values[language] = value;
    }
}

public sealed class TextInDifferentFormats
{
    public PerLanguage<IRichTextNode> RichTextByLanguage { get; } = new();
    public PerLanguage<string> CodeByLanguage { get; } = new();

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

public abstract record QuizQuestion(string Name, decimal Grade, string? IdNumber)
{
    public TextInDifferentFormats QuestionText { get; init; } = new();
    public TextInDifferentFormats GeneralFeedback { get; init; } = new();
}
public sealed record MultiChoiceAnswer(TextInDifferentFormats Text, decimal Fraction, TextInDifferentFormats Feedback);
public sealed record MultiChoice(string QuestionName, decimal QuestionGrade,
    IReadOnlyList<MultiChoiceAnswer> Answers, string? OverrideIdNumber = null)
    : QuizQuestion(Name: QuestionName, Grade: QuestionGrade, IdNumber: OverrideIdNumber)
{
    public bool ShuffleAnswers { get; init; }
    public bool Single { get; init; }
    public required TextInDifferentFormats CorrectFeedback { get; init; }
    public required TextInDifferentFormats PartiallyCorrectFeedback { get; init; }
    public required TextInDifferentFormats IncorrectFeedback { get; init; }
}
public sealed record Essay(string QuestionName, decimal QuestionGrade, string? OverrideIdNumber = null)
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
        var root = new XElement("quiz");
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
        var root = new XElement("question");
        root.Add(new XAttribute("type", "category"));
        root.Add(Element("idnumber", ""));
        var pathText = $"$course$/top/{path.Value}";
        var category = new XElement("category");
        category.Add(Element("text", pathText));
        root.Add(category);
        var info = XmlOptions.CategoryInfo.Formatted("info", language, XmlOptions.HtmlConverterOptions);
        root.Add(info);
        return root;
    }
    private XElement Question(QuizQuestion question, Language language)
    {
        var type = question is MultiChoice ? "multichoice" : "essay";
        var root = new XElement("question");
        root.Add(new XAttribute("type", type));
        var idNumber = question.IdNumber ?? DefaultIdNumber(question.Name);
        var nameText = Element("text", question.Name);
        root.Add(new XElement("name", nameText));
        root.Add(Element("idnumber", idNumber));
        var questionText = question.QuestionText.Formatted("questiontext", language, XmlOptions.HtmlConverterOptions);
        var generalFeedback = question.GeneralFeedback.Formatted("generalfeedback", language, XmlOptions.HtmlConverterOptions);
        root.Add(questionText);
        root.Add(generalFeedback);
        root.Add(Element("defaultgrade", question.Grade));
        var penalty = question is MultiChoice ? "0.3333333" : "0";
        root.Add(Element("penalty", penalty));
        root.Add(Element("hidden", 0));
        if (question is MultiChoice multi)
        {
            var singleText = multi.Single ? "true" : "false";
            root.Add(Element("single", singleText));
            var shuffleAnswers = multi.ShuffleAnswers ? "true" : "false";
            root.Add(Element("shuffleanswers", shuffleAnswers));
            root.Add(Element("answernumbering", "abc"));
            root.Add(Element("showstandardinstruction", 1));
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
            root.Add(new XElement("shownumcorrect"));
            var positiveTotal = multi.Answers
                .Where(answer => answer.Fraction > 0)
                .Sum(answer => answer.Fraction);
            foreach (var answer in multi.Answers)
            {
                var answerElement = new XElement("answer");
                var fraction = !multi.Single && answer.Fraction > 0
                    ? answer.Fraction * 100m / positiveTotal
                    : answer.Fraction;
                answerElement.Add(new XAttribute("fraction", fraction));
                answerElement.Add(new XAttribute("format", "html"));
                var answerText = answer.Text.ToHtml(language, XmlOptions.HtmlConverterOptions);
                answerElement.Add(Element("text", answerText));
                var answerFeedback = answer.Feedback.Formatted("feedback", language, XmlOptions.HtmlConverterOptions);
                answerElement.Add(answerFeedback);
                root.Add(answerElement);
            }
        }
        else
        {
            root.Add(Element("responseformat", "monospaced"));
            root.Add(Element("responserequired", 1));
            root.Add(Element("responsefieldlines", 40));
            root.Add(Element("minwordlimit", ""));
            root.Add(Element("maxwordlimit", ""));
            root.Add(Element("attachments", 0));
            root.Add(Element("attachmentsrequired", 0));
            root.Add(Element("maxbytes", 0));
            root.Add(Element("filetypeslist", ""));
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
        element.Add(Element("text", text));
        return element;
    }
    private static XElement Element(string name, object value)
    {
        var element = new XElement(name);
        element.Add(value);
        return element;
    }
    private static string DefaultIdNumber(string name)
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
        var formatted = new XElement(element);
        formatted.Add(new XAttribute("format", "html"));
        var html = text.ToHtml(language, options);
        formatted.Add(new XElement("text", html));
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
        if (_languages.Count == 0)
        {
            _languages.UnionWith([Language.En]);
        }
        if (_sets.Count == 0)
        {
            _sets.Add(new QuestionSetBuilder("Default"));
        }
        var sets = new List<QuestionSet>(_sets.Count);
        foreach (var setBuilder in _sets)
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
                var renamedQuestion = question with
                {
                    Name = questionName,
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
        var validationMessages = allQuestions.SelectMany(question => Validate(question, _languages));
        var errors = validationMessages.ToArray();
        if (errors.Length != 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }
        var languages = _languages.OrderBy(language => language.ToString()).ToArray();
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
            CorrectFeedback = CorrectFeedback,
            PartiallyCorrectFeedback = PartiallyCorrectFeedback,
            IncorrectFeedback = IncorrectFeedback,
            CategoryInfo = CategoryInfo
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
    private string? _idNumber;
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
        _idNumber = value;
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
    private string? _idNumber;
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
        _idNumber = value;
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
