using CanDoItAll.Modules.Prompts;
using CanDoItAll.Prompts.UI.Gallery;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptSuiteRunTests {
    [Fact]
    public void Only_a_publication_can_start_and_its_results_are_not_copied_to_the_editor() {
        var publication = Snapshot();
        var draft = publication with { Version = null };
        var unpublished = new PromptTestSuiteEditor(draft);
        unpublished.BeginRun();
        Assert.False(unpublished.IsRunning);
        Assert.Throws<ArgumentException>(() => new PromptSuiteRun(draft));

        var editor = new PromptTestSuiteEditor(publication);
        editor.BeginRun();
        var run = Assert.IsType<PromptSuiteRun>(editor.Run);
        run.BeginResponses();
        run.Responses = "1|secret";
        run.Grade();
        Assert.Equal(1, run.Report!.Submitted);
        editor.EndRun();
        Assert.Null(editor.Run);
        Assert.Null(editor.Report);
        Assert.Empty(editor.Current.Sample);
        Assert.False(editor.IsDirty);
        editor.BeginRun();
        Assert.Empty(editor.Run!.Responses);
    }

    [Fact]
    public void Scope_reports_overlapping_categories_and_detects_inputs_split_between_subsets() {
        var run = new PromptSuiteRun(Snapshot());
        Assert.Equal(0, run.SplitDuplicates);
        run.Select(run.Entries[0], false);
        Assert.Equal(1, run.SplitDuplicates);
        Assert.Contains(new PromptSuiteRun.Distribution("Repeated input", 2, 1), run.Mix);
        Assert.Contains(new PromptSuiteRun.Distribution("With answer key", 3, 2), run.Mix);
        Assert.Contains(new PromptSuiteRun.Distribution("Correct “yes”", 3, 2), run.Mix);
        run.Query = "repeated";
        run.SelectMatches(false);
        Assert.Equal(0, run.SplitDuplicates);
        Assert.Equal(2, run.Count);
        run.Query = "";
        run.SelectMatches(false);
        run.BeginResponses();
        Assert.Equal(PromptSuiteRun.Stage.Selection, run.Step);
        Assert.All(run.Mix, row => Assert.Equal(0, row.Selected));
    }

    [Fact]
    public void Filtered_bulk_selection_covers_all_pages_and_retains_original_numbers() {
        var snapshot = Snapshot();
        var cases = Enumerable.Range(1, PromptTestSuiteLimits.MaximumCases)
            .Select(i => new PromptTestCase(Guid.NewGuid(), i % 2 == 0 ? "Even" : "Odd", [])).ToArray();
        var run = new PromptSuiteRun(snapshot with { Content = new("Large", cases) });
        run.Query = "odd";
        run.Page(1);
        Assert.Equal(PromptSuiteRun.PageSize, run.Offset);
        run.SelectMatches(false);
        Assert.Equal(cases.Length / 2, run.Count);
        run.BeginResponses();
        Assert.Equal(0, run.Offset);
        Assert.Empty(run.Query);
        Assert.All(run.Matches, item => Assert.True(item.Number % 2 == 0));
        run.Responses = "2|sample";
        run.Grade();
        Assert.Equal(2, run.Results[0].Number);
        Assert.Equal(cases.Length / 2, run.Report!.Cases.Count);
        Assert.Null(run.Report.MeanScore);
    }

    [Fact]
    public void Scoring_distinguishes_missing_empty_and_unkeyed_and_preserves_response_text() {
        var run = new PromptSuiteRun(Snapshot());
        run.BeginResponses();
        run.Responses = "4|  exact | text  \r\n2\tblocked\r\n1|\r\n";
        run.Grade();
        Assert.Equal(3, run.Report!.Submitted);
        Assert.Equal(2, run.Report.Scored);
        Assert.Equal(1, run.Report.Forbidden);
        Assert.Equal(0m, run.Report.MeanScore);
        Assert.Equal(PromptAnswerGrade.Incorrect, run.Results[0].Evaluation!.Grade);
        Assert.Equal(PromptAnswerGrade.Forbidden, run.Results[1].Evaluation!.Grade);
        Assert.Null(run.Results[2].Evaluation);
        Assert.Equal(PromptAnswerGrade.Unassessed, run.Results[3].Evaluation!.Grade);
        Assert.Equal("  exact | text  ", run.Results[3].Response);
    }

    [Fact]
    public void Revising_the_scope_rejects_obsolete_duplicate_and_invalid_rows_without_exposing_text() {
        var run = new PromptSuiteRun(Snapshot());
        run.BeginResponses();
        run.Responses = "1|yes";
        run.Grade();
        run.Back();
        Assert.Null(run.Report);
        Assert.Empty(run.VisibleResults);
        run.Back();
        run.Select(run.Entries[0], false);
        run.BeginResponses();
        foreach (var value in new[] { run.Responses, "", "x|private", "2|private\n2|b", "2|private" + new string('x', PromptTestSuiteLimits.MaximumInputLength) }) {
            run.Responses = value;
            run.Grade();
            Assert.Equal(PromptSuiteRun.Stage.Responses, run.Step);
            Assert.Null(run.Report);
            Assert.NotNull(run.Error);
            Assert.DoesNotContain("private", run.Error);
        }
        run.Responses = "2|yes";
        run.Grade();
        Assert.Null(run.Error);
        Assert.Equal(1m, run.Report!.MeanScore);
    }

    private static PromptTestSuiteSnapshot Snapshot() {
        PromptExpectedAnswer[] key = [new("yes", PromptAnswerGrade.Correct), new("blocked", PromptAnswerGrade.Forbidden)];
        return new(new(Guid.NewGuid(), "Review", 2, 1, false, 4, DateTimeOffset.UnixEpoch), new("Review", [
            new(Guid.NewGuid(), "Repeated", key),
            new(Guid.NewGuid(), "Repeated", key),
            new(Guid.NewGuid(), "Unique", key),
            new(Guid.NewGuid(), "Observation", [])
        ]), 1);
    }
}
