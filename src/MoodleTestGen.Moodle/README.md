# MoodleTestGen.Moodle

Applies a Quiz to a live Moodle site through a Playwright-driven Chromium browser. Moodle 4.1 to
5.0 are supported; v1 only creates new content and never edits or deletes existing content.

```csharp
await using var applier = await MoodleQuizApplier.ConnectAsync(options);
var plan = await applier.PlanAsync(request);   // read-only preflight
Console.WriteLine(ApplyPlanReport.Render(plan));
if (plan.IsReady)
{
    var result = await applier.ApplyAsync(plan);
}
```

- `MoodleConnectionOptions`: site root, session file, optional username and password, `Headed`,
  diagnostics directory and an optional browser executable.
- `MoodleApplyRequest`: the Quiz, language, course, Moodle Quiz title, target course section
  (`MoodleSectionSelector` by 0-based `MoodleCourseSection` number, database `MoodleSectionId`,
  or section name), optional `QuestionBankName` (Moodle 5.0+ shared `mod_qbank` name, defaulting to
  the requested quiz title), `MoodleQuizSettings` and `ConflictPolicy`. Section names match
  case-insensitively after trimming and collapsing whitespace runs; missing or ambiguous sections
  block the plan before any mutation.
- `MoodleApplyRequest.Targets`: one `MoodleQuizTarget` per student group. Each becomes a Moodle Quiz
  restricted to that group, with optional title and open/close time overrides. Without targets, the
  apply creates one quiz for the whole course.
- `MoodleApplyRequest.EnrolStudents`: enrols cohort members who are not in the course yet, through
  the course's manual enrolment method and with its default role. Off by default.
- `MoodleQuizSettings.Visibility`: `Visible`, `HiddenUntilOpen` (needs an open time) or `Hidden`.
- `ApplyPlan`: what preflight found and what the apply will do, including `Conflicts`, `Blockers`,
  the planned Moodle 5.0+ `QuestionBank`, the resolved `Section`, and one entry of `Quizzes` per
  target with its `PlannedGroup`.
- `MoodleApplyResult`: the imported and reused question counts, and every created Moodle Quiz.
- `MoodleApplyException`: the failed `MoodleApplyStep`, whether Moodle may already be changed, and
  the diagnostics bundle directory.

A target's group is an existing course group of that name, or else a cohort matched by name or ID
number. Missing, ambiguous and empty groups block the plan. The apply enrols students and creates
groups before it imports anything, and checks each group's members again before it restricts a quiz
to the group.

On Moodle 4.1–4.5, apply imports Moodle XML into the course Question Bank. On Moodle 5.0+,
read-only preflight (`PlanAsync`) auto-detects shared `mod_qbank` Question Banks and plans whether
to create or reuse the target bank. During `ApplyAsync`, the applier creates or reuses that shared
bank, imports Moodle XML into its module context, verifies every question by its idnumber, creates
the Moodle Quiz, switches to the target bank to add questions and random slots, and reads the
result back. Pages are loaded with `lang=en` and located by body ids, element ids and data
attributes; every wait ends when Moodle's `M.util.pending_js` queue is empty. Selectors live in
`Browser/MoodleSelectors.cs`.
