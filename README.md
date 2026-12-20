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

## Apply to Moodle

`moodle apply` imports a quiz's questions into a Moodle course and creates a new Moodle Quiz,
driving Chromium through Playwright (Moodle 4.1 to 5.0):

```sh
dotnet run -- moodle apply arithmetic --course 2 --language en --dry-run
dotnet run -- moodle apply arithmetic --course 2 --language en
```

Configure Moodle settings app-wide with `app.ConfigureMoodle(...)` or per quiz by chaining
`.ConfigureMoodle(...)` and `.ConfigurePrint(...)` on `app.AddQuiz(...)`:

```csharp
app.AddQuiz("arithmetic", ConfigureArithmetic)
    .ConfigureMoodle(m =>
    {
        m.CourseId = 2;
        m.Section = MoodleSectionSelector.ByName("Exams");
        m.TitleFunc = (_, lang) =>
            $"Arithmetic {DateTime.Now.Year} ({lang.ToString().ToUpperInvariant()})";
    })
    .ConfigurePrint(p => p.Duration = TimeSpan.FromMinutes(45));
```

### One quiz per student group

Add targets to create several Moodle Quizzes with the same questions, each visible only to one
group of students:

```csharp
var mondayMorning = new MoodleWallClockTime(new DateTime(2030, 1, 14, 8, 0, 0));
var mondayNoon = new MoodleWallClockTime(new DateTime(2030, 1, 14, 12, 0, 0));
app.AddQuiz("arithmetic", ConfigureArithmetic)
    .ConfigureMoodle(m =>
    {
        m.Title = "Arithmetic exam";
        m.QuizSettings = m.QuizSettings with
        {
            TimeLimit = new QuizTimeLimit(TimeSpan.FromMinutes(45)),
            Visibility = QuizVisibility.HiddenUntilOpen,
        };
        m.Targets =
        [
            MoodleQuizTarget.ForGroup("CS-101") with { OpenTime = mondayMorning },
            MoodleQuizTarget.ForGroup("CS-102") with { OpenTime = mondayNoon },
        ];
        m.EnrolStudents = true;
    });
```

The questions are imported once. Each quiz is titled `<title> <group>` unless the target sets its
own `Title`, and takes any open or close time the target leaves out from `QuizSettings`.

A target's group is an existing group of the course or a Moodle cohort (a site-wide group) of that
name. From a cohort, the apply creates the course group and fills it with the cohort's students who
are enrolled in the course. Set `EnrolStudents` (or pass `--enrol-students`) to first enrol the
cohort's remaining students; without it, nobody is enrolled. Moodle sends each new student the
course welcome message if the course's manual enrolment method has it turned on.

`Visibility` controls what students see: `Visible` (the default, unless the course hides new
activities), `Hidden` until you show the quiz by hand, or `HiddenUntilOpen`, which makes Moodle show
the quiz at its open time.

### Plans and conflicts

A read-only preflight runs first and prints the Apply Plan. On Moodle 5.0+, `moodle apply`
auto-detects shared `mod_qbank` Question Banks and creates or reuses a bank named after the
requested quiz title (override with `--question-bank` or `Moodle:QuestionBank`). Choose the target
course section with `--section <number>` (0-based, default `0`), `--section-id <id>`, or
`--section-name <text>` (case-insensitive with normalized whitespace). Existing categories,
duplicate questions and quizzes with the same title are conflicts that block the apply until
resolved with `--on-existing-category`, `--on-duplicate-questions` or `--on-existing-quiz`.
`--dry-run` stops after the plan. If a step fails after the browser session opens, the command
stops, writes a Diagnostics Bundle to `.moodle-artifacts/` and asks you to re-run (if Chromium fails
to start, no diagnostics bundle is created); it never retries a change automatically.

Configure `Moodle:BaseUrl`, `Moodle:Username` and `Moodle:CourseId`. Supply the password through
user secrets or `MOODLETESTGEN__Moodle__Password`, never on the command line, or sign in by hand
with `--headed`. The signed-in session is saved per host (`Moodle:StorageStatePath` overrides the
location) and reused. On NixOS, set `Moodle:BrowserExecutablePath` to a system Chromium.
See `samples/MoodleTestGen.Sample/README.md` for every option and
`build/moodle-docker/README.md` for the local test sites.

Runtime settings load from `appsettings.json` and `appsettings.Local.json` (discovered in
`AppContext.BaseDirectory`, layered with the current working directory on top), user secrets,
environment variables prefixed with `MOODLETESTGEN__`, C# `ConfigureMoodle` / `ConfigurePrint`
callbacks, and explicit command-line flags.

## CI and releasing

GitHub Actions ([ci.yml](.github/workflows/ci.yml)) runs on every pull request and push to `main`.
It restores from `nuget.org` only (`build/NuGet.CI.Config`), builds the solution, packs all five
NuGet packages, and runs the .NET and Print JS tests. `tests/MoodleTestGen.Package.Tests` checks the
contents of those exact packages, and uses them in a clean consumer without `npm` or
`node_modules`. On `main`, CI then signs the packages with a [GitHub attestation][attestation].

To release:

1. Change `VersionPrefix` in `Directory.Build.props`, merge it, and wait until CI passes on `main`.
2. Publish a GitHub release with the tag `v<VersionPrefix>` on that commit. The tag alone does
   nothing.

The release ([release.yml](.github/workflows/release.yml)) builds nothing. It publishes the packages
that CI tested for that commit, after checking that all five are there with the version of the tag,
and that CI signed each of them for that commit of `main`. If it fails halfway, run it again: it
skips the packages that are already published. CI keeps packages for 90 days; after that, release a
new commit.

A new package must be added to `ci.yml`, `release.yml` and the package tests.

Setup:

- NuGet.org has a [trusted publishing policy][trusted-publishing] for the repository
  `AntonC9018/MoodleTestGen`, the workflow `release.yml` and the environment `release`, so there is
  no API key to store.
- The repository variable `NUGET_USER` is the NuGet.org account.
- The GitHub environment `release` should have the owner as a required reviewer. Without one, anyone
  who can push a tag can publish any file, because GitHub runs the `release.yml` of the tagged
  commit.

[attestation]: https://docs.github.com/actions/concepts/security/artifact-attestations
[trusted-publishing]: https://learn.microsoft.com/nuget/nuget-org/trusted-publishing

Packages target `net10.0`. Licensed under MIT (`MoodleTestGen.Print` uses `MIT AND ISC AND Zlib`
for its bundled JavaScript dependencies; see `src/MoodleTestGen.Print/THIRD-PARTY-NOTICES.txt` and
`src/MoodleTestGen.Print/PROVENANCE.md`).
