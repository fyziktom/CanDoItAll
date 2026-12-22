using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Prompts.Components;
using CanDoItAll.Prompts.UI.Gallery;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Prompts;

public sealed class PromptExperimentHostTests {
    [Fact]
    public void Remote_planning_rejects_unsupported_targets_unbounded_input_and_invalid_money_or_token_limits() {
        using var context = Context(new Runs());
        var cut = Configure(context);
        cut.Find(Id("mode-OpenAiBatch")).Click();
        cut.Find(Id("target")).Change("1");
        cut.Find(Id("budget-input")).Input("0.25");
        Assert.Contains("does not support", cut.Find(Id("plan-error")).TextContent);
        Assert.True(cut.Find(Id("plan")).HasAttribute("disabled"));
        cut.Find(Id("target")).Change("0");
        Assert.False(cut.Find(Id("plan")).HasAttribute("disabled"));
        foreach (var value in new[] { "", " ", "-1", "1,000", "1e2", ".", "1.", "0.12345678901234567890123456789" }) {
            cut.Find(Id("budget-input")).Input(value);
            Assert.True(cut.Find(Id("plan")).HasAttribute("disabled"));
        }
        cut.Find(Id("budget-input")).Input("0.000000001");
        foreach (var value in new[] { "", "15", "4097" }) {
            cut.Find(Id("output-limit")).Input(value);
            Assert.True(cut.Find(Id("plan")).HasAttribute("disabled"));
        }
        cut.Find(Id("output-limit")).Input("16");
        Assert.False(cut.Find(Id("plan")).HasAttribute("disabled"));
        cut.Find(Id("repeats")).Change("6");
        Assert.Contains("128", cut.Find(Id("plan-error")).TextContent);
        Assert.Empty(cut.FindAll(Id("parallelism")));
        cut.Find(Id("mode-Managed")).Click();
        var editor = cut.FindComponent<PromptExperimentSurface>().Instance.Editor;
        Assert.Equal(0.000000001m, editor.CreatePlan().BudgetUsd);
        Assert.Equal(16, editor.CreatePlan().MaxOutputTokens);
        Assert.NotNull(cut.Find(Id("parallelism")));
    }

    [Fact]
    public void Local_batches_preserve_free_only_consent_and_slice_more_than_128_predictions_without_changing_mode() {
        var service = new Runs();
        using var context = Context(service);
        var cut = Configure(context);
        cut.Find(Id("target")).Change("1");
        cut.Find(Id("mode-LocalBatch")).Click();
        cut.Find(Id("budget-input")).Input("0");
        cut.Find(Id("repeats")).Change("6");
        Assert.Contains("144 predictions", cut.Find(Id("planned-count")).TextContent);
        Assert.Contains("semantic", cut.Markup, StringComparison.OrdinalIgnoreCase);
        cut.Find(Id("plan")).Click();
        Assert.Empty(service.Calls);
        Assert.Equal(PromptExperimentMode.LocalBatch, service.Report.Plan.Mode);
        Assert.Equal(0m, service.Report.Plan.BudgetUsd);
        Assert.Equal("Test 24", cut.Find(Id("partitions")).TextContent.Trim());
        Assert.Contains("entire batch", cut.Find(Id("batch-timing")).TextContent);
        Assert.Contains("Limit USD 0", cut.Find(Id("budget")).TextContent);
        Assert.True(cut.Find(Id("all")).HasAttribute("disabled"));
        cut.Find(Id("consent")).Change(true);
        cut.Find(Id("all")).Click();
        Assert.Equal(new[] { 128, 16 }, service.Calls.Select(item => item.MaximumCalls));
        Assert.All(service.Calls, item => Assert.True(item.ConfirmTransferAndCost));
        Assert.Empty(cut.FindAll(Id("advance")));
        Assert.Contains("Completed 144", cut.Find(Id("coverage")).TextContent);
    }

