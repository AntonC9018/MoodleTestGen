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

List configured quizzes, export Moodle XML, or print the sample exam template:

```sh
dotnet run -- list
dotnet run -- xml arithmetic --language en --output ./out
dotnet run -- print arithmetic --output ./out
dotnet run -- print arithmetic --output ./out --pdf
```

`print` writes a DOCX for each selected Variant, named `<quiz>-<language>-variant-<n>.docx`
(for example `arithmetic-en-variant-1.docx`). Output is staged and only published once every file
has been produced. It uses the embedded neutral sample template by
default; pass `--template ./exam-template.docx` to use a custom `.docx` template. `--duration`
accepts a `TimeSpan` such as `01:30:00`. Add `--pdf` to convert generated DOCX files with
Microsoft Word on Windows when available, or LibreOffice (`soffice`) otherwise. Node.js must be
available on `PATH` for DOCX rendering.

Runtime settings load from `appsettings.json`, `appsettings.Local.json`, user secrets, environment
variables prefixed with `MOODLETESTGEN__`, and command-line flags.

Packages target `net10.0`. Licensed under MIT.
