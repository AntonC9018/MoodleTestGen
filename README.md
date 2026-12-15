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
It runs the release-guard tests, restores from `nuget.org` only (`build/NuGet.CI.Config`), builds
and tests the .NET solution and Print JS tests, packs all five NuGet packages, and verifies them in
an isolated clean consumer with `npm` blocked on `PATH` and zero `node_modules`. On `push` to
`main`, CI retains the verified `.nupkg` set and its SHA-256 `manifest.json` as a 90-day artifact.

Publishing ([release.yml](.github/workflows/release.yml)) runs when a non-draft GitHub Release with
tag `v<VersionPrefix>` is published for a commit reachable from `main`. The release workflow checks
out the trusted guards from `main`, verifies that a successful `main` push CI run produced an
unmodified artifact matching that exact commit and version, and publishes via NuGet.org OIDC
Trusted Publishing.

To enable NuGet.org OIDC Trusted Publishing for this repository:

- Configure a Trusted Publishing policy on NuGet.org for repository `AntonC9018/MoodleTestGen`,
  workflow file `release.yml`, and GitHub Environment `release`.
- Create the `release` GitHub Environment and set the `NUGET_USER` repository or environment
  variable to the NuGet.org account username.

Packages target `net10.0`. Licensed under MIT (`MoodleTestGen.Print` uses `MIT AND ISC AND Zlib`
for its bundled JavaScript dependencies; see `src/MoodleTestGen.Print/THIRD-PARTY-NOTICES.txt` and
`src/MoodleTestGen.Print/PROVENANCE.md`).