    [Fact]
    public void Upload_requires_fresh_submission_consent_and_remote_reconciliation_never_authorizes_transfer() {
        var service = new Runs();
        using var context = Context(service);
        var cut = Configure(context);
        cut.Find(Id("target")).Change("0");
        cut.Find(Id("mode-OpenAiBatch")).Click();
        cut.Find(Id("budget-input")).Input("1.25");
        cut.Find(Id("plan")).Click();
        Assert.Contains("Plan maximum USD 1", cut.Find(Id("budget")).TextContent);
        Assert.Empty(service.Calls);
        cut.Find(Id("consent")).Change(true);
        cut.Find(Id("advance")).Click();
        Assert.Contains("Uploaded", cut.Find(Id("remote")).TextContent);
        Assert.True(cut.Find(Id("advance")).HasAttribute("disabled"));
        Assert.Empty(cut.FindAll(Id("reconcile")));
        cut.Find(Id("consent")).Change(true);
        cut.Find(Id("advance")).Click();
        Assert.Empty(cut.FindAll(Id("consent")));
        Assert.Contains("Submitted", cut.Find(Id("remote")).TextContent);
        cut.Find(Id("reconcile")).Click();
        Assert.Contains("Running", cut.Find(Id("remote")).TextContent);
        Assert.Contains("Reserved USD 0.75", cut.Find(Id("budget")).TextContent);
        Assert.Contains("Confirmed USD 0.25", cut.Find(Id("budget")).TextContent);
        Assert.Contains("Available USD 0.25", cut.Find(Id("budget")).TextContent);
        Assert.Contains("no confirmed price", cut.Find(Id("cost-unknown")).TextContent);
        cut.Find(Id("cancel")).Click();
        Assert.Contains("Cancelling", cut.Find(Id("remote")).TextContent);
        Assert.Empty(cut.FindAll(Id("cancel")));
        cut.Find(Id("reconcile")).Click();
        Assert.Contains("cleanup pending", cut.Find(Id("remote")).TextContent);
        Assert.Contains("Remove remote files", cut.Find(Id("reconcile")).TextContent);
        cut.Find(Id("reconcile")).Click();
        Assert.Contains("files removed", cut.Find(Id("remote")).TextContent);
        Assert.Empty(cut.FindAll(Id("reconcile")));
        Assert.Equal(new[] { true, true, false, false, false }, service.Calls.Select(item => item.ConfirmTransferAndCost));
        Assert.Equal(new[] { 24, 24, 1, 1, 1 }, service.Calls.Select(item => item.MaximumCalls));
    }

    [Fact]
    public void Uncertain_remote_delivery_disables_resubmission_even_when_previously_queued_positions_remain_visible() {
        var service = new Runs { Uncertain = true };
        using var context = Context(service);
        var cut = Configure(context);
        cut.Find(Id("target")).Change("0");
        cut.Find(Id("mode-OpenAiBatch")).Click();
        cut.Find(Id("budget-input")).Input("2");
        cut.Find(Id("plan")).Click();
        cut.Find(Id("consent")).Change(true);
        cut.Find(Id("advance")).Click();
        cut.Find(Id("reload")).Click();
        Assert.NotNull(cut.Find(Id("uncertain")));
        Assert.Empty(cut.FindAll(Id("consent")));
        Assert.Empty(cut.FindAll(Id("advance")));
        Assert.Empty(cut.FindAll(Id("reconcile")));
        Assert.Empty(cut.FindAll(Id("cancel")));
        Assert.Single(service.Calls);
    }

    private static BunitContext Context(Runs service) {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton<IPromptExperiments>(service);
        PromptGalleryUiTestAccess.Register(context.Services);
        return context;
    }

    private static IRenderedComponent<PromptExperimentHost> Configure(BunitContext context) {
        var content = PromptTestSuiteExamples.Create();
        var id = Guid.NewGuid();
        var run = new PromptSuiteRun(new(new(id, content.Title, 2, 1, false, content.Cases.Count, DateTimeOffset.UnixEpoch), content, 1));
        var cut = context.Render<PromptExperimentHost>(parameters => parameters
            .Add(host => host.Run, run).Add(host => host.Version, 1)
            .Add(host => host.SuiteId, id).Add(host => host.AllowEdit, true));
        cut.WaitForElement(Id("configure")).Click();
        return cut;
    }

