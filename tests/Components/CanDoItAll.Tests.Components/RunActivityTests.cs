using CanDoItAll.AppComponents;

namespace CanDoItAll.Tests.Components;

public sealed class RunActivityTests {
    [Fact]
    public void History_filters_before_cost_aggregation_and_paging() {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var rows = Enumerable.Range(0, RunActivityQuery.PageSize + 1)
            .Select(i => new RunActivityItem(Guid.NewGuid(), i == 0 ? first : second, "Intake", "Completed",
                DateTimeOffset.UnixEpoch, 10, i == 0 ? null : 1m, Incomplete: i == 2)).ToList();
        rows.Add(new(Guid.NewGuid(), first, "Other", "Running", DateTimeOffset.UnixEpoch, 50, 100m));

        var query = new RunActivityQuery("intake", 7, 3, false);
        var page = RunActivityPage.From(rows, query, "Own runs");
        Assert.Equal(2, page.Pages);
        Assert.Equal(2, page.Page);
        Assert.Equal(rows[^2], Assert.Single(page.Items));
        Assert.Equal(2, page.MissingCost);
        Assert.Equal((decimal)RunActivityQuery.PageSize, page.Cost);
        Assert.Equal(10L * (RunActivityQuery.PageSize + 1), page.Tokens);

        var analysis = RunActivityPage.From(rows, query with { Analytics = true }, "Own runs");
        Assert.Equal(page.Total, analysis.Items.Count);
        Assert.Equal(2, analysis.Items.Select(item => item.DefinitionId).Distinct().Count());
        Assert.Equal(page.Cost, analysis.Cost);
    }

    [Fact]
    public void Missing_evidence_is_distinct_from_zero_usage() {
        var run = new RunActivityItem(Guid.NewGuid(), Guid.NewGuid(), "Build", "Running", DateTimeOffset.UnixEpoch, null, null);
        var missing = RunActivityPage.From([run], new(run.RunId.ToString("D"), 1, 1, false), "Own runs");
        Assert.Equal(1, missing.Total);
        Assert.Null(missing.Cost);
        Assert.Null(missing.Tokens);
        Assert.Equal(1, missing.MissingCost);

        var actual = RunActivityPage.From([run with { Tokens = 0, Cost = 0m }], new("running", 1, 1, false), "Own runs");
        Assert.Equal(0m, actual.Cost);
        Assert.Equal(0L, actual.Tokens);
        Assert.Equal(0, actual.MissingCost);
    }
}
