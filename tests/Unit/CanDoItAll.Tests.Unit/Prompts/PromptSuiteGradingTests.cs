using CanDoItAll.Modules.Prompts;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptSuiteGradingTests {
    private static readonly PromptTestSuiteSnapshot Version = Create();

    [Fact]
    public void Published_order_and_denominators_survive_sparse_out_of_order_responses() {
        var cases = Version.Content.Cases;
        var report = PromptSuiteGrading.Evaluate(Version, new([
            new(cases[4].CaseId, "unkeyed"),
            new(cases[2].CaseId, "blocked"),
            new(cases[1].CaseId, "almost"),
            new(cases[0].CaseId, "yes")
        ]));
        Assert.Equal(Version.Summary.SuiteId, report.SuiteId);
        Assert.Equal(1, report.Version);
        Assert.Equal(cases.Select(item => item.CaseId), report.Cases.Select(item => item.CaseId));
        Assert.Equal(4, report.Submitted);
        Assert.Equal(3, report.Scored);
        Assert.Equal(1, report.Forbidden);
        Assert.Equal(0.5m, report.MeanScore);
        Assert.Null(report.Cases[3].Evaluation);
        Assert.Equal(PromptAnswerGrade.Unassessed, report.Cases[4].Evaluation!.Grade);
    }

    [Fact]
    public void No_grade_is_distinct_from_scoring_zero_for_a_submitted_empty_response() {
        var cases = Version.Content.Cases;
        Assert.Null(PromptSuiteGrading.Evaluate(Version, new([])).MeanScore);
        var unkeyed = PromptSuiteGrading.Evaluate(Version, new([new(cases[4].CaseId, "anything")]));
        Assert.Null(unkeyed.MeanScore);
        var empty = PromptSuiteGrading.Evaluate(Version, new([new(cases[0].CaseId, "")]));
        Assert.Equal(0m, empty.MeanScore);
        Assert.Equal(1, empty.Submitted);
        Assert.Equal(0, empty.Forbidden);
    }

    [Fact]
    public void Ambiguous_invalid_or_excessive_responses_and_drafts_are_rejected() {
        var valid = new PromptCaseResponse(Version.Content.Cases[0].CaseId, "yes");
        GradePromptTestSuite[] requests = [
            new([valid, valid]),
            new([new(Guid.NewGuid(), "yes")]),
            new([valid with { Text = new string('a', PromptTestSuiteLimits.MaximumInputLength + 1) }]),
            new([valid with { Text = null! }]),
            new([null!]),
            new(null!)
        ];
        foreach (var request in requests) {
            var error = Assert.Throws<PromptTestSuiteException>(() => PromptSuiteGrading.Evaluate(Version, request));
            Assert.Equal(PromptTestSuiteFailure.Invalid, error.Failure);
        }
        Assert.Throws<PromptTestSuiteException>(() => PromptSuiteGrading.Evaluate(Version with { Version = null }, new([valid])));
    }

    private static PromptTestSuiteSnapshot Create() {
        PromptExpectedAnswer[] key = [
            new("yes", PromptAnswerGrade.Correct),
            new("almost", PromptAnswerGrade.Partial),
            new("blocked", PromptAnswerGrade.Forbidden)
        ];
        var cases = Enumerable.Range(0, 5)
            .Select(i => new PromptTestCase(Guid.NewGuid(), $"Question {i}", i == 4 ? [] : key)).ToArray();
        return new(new(Guid.NewGuid(), "Assessment", 2, 1, false, cases.Length, DateTimeOffset.UnixEpoch),
            new("Assessment", cases), 1);
    }
}
