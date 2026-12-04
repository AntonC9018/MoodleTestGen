# MoodleTestGen

Author quizzes in C#, export them as Moodle XML, print them as DOCX/PDF exams, and apply them to
a Moodle course through browser automation.

Packages target `net10.0`:

- `MoodleTestGen.Abstractions` — extensible value types (`Language`, `Degree`, `Specialty`,
  `AttendanceMode`, category paths) and shared interfaces.
- `MoodleTestGen` — `QuizBuilder`, question sets, and Moodle XML serialization.
- `MoodleTestGen.Print` — DOCX templating and PDF conversion for printed exams.
- `MoodleTestGen.Moodle` — Playwright automation that applies a quiz to a Moodle course.
- `MoodleTestGen.Cli` — a `CommandDotNet` runner for small C# driver programs.

Licensed under MIT.