    private static string Id(string name) => $"[data-testid='experiment-{name}']";

    private sealed class Runs : IPromptExperiments {
        public PromptExperimentReport Report { get; private set; } = default!;
        public List<AdvancePromptExperiment> Calls { get; } = [];
        public bool Uncertain { get; init; }

        public Task<IReadOnlyList<PromptExperimentTarget>> TargetsAsync(CancellationToken token)
            => Task.FromResult<IReadOnlyList<PromptExperimentTarget>>([
                new(Guid.NewGuid(), "Remote", "Chat", PromptExperimentMethod.Chat, "cloud", false, SupportsOpenAiBatch: true, SupportsBudget: true),
                new(Guid.Empty, "Local", "Semantic", PromptExperimentMethod.Semantic, "pilot", false, SupportsLocalBatch: true, SupportsBudget: true)
            ]);

        public Task<IReadOnlyList<PromptExperimentSummary>> ListAsync(Guid suiteId, int version, CancellationToken token)
            => Task.FromResult<IReadOnlyList<PromptExperimentSummary>>([]);

        public Task<PromptExperimentReport> PlanAsync(PromptExperimentPlan plan, CancellationToken token) {
            var slots = plan.CaseIds.SelectMany(id => Enumerable.Range(1, plan.Repeats)
                .Select(repeat => new PromptExperimentPosition(Guid.NewGuid(), id, 0, repeat, PromptAttemptState.Queued, null, null, null, null, 0)));
            var maximum = plan.Mode == PromptExperimentMode.LocalBatch ? 0m : 1m;
            Report = new(plan, DateTimeOffset.UnixEpoch, slots.ToArray(), [], null, new(plan.BudgetUsd, maximum, 0, 0, 0));
            return Task.FromResult(Report);
        }

        public Task<PromptExperimentReport> GetAsync(Guid runId, double? threshold, CancellationToken token)
            => Task.FromResult(Report);

        public Task<PromptExperimentReport> AdvanceAsync(AdvancePromptExperiment request, CancellationToken token) {
            Calls.Add(request);
            if (Report.Plan.Mode == PromptExperimentMode.LocalBatch) {
                var count = Calls.Sum(item => item.MaximumCalls);
                Report = Report with { Positions = Report.Positions.Select((row, index) => index < count
                    ? row with { State = PromptAttemptState.Completed, Response = new("no", CostUsd: 0, RiskScore: 0.1) } : row).ToArray() };
                return Task.FromResult(Report);
            }
            var phase = Uncertain ? PromptRemotePhase.Uncertain : Report.Remote?.Phase switch {
                null => PromptRemotePhase.Uploaded,
                PromptRemotePhase.Uploaded => PromptRemotePhase.Submitted,
                PromptRemotePhase.Submitted => PromptRemotePhase.Running,
                PromptRemotePhase.Cancelling or PromptRemotePhase.Cancelled => PromptRemotePhase.Cancelled,
                _ => throw new InvalidOperationException()
            };
            Report = Report with {
                Budget = new(Report.Plan.BudgetUsd, 1, 0.25m, 0.75m, 1),
                Remote = new(phase, 1, 0, Report.Remote?.Terminal == true, phase == PromptRemotePhase.Cancelled)
            };
            return Task.FromResult(Report);
        }

        public Task<PromptExperimentReport> CancelAsync(Guid runId, CancellationToken token) {
            Report = Report with { Remote = new(PromptRemotePhase.Cancelling, 1, 0, false, false) };
            return Task.FromResult(Report);
        }

        public Task<PromptExperimentReport> ReviewAsync(ReviewPromptExperiment request, CancellationToken token)
            => throw new NotSupportedException();
    }
}
