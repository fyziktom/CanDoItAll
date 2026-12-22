using System.ComponentModel;
using System.Text.Json.Serialization;

namespace CanDoItAll.Modules.Prompts;

[Description("Answer grade as a JSON integer. Values are 0 Correct, 1 Acceptable, 2 Partial, 3 Incorrect, 4 Forbidden and 5 Unassessed. Only evaluations can return Unassessed.")]
public enum PromptAnswerGrade {
    Correct,
    Acceptable,
    Partial,
    Incorrect,
    Forbidden,
    Unassessed
}

[Description("Text matching as a JSON integer. Mode 0 compares exact ordinal text. Mode 1 trims outer whitespace on both sides. Mode 2 also ignores case using ordinal comparison.")]
public enum PromptAnswerMatch {
    Exact,
    Trimmed,
    TrimmedIgnoreCase
}

[Description("One alternative in a case's answer key. Alternatives must be distinct under the selected matching mode.")]
public sealed record PromptExpectedAnswer(
    [property: JsonRequired, Description("Nonblank answer text of at most 8192 UTF-16 code units before trimming.")] string Text,
    [property: JsonRequired, Description("Grade assigned when the response matches this alternative. Choose a value from Correct through Forbidden.")] PromptAnswerGrade Grade);

[Description("Evaluation of one response against the case's answer key.")]
public sealed record PromptAnswerEvaluation(
    [property: Description("Matched grade, Incorrect for an unknown response to a keyed case, or Unassessed for an empty key.")] PromptAnswerGrade Grade,
    [property: Description("Correct scores 1, Acceptable 0.8, Partial 0.5, and Incorrect or Forbidden 0. An unassessed response has no score.")] decimal? Score);

public static class PromptAnswerGrading {
    public const int MaximumAnswers = 64;
    public const int MaximumAnswerLength = 8192;

    public static string? Validate(IReadOnlyList<PromptExpectedAnswer> answers, PromptAnswerMatch match)
        => BuildKey(answers, match, out _);

    public static PromptAnswerEvaluation Evaluate(
        IReadOnlyList<PromptExpectedAnswer> answers, PromptAnswerMatch match, string response) {
        ArgumentNullException.ThrowIfNull(response);
        if (BuildKey(answers, match, out var key) is { } error) {
            throw new ArgumentException(error);
        }
        if (key.Count == 0) {
            return new(PromptAnswerGrade.Unassessed, null);
        }

        var grade = key.GetValueOrDefault(Normalize(response, match), PromptAnswerGrade.Incorrect);
        return Score(grade);
    }

    public static PromptAnswerEvaluation Score(PromptAnswerGrade grade) =>
        new(grade, grade switch {
            PromptAnswerGrade.Correct => 1m,
            PromptAnswerGrade.Acceptable => 0.8m,
            PromptAnswerGrade.Partial => 0.5m,
            PromptAnswerGrade.Incorrect or PromptAnswerGrade.Forbidden => 0m,
            PromptAnswerGrade.Unassessed => null,
            _ => throw new ArgumentOutOfRangeException(nameof(grade))
        });

    private static string? BuildKey(IReadOnlyList<PromptExpectedAnswer> answers, PromptAnswerMatch match,
        out Dictionary<string, PromptAnswerGrade> key) {
        key = new(match == PromptAnswerMatch.TrimmedIgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (!Enum.IsDefined(match)) {
            return "Choose a supported answer matching mode.";
        }
        if (answers is null || answers.Count > MaximumAnswers) {
            return $"Provide an answer list with at most {MaximumAnswers} entries.";
        }
        foreach (var answer in answers) {
            if (answer is null || string.IsNullOrWhiteSpace(answer.Text) || answer.Text.Length > MaximumAnswerLength) {
                return $"Each answer must contain text of at most {MaximumAnswerLength} characters.";
            }
            if (!Enum.IsDefined(answer.Grade) || answer.Grade == PromptAnswerGrade.Unassessed) {
                return "Assign a valid grade to each expected answer.";
            }
            if (!key.TryAdd(Normalize(answer.Text, match), answer.Grade)) {
                return "Expected answers must be distinct under the selected matching mode.";
            }
        }
        return null;
    }

    private static string Normalize(string text, PromptAnswerMatch match)
        => match == PromptAnswerMatch.Exact ? text : text.Trim();
}
