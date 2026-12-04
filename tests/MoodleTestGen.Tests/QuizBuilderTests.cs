using System.Xml.Linq;
using MoodleTestGen;
using static Anton.Utilities.RichText.RichTextFactory;

namespace MoodleTestGen.Tests;

public sealed class QuizBuilderTests
{
    [Fact]
    public void BuildThrowsCollectedMissingTextErrors()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.Essay(question => question.Name("missing"));
        var error = Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Contains(expectedSubstring: "missing", actualString: error.Message);
        Assert.Contains(expectedSubstring: "en", actualString: error.Message);
    }

    [Fact]
    public void OptionalAnswerFeedbackMayBeMissing()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.MultiChoice(question =>
        {
            question.Name("sum");
            question.Question(text => text.Text("What is 1 + 1?"));
            question.Answer(answer =>
            {
                answer.Text("2");
                answer.Correct();
            });
            question.Answer(answer =>
            {
                answer.Text("3");
                answer.Wrong();
            });
        });
        var quiz = builder.Build();
        var questionSets = quiz.QuestionSets;
        var questions = questionSets.SelectMany(set => set.Questions).ToArray();
        Assert.Single(questions);
    }

    [Fact]
    public void TextNullStateTracksContent()
    {
        var text = new TextInDifferentFormats();
        Assert.True(text.IsNull);
        text.Text("question", Language.En);
        Assert.False(text.IsNull);
    }

    [Fact]
    public void ConfiguredLanguagesAreUsedForValidationAndExport()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.Ro);
        builder.Essay(question =>
        {
            question.Name("prompt");
            question.Question(text => text.Text("Enunț neutru.", Language.Ro));
        });
        var quiz = builder.Build();
        Assert.Equal(expected: new[] { Language.Ro }, actual: quiz.Languages);
        var xml = quiz.ToMoodleXml(Language.Ro);
        Assert.Contains(expectedSubstring: "Enunț neutru.", actualString: xml);
    }

    [Fact]
    public void ExportRejectsUnconfiguredLanguage()
    {
        var quiz = SingleEssayQuiz("configured");
        var error = Assert.Throws<ArgumentException>(() => quiz.ToMoodleXml(Language.Ro));
        Assert.Contains(expectedSubstring: "not configured", actualString: error.Message);
    }

    [Fact]
    public void AlphabetNamesExcludeCategoryEntries()
    {
        var quiz = TwoLanguageQuiz();
        var xml = XDocument.Parse(quiz.ToMoodleXml(Language.En));
        var questionElements = xml.Root!.Elements("question");
        var nonCategoryElements = questionElements
            .Where(element => (string?) element.Attribute("type") != "category");
        var names = nonCategoryElements
            .Select(element => element.Element("name")!.Element("text")!.Value)
            .ToArray();
        Assert.Equal(expected: new[] { "a_addition", "b_explanation" }, actual: names);
    }

    [Fact]
    public void MultiChoiceUsesSingleModeForOneCorrectAnswerAndMultipleModeWhenRequested()
    {
        Quiz CreateQuiz(bool multipleResponse)
        {
            var builder = new QuizBuilder();
            builder.Languages(Language.En);
            builder.MultiChoice(question =>
            {
                question.Name("choice").MultipleResponse(multipleResponse);
                question.Question(text => text.Text("Pick the correct answers."));
                question.Answer(answer => answer.Text("A").Correct());
                question.Answer(answer =>
                {
                    answer.Text("B");
                    if (multipleResponse)
                    {
                        answer.Correct();
                    }
                    else
                    {
                        answer.Wrong();
                    }
                });
                question.Answer(answer => answer.Text("C").Fraction(-50));
            });
            return builder.Build();
        }

        var single = XDocument.Parse(CreateQuiz(false).ToMoodleXml(Language.En));
        var multiple = XDocument.Parse(CreateQuiz(true).ToMoodleXml(Language.En));
        var singleQuestion = single.Root!.Elements("question")
            .Single(x => (string?) x.Attribute("type") == "multichoice");
        var multipleQuestion = multiple.Root!.Elements("question")
            .Single(x => (string?) x.Attribute("type") == "multichoice");
        var singleMode = singleQuestion.Element("single")!.Value;
        var multipleMode = multipleQuestion.Element("single")!.Value;
        Assert.Equal(expected: "true", actual: singleMode);
        Assert.Equal(expected: "false", actual: multipleMode);
        var fractions = multipleQuestion.Elements("answer")
            .Select(x => (decimal) x.Attribute("fraction")!)
            .ToArray();
        Assert.Equal(expected: new[] { 50m, 50m, -50m }, actual: fractions);
    }

    [Fact]
    public void FeedbackAndIdNumbersAreConfigurableAndDeterministic()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.XmlOptions(options =>
        {
            options.CorrectFeedback.Text("Nice work.", Language.En);
        });
        builder.MultiChoice(question =>
        {
            question.Name("stable-name");
            question.IdNumber("external-id");
            question.Question(text => text.Text("Choose the sum."));
            question.Answer(answer =>
            {
                answer.Text("2");
                answer.Correct();
            });
        });
        var quiz = builder.Build();
        var xml = XDocument.Parse(quiz.ToMoodleXml(Language.En));
        var questions = xml.Root!.Elements("question");
        var questionXml = questions.Single(element => (string?) element.Attribute("type") == "multichoice");
        var idNumberElement = questionXml.Element("idnumber");
        var idNumber = idNumberElement!.Value;
        Assert.Equal(expected: "external-id", actual: idNumber);
        var correctFeedbackElement = questionXml.Element("correctfeedback");
        var correctFeedbackText = correctFeedbackElement!.Element("text");
        var correctFeedback = correctFeedbackText!.Value;
        Assert.Contains(expectedSubstring: "Nice work.", actualString: correctFeedback);

        var secondQuiz = SingleEssayQuiz("same-name");
        var thirdQuiz = SingleEssayQuiz("same-name");
        var secondId = GetOnlyQuestionId(secondQuiz);
        var thirdId = GetOnlyQuestionId(thirdQuiz);
        Assert.Equal(expected: secondId, actual: thirdId);
    }

    [Fact]
    public void MoodleXmlContainsTwoLanguagesQuestionTypesAndQuestionSets()
    {
        var quiz = TwoLanguageQuiz();
        var englishXml = quiz.ToMoodleXml(Language.En);
        var romanianXml = quiz.ToMoodleXml(Language.Ro);
        var english = XDocument.Parse(englishXml);
        var romanian = XDocument.Parse(romanianXml);
        Assert.Contains(expectedSubstring: "&lt;code&gt;", actualString: englishXml);
        Assert.Contains(expectedSubstring: "2&amp;#160;+&amp;#160;2", actualString: englishXml);
        Assert.Contains(expectedSubstring: "C&amp;#226;t face 2 + 2?", actualString: romanianXml);
        var questionElements = english.Root!.Elements("question");
        var categories = questionElements.Count(element => (string?) element.Attribute("type") == "category");
        Assert.Equal(expected: 2, actual: categories);
        Assert.Contains(expectedSubstring: "essay", actualString: englishXml);
        Assert.Contains(expectedSubstring: "$course$/top/Arithmetic/Set A", actualString: englishXml);
        Assert.Contains(expectedSubstring: "$course$/top/Arithmetic/Set B", actualString: englishXml);
    }

    private static Quiz TwoLanguageQuiz()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En, Language.Ro);
        builder.XmlOptions(options =>
        {
            options.BaseCategory = new BaseCategoryPath("Arithmetic");
            options.CategoryPathSelector = CategoryPathSelectors.SubcategoryPerSet;
            options.HtmlConverterOptions = new()
            {
                MoodleInlineCodeSpacing = true
            };
        });
        builder.QuestionSet("Set A", ConfigureSetA);
        builder.QuestionSet("Set B", ConfigureSetB);
        return builder.Build("arithmetic");
    }

    private static void ConfigureSetA(QuestionSetBuilder set)
    {
        set.MultiChoice(question =>
        {
            question.Name("addition");
            question.Question(text =>
            {
                var richText = Create($"Compute {Code("2 + 2")}.");
                text.RichText(richText, Language.En);
                text.Text("Cât face 2 + 2?", Language.Ro);
            });
            question.Answer(answer =>
            {
                answer.Text("4", Language.En);
                answer.Text("4", Language.Ro);
                answer.Correct();
            });
            question.Answer(answer =>
            {
                answer.Text("5", Language.En);
                answer.Text("5", Language.Ro);
                answer.Wrong();
            });
        });
    }

    private static void ConfigureSetB(QuestionSetBuilder set)
    {
        set.Essay(question =>
        {
            question.Name("explanation");
            question.Question(text =>
            {
                text.Text("Describe a way to check a sum.", Language.En);
                text.Text("Descrie o metodă de verificare a unei sume.", Language.Ro);
            });
        });
    }

    private static Quiz SingleEssayQuiz(string name)
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.Essay(question =>
        {
            question.Name(name);
            question.Question(text => text.Text("Explain the result."));
        });
        return builder.Build();
    }

    private static string GetOnlyQuestionId(Quiz quiz)
    {
        var xml = XDocument.Parse(quiz.ToMoodleXml(Language.En));
        var questions = xml.Root!.Elements("question");
        var question = questions.Single(element => (string?) element.Attribute("type") != "category");
        return question.Element("idnumber")!.Value;
    }
}
