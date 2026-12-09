using System.Globalization;
using Anton.Utilities;

namespace MoodleTestGen.Moodle;

/// <summary>Renders an <see cref="ApplyPlan"/> as human-readable text, e.g. for <c>--dry-run</c>.</summary>
public static class ApplyPlanReport
{
    private static readonly OneForEachEnumMemberArray<ConflictKind, string> ConflictTitles =
        OneForEach.Enum<ConflictKind>()
            .Builder<string>()
            .Set(ConflictKind.ExistingCategory, "Target Question Bank Category already exists")
            .Set(ConflictKind.DuplicateQuestions, "Questions with the same idnumber or name already exist")
            .Set(ConflictKind.ExistingQuiz, "A Moodle Quiz with this title already exists")
            .Build();

    private static readonly OneForEachEnumMemberArray<ConflictResolution, string> ResolutionLabels =
        OneForEach.Enum<ConflictResolution>()
            .Builder<string>()
            .Set(ConflictResolution.Abort, "abort")
            .Set(ConflictResolution.CreateNew, "create new")
            .Set(ConflictResolution.Skip, "skip and reuse the existing questions")
            .Build();

    public static string Render(ApplyPlan plan)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        Write(plan, writer);
        return writer.ToString();
    }

    public static void Write(ApplyPlan plan, TextWriter writer)
    {
        var request = plan.Request;
        var status = plan.IsReady ? "ready" : "blocked";
        writer.WriteLine(
            $"Moodle apply plan for quiz '{request.Quiz.Name}' ({request.Language}) in course {request.CourseId.Value}: {status}");
        WriteQuestionBank(plan, writer);
        WriteConflicts(plan, writer);
        WriteBlockers(plan, writer);
        WriteCategories(plan, writer);
        WriteQuestions(plan, writer);
        WriteQuiz(plan, writer);
    }

    private static void WriteQuestionBank(ApplyPlan plan, TextWriter writer)
    {
        if (plan.Snapshot.QuestionBankMode == QuestionBankMode.SharedModule)
        {
            if (plan.QuestionBank.HasValue)
            {
                var bank = plan.QuestionBank.ValueOrThrow;
                var bankStatus = bank.WillCreate
                    ? "will create"
                    : string.Create(CultureInfo.InvariantCulture, $"existing cmid {bank.ExistingId.ValueOrThrow.Value}");
                writer.WriteLine($"Question bank: '{bank.Name}' ({bankStatus})");
            }
            else
            {
                var targetName = ApplyPlanner.TargetQuestionBankName(plan.Request);
                writer.WriteLine($"Question bank: unresolved ('{targetName}')");
            }
            return;
        }
        if (plan.Request.QuestionBankName is not null)
        {
            writer.WriteLine(
                $"Note: Question bank '{plan.Request.QuestionBankName}' is ignored because this Moodle site uses the course Question Bank.");
        }
    }

    private static void WriteConflicts(ApplyPlan plan, TextWriter writer)
    {
        if (plan.Conflicts.Count == 0)
        {
            writer.WriteLine("Conflicts: none");
            return;
        }
        writer.WriteLine("Conflicts:");
        foreach (var conflict in plan.Conflicts)
        {
            var title = ConflictTitles[conflict.Kind];
            var resolution = ResolutionLabels[conflict.Resolution];
            writer.WriteLine($"  - {title} [{conflict.Kind}] -> {resolution}");
            foreach (var item in conflict.Items)
            {
                writer.WriteLine($"      {item}");
            }
        }
    }

    private static void WriteBlockers(ApplyPlan plan, TextWriter writer)
    {
        if (plan.Blockers.Count == 0)
        {
            return;
        }
        writer.WriteLine("Blockers:");
        foreach (var blocker in plan.Blockers)
        {
            writer.WriteLine($"  - {blocker.Message}");
        }
    }

    private static void WriteCategories(ApplyPlan plan, TextWriter writer)
    {
        writer.WriteLine($"Base category: {plan.BaseCategory.Value}");
        if (plan.CategoriesToCreate.Count == 0)
        {
            writer.WriteLine("Categories to create: none");
            return;
        }
        writer.WriteLine("Categories to create:");
        foreach (var category in plan.CategoriesToCreate)
        {
            writer.WriteLine($"  - {category.Path.Value}");
        }
    }

    private static void WriteQuestions(ApplyPlan plan, TextWriter writer)
    {
        writer.WriteLine($"Questions: {plan.ImportCount} to import, {plan.ReuseCount} to reuse");
        foreach (var question in plan.Questions)
        {
            var name = question.Question.Name;
            var category = question.Category.Value;
            if (question.IsImported)
            {
                writer.WriteLine($"  - import {name} into '{category}'");
                continue;
            }
            var existingId = question.ExistingQuestion.ValueOrThrow.Value;
            writer.WriteLine($"  - reuse  {name} (question {existingId} in '{category}')");
        }
    }

    private static void WriteQuiz(ApplyPlan plan, TextWriter writer)
    {
        var settings = plan.Request.Settings;
        writer.WriteLine($"Moodle Quiz: create '{plan.QuizTitle}'");
        var section = plan.Section.HasValue
            ? plan.Section.ValueOrThrow.Describe()
            : $"unresolved ({plan.Request.Section.Describe()})";
        writer.WriteLine($"  section: {section}");
        if (settings.RandomQuestionsPerCategory.HasValue)
        {
            var count = settings.RandomQuestionsPerCategory.ValueOrThrow.Value;
            var categories = plan.QuestionCategories().Count;
            writer.WriteLine($"  questions: {count} random from each of {categories} category(ies)");
        }
        else
        {
            writer.WriteLine($"  questions: all {plan.Questions.Count}");
        }
        var timeLimit = settings.TimeLimit.HasValue
            ? settings.TimeLimit.ValueOrThrow.Value.ToString("c", CultureInfo.InvariantCulture)
            : "none";
        writer.WriteLine($"  time limit: {timeLimit}");
        writer.WriteLine($"  opens: {FormatTime(settings.OpenTime)}; closes: {FormatTime(settings.CloseTime)}");
        var attempts = settings.Attempts == QuizAttemptLimit.Unlimited
            ? "unlimited"
            : settings.Attempts.Value.ToString(CultureInfo.InvariantCulture);
        if (settings.Attempts == QuizAttemptLimit.Single)
        {
            writer.WriteLine($"  attempts: {attempts}");
        }
        else
        {
            writer.WriteLine($"  attempts: {attempts}; grade method: {settings.GradeMethod}");
        }
        writer.WriteLine($"  shuffle answers: {settings.ShuffleAnswers}; shuffle questions: {settings.ShuffleQuestions}");
        var maximumGrade = settings.MaximumGrade.HasValue
            ? settings.MaximumGrade.ValueOrThrow.Value.ToString(CultureInfo.InvariantCulture)
            : "Moodle default";
        var reviewOptions = settings.ReviewOptions.HasValue ? "configured" : "site defaults";
        writer.WriteLine($"  maximum grade: {maximumGrade}; review options: {reviewOptions}");
    }

    private static string FormatTime(OptionalMoodleWallClockTime time)
    {
        if (!time.HasValue)
        {
            return "not set";
        }
        return time.ValueOrThrow.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }
}
