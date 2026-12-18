using System.Net;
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
    public void BuildCanBeRepeatedWithoutChangingBuilderAndIdsIgnoreQuestionPosition()
    {
        static void ConfigureFirst(EssayBuilder question)
        {
            question.Name("first");
            question.Question(text => text.Text("First."));
        }
        static void ConfigureSecond(EssayBuilder question)
        {
            question.Name("second");
            question.Question(text => text.Text("Second."));
        }
        static Quiz Create(bool reverse)
        {
            var builder = new QuizBuilder();
            builder.Languages(Language.En);
            if (reverse)
            {
                builder.Essay(ConfigureSecond);
            }
            builder.Essay(ConfigureFirst);
            if (!reverse)
            {
                builder.Essay(ConfigureSecond);
            }
            return builder.Build();
        }
        static Dictionary<string, string> IdsByName(Quiz quiz)
        {
            return quiz.QuestionSets
                .SelectMany(set => set.Questions)
                .ToDictionary(
                keySelector: question => question.Name[2..],
                elementSelector: question => question.IdNumber.Value.Value);
        }
        static void ConfigureRepeat(EssayBuilder question)
        {
            question.Name("repeat");
            question.Question(text => text.Text("Text."));
        }

        var firstOrder = IdsByName(Create(reverse: false));
        var reversed = IdsByName(Create(reverse: true));
        Assert.Equal(expected: firstOrder["first"], actual: reversed["first"]);
        Assert.Equal(expected: firstOrder["second"], actual: reversed["second"]);

        var builder = new QuizBuilder();
        builder.Essay(ConfigureRepeat);
        var firstBuildXml = builder.Build().ToMoodleXml(Language.En);
        var secondBuildXml = builder.Build().ToMoodleXml(Language.En);
        Assert.Equal(expected: firstBuildXml, actual: secondBuildXml);
    }

    [Fact]
    public void MultiChoiceRequiresAnswersAndAtLeastOnePositiveFraction()
    {
        QuizBuilder Create(bool addAnswer)
        {
            var builder = new QuizBuilder();
            builder.MultiChoice(question =>
            {
                question.Question(ConfigureMultiChoiceText);
                if (addAnswer)
                {
                    question.Answer(ConfigureWrongAnswer);
                }
            });
            return builder;
        }

        static void ConfigureWrongAnswer(AnswerBuilder answer)
        {
            answer.Text("No");
            answer.Wrong();
        }
        static void ConfigureMultiChoiceText(TextInDifferentFormats text)
        {
            text.Text("Pick one.");
        }
        var noAnswerBuilder = Create(addAnswer: false);
        var noAnswers = Assert.Throws<InvalidOperationException>(() => noAnswerBuilder.Build());
        Assert.Contains(expectedSubstring: "no answers", actualString: noAnswers.Message);
        var answeredBuilder = Create(addAnswer: true);
        var noCorrectAnswer = Assert.Throws<InvalidOperationException>(() => answeredBuilder.Build());
        Assert.Contains(expectedSubstring: "no positive-fraction answer", actualString: noCorrectAnswer.Message);
    }

    [Fact]
    public void BuiltQuizTextIsSnapshottedFromBuilderCallbacks()
    {
        TextInDifferentFormats? sourceText = null;
        var builder = new QuizBuilder();
        builder.Essay(question =>
        {
            question.Name("snapshot");
            question.Question(text =>
            {
                text.Text("Before build.");
                sourceText = text;
            });
        });

        var quiz = builder.Build();
        sourceText!.Text("After build.");
        var xml = quiz.ToMoodleXml(Language.En);

        Assert.Contains(expectedSubstring: "Before build.", actualString: xml);
        Assert.DoesNotContain(expectedSubstring: "After build.", actualString: xml);
        var builtText = quiz.QuestionSets[0].Questions[0].QuestionText;
        Assert.Throws<InvalidOperationException>(() => builtText.Text("Mutation."));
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
        Assert.Contains(expectedSubstring: "<code>", actualString: englishXml);
        Assert.Contains(expectedSubstring: "2&#160;+&#160;2", actualString: englishXml);
        Assert.Contains(expectedSubstring: "C&#226;t face 2 + 2?", actualString: romanianXml);
        var questionElements = english.Root!.Elements("question");
        var categories = questionElements.Count(element => (string?) element.Attribute("type") == "category");
        Assert.Equal(expected: 2, actual: categories);
        Assert.Contains(expectedSubstring: "essay", actualString: englishXml);
        Assert.Contains(expectedSubstring: "$course$/top/Arithmetic/Set A", actualString: englishXml);
        Assert.Contains(expectedSubstring: "$course$/top/Arithmetic/Set B", actualString: englishXml);
    }

    /// <summary>
    /// Moodle's importer loses whitespace next to entities in escaped text, so every text must be CDATA.
    /// </summary>
    [Fact]
    public void EveryTextIsExportedAsCData()
    {
        const string trickyName = "A & B ]]> <c>";
        var builder = new QuizBuilder();
        builder.Languages(Language.Ru);
        builder.MultiChoice(question =>
        {
            question.Name(trickyName);
            question.Question(text =>
            {
                text.RichText($"Чего {Italic("не дает")} статическая {Bold("фабричная")} {Code("f")} и?");
            });
            question.Answer(answer =>
            {
                answer.RichText($"{Code("nick_age")} и {Code("steve_age")}");
                answer.Correct();
            });
        });
        builder.Essay(question =>
        {
            question.Name("essay");
            question.Question(text => text.Text("Объясните."));
        });

        var xml = builder.Build().ToMoodleXml(Language.Ru);

        Assert.Contains(
            expectedSubstring: "Чего <i>не дает</i> статическая <b>фабричная</b> <code>f</code> и?",
            actualString: WebUtility.HtmlDecode(xml));
        var document = XDocument.Parse(xml);
        var textNodes = document.Descendants("text")
            .SelectMany(text => text.Nodes())
            .ToArray();
        Assert.NotEmpty(textNodes);
        Assert.All(textNodes, node => Assert.IsType<XCData>(node));
        var names = document.Descendants("name").Select(name => name.Value);
        Assert.Contains(expected: $"a_{trickyName}", collection: names);
    }

    [Fact]
    public void RichAnswerContentFeedbackAndInterpolatedRichTextExportToMoodleXml()
    {
        TextInDifferentFormats? capturedAnswerContent = null;
        TextInDifferentFormats? capturedFeedbackContent = null;
        var builder = new QuizBuilder();
        builder.Languages(Language.En, Language.Ro);
        builder.MultiChoice(question =>
        {
            question.Name("rich");
            question.Question(text =>
            {
                text.RichText($"Evaluate {Code("1 + 2")}.", Language.En);
                text.RichText($"Calculează {Bold("1 + 2")}.", Language.Ro);
            });
            question.Answer(answer =>
            {
                answer.RichText($"Result is {Bold("3")}", Language.En);
                answer.RichText($"Rezultatul este {Bold("3")}", Language.Ro);
                answer.Code("return 3;", Language.En);
                answer.Code("return 3;", Language.Ro);
                answer.Feedback($"Because {Code("1 + 2 == 3")}.", Language.En);
                answer.Feedback(Create($"Deoarece {Bold("1 + 2 == 3")}."), Language.Ro);
                answer.Correct();
            });
            question.Answer(answer =>
            {
                answer.Content(content =>
                {
                    content.Text("Four", Language.En);
                    content.Code("return 4;", Language.En);
                    content.Text("Patru", Language.Ro);
                    capturedAnswerContent = content;
                });
                answer.Feedback(feedback =>
                {
                    feedback.RichText($"Not {Code("4")}.", Language.En);
                    feedback.Code("// wrong", Language.En);
                    feedback.Text("Greșit.", Language.Ro);
                    capturedFeedbackContent = feedback;
                });
                answer.Wrong();
            });
        });

        var quiz = builder.Build();
        capturedAnswerContent!.Text("Mutated answer", Language.En);
        capturedFeedbackContent!.Text("Mutated feedback", Language.En);

        var englishXml = quiz.ToMoodleXml(Language.En);
        var romanianXml = quiz.ToMoodleXml(Language.Ro);
        var englishDoc = XDocument.Parse(englishXml);
        var englishQuestion = englishDoc.Root!.Elements("question")
            .Single(element => (string?) element.Attribute("type") == "multichoice");
        var answers = englishQuestion.Elements("answer")
            .ToArray();

        static string NestedText(XElement parent, string elementName)
        {
            var child = parent.Element(elementName)!;
            var text = child.Element("text")!;
            return text.Value;
        }

        Assert.Equal(expected: 2, actual: answers.Length);
        var questionHtml = NestedText(englishQuestion, "questiontext");
        var firstAnswerText = answers[0].Element("text")!.Value;
        var firstAnswerFeedback = NestedText(answers[0], "feedback");
        var secondAnswerText = answers[1].Element("text")!.Value;
        var secondAnswerFeedback = NestedText(answers[1], "feedback");

        Assert.Contains(expectedSubstring: "<code>1 + 2</code>", actualString: questionHtml);
        Assert.Contains(expectedSubstring: "<b>3</b>", actualString: firstAnswerText);
        Assert.Contains(expectedSubstring: "<pre>return 3;</pre>", actualString: firstAnswerText);
        Assert.Contains(expectedSubstring: "<code>1 + 2 == 3</code>", actualString: firstAnswerFeedback);
        Assert.Contains(expectedSubstring: "Four", actualString: secondAnswerText);
        Assert.Contains(expectedSubstring: "<pre>return 4;</pre>", actualString: secondAnswerText);
        Assert.DoesNotContain(expectedSubstring: "Mutated answer", actualString: secondAnswerText);
        Assert.Contains(expectedSubstring: "<code>4</code>", actualString: secondAnswerFeedback);
        Assert.Contains(expectedSubstring: "<pre>// wrong</pre>", actualString: secondAnswerFeedback);
        Assert.DoesNotContain(expectedSubstring: "Mutated feedback", actualString: secondAnswerFeedback);

        var romanianDoc = XDocument.Parse(romanianXml);
        var romanianQuestion = romanianDoc.Root!.Elements("question")
            .Single(element => (string?) element.Attribute("type") == "multichoice");
        var romanianFirstAnswer = romanianQuestion.Elements("answer")
            .First();
        var romanianFirstFeedback = NestedText(romanianFirstAnswer, "feedback");
        Assert.Contains(expectedSubstring: "<b>1 + 2 == 3</b>", actualString: romanianFirstFeedback);
    }

    [Fact]
    public void MultiChoiceRoundsFractionsToMoodleStandardByDefaultAndSupportsUnrounded()
    {
        Quiz BuildThreeCorrect(bool round)
        {
            var builder = new QuizBuilder();
            builder.Languages(Language.En);
            builder.MultiChoice(question =>
            {
                question.Name("thirds");
                question.Scoring(new MultiChoiceScoring
                {
                    RoundToMoodleStandardFractions = round,
                });
                question.Question(text => text.Text("Pick three."));
                question.Answer(answer => answer.Text("A").Correct());
                question.Answer(answer => answer.Text("B").Correct());
                question.Answer(answer => answer.Text("C").Correct());
                question.Answer(answer => answer.Text("D").Wrong());
            });
            return builder.Build();
        }

        var roundedQuiz = BuildThreeCorrect(round: true);
        var roundedFractions = GetMultiChoiceAnswerFractions(roundedQuiz);
        Assert.Equal(expected: new[] { 33.3333333m, 33.3333333m, 33.3333333m, 0m }, actual: roundedFractions);

        var roundedXml = XDocument.Parse(roundedQuiz.ToMoodleXml(Language.En));
        var xmlFractionStrings = roundedXml.Root!.Elements("question")
            .Single(element => (string?) element.Attribute("type") == "multichoice")
            .Elements("answer")
            .Select(element => (string) element.Attribute("fraction")!)
            .ToArray();
        Assert.Equal(expected: new[] { "33.3333333", "33.3333333", "33.3333333", "0" }, actual: xmlFractionStrings);

        var unroundedQuiz = BuildThreeCorrect(round: false);
        var unroundedFractions = GetMultiChoiceAnswerFractions(unroundedQuiz);
        var exactThird = 100m / 3m;
        Assert.Equal(expected: new[] { exactThird, exactThird, exactThird, 0m }, actual: unroundedFractions);
    }

    [Fact]
    public void MultiChoicePenalizeWrongSplitsPenaltyAcrossWrongAndUnsetAnswersButNotExplicitZero()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.MultiChoice(question =>
        {
            question.Name("penalize");
            question.Scoring(MultiChoiceScoring.PenalizeWrong);
            question.Question(text => text.Text("Pick two."));
            question.Answer(answer => answer.Text("A").Correct());
            question.Answer(answer => answer.Text("B").Correct());
            question.Answer(answer => answer.Text("C").Wrong());
            question.Answer(answer => answer.Text("D"));
            question.Answer(answer => answer.Text("E").Wrong());
            question.Answer(answer => answer.Text("F").Fraction(0));
        });

        var quiz = builder.Build();
        var fractions = GetMultiChoiceAnswerFractions(quiz);
        Assert.Equal(
            expected: new[] { 50m, 50m, -33.3333333m, -33.3333333m, -33.3333333m, 0m },
            actual: fractions);
    }

    [Fact]
    public void MultiChoiceEqualSplitCountsOnlyFlexWrongIndependentlyOfExplicitNegativeFractions()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.MultiChoice(question =>
        {
            question.Name("mixed-negative");
            question.Scoring(MultiChoiceScoring.PenalizeWrong);
            question.Question(text => text.Text("Pick one."));
            question.Answer(answer => answer.Text("Right").Correct());
            question.Answer(answer => answer.Text("Wrong 1").Wrong());
            question.Answer(answer => answer.Text("Wrong 2").Wrong());
            question.Answer(answer => answer.Text("Partial Penalty").Fraction(-0.25m));
        });

        var quiz = builder.Build();
        var fractions = GetMultiChoiceAnswerFractions(quiz);
        Assert.Equal(
            expected: new[] { 100m, -50m, -50m, -25m },
            actual: fractions);
    }

    [Fact]
    public void DefaultMultiChoiceScoringPreservesMoodleStandardRounding()
    {
        MultiChoiceScoring defaultScoring = default;
        Assert.True(defaultScoring.RoundToMoodleStandardFractions);
        Assert.Equal(expected: MultiChoiceScoring.Default, actual: defaultScoring);

        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.DefaultScoring(default);
        builder.MultiChoice(question =>
        {
            question.Name("thirds-default");
            question.Question(text => text.Text("Pick three."));
            question.Answer(answer => answer.Text("A").Correct());
            question.Answer(answer => answer.Text("B").Correct());
            question.Answer(answer => answer.Text("C").Correct());
        });

        var quiz = builder.Build();
        Assert.Equal(
            expected: new[] { 33.3333333m, 33.3333333m, 33.3333333m },
            actual: GetMultiChoiceAnswerFractions(quiz));
    }

    [Fact]
    public void MultiChoiceExplicitFractionsRespectAbsoluteVsScaledAndClamping()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.MultiChoice(question =>
        {
            question.Name("single-absolute");
            question.Scoring(new MultiChoiceScoring
            {
                NegativeFractions = NegativeFractionMode.Absolute,
                RoundToMoodleStandardFractions = true,
            });
            question.Question(text => text.Text("Single absolute."));
            question.Answer(answer => answer.Text("Half").Fraction(50));
            question.Answer(answer => answer.Text("Penalty").Fraction(-25));
        });
        builder.MultiChoice(question =>
        {
            question.Name("single-scaled");
            question.Scoring(new MultiChoiceScoring
            {
                NegativeFractions = NegativeFractionMode.Scaled,
                RoundToMoodleStandardFractions = true,
            });
            question.Question(text => text.Text("Single scaled."));
            question.Answer(answer => answer.Text("Weight1").Fraction(1));
            question.Answer(answer => answer.Text("HalfPenalty").Fraction(-0.5m));
        });
        builder.MultiChoice(question =>
        {
            question.Name("multi-scaled-clamped");
            question.Scoring(new MultiChoiceScoring
            {
                NegativeFractions = NegativeFractionMode.Scaled,
                RoundToMoodleStandardFractions = false,
            });
            question.Question(text => text.Text("Multi scaled clamped."));
            question.Answer(answer => answer.Text("One").Fraction(1));
            question.Answer(answer => answer.Text("Two").Fraction(2));
            question.Answer(answer => answer.Text("Severe").Fraction(-5));
        });
        builder.MultiChoice(question =>
        {
            question.Name("multi-absolute");
            question.Scoring(new MultiChoiceScoring
            {
                NegativeFractions = NegativeFractionMode.Absolute,
                RoundToMoodleStandardFractions = false,
            });
            question.Question(text => text.Text("Multi absolute."));
            question.Answer(answer => answer.Text("One").Fraction(1));
            question.Answer(answer => answer.Text("Three").Fraction(3));
            question.Answer(answer => answer.Text("AbsoluteNeg").Fraction(-20));
        });

        var quiz = builder.Build();
        var questions = quiz.QuestionSets[0].Questions.Cast<MultiChoice>().ToArray();

        var singleAbsoluteFractions = questions[0].Answers
            .Select(answer => answer.Fraction)
            .ToArray();
        Assert.True(questions[0].Single);
        Assert.Equal(expected: new[] { 50m, -25m }, actual: singleAbsoluteFractions);

        var singleScaledFractions = questions[1].Answers
            .Select(answer => answer.Fraction)
            .ToArray();
        Assert.True(questions[1].Single);
        Assert.Equal(expected: new[] { 100m, -50m }, actual: singleScaledFractions);

        var multiScaledFractions = questions[2].Answers
            .Select(answer => answer.Fraction)
            .ToArray();
        Assert.False(questions[2].Single);
        Assert.Equal(
            expected: new[] { 100m / 3m, 200m / 3m, -100m },
            actual: multiScaledFractions);

        var multiAbsoluteFractions = questions[3].Answers
            .Select(answer => answer.Fraction)
            .ToArray();
        Assert.False(questions[3].Single);
        Assert.Equal(
            expected: new[] { 25m, 75m, -20m },
            actual: multiAbsoluteFractions);
    }

    [Fact]
    public void MultiChoiceRoundingMatchesMoodleStandardTableAcrossCommonDivisors()
    {
        decimal FirstCorrectFraction(int correctCount)
        {
            var builder = new QuizBuilder();
            builder.Languages(Language.En);
            builder.MultiChoice(question =>
            {
                question.Name($"n{correctCount}");
                question.Question(text => text.Text("Pick all."));
                for (var index = 0; index < correctCount; index++)
                {
                    question.Answer(answer => answer.Text($"Option {index}").Correct());
                }
            });
            return GetMultiChoiceAnswerFractions(builder.Build())[0];
        }

        Assert.Equal(expected: 16.6666667m, actual: FirstCorrectFraction(6));
        Assert.Equal(expected: 14.2857143m, actual: FirstCorrectFraction(7));
        Assert.Equal(expected: 12.5m, actual: FirstCorrectFraction(8));
        Assert.Equal(expected: 11.1111111m, actual: FirstCorrectFraction(9));
        Assert.Equal(expected: 10m, actual: FirstCorrectFraction(10));
        Assert.Equal(expected: 5m, actual: FirstCorrectFraction(20));

        var smallBuilder = new QuizBuilder();
        smallBuilder.Languages(Language.En);
        smallBuilder.MultiChoice(question =>
        {
            question.Name("small");
            question.Question(text => text.Text("Small positive."));
            question.Answer(answer => answer.Text("Tiny").Fraction(1));
        });
        var smallQuiz = smallBuilder.Build();
        Assert.Equal(expected: new[] { 5m }, actual: GetMultiChoiceAnswerFractions(smallQuiz));
    }

    [Theory]
    [InlineData(11)]
    [InlineData(14)]
    public void MultiChoiceRejectsRoundedCorrectDistributionThatDoesNotSumToFullCredit(int correctCount)
    {
        QuizBuilder CreateBuilder(bool round)
        {
            var builder = new QuizBuilder();
            builder.Languages(Language.En);
            builder.MultiChoice(question =>
            {
                question.Name($"n{correctCount}");
                question.Scoring(new MultiChoiceScoring
                {
                    RoundToMoodleStandardFractions = round,
                });
                question.Question(text => text.Text("Pick all."));
                for (var index = 0; index < correctCount; index++)
                {
                    question.Answer(answer => answer.Text($"Option {index}").Correct());
                }
            });
            return builder;
        }

        var roundedBuilder = CreateBuilder(round: true);
        var error = Assert.Throws<InvalidOperationException>(() => roundedBuilder.Build());
        Assert.Contains(expectedSubstring: $"n{correctCount}", actualString: error.Message);
        Assert.Contains(expectedSubstring: "instead of 100", actualString: error.Message);

        var unroundedQuiz = CreateBuilder(round: false).Build();
        var unroundedFractions = GetMultiChoiceAnswerFractions(unroundedQuiz);
        Assert.Equal(expected: correctCount, actual: unroundedFractions.Length);
        Assert.InRange(actual: unroundedFractions.Sum(), low: 99.999m, high: 100.001m);
    }

    [Fact]
    public void MultiChoiceRejectsMixingCorrectWithExplicitPositiveFraction()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.MultiChoice(question =>
        {
            question.Name("mixed");
            question.Question(text => text.Text("Mixed positives."));
            question.Answer(answer => answer.Text("Flex").Correct());
            question.Answer(answer => answer.Text("Explicit").Fraction(50));
        });

        var error = Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Contains(expectedSubstring: "mixed", actualString: error.Message);
        Assert.Contains(expectedSubstring: "Correct()", actualString: error.Message);
        Assert.Contains(expectedSubstring: "Fraction()", actualString: error.Message);
    }

    [Fact]
    public void MultiChoiceWithScaledModeAndNoPositiveAnswersReportsValidationErrorWithoutDivideByZero()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.DefaultScoring(MultiChoiceScoring.PenalizeWrong);
        builder.MultiChoice(question =>
        {
            question.Name("all-negative");
            question.Question(text => text.Text("No positives."));
            question.Answer(answer => answer.Text("A").Fraction(-1));
            question.Answer(answer => answer.Text("B").Wrong());
        });

        var error = Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Contains(expectedSubstring: "no positive-fraction answer", actualString: error.Message);
    }

    [Fact]
    public void QuizLevelDefaultsApplyToTopLevelAndQuestionSetQuestionsAndAllowPerQuestionOverrides()
    {
        var builder = new QuizBuilder();
        builder.Languages(Language.En);
        builder.DefaultGrade(2.5m);
        builder.DefaultMultipleResponse();
        builder.DefaultShuffleAnswers();
        builder.DefaultScoring(MultiChoiceScoring.PenalizeWrong);

        builder.MultiChoice(question =>
        {
            question.Name("default-mc");
            question.Question(text => text.Text("Uses quiz defaults."));
            question.Answer(answer => answer.Text("Right").Correct());
            question.Answer(answer => answer.Text("Wrong 1").Wrong());
            question.Answer(answer => answer.Text("Wrong 2").Wrong());
        });
        builder.Essay(question =>
        {
            question.Name("default-essay");
            question.Question(text => text.Text("Default grade essay."));
        });
        builder.QuestionSet("Set A", set =>
        {
            set.MultiChoice(question =>
            {
                question.Name("set-default-mc");
                question.Question(text => text.Text("Set inherits quiz defaults."));
                question.Answer(answer => answer.Text("Right").Correct());
                question.Answer(answer => answer.Text("Wrong").Wrong());
            });
            set.MultiChoice(question =>
            {
                question.Name("set-override-mc");
                question.Grade(5m);
                question.MultipleResponse(false);
                question.ShuffleAnswers = false;
                question.Scoring(MultiChoiceScoring.Default);
                question.Question(text => text.Text("Overrides quiz defaults."));
                question.Answer(answer => answer.Text("Right").Correct());
                question.Answer(answer => answer.Text("Wrong").Wrong());
            });
            set.Essay(question =>
            {
                question.Name("set-override-essay");
                question.Grade(10m);
                question.Question(text => text.Text("Overridden grade essay."));
            });
        });

        var quiz = builder.Build();
        var defaultSetQuestions = quiz.QuestionSets[0].Questions;
        var setAQuestions = quiz.QuestionSets[1].Questions;

        static decimal[] FractionsOf(MultiChoice multiChoice)
        {
            return multiChoice.Answers
                .Select(answer => answer.Fraction)
                .ToArray();
        }

        var defaultMc = Assert.IsType<MultiChoice>(defaultSetQuestions[0]);
        Assert.Equal(expected: 2.5m, actual: defaultMc.Grade);
        Assert.False(defaultMc.Single);
        Assert.True(defaultMc.ShuffleAnswers);
        Assert.Equal(expected: new[] { 100m, -50m, -50m }, actual: FractionsOf(defaultMc));

        var defaultEssay = Assert.IsType<Essay>(defaultSetQuestions[1]);
        Assert.Equal(expected: 2.5m, actual: defaultEssay.Grade);

        var setDefaultMc = Assert.IsType<MultiChoice>(setAQuestions[0]);
        Assert.Equal(expected: 2.5m, actual: setDefaultMc.Grade);
        Assert.False(setDefaultMc.Single);
        Assert.True(setDefaultMc.ShuffleAnswers);
        Assert.Equal(expected: new[] { 100m, -100m }, actual: FractionsOf(setDefaultMc));

        var setOverrideMc = Assert.IsType<MultiChoice>(setAQuestions[1]);
        Assert.Equal(expected: 5m, actual: setOverrideMc.Grade);
        Assert.True(setOverrideMc.Single);
        Assert.False(setOverrideMc.ShuffleAnswers);
        Assert.Equal(expected: new[] { 100m, 0m }, actual: FractionsOf(setOverrideMc));

        var setOverrideEssay = Assert.IsType<Essay>(setAQuestions[2]);
        Assert.Equal(expected: 10m, actual: setOverrideEssay.Grade);
    }

    private static decimal[] GetMultiChoiceAnswerFractions(Quiz quiz)
    {
        var xml = XDocument.Parse(quiz.ToMoodleXml(Language.En));
        return xml.Root!.Elements("question")
            .Single(element => (string?) element.Attribute("type") == "multichoice")
            .Elements("answer")
            .Select(element => (decimal) element.Attribute("fraction")!)
            .ToArray();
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
