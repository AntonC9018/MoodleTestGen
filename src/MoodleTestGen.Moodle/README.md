# MoodleTestGen.Moodle

Applies a Quiz to a live Moodle site through a Playwright-driven Chromium browser. Moodle 4.1 to
4.5 are supported; v1 only creates new content and never edits or deletes existing content.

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
  or section name), `MoodleQuizSettings` and `ConflictPolicy`. Section names match
  case-insensitively after trimming and collapsing whitespace runs; missing or ambiguous sections
  block the plan before any mutation.
- `ApplyPlan`: what preflight found and what the apply will do, including `Conflicts`, `Blockers`,
  and the resolved `Section`.
- `MoodleApplyException`: the failed `MoodleApplyStep`, whether Moodle may already be changed, and
  the diagnostics bundle directory.

The apply imports the Moodle XML into the course Question Bank (the import creates the Question
Bank Categories), verifies every question by its idnumber, creates the Moodle Quiz, adds the
questions and random slots, and reads the result back. Pages are loaded with `lang=en` and
located by body ids, element ids and data attributes; every wait ends when Moodle's
`M.util.pending_js` queue is empty. Selectors live in `Browser/MoodleSelectors.cs`.
