# MoodleTestGen.Cli

A `CommandDotNet` runner library for C# driver applications. Register quizzes with
`MoodleTestGenApp.CreateBuilder(args)` and `AddQuiz`, then call `RunAsync`.

The CLI includes `print <quiz>` for DOCX output and `print <quiz> --pdf` for DOCX plus PDF.
Without `--language`, `print` renders every language configured on the quiz. It uses an embedded
neutral sample template by default; customize printing app-wide with `ConfigurePrint`, per quiz via
`AddQuiz(..., configurePrint: ...)`, or on the command line with `--template` / `Print:TemplatePath`
and `--duration` (such as `01:30:00`).

`moodle apply <quiz>` imports a quiz into a Moodle course and creates a new Moodle Quiz. It reads
`Moodle:BaseUrl`, `Moodle:Username`, `Moodle:CourseId` and `Moodle:StorageStatePath` from
configuration; the password comes only from configuration, user secrets or environment variables.
Use `--dry-run` to preview and the `--on-*` options to resolve conflicts.
