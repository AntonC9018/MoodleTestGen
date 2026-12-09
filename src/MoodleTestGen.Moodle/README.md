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
- `ApplyPlan`: what preflight found and what the apply will do, including `Conflicts`, `Blockers`,
  the planned Moodle 5.0+ `QuestionBank`, and the resolved `Section`.
- `MoodleApplyException`: the failed `MoodleApplyStep`, whether Moodle may already be changed, and
  the diagnostics bundle directory.

On Moodle 4.1–4.5, apply imports Moodle XML into the course Question Bank. On Moodle 5.0+,
read-only preflight (`PlanAsync`) auto-detects shared `mod_qbank` Question Banks and plans whether
to create or reuse the target bank. During `ApplyAsync`, the applier creates or reuses that shared
bank, imports Moodle XML into its module context, verifies every question by its idnumber, creates
the Moodle Quiz, switches to the target bank to add questions and random slots, and reads the
result back. Pages are loaded with `lang=en` and located by body ids, element ids and data
attributes; every wait ends when Moodle's `M.util.pending_js` queue is empty. Selectors live in
`Browser/MoodleSelectors.cs`.
