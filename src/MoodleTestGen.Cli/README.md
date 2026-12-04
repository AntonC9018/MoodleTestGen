# MoodleTestGen.Cli

A `CommandDotNet` runner library for C# driver applications. Register quizzes with
`MoodleTestGenApp.CreateBuilder(args)` and `AddQuiz`, then call `RunAsync`.

The CLI includes `print <quiz>` for DOCX output and `print <quiz> --pdf` for DOCX plus PDF. It uses
an embedded neutral sample template by default; pass `--template` or configure `Print:TemplatePath`
to provide a custom template. `--duration` accepts values such as `01:30:00`.
