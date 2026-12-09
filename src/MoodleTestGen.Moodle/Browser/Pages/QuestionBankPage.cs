using System.Text.Json;
using Selectors = MoodleTestGen.Moodle.Browser.MoodleSelectors.QuestionBank;

namespace MoodleTestGen.Moodle.Browser.Pages;

/// <summary>Lists the questions of one category, including hidden ones, on a single page.</summary>
internal sealed class QuestionBankPage(MoodleBrowserSession session)
{
    public async Task<IReadOnlyList<ExistingQuestion>> ReadAsync(QuestionBankLocation location, MoodleCategoryRef category)
    {
        var url = MoodleUrls.QuestionBank(location, category);
        await session.GotoAsync(relativeUrl: url, expectedPageId: MoodleSelectors.PageIds.QuestionBank);
        if (await session.Page.Locator(Selectors.Pagination).CountAsync() > 0)
        {
            throw new MoodleAutomationException(MoodleProblem.TooManyQuestions, detail: category.ToQueryValue());
        }
        var rows = session.Page.Locator($"{Selectors.Table} > tbody > tr");
        var payload = await rows.EvaluateAllAsync<JsonElement>(Selectors.ReadRowsScript);
        return ParseQuestions(payload, category);
    }

    internal static IReadOnlyList<ExistingQuestion> ParseQuestions(JsonElement payload, MoodleCategoryRef category)
    {
        if (payload.GetProperty("missingNameColumn").GetBoolean())
        {
            throw new MoodleAutomationException(
                MoodleProblem.QuestionNameColumnMissing,
                detail: category.ToQueryValue());
        }
        return payload.GetProperty("rows")
            .EnumerateArray()
            .Select(question => ToExistingQuestion(question, category))
            .ToArray();
    }

    private static ExistingQuestion ToExistingQuestion(JsonElement question, MoodleCategoryRef category)
    {
        var idNumber = question.GetProperty("idNumber").GetString()!;
        var optionalIdNumber = idNumber.Length == 0
            ? OptionalQuestionId.Null
            : OptionalQuestionId.Some(new QuestionId(idNumber));
        var id = new MoodleQuestionId(question.GetProperty("id").GetInt32());
        var name = question.GetProperty("name").GetString()!;
        var isHidden = question.GetProperty("isHidden").GetBoolean();
        return new ExistingQuestion(
            Id: id,
            Name: name,
            IdNumber: optionalIdNumber,
            Category: category,
            IsHidden: isHidden);
    }
}
