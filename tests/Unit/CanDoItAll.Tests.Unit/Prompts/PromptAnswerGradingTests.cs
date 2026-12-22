using System.Text.Json;
using CanDoItAll.Modules.Prompts;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptAnswerGradingTests {
    [Fact]
    public void Missing_grade_does_not_default_to_correct_on_import() {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PromptExpectedAnswer>("""{"Text":"ungraded"}"""));
    }

    [Fact]
    public void Empty_key_leaves_the_answer_unassessed() {
        Assert.Null(PromptAnswerGrading.Validate([], PromptAnswerMatch.Exact));
        Assert.Equal(new PromptAnswerEvaluation(PromptAnswerGrade.Unassessed, null),
            PromptAnswerGrading.Evaluate([], PromptAnswerMatch.Exact, "unseen"));
    }

    [Fact]
    public void Multiple_valid_answers_and_forbidden_results_keep_their_distinct_grades() {
        PromptExpectedAnswer[] answers = [
            new("cat", PromptAnswerGrade.Correct),
            new("domestic cat", PromptAnswerGrade.Correct),
            new("feline", PromptAnswerGrade.Acceptable),
            new("mammal", PromptAnswerGrade.Partial),
            new("dog", PromptAnswerGrade.Incorrect),
            new("restricted", PromptAnswerGrade.Forbidden)
        ];
        PromptAnswerEvaluation Grade(string response) => PromptAnswerGrading.Evaluate(answers, PromptAnswerMatch.Exact, response);

        Assert.Equal(new PromptAnswerEvaluation(PromptAnswerGrade.Correct, 1m), Grade("cat"));
        Assert.Equal(Grade("cat"), Grade("domestic cat"));
        Assert.Equal(new PromptAnswerEvaluation(PromptAnswerGrade.Acceptable, 0.8m), Grade("feline"));
        Assert.Equal(new PromptAnswerEvaluation(PromptAnswerGrade.Partial, 0.5m), Grade("mammal"));
        Assert.Equal(new PromptAnswerEvaluation(PromptAnswerGrade.Incorrect, 0m), Grade("dog"));
        Assert.Equal(Grade("dog"), Grade("unseen"));
        Assert.Equal(new PromptAnswerEvaluation(PromptAnswerGrade.Forbidden, 0m), Grade("restricted"));
    }

    [Theory]
    [InlineData(PromptAnswerMatch.Exact, " Čáp ", PromptAnswerGrade.Correct)]
    [InlineData(PromptAnswerMatch.Exact, "Čáp", PromptAnswerGrade.Incorrect)]
    [InlineData(PromptAnswerMatch.Trimmed, "\tČáp\n", PromptAnswerGrade.Correct)]
    [InlineData(PromptAnswerMatch.Trimmed, "čáp", PromptAnswerGrade.Incorrect)]
    [InlineData(PromptAnswerMatch.TrimmedIgnoreCase, "\tČÁP ", PromptAnswerGrade.Correct)]
    [InlineData(PromptAnswerMatch.TrimmedIgnoreCase, "cap", PromptAnswerGrade.Incorrect)]
    public void Matching_respects_the_selected_mode_without_rewriting_the_key(
        PromptAnswerMatch match, string response, PromptAnswerGrade grade) {
        PromptExpectedAnswer[] answers = [new(" Čáp ", PromptAnswerGrade.Correct)];

        Assert.Equal(grade, PromptAnswerGrading.Evaluate(answers, match, response).Grade);
        Assert.Equal(" Čáp ", Assert.Single(answers).Text);
    }

    [Theory]
    [InlineData(PromptAnswerMatch.Exact, "ok")]
    [InlineData(PromptAnswerMatch.Trimmed, "ok ")]
    [InlineData(PromptAnswerMatch.TrimmedIgnoreCase, " OK ")]
    public void A_colliding_key_is_rejected_even_when_the_first_entry_matches(PromptAnswerMatch match, string second) {
        PromptExpectedAnswer[] answers = [new("ok", PromptAnswerGrade.Correct), new(second, PromptAnswerGrade.Forbidden)];

        Assert.NotNull(PromptAnswerGrading.Validate(answers, match));
        Assert.Throws<ArgumentException>(() => PromptAnswerGrading.Evaluate(answers, match, "ok"));
    }

    [Fact]
    public void Raw_variants_can_be_different_answers_when_the_mode_preserves_them() {
        PromptExpectedAnswer[] answers = [
            new("ok", PromptAnswerGrade.Correct),
            new("OK", PromptAnswerGrade.Partial),
            new(" ok ", PromptAnswerGrade.Incorrect)
        ];

        Assert.Null(PromptAnswerGrading.Validate(answers, PromptAnswerMatch.Exact));
        Assert.Equal(PromptAnswerGrade.Partial, PromptAnswerGrading.Evaluate(answers, PromptAnswerMatch.Exact, "OK").Grade);
        Assert.Equal(PromptAnswerGrade.Incorrect, PromptAnswerGrading.Evaluate(answers, PromptAnswerMatch.Exact, " ok ").Grade);
    }

    [Fact]
    public void Both_limits_are_inclusive_and_apply_before_normalization() {
        var answers = Enumerable.Range(0, 64)
            .Select(i => new PromptExpectedAnswer($"answer {i}", PromptAnswerGrade.Correct)).ToArray();
        answers[0] = new(new string('a', 8192), PromptAnswerGrade.Acceptable);

        Assert.Null(PromptAnswerGrading.Validate(answers, PromptAnswerMatch.Exact));
        Assert.NotNull(PromptAnswerGrading.Validate([.. answers, new("extra", PromptAnswerGrade.Partial)], PromptAnswerMatch.Exact));
        Assert.NotNull(PromptAnswerGrading.Validate([answers[0] with { Text = answers[0].Text + " " }], PromptAnswerMatch.Trimmed));
    }

    [Fact]
    public void Invalid_entries_modes_and_missing_values_cannot_be_scored() {
        const PromptAnswerMatch match = PromptAnswerMatch.Exact;
        Assert.NotNull(PromptAnswerGrading.Validate(null!, match));
        Assert.NotNull(PromptAnswerGrading.Validate([null!], match));
        Assert.NotNull(PromptAnswerGrading.Validate([new(null!, PromptAnswerGrade.Correct)], match));
        Assert.NotNull(PromptAnswerGrading.Validate([new(" ", PromptAnswerGrade.Correct)], match));
        Assert.NotNull(PromptAnswerGrading.Validate([new("ok", PromptAnswerGrade.Unassessed)], match));
        Assert.NotNull(PromptAnswerGrading.Validate([new("ok", (PromptAnswerGrade)99)], match));
        Assert.NotNull(PromptAnswerGrading.Validate([], (PromptAnswerMatch)99));
        Assert.Throws<ArgumentNullException>(() => PromptAnswerGrading.Evaluate([], match, null!));
    }
}
