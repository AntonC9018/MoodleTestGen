# MoodleTestGen.Sample

Run the sample driver from this directory to create a DOCX from its synthetic arithmetic quiz:

```sh
dotnet run -- print arithmetic --output ./out
dotnet run -- print arithmetic --output ./out --pdf
```

The DOCX command uses the embedded neutral template. PDF output requires LibreOffice (`soffice`)
on non-Windows systems; Windows uses Word COM when available and falls back to LibreOffice.

## Apply a quiz to Moodle

`moodle apply` imports the quiz's questions into a course Question Bank and creates a new Moodle
Quiz with the settings registered in `Program.cs`. It drives a Chromium browser through Playwright;
the first run installs Playwright's Chromium when it is missing.

Set the site in `appsettings.json` (`Moodle:BaseUrl`, `Moodle:Username`, `Moodle:CourseId`) or in
environment variables such as `MOODLETESTGEN__Moodle__BaseUrl`. Keep the password out of files
that are committed, and never pass it on the command line:

```sh
dotnet user-secrets set Moodle:Password '<password>'
# or: export MOODLETESTGEN__Moodle__Password='<password>'
```

Always preview first. A dry run only reads Moodle and prints the plan, including conflicts with
what the course already contains:

```sh
dotnet run -- moodle apply arithmetic --course 2 --language en --dry-run
dotnet run -- moodle apply arithmetic --course 2 --language en
```

Conflicts block the apply until you choose how to handle them:

| Option                     | Values                | Meaning                                   |
| -------------------------- | --------------------- | ----------------------------------------- |
| `--on-existing-category`   | `abort`, `create-new` | Import next to an existing category.      |
| `--on-duplicate-questions` | `abort`, `skip`       | Reuse questions that are already there.   |
| `--on-existing-quiz`       | `abort`, `create-new` | Create the quiz under a new title.        |

Other options: `--title`, `--question-bank` (Moodle 5.0+ shared Question Bank name; defaults to the
requested quiz title), `--section` (0-based course section number, default 0), `--section-id`
(Moodle `course_sections.id`), `--section-name` (case-insensitive section heading), and `--duration`
(time limit, e.g. `00:45:00`). You may pass at most one section selector.

To give each student group its own Moodle Quiz, use:

- `--group <name>`: a course group or cohort to create a quiz for. Repeat it for more groups.
- `--enrol-students`: enrol the cohorts' students who are not in the course yet.
- `--visibility <value>`: `visible`, `hidden-until-open` (shown at the configured open time) or
  `hidden` (until you show the quiz in Moodle).

Sign-in is reused between runs from a session file (default:
`~/.local/share/MoodleTestGen/moodle-session-<host>.json`, or `Moodle:StorageStatePath`). Without a
stored session or a password, `--headed` opens a visible browser so you can sign in by hand, e.g.
through single sign-on.

When a step fails, the command stops without retrying and writes a diagnostics bundle (screenshot,
HTML, Playwright trace) to `.moodle-artifacts/`. The bundle can contain session data: do not share
it publicly. Re-run with `--dry-run` to see what Moodle already contains before applying again.

Exit codes: 0 success, 1 failure, 2 invalid arguments or configuration, 3 blocked by conflicts.

On NixOS, Playwright's bundled Chromium cannot start; set `Moodle:BrowserExecutablePath` to a
system Chromium.
