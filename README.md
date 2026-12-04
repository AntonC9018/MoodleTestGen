# MoodleTestGen

Author multilingual quizzes in C#, export Moodle XML, and run the workflow from a small C# driver.

## Quick start

Create a console app that references `MoodleTestGen.Cli`, then configure a quiz in `Program.cs`:

```csharp
using MoodleTestGen;
using MoodleTestGen.Cli;

var app = MoodleTestGenApp.CreateBuilder(args);
app.AddQuiz("arithmetic", quiz =>
{
    quiz.Languages(Language.En);
    quiz.MultiChoice(question =>
    {
        question.Name("addition");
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
});
return await app.RunAsync();
```

List configured quizzes or export one as Moodle XML:

```sh
dotnet run -- list
dotnet run -- xml arithmetic --language en --output ./out
```

Runtime settings load from `appsettings.json`, `appsettings.Local.json`, user secrets, environment
variables prefixed with `MOODLETESTGEN__`, and command-line flags.

Packages target `net10.0`. Licensed under MIT.
