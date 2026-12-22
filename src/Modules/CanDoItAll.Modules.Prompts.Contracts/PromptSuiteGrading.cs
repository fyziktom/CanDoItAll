using System.ComponentModel;
using System.Text.Json.Serialization;

namespace CanDoItAll.Modules.Prompts;

[Description("A single externally supplied response to a case from a published test suite.")]
public sealed record PromptCaseResponse(
    [property: JsonRequired, Description("ID of the case in the selected version. Supply at most one response per case.")] Guid CaseId,
    [property: JsonRequired, Description("Response text of up to 32768 characters. An empty response counts as submitted.")] string Text);

[Description("Responses for one published version. Omit cases without a response.")]
public sealed record GradePromptTestSuite(
    [property: JsonRequired, Description("Up to 1000 responses with at most 1048576 characters in total.")] IReadOnlyList<PromptCaseResponse> Responses);

[Description("Result for a single case. The original input, response and answer key are excluded.")]
public sealed record PromptCaseResult(
    [property: Description("Stable case ID in the requested version.")] Guid CaseId,
    [property: Description("Result for a submitted response, or null when no response was provided.")] PromptAnswerEvaluation? Evaluation);

[Description("Unweighted results for one published suite. Only responses with an answer key enter the mean.")]
public sealed record PromptSuiteReport(
    [property: Description("ID of the evaluated suite.")] Guid SuiteId,
    [property: Description("Evaluated publication number.")] int Version,
    [property: Description("One row per planned case, in the order of the publication.")] IReadOnlyList<PromptCaseResult> Cases,
    [property: Description("Number of supplied responses, including responses without a key.")] int Submitted,
    [property: Description("Number of scored cases, used as the denominator for the mean.")] int Scored,
    [property: Description("Number of responses matching an explicitly forbidden alternative.")] int Forbidden,
    [property: Description("Arithmetic mean of scored cases from zero to one, or null if none were scored.")] decimal? MeanScore);

public static class PromptSuiteGrading {
    public static PromptSuiteReport Evaluate(PromptTestSuiteSnapshot suite, GradePromptTestSuite request) {
        if (suite.Version is not > 0) {
            throw Invalid("Choose a published test suite version.");
        }
        if (request.Responses is null || request.Responses.Count > suite.Content.Cases.Count) {
            throw Invalid("Supply a list with at most one response per case.");
        }

        var responses = new Dictionary<Guid, string>();
        var size = 0;
        foreach (var response in request.Responses) {
            if (response?.Text is null || response.Text.Length > PromptTestSuiteLimits.MaximumInputLength ||
                !responses.TryAdd(response.CaseId, response.Text)) {
                throw Invalid("Supply a unique case ID and a response of at most 32768 characters for each entry.");
            }
            size += response.Text.Length;
            if (size > PromptTestSuiteLimits.MaximumContentLength) {
                throw Invalid("The combined response text exceeds the suite size limit.");
            }
        }

        var results = new List<PromptCaseResult>(suite.Content.Cases.Count);
        foreach (var item in suite.Content.Cases) {
            var evaluation = responses.Remove(item.CaseId, out var response)
                ? PromptAnswerGrading.Evaluate(item.Answers, item.Match, response) : null;
            results.Add(new(item.CaseId, evaluation));
        }
        if (responses.Count != 0) {
            throw Invalid("One or more case IDs are missing from the requested version.");
        }
        return Summarize(suite.Summary.SuiteId, suite.Version.Value, results);
    }

    public static PromptSuiteReport Summarize(Guid suiteId, int version, IReadOnlyList<PromptCaseResult> results) {
        var submitted = 0;
        var scored = 0;
        var forbidden = 0;
        var points = 0m;
        foreach (var result in results) {
            if (result.Evaluation is not { } evaluation) {
                continue;
            }
            submitted++;
            if (evaluation.Grade == PromptAnswerGrade.Forbidden) {
                forbidden++;
            }
            if (evaluation.Score is { } score) {
                scored++;
                points += score;
            }
        }
        return new(suiteId, version, results, submitted, scored, forbidden, scored == 0 ? null : points / scored);
    }

    private static PromptTestSuiteException Invalid(string message) => new(PromptTestSuiteFailure.Invalid, message);
}
