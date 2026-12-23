using CanDoItAll.Modules.Prompts;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptBatchExecutionTests {
    private readonly PromptGalleryTestSupport.TestDbContextFactory factory = PromptGalleryTestSupport.CreateFactory(nameof(PromptBatchExecutionTests));
    private readonly Access access = new();
    private readonly Invoker invoker = new();
    private readonly PromptGalleryTestSupport.FixedClock clock = new();
    private PromptTestSuiteService Suites => new(factory, access, PromptGalleryObservationTestSupport.Create(), clock);
    private PromptExperiments Runs => new(factory, access, Suites, clock, NullLogger<PromptExperiments>.Instance, invoker);

    private async Task<PromptExperimentPlan> PlanAsync(int count = 2) {
        var id = Guid.NewGuid();
        var cases = Enumerable.Range(1, count).Select(index => new PromptTestCase(Guid.NewGuid(), $"Case {index}",
            [new("yes", PromptAnswerGrade.Correct)])).ToArray();
        var saved = await Suites.SaveAsync(new(id, 0, new("Batch", cases)));
        await Suites.PublishAsync(new(id, saved.Summary.Revision));
        return new(Guid.NewGuid(), id, 1, cases.Select(item => item.CaseId).ToArray(), [new(invoker.Chat)],
            Mode: PromptExperimentMode.OpenAiBatch, BudgetUsd: 1, MaxOutputTokens: 64);
    }

    [Fact]
    public async Task Enforces_full_run_reservation_and_never_uses_an_unpriced_or_incompatible_route() {
        var plan = await PlanAsync();
        foreach (var variant in new[] {
            plan with { BudgetUsd = null }, plan with { BudgetUsd = -1 }, plan with { BudgetUsd = 0 },
            plan with { BudgetUsd = 0.99m }, plan with { Repeats = 2 }, plan with { MaxOutputTokens = 4097 },
            plan with { MaxOutputTokens = 15 }, plan with { Mode = PromptExperimentMode.LocalBatch },
            plan with { Mode = (PromptExperimentMode)99 }, plan with { Mode = PromptExperimentMode.Managed, BudgetUsd = 0.99m },
            plan with { Candidates = [new(invoker.Chat), new(invoker.Chat, "Answer briefly.")] }
        }) {
            await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.PlanAsync(variant, default));
        }
        var large = await PlanAsync(13);
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.PlanAsync(large with { Repeats = 10, BudgetUsd = 100 }, default));
        invoker.Price = null;
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.PlanAsync(plan, default));
        Assert.Empty(await Runs.ListAsync(plan.SuiteId, plan.Version, default));
        Assert.Equal(0, invoker.Uploads);
    }

    [Fact]
    public async Task Consent_selection_cost_and_owner_are_checked_before_upload() {
        var plan = await PlanAsync();
        var planned = await Runs.PlanAsync(plan, default);
        Assert.Equal(new PromptExperimentBudget(1, 1, 0, 1, 0), planned.Budget);
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.AdvanceAsync(new(plan.RunId, false, 2), default));
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.AdvanceAsync(new(plan.RunId, true, 1), default));
        invoker.Price = 0.4m;
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.AdvanceAsync(new(plan.RunId, true, 2), default));
        invoker.Price = 0.5m;
        access.Owner = "other";
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.AdvanceAsync(new(plan.RunId, true, 2), default));
        Assert.Equal(0, invoker.Uploads);
    }

    [Fact]
    public async Task Concurrent_advances_upload_and_submit_once_then_reconcile_by_id_before_cleanup() {
        var plan = await PlanAsync();
        await Runs.PlanAsync(plan, default);
        invoker.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        await invoker.UploadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try {
            var concurrent = await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
            Assert.Equal(PromptRemotePhase.Uploading, concurrent.Remote?.Phase);
        } finally {
            invoker.Gate.SetResult();
        }
        Assert.Equal(PromptRemotePhase.Running, (await first).Remote?.Phase);
        access.Owner = "other";
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.CancelAsync(plan.RunId, default));
        access.Owner = "owner";
        invoker.FailCleanup = true;
        var result = await Runs.AdvanceAsync(new(plan.RunId, false), default);
        Assert.True(result.Remote is { Terminal: true, CleanedUp: false });
        Assert.Equal("yes", result.Positions[0].Response?.Text);
        Assert.Equal("no", result.Positions[1].Response?.Text);
        Assert.Equal(new PromptExperimentBudget(1, 1, 0.1m, 0.5m, 1), result.Budget);
        invoker.FailCleanup = false;
        Assert.True((await Runs.AdvanceAsync(new(plan.RunId, false), default)).Remote?.CleanedUp);
        await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.Equal((1, 1, 1, 2), (invoker.Uploads, invoker.Submissions, invoker.Downloads, invoker.Cleanups));
    }

    [Fact]
    public async Task A_rejected_submission_discards_the_upload_without_reserving_spend_or_retrying() {
        var plan = await PlanAsync();
        await Runs.PlanAsync(plan, default);
        invoker.SubmissionFailure = new PromptBatchRejectedException();
        var result = await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.True(result.Remote is { Phase: PromptRemotePhase.Failed, Terminal: true, CleanedUp: true });
        Assert.All(result.Positions, row => Assert.Equal(PromptAttemptState.Failed, row.State));
        Assert.Equal(new PromptExperimentBudget(1, 1, 0, 0, 0), result.Budget);
        await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.Equal((1, 1, 1), (invoker.Uploads, invoker.Submissions, invoker.Cleanups));
    }

    [Fact]
    public async Task Unknown_delivery_never_replays_and_keeps_the_reservation() {
        var plan = await PlanAsync();
        await Runs.PlanAsync(plan, default);
        invoker.SubmissionFailure = new IOException();
        var result = await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.Equal(PromptRemotePhase.Uncertain, result.Remote?.Phase);
        Assert.All(result.Positions, row => Assert.Equal(PromptAttemptState.Uncertain, row.State));
        Assert.Equal(new PromptExperimentBudget(1, 1, 0, 1, 2), result.Budget);
        await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        await Runs.CancelAsync(plan.RunId, default);
        Assert.Equal((1, 1, 0), (invoker.Uploads, invoker.Submissions, invoker.Cleanups));
    }

    [Fact]
    public async Task A_policy_block_stops_the_entire_upload_and_releases_its_reservation() {
        var plan = await PlanAsync();
        await Runs.PlanAsync(plan, default);
        invoker.Block = true;
        var result = await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.True(result.Remote is { Terminal: true, CleanedUp: true });
        Assert.All(result.Positions, row => Assert.Equal(PromptAttemptState.Blocked, row.State));
        Assert.Equal(0m, result.Budget?.ReservedUsd);
        Assert.Equal(0, invoker.Submissions);
    }

    [Fact]
    public async Task Cancelling_a_job_reconciles_billed_work_and_cancels_only_the_unprocessed_part() {
        var plan = await PlanAsync();
        await Runs.PlanAsync(plan, default);
        await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        var result = await Runs.CancelAsync(plan.RunId, default);
        Assert.Equal(PromptRemotePhase.Cancelled, result.Remote?.Phase);
        Assert.Equal(PromptAttemptState.Completed, result.Positions[0].State);
        Assert.Equal(PromptAttemptState.Cancelled, result.Positions[1].State);
        Assert.Equal(new PromptExperimentBudget(1, 1, 0.1m, 0, 0), result.Budget);
    }

    [Fact]
    public async Task Bad_result_ids_cannot_overwrite_a_position_and_a_new_read_can_finish_without_replay() {
        var plan = await PlanAsync();
        await Runs.PlanAsync(plan, default);
        await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        invoker.Mismatch = true;
        await Assert.ThrowsAsync<InvalidDataException>(() => Runs.AdvanceAsync(new(plan.RunId, false), default));
        var pending = await Runs.GetAsync(plan.RunId, null, default);
        Assert.All(pending.Positions, row => Assert.Equal(PromptAttemptState.InFlight, row.State));
        Assert.Equal(0, invoker.Cleanups);
        invoker.Mismatch = false;
        Assert.True((await Runs.AdvanceAsync(new(plan.RunId, false), default)).Remote?.CleanedUp);
        Assert.Equal((1, 1, 2, 1), (invoker.Uploads, invoker.Submissions, invoker.Downloads, invoker.Cleanups));
    }

    [Fact]
    public async Task Managed_work_uses_frozen_token_limits_and_retains_uncertain_amounts() {
        var plan = (await PlanAsync()) with { Mode = PromptExperimentMode.Managed };
        await Runs.PlanAsync(plan, default);
        var one = await Runs.AdvanceAsync(new(plan.RunId, true), default);
        Assert.Equal(new PromptExperimentBudget(1, 1, 0.1m, 0.5m, 0), one.Budget);
        Assert.Equal(64, invoker.ReceivedLimit);
        var cancelled = await Runs.CancelAsync(plan.RunId, default);
        Assert.Equal(new PromptExperimentBudget(1, 1, 0.1m, 0, 0), cancelled.Budget);
        Assert.Equal(0, invoker.Uploads);
    }

    [Fact]
    public async Task A_zero_budget_local_batch_uses_one_multi_input_call_and_preserves_order() {
        var plan = (await PlanAsync()) with {
            Mode = PromptExperimentMode.LocalBatch, Candidates = [new(invoker.Local)], BudgetUsd = 0
        };
        await Runs.PlanAsync(plan, default);
        var report = await Runs.AdvanceAsync(new(plan.RunId, true, 128), default);
        Assert.Equal(new PromptExperimentBudget(0, 0, 0, 0, 0), report.Budget);
        Assert.Equal(["Case 1", "Case 2"], report.Positions.Select(row => row.Response?.Text));
        Assert.Null(report.Remote);
        Assert.Equal((1, 0), (invoker.LocalCalls, invoker.Uploads));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Durable_cancellation_during_transfer_prevents_a_new_submission_and_reconciles_existing_work(bool submitting) {
        var plan = await PlanAsync();
        await Runs.PlanAsync(plan, default);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (submitting) {
            invoker.SubmissionGate = release;
        } else {
            invoker.Gate = release;
        }
        var advance = Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        try {
            var started = submitting ? invoker.SubmissionStarted : invoker.UploadStarted;
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Runs.CancelAsync(plan.RunId, default);
        } finally {
            release.TrySetResult();
        }
        var report = await advance;
        Assert.True(report.Remote is { Phase: PromptRemotePhase.Cancelled, Terminal: true, CleanedUp: true });
        Assert.Equal(0m, report.Budget?.ReservedUsd);
        Assert.Equal(submitting ? 0.1m : 0m, report.Budget?.SpentUsd);
        await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.Equal(1, invoker.Uploads);
        Assert.Equal(submitting ? 1 : 0, invoker.Submissions);
        Assert.Equal(submitting ? 1 : 0, invoker.Downloads);
        Assert.Equal(1, invoker.Cleanups);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pricing_change_after_upload_requires_reconfirmation_and_fresh_authorization_without_reupload(bool blocked) {
        var plan = await PlanAsync();
        await Runs.PlanAsync(plan, default);
        invoker.AfterUpload = () => invoker.Price = 0.4m;
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.AdvanceAsync(new(plan.RunId, true, 2), default));
        Assert.Equal(PromptRemotePhase.Uploaded, (await Runs.GetAsync(plan.RunId, null, default)).Remote?.Phase);
        Assert.Equal((1, 1, 0), (invoker.Preparations, invoker.Uploads, invoker.Submissions));
        invoker.Price = 0.5m;
        invoker.Block = blocked;
        await Assert.ThrowsAsync<PromptTestSuiteException>(() => Runs.AdvanceAsync(new(plan.RunId, false, 2), default));
        var report = await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.Equal(blocked ? PromptRemotePhase.Failed : PromptRemotePhase.Running, report.Remote?.Phase);
        Assert.Equal((2, 1, blocked ? 0 : 1), (invoker.Preparations, invoker.Uploads, invoker.Submissions));
        Assert.Equal(blocked ? 1 : 0, invoker.Cleanups);
        if (blocked) {
            Assert.All(report.Positions, row => Assert.Equal(PromptAttemptState.Blocked, row.State));
            Assert.Equal(0m, report.Budget?.ReservedUsd);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Managed_reservation_is_released_only_for_confirmed_non_delivery(bool notSent) {
        var plan = (await PlanAsync()) with { Mode = PromptExperimentMode.Managed };
        await Runs.PlanAsync(plan, default);
        invoker.ManagedFailure = notSent ? new PromptExperimentNotSentException() : new IOException();
        var report = await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.All(report.Positions, row => Assert.Equal(notSent ? PromptAttemptState.Failed : PromptAttemptState.Uncertain, row.State));
        Assert.Equal(notSent ? 0m : 1m, report.Budget?.ReservedUsd);
        Assert.Equal(notSent ? 0 : 2, report.Budget?.UnknownCosts);
        await Runs.AdvanceAsync(new(plan.RunId, true, 2), default);
        Assert.Equal(2, invoker.ManagedCalls);
    }

    private sealed class Access : IPromptTestSuiteAccess {
        public string Owner { get; set; } = "owner";
        public ValueTask<PromptTestSuiteOwner> RequireAsync(bool write, CancellationToken cancellationToken)
            => ValueTask.FromResult(new PromptTestSuiteOwner(Owner, new(PromptActorKind.User, Owner)));
    }

    private sealed class Invoker : IPromptExperimentInvoker, IPromptBatchInvoker {
        public PromptExperimentTarget Chat { get; } = new(Guid.NewGuid(), "Remote", "A", PromptExperimentMethod.Chat, "A1", false,
            SupportsOpenAiBatch: true, SupportsBudget: true);
        public PromptExperimentTarget Local { get; } = new(Guid.Empty, "Local", "B", PromptExperimentMethod.Pattern, "B1", false,
            SupportsLocalBatch: true, SupportsBudget: true);
        public decimal? Price { get; set; } = 0.5m;
        public int? ReceivedLimit { get; private set; }
        public int LocalCalls { get; private set; }
        public int Uploads { get; private set; }
        public int Submissions { get; private set; }
        public int Downloads { get; private set; }
        public int Cleanups { get; private set; }
        public TaskCompletionSource UploadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? Gate { get; set; }
        public Exception? SubmissionFailure { get; set; }
        public TaskCompletionSource SubmissionStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? SubmissionGate { get; set; }
        public Action? AfterUpload { get; set; }
        public int Preparations { get; private set; }
        public Exception? ManagedFailure { get; set; }
        public int ManagedCalls => managedCalls;
        private int managedCalls;
        public bool Block { get; set; }
        public bool Mismatch { get; set; }
        public bool FailCleanup { get; set; }

        public Task<IReadOnlyList<PromptExperimentTarget>> TargetsAsync(CancellationToken token)
            => Task.FromResult<IReadOnlyList<PromptExperimentTarget>>([Chat, Local]);

        public Task<PromptExperimentResponse> InvokeAsync(PromptExperimentInput input, CancellationToken token) {
            Interlocked.Increment(ref managedCalls);
            if (ManagedFailure is not null) {
                throw ManagedFailure;
            }
            ReceivedLimit = input.MaxOutputTokens;
            return Task.FromResult(new PromptExperimentResponse("yes", CostUsd: 0.1m));
        }

        public Task<decimal?> EstimateCeilingAsync(PromptBatchContext context, bool remote, IReadOnlyList<string> inputs,
            CancellationToken token) => Task.FromResult(Price);

        public Task<IReadOnlyList<PromptBatchOutcome>> EvaluateLocalAsync(IReadOnlyList<PromptExperimentInput> inputs,
            CancellationToken token) {
            LocalCalls++;
            return Task.FromResult<IReadOnlyList<PromptBatchOutcome>>(inputs.Reverse().Select(item =>
                new PromptBatchOutcome(item.OperationId, PromptAttemptState.Completed, new(item.Input, CostUsd: 0))).ToArray());
        }

        public Task<PromptRemotePreparation> PrepareAsync(PromptBatchContext context, IReadOnlyList<PromptExperimentInput> inputs,
            CancellationToken token) {
            Preparations++;
            return Block ? throw new PromptExperimentBlockedException()
                : Task.FromResult(new PromptRemotePreparation(UploadAsync, SubmitAsync));
        }

        private async Task<PromptRemoteHandle> UploadAsync(CancellationToken token) {
            Uploads++;
            UploadStarted.SetResult();
            if (Gate is not null) {
                await Gate.Task.WaitAsync(token);
            }
            AfterUpload?.Invoke();
            return new("file", "binding");
        }

        private async Task<PromptRemoteProgress> SubmitAsync(PromptRemoteHandle upload, CancellationToken token) {
            Submissions++;
            SubmissionStarted.SetResult();
            if (SubmissionGate is not null) {
                await SubmissionGate.Task.WaitAsync(token);
            }
            if (SubmissionFailure is not null) {
                throw SubmissionFailure;
            }
            return new(PromptRemotePhase.Running, upload with { JobId = "job" });
        }

        public Task<PromptRemoteProgress> RefreshAsync(PromptBatchContext context, PromptRemoteHandle job, bool cancel, CancellationToken token)
            => Task.FromResult(new PromptRemoteProgress(cancel ? PromptRemotePhase.Cancelled : PromptRemotePhase.Completed, job,
                cancel ? 1 : 2));

        public Task<IReadOnlyList<PromptBatchOutcome>> ResultsAsync(PromptBatchContext context, PromptRemoteProgress progress,
            IReadOnlyList<Guid> ids, CancellationToken token) {
            Downloads++;
            return Task.FromResult<IReadOnlyList<PromptBatchOutcome>>([
                progress.Phase == PromptRemotePhase.Cancelled ? new(ids[1], PromptAttemptState.Cancelled)
                    : new(Mismatch ? Guid.NewGuid() : ids[1], PromptAttemptState.Completed, new("no")),
                new(ids[0], PromptAttemptState.Completed, new("yes", CostUsd: 0.1m))
            ]);
        }

        public Task CleanupAsync(PromptBatchContext context, PromptRemoteProgress progress, CancellationToken token) {
            Cleanups++;
            return FailCleanup ? throw new IOException() : Task.CompletedTask;
        }
    }
}
