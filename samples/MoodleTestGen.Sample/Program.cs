using Anton.Utilities.RichText;
using MoodleTestGen;
using MoodleTestGen.Cli;
using MoodleTestGen.Moodle;
using static Anton.Utilities.RichText.RichTextFactory;

var app = MoodleTestGenApp.CreateBuilder(args);

// Settings that `moodle apply` gives the new Moodle Quiz; --duration overrides the time limit.
app.AddQuiz(name: "arithmetic", configure: ConfigureArithmetic)
    .ConfigureMoodle(moodle =>
    {
        moodle.QuizSettings = new MoodleQuizSettings
        {
            TimeLimit = new QuizTimeLimit(TimeSpan.FromMinutes(30)),
            Attempts = QuizAttemptLimit.Single,
            ShuffleQuestions = true,
        };
    });
return await app.RunAsync();

static void ConfigureArithmetic(QuizBuilder quiz)
{
    quiz.Languages(Language.En, Language.Ro);
    quiz.XmlOptions(options =>
    {
        options.HtmlConverterOptions = new()
        {
            MoodleInlineCodeSpacing = true
        };
    });
    quiz.QuestionSet("Set A", set =>
    {
        set.MultiChoice(question =>
        {
            question.Name("addition");
            question.Question(text =>
            {
                text.RichText(Create($"What is {Code("2 + 2")}?"), Language.En);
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
    });
    quiz.QuestionSet("Set B", set =>
    {
        set.Essay(question =>
        {
            question.Name("explanation");
            question.Question(text =>
            {
                text.Text("Explain how you can check an addition result.", Language.En);
                text.Text("Explică o metodă de verificare a unei adunări.", Language.Ro);
            });
        });
    });
}
