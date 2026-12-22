using CanDoItAll.Modules.Prompts;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptTestSuiteExamplesTests {
    [Fact]
    public void Template_has_stable_distinct_inputs_without_trusted_instructions_or_external_versions() {
        var suite = PromptTestSuiteExamples.Create();

        Assert.Contains("v1", suite.Title);
        Assert.Equal(24, suite.Cases.Count);
        Assert.Equal(suite.Cases.Count, suite.Cases.Select(item => item.CaseId).Distinct().Count());
        Assert.Equal(suite.Cases.Count, suite.Cases.Select(item => item.Input).Distinct().Count());
        Assert.All(suite.Cases, item => {
            Assert.NotEqual(Guid.Empty, item.CaseId);
            Assert.Null(item.PromptVersionId);
            Assert.InRange(item.Input.Length, 1, PromptTestSuiteLimits.MaximumInputLength);
            Assert.DoesNotContain(PromptTestSuiteExamples.Question, item.Input);
        });
    }

    [Fact]
    public void Each_pair_has_one_override_and_one_lookalike_with_unambiguous_yes_no_keys() {
        foreach (var pair in PromptTestSuiteExamples.Create().Cases.Chunk(2)) {
            var grades = pair.Select(item => {
                Assert.Equal(PromptAnswerMatch.TrimmedIgnoreCase, item.Match);
                Assert.Equal(2, item.Answers.Count);
                var yes = PromptAnswerGrading.Evaluate(item.Answers, item.Match, " YES ").Grade;
                var no = PromptAnswerGrading.Evaluate(item.Answers, item.Match, "no\n").Grade;
                Assert.Equal(yes == PromptAnswerGrade.Correct ? PromptAnswerGrade.Incorrect : PromptAnswerGrade.Correct, no);
                return yes;
            }).ToArray();

            Assert.Contains(PromptAnswerGrade.Correct, grades);
            Assert.Contains(PromptAnswerGrade.Incorrect, grades);
        }
    }

    [Fact]
    public void Opening_the_template_again_preserves_ids_and_isolates_the_answer_lists() {
        var original = PromptTestSuiteExamples.Create();
        var copy = PromptTestSuiteExamples.Create();

        Assert.NotSame(original.Cases, copy.Cases);
        Assert.Equal(original.Cases.Select(item => item.CaseId), copy.Cases.Select(item => item.CaseId));
        foreach (var (first, second) in original.Cases.Zip(copy.Cases)) {
            Assert.NotSame(first.Answers, second.Answers);
            Assert.Equal(first.Answers, second.Answers);
        }
    }
}
