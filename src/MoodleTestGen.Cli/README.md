# MoodleTestGen.Cli

A `CommandDotNet` runner library for C# driver applications. Register quizzes with
`MoodleTestGenApp.CreateBuilder(args)` and `AddQuiz`, chain `.ConfigureMoodle(...)` and
`.ConfigurePrint(...)` on the returned `QuizRegistrationBuilder`, and call `RunAsync`.

When `contentRoot` is omitted, `CreateBuilder` layers optional `appsettings.json` and
`appsettings.Local.json` from `AppContext.BaseDirectory` first, then the current working directory
on top (passing an explicit `contentRoot` loads JSON files only from that directory). That is
followed by user secrets, `MOODLETESTGEN__*` environment variables, app-wide `ConfigureMoodle` /
`ConfigurePrint`, per-quiz configurators, and explicit CLI flags.

The CLI includes `print <quiz>` for DOCX output and `print <quiz> --pdf` for DOCX plus PDF.
Without `--language`, `print` renders every language configured on the quiz. It uses an embedded
neutral sample template by default; customize printing app-wide with `ConfigurePrint`, per quiz via
`AddQuiz(...).ConfigurePrint(...)`, or on the command line with `--template` / `Print:TemplatePath`
and `--duration` (such as `01:30:00`).

`moodle apply <quiz>` imports a quiz into a Moodle course (4.1–5.0) and creates a new Moodle Quiz.
Configure defaults in `appsettings.json` (`Moodle:BaseUrl`, `Moodle:Username`, `Moodle:CourseId`,
`Moodle:StorageStatePath`, `Moodle:QuestionBank`, and optional `Moodle:Section`,
`Moodle:SectionId`, or `Moodle:SectionName`) or in C# via `app.ConfigureMoodle(...)` and
`AddQuiz(...).ConfigureMoodle(...)`. Supply passwords via user secrets or
`MOODLETESTGEN__Moodle__Password`. Select the target course section with `--section <number>`
(0-based, default `0`), `--section-id <id>` (Moodle `course_sections.id`), or
`--section-name <text>` (matched case-insensitively with normalized whitespace), and override
Moodle 5.0's shared Question Bank name with `--question-bank <name>`.

Set `Targets` in `ConfigureMoodle`, or repeat `--group <name>`, to create one Moodle Quiz per
student group from a single import. `--group` replaces the configured targets, and keeps the title
and times of a configured target with the same group. `--enrol-students` also enrols the groups'
cohort members who are not in the course yet. `--visibility visible|hidden-until-open|hidden`
chooses when students see the new quizzes. Use `--dry-run` to preview
and the `--on-*` options to resolve conflicts.
