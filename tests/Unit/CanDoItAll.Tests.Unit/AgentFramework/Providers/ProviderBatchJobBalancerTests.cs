using System.Collections.Concurrent;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class ProviderBatchJobBalancerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProviderBatchBalancer_never_repeats_inference_after_history_failure(bool wrapped) {
        var provider = CreateProvider("History failure", Guid.NewGuid());
        await using var pool = CreateRuntimePool([provider], new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits> {
            [provider.Id] = ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(5))
        }));
        var calls = 0;
        var result = await new ProviderBatchJobBalancer(pool).ExecuteAsync<int, int>(
            CreateRequest(inputs: CreateInputs(1), providers: [new(provider)],
                policy: new ProviderBatchExecutionPolicy(MaxAttempts: 3)),
            (context, cancellationToken) => {
                calls++;
                var failure = new CanDoItAll.AgentFramework.ProviderHistory.ProviderHistoryException(
                    CanDoItAll.AgentFramework.ProviderHistory.HistoryFailure.Unavailable, "Terminal persistence failed.");
                throw wrapped ? new InvalidOperationException("Invocation failed.", failure) : failure;
            });
        Assert.Equal(1, calls);
        Assert.Equal(1, Assert.Single(result.Items).AttemptCount);
        Assert.Equal(ProviderBatchItemStatus.Failed, result.Items[0].Status);
    }

    [Fact]
    public async Task ProviderBatchBalancer_retries_share_a_stable_checkpointed_history_context() {
        var provider = CreateProvider("History context", Guid.NewGuid());
        await using var pool = CreateRuntimePool([provider], new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits> {
            [provider.Id] = ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(5))
        }));
        var contexts = new List<CanDoItAll.AgentFramework.ProviderHistory.HistoryInvocationContext>();
        var request = CreateRequest(inputs: CreateInputs(1), providers: [new(provider)],
            policy: new ProviderBatchExecutionPolicy(MaxAttempts: 2, PersistenceMode: ProviderBatchPersistenceMode.Checkpointed));
        var result = await new ProviderBatchJobBalancer(pool, new InMemoryProviderBatchJobCheckpointStore()).ExecuteAsync<int, int>(request, (context, cancellationToken) => {
            contexts.Add(context.History);
            if (contexts.Count == 1) {
                throw new ProviderBatchNotSentException();
            }
            return Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(1));
        });
        Assert.True(result.Succeeded);
        Assert.Equal(2, contexts.Count);
        Assert.Same(contexts[0], contexts[1]);
        Assert.Null(contexts[0].Owner);
        Assert.Equal(ProviderBatchHistoryContext.Create(request.JobId, request.Inputs[0].InputId).RequestId, contexts[0].RequestId);
    }

    [Fact]
    public async Task ProviderBatchBalancer_PartitionsItemsAcrossEligibleProviderProfilesByDispatchLimits()
    {
        var fastProvider = CreateProvider("Alpha", Guid.Parse("11111111-1111-1111-1111-111111111111"));
        var slowProvider = CreateProvider("Beta", Guid.Parse("22222222-2222-2222-2222-222222222222"));
        await using var pool = CreateRuntimePool(
            [fastProvider, slowProvider],
            new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits>
            {
                [fastProvider.Id] = ProviderDispatchLimits.Batched(
                    maxBatchSize: 4,
                    maxInFlightBatches: 4,
                    maxQueueDepth: 16,
                    maxQueueDelay: TimeSpan.FromMilliseconds(10),
                    requestTimeout: TimeSpan.FromSeconds(5)),
                [slowProvider.Id] = ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(5))
            }));
        var balancer = new ProviderBatchJobBalancer(pool);

        var plan = await balancer.CreatePlanAsync(CreateRequest(
            inputs: CreateInputs(6),
            providers:
            [
                new ProviderBatchProviderSelection(fastProvider),
                new ProviderBatchProviderSelection(slowProvider)
            ],
            policy: new ProviderBatchExecutionPolicy(MaxTotalParallelism: 8, MaxPerProviderParallelism: 8)));

        Assert.Equal(2, plan.Lanes.Count);
        Assert.Equal(6, plan.Assignments.Count);
        var fastAssignments = plan.Assignments.Count(assignment => assignment.ProviderProfileId == fastProvider.Id);
        var slowAssignments = plan.Assignments.Count(assignment => assignment.ProviderProfileId == slowProvider.Id);
        Assert.True(fastAssignments > slowAssignments);
        Assert.True(slowAssignments > 0);
        Assert.Equal(4, plan.Lanes.Single(lane => lane.ProviderProfileId == fastProvider.Id).PlannedParallelism);
        Assert.Equal(1, plan.Lanes.Single(lane => lane.ProviderProfileId == slowProvider.Id).PlannedParallelism);
    }

    [Fact]
    public async Task ProviderBatchBalancer_ExecutesThroughRuntimePoolAndPreservesCorrelationUsageAndOrder()
    {
        var provider = CreateProvider("Runtime provider", Guid.Parse("33333333-3333-3333-3333-333333333333"));
        await using var pool = CreateRuntimePool(
            [provider],
            new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits>
            {
                [provider.Id] = ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(5))
            }));
        var balancer = new ProviderBatchJobBalancer(pool);
        var correlations = new ConcurrentBag<(Guid InputId, Guid RuntimeCorrelationId)>();

        var result = await balancer.ExecuteAsync<int, int>(
            CreateRequest(
                inputs: CreateInputs(4),
                providers: [new ProviderBatchProviderSelection(provider)],
                policy: new ProviderBatchExecutionPolicy(MaxTotalParallelism: 2, MaxPerProviderParallelism: 2)),
            (context, cancellationToken) =>
            {
                correlations.Add((context.Input.InputId, context.RuntimeContext.CorrelationId));
                var usage = CreateUsageObservation(
                    provider,
                    context.Assignment.Model,
                    context.RuntimeContext.CorrelationId);
                return Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(
                    context.Input.Payload * 10,
                    usage,
                    $"artifact://{context.Input.InputId:N}"));
            });

        Assert.True(result.Succeeded);
        Assert.Equal([10, 20, 30, 40], result.Items.Select(item => item.Value).ToArray());
        Assert.All(result.Items, item =>
        {
            Assert.Equal(ProviderBatchItemStatus.Succeeded, item.Status);
            Assert.Equal(provider.Id, item.ProviderProfileId);
            Assert.NotNull(item.UsageObservation);
            Assert.StartsWith("artifact://", item.ResultReference, StringComparison.Ordinal);
        });
        Assert.All(correlations, pair => Assert.Equal(pair.InputId, pair.RuntimeCorrelationId));
    }

    [Fact]
    public async Task ProviderBatchBalancer_CheckpointedRecoverySkipsCompletedItemsAndRetriesFailures()
    {
        var provider = CreateProvider("Checkpoint provider", Guid.Parse("44444444-4444-4444-4444-444444444444"));
        var inputs = CreateInputs(3);
        using var stop = new CancellationTokenSource();
        var jobId = Guid.NewGuid();
        var store = new CheckpointProbe {
            AfterWrite = item => {
                if (item.Status == ProviderBatchItemStatus.Succeeded && item.Sequence == 1) {
                    stop.Cancel();
                }
            }
        };
        await using var pool = SinglePool(provider);
        var balancer = new ProviderBatchJobBalancer(pool, store);
        var request = CreateRequest(jobId, inputs, [new(provider)], new(
            MaxTotalParallelism: 1, MaxAttempts: 2, PersistenceMode: ProviderBatchPersistenceMode.Checkpointed));
        var interrupted = await balancer.ExecuteAsync<int, int>(request, (context, token) =>
            Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(context.Input.Payload, resultReference: "artifact://existing")),
            stop.Token);
        Assert.Single(interrupted.Items, item => item.Status == ProviderBatchItemStatus.Succeeded);
        Assert.Equal(2, interrupted.Items.Count(item => item.Status == ProviderBatchItemStatus.Cancelled));
        var attemptCounts = new ConcurrentDictionary<Guid, int>();
        var result = await balancer.ExecuteAsync<int, int>(request,
            (context, cancellationToken) =>
            {
                var attempt = attemptCounts.AddOrUpdate(context.Input.InputId, 1, (_, count) => count + 1);
                if (context.Input.InputId == inputs[1].InputId && attempt == 1)
                {
                    throw new ProviderBatchNotSentException();
                }

                return Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(context.Input.Payload * 100));
            });

        Assert.Equal(ProviderBatchItemStatus.Recovered, result.Items[0].Status);
        Assert.Equal("artifact://existing", result.Items[0].ResultReference);
        Assert.False(attemptCounts.ContainsKey(inputs[0].InputId));
        Assert.Equal(2, result.Items.Single(item => item.InputId == inputs[1].InputId).AttemptCount);
        Assert.Equal(ProviderBatchItemStatus.Succeeded, result.Items.Single(item => item.InputId == inputs[2].InputId).Status);
        var checkpoints = await store.GetItemCheckpointsAsync(jobId);
        Assert.Equal(3, checkpoints.Count(checkpoint => checkpoint.Status == ProviderBatchItemStatus.Succeeded));
    }

    [Fact]
    public async Task ProviderBatchBalancer_RejectsDisabledUnhealthyModelMismatchAndUnsupportedProviders()
    {
        var disabled = CreateProvider(
            "Disabled",
            Guid.Parse("55555555-5555-5555-5555-555555555555"),
            isEnabled: false);
        var wrongModel = CreateProvider(
            "Wrong model",
            Guid.Parse("66666666-6666-6666-6666-666666666666"),
            suggestedModels: ["other-model"]);
        var unhealthy = CreateProvider(
            "Unhealthy",
            Guid.Parse("77777777-7777-7777-7777-777777777777"),
            healthStatus: "Down");
        var unsupported = CreateProvider(
            "Image only",
            Guid.Parse("88888888-8888-8888-8888-888888888888"),
            kind: ProviderKind.ComfyUi);
        await using var pool = CreateRuntimePool(
            [unsupported],
            new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits>()));
        var balancer = new ProviderBatchJobBalancer(pool);

        var exception = await Assert.ThrowsAsync<ProviderBatchPlanningException>(() => balancer.CreatePlanAsync(CreateRequest(
            inputs: CreateInputs(1),
            providers:
            [
                new ProviderBatchProviderSelection(disabled),
                new ProviderBatchProviderSelection(wrongModel),
                new ProviderBatchProviderSelection(unhealthy, RequireHealthy: true),
                new ProviderBatchProviderSelection(unsupported)
            ],
            policy: new ProviderBatchExecutionPolicy())));

        Assert.Contains(exception.Rejections, rejection => rejection.ReasonCode == ProviderBatchRejectionCodes.ProviderDisabled);
        Assert.Contains(exception.Rejections, rejection => rejection.ReasonCode == ProviderBatchRejectionCodes.ModelMismatch);
        Assert.Contains(exception.Rejections, rejection => rejection.ReasonCode == ProviderBatchRejectionCodes.ProviderUnhealthy);
        Assert.Contains(exception.Rejections, rejection => rejection.ReasonCode == ProviderBatchRejectionCodes.CapabilityUnsupported);
    }

    [Fact]
    public async Task ProviderBatchBalancer_FailFastCancelsPendingDispatchAndRecordsOutcomes()
    {
        var provider = CreateProvider("Fail fast provider", Guid.Parse("99999999-9999-9999-9999-999999999999"));
        await using var pool = CreateRuntimePool(
            [provider],
            new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits>
            {
                [provider.Id] = ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(5))
            }));
        var balancer = new ProviderBatchJobBalancer(pool);
        var dispatchCount = 0;

        var result = await balancer.ExecuteAsync<int, int>(
            CreateRequest(
                inputs: CreateInputs(3),
                providers: [new ProviderBatchProviderSelection(provider)],
                policy: new ProviderBatchExecutionPolicy(
                    MaxTotalParallelism: 1,
                    MaxPerProviderParallelism: 1,
                    FailurePolicy: ProviderBatchFailurePolicy.FailFast)),
            (context, cancellationToken) =>
            {
                Interlocked.Increment(ref dispatchCount);
                throw new InvalidOperationException("fatal provider failure");
            });

        Assert.False(result.Succeeded);
        Assert.Equal(1, dispatchCount);
        Assert.Single(result.Items, item => item.Status == ProviderBatchItemStatus.Failed);
        Assert.Equal(2, result.Items.Count(item => item.Status == ProviderBatchItemStatus.Cancelled));
    }

    [Fact]
    public async Task A_saturated_lane_does_not_hold_a_slot_needed_by_the_other_lane() {
        var a = CreateProvider("Alpha", Guid.NewGuid());
        var b = CreateProvider("Beta", Guid.NewGuid()) with { BaseUrl = "http://localhost:11435" };
        await using var pool = CreateRuntimePool([a, b], new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits>()));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completedB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new ConcurrentQueue<int>();
        var foreground = 0;
        var execute = new ProviderBatchJobBalancer(pool).ExecuteAsync<int, int>(
            CreateRequest(CreateInputs(8), [new(a), new(b)], new(MaxTotalParallelism: 2, MaxPerProviderParallelism: 1)),
            async (ctx, token) => {
                observed.Enqueue(ctx.Input.Sequence);
                if (!ctx.RuntimeContext.Query.IsBackground) {
                    Interlocked.Increment(ref foreground);
                }
                if (ctx.Input.Sequence == 1) {
                    await release.Task.WaitAsync(token);
                }
                if (ctx.Input.Sequence == 8) {
                    completedB.TrySetResult();
                }
                return ProviderBatchDispatchOutcome<int>.FromValue(ctx.Input.Sequence);
            });
        try {
            await completedB.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal([1, 2, 4, 6, 8], observed.ToArray());
        } finally {
            release.TrySetResult();
        }
        var result = await execute;
        Assert.True(result.Succeeded);
        Assert.Equal(0, foreground);
        Assert.Equal(Enumerable.Range(1, 8), result.Items.Select(item => item.Value));
    }

    [Fact]
    public async Task Large_job_keeps_only_permitted_items_in_flight_and_never_writes_transient_checkpoints() {
        var provider = CreateProvider("Bounded", Guid.NewGuid());
        await using var pool = CreateRuntimePool([provider], new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits> {
            [provider.Id] = ProviderDispatchLimits.Unbatched(maxInFlightRequests: 4)
        }));
        var store = new InMemoryProviderBatchJobCheckpointStore();
        var request = CreateRequest(CreateInputs(2048), [new(provider)], new(MaxTotalParallelism: 2, MaxPerProviderParallelism: 4));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var active = 0;
        var excess = 0;
        var run = new ProviderBatchJobBalancer(pool, store).ExecuteAsync<int, int>(request, async (ctx, token) => {
            if (Interlocked.Increment(ref active) > 2) {
                Interlocked.Increment(ref excess);
            }
            if (Interlocked.Increment(ref started) == 2) {
                entered.TrySetResult();
            }
            await release.Task.WaitAsync(token);
            Interlocked.Decrement(ref active);
            return ProviderBatchDispatchOutcome<int>.FromValue(ctx.Input.Payload);
        });
        try {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(2, Volatile.Read(ref started));
        } finally {
            release.TrySetResult();
        }
        var result = await run;
        Assert.True(result.Succeeded);
        Assert.Equal(2048, started);
        Assert.Equal(0, excess);
        Assert.Equal(0, active);
        Assert.Equal(Enumerable.Range(1, 2048), result.Items.Select(item => item.Value));
        Assert.Empty(await store.GetItemCheckpointsAsync(request.JobId));
    }

    [Fact]
    public async Task Cancelling_a_large_backlog_never_starts_waiters_and_returns_the_slot() {
        var provider = CreateProvider("Cancellation", Guid.NewGuid());
        await using var pool = SinglePool(provider);
        using var stop = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var balancer = new ProviderBatchJobBalancer(pool);
        var run = balancer.ExecuteAsync<int, int>(CreateRequest(CreateInputs(1024), [new(provider)], new()),
            async (ctx, token) => {
                Interlocked.Increment(ref calls);
                entered.TrySetResult();
                try {
                    await wait.Task.WaitAsync(token);
                } finally {
                    stopped.TrySetResult();
                }
                return ProviderBatchDispatchOutcome<int>.FromValue(ctx.Input.Payload);
            }, stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await stop.CancelAsync();
        var result = await run.WaitAsync(TimeSpan.FromSeconds(3));
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, calls);
        Assert.Equal(1024, result.Items.Count);
        Assert.All(result.Items, item => Assert.Equal(ProviderBatchItemStatus.Cancelled, item.Status));
        Assert.Equal(1, result.Items.Sum(item => item.AttemptCount));
        var next = await balancer.ExecuteAsync<int, int>(CreateRequest(CreateInputs(1), [new(provider)], new()),
            (ctx, _) => Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(ctx.Input.Payload)));
        Assert.True(next.Succeeded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_success_acknowledgement_never_repeats_a_paid_dispatch(bool persisted) {
        var provider = CreateProvider("Lost acknowledgement", Guid.NewGuid());
        await using var pool = SinglePool(provider);
        var request = CheckpointRequest(provider);
        var store = new CheckpointProbe {
            BeforeWrite = item => FailAt(item, false),
            AfterWrite = item => FailAt(item, true)
        };
        var balancer = new ProviderBatchJobBalancer(pool, store);
        var sends = 0;
        Task<ProviderBatchJobResult<int>> Execute() => balancer.ExecuteAsync<int, int>(request, (_, _) => {
            sends++;
            return Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(1, resultReference: "artifact://paid"));
        });
        var failure = await Assert.ThrowsAsync<ProviderBatchCheckpointUnavailableException>(Execute);
        Assert.DoesNotContain("private", failure.ToString(), StringComparison.Ordinal);
        var saved = Assert.Single(await store.GetItemCheckpointsAsync(request.JobId));
        Assert.Equal(persisted ? ProviderBatchItemStatus.Succeeded : ProviderBatchItemStatus.Running, saved.Status);
        if (persisted) {
            var item = Assert.Single((await Execute()).Items);
            Assert.Equal(ProviderBatchItemStatus.Recovered, item.Status);
            Assert.Equal("artifact://paid", item.ResultReference);
        } else {
            await Assert.ThrowsAsync<ProviderBatchCheckpointConflictException>(Execute);
        }
        Assert.Equal(1, sends);

        void FailAt(ProviderBatchItemCheckpoint item, bool after) {
            if (item.Status == ProviderBatchItemStatus.Succeeded && after == persisted) {
                throw new IOException("private error");
            }
        }
    }

    [Fact]
    public async Task Ambiguous_transport_failure_is_sanitized_and_not_retried_even_after_restart() {
        var provider = CreateProvider("Delivery unknown", Guid.NewGuid());
        await using var pool = SinglePool(provider);
        var store = new InMemoryProviderBatchJobCheckpointStore();
        var request = CheckpointRequest(provider);
        var sends = 0;
        Task<ProviderBatchJobResult<int>> Execute() => new ProviderBatchJobBalancer(pool, store)
            .ExecuteAsync<int, int>(request, (_, _) => {
                sends++;
                throw new IOException("private payload");
            });
        var result = Assert.Single((await Execute()).Items);
        Assert.Equal(ProviderBatchItemStatus.Failed, result.Status);
        Assert.Equal(1, result.AttemptCount);
        Assert.DoesNotContain("private", result.ErrorMessage, StringComparison.Ordinal);
        var saved = Assert.Single(await store.GetItemCheckpointsAsync(request.JobId));
        Assert.Equal(result.ErrorCode, saved.ErrorCode);
        Assert.Equal(result.ErrorMessage, saved.ErrorMessage);
        await Assert.ThrowsAsync<ProviderBatchCheckpointConflictException>(Execute);
        Assert.Equal(1, sends);
    }

    [Fact]
    public async Task Recovery_rejects_a_changed_partition_actor_input_target_or_policy_before_dispatch() {
        var provider = CreateProvider("Recovery", Guid.NewGuid(), suggestedModels: ["batch-model", "alternate"]);
        await using var pool = SinglePool(provider);
        var store = new InMemoryProviderBatchJobCheckpointStore();
        var request = CheckpointRequest(provider);
        var sends = 0;
        Task<ProviderBatchJobResult<int>> Execute(ProviderBatchJobRequest<int> job) =>
            new ProviderBatchJobBalancer(pool, store).ExecuteAsync<int, int>(job, (_, _) => {
                sends++;
                return Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(1, resultReference: "artifact://private"));
            });
        Assert.True((await Execute(request)).Succeeded);
        var input = request.Inputs.Single();
        var owner = request.RecoveryOwner!.Value;
        ProviderBatchJobRequest<int>[] variants = [
            request with { RecoveryOwner = null },
            request with { RecoveryOwner = owner with { ActorId = Guid.NewGuid() } },
            request with { RecoveryOwner = owner with { PartitionId = Guid.NewGuid() } },
            request with { Inputs = [input with { Payload = 9 }] },
            request with { Inputs = [input with { SourceReference = "other" }] },
            request with { Inputs = [input with { Sequence = 100 }] },
            request with { Inputs = [input with { InputId = Guid.NewGuid() }] },
            request with { Inputs = [input, new(Guid.NewGuid(), 2, "other", 4)] },
            request with { Model = "alternate" },
            request with { Policy = request.Policy! with { MaxAttempts = 4 } }
        ];
        foreach (var variant in variants) {
            await Assert.ThrowsAsync<ProviderBatchCheckpointConflictException>(() => Execute(variant));
        }
        var rotated = provider with { BaseUrl = "http://localhost:11437" };
        await using var rotatedPool = SinglePool(rotated);
        await Assert.ThrowsAsync<ProviderBatchCheckpointConflictException>(() =>
            new ProviderBatchJobBalancer(rotatedPool, store).ExecuteAsync<int, int>(
                request with { Providers = [new(rotated)] }, (_, _) => {
                    sends++;
                    throw new InvalidOperationException();
                }));
        Assert.Equal(1, sends);
    }

    [Fact]
    public async Task Checkpoint_claim_is_atomic_against_a_concurrent_runner_with_a_stale_read() {
        var provider = CreateProvider("Claim", Guid.NewGuid());
        await using var pool = SinglePool(provider);
        var store = new CheckpointProbe { SimulateStaleRead = true };
        var request = CheckpointRequest(provider);
        var sends = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ProviderBatchJobResult<int>> Execute() => new ProviderBatchJobBalancer(pool, store)
            .ExecuteAsync<int, int>(request, async (_, token) => {
                Interlocked.Increment(ref sends);
                started.TrySetResult();
                await release.Task.WaitAsync(token);
                return ProviderBatchDispatchOutcome<int>.FromValue(1);
            });
        var first = Execute();
        try {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Assert.ThrowsAsync<ProviderBatchCheckpointConflictException>(Execute);
        } finally {
            release.TrySetResult();
        }
        Assert.True((await first).Succeeded);
        await Assert.ThrowsAsync<ProviderBatchCheckpointConflictException>(Execute);
        Assert.Equal(1, sends);
    }

    [Fact]
    public async Task Unowned_job_can_execute_once_but_cannot_return_saved_results() {
        var provider = CreateProvider("One shot", Guid.NewGuid());
        await using var pool = SinglePool(provider);
        var request = CheckpointRequest(provider) with { RecoveryOwner = null };
        var store = new InMemoryProviderBatchJobCheckpointStore();
        var calls = 0;
        Task<ProviderBatchJobResult<int>> Execute() => new ProviderBatchJobBalancer(pool, store)
            .ExecuteAsync<int, int>(request, (_, _) => {
                calls++;
                return Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(1));
            });
        Assert.True((await Execute()).Succeeded);
        await Assert.ThrowsAsync<ProviderBatchCheckpointConflictException>(Execute);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Opaque_input_requires_an_authoritative_revision_for_recovery() {
        var provider = CreateProvider("Opaque", Guid.NewGuid());
        await using var pool = SinglePool(provider);
        var store = new InMemoryProviderBatchJobCheckpointStore();
        var input = new ProviderBatchInput<byte[]>(Guid.NewGuid(), 1, "artifact://input", [5]);
        var job = new ProviderBatchJobRequest<byte[]>(Guid.NewGuid(), [input], [new(provider)],
            AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat,
            Policy: new(PersistenceMode: ProviderBatchPersistenceMode.Checkpointed)) {
            RecoveryOwner = new(Guid.NewGuid(), Guid.NewGuid())
        };
        var calls = 0;
        Task<ProviderBatchJobResult<int>> Execute(ProviderBatchInput<byte[]> source) =>
            new ProviderBatchJobBalancer(pool, store).ExecuteAsync<byte[], int>(job with { Inputs = [source] }, (_, _) => {
                calls++;
                return Task.FromResult(ProviderBatchDispatchOutcome<int>.FromValue(1));
            });
        await Assert.ThrowsAsync<ArgumentException>(() => Execute(input));
        var snapshot = input with { ContentRevision = Guid.NewGuid() };
        Assert.True((await Execute(snapshot)).Succeeded);
        Assert.Equal(ProviderBatchItemStatus.Recovered, Assert.Single((await Execute(snapshot)).Items).Status);
        await Assert.ThrowsAsync<ProviderBatchCheckpointConflictException>(() => Execute(snapshot with {
            Payload = [9], ContentRevision = Guid.NewGuid()
        }));
        Assert.Equal(1, calls);
    }

    private static ProviderBatchJobRequest<int> CheckpointRequest(ProviderProfile provider) =>
        CreateRequest(CreateInputs(1), [new(provider)], new(
            MaxAttempts: 3, PersistenceMode: ProviderBatchPersistenceMode.Checkpointed));

    private static ProviderRuntimePool SinglePool(ProviderProfile provider) =>
        CreateRuntimePool([provider], new FakeChatDriver(new Dictionary<Guid, ProviderDispatchLimits>()));

    private sealed class CheckpointProbe : IProviderBatchJobCheckpointStore {
        private readonly InMemoryProviderBatchJobCheckpointStore store = new();

        public Action<ProviderBatchItemCheckpoint>? BeforeWrite { get; init; }
        public Action<ProviderBatchItemCheckpoint>? AfterWrite { get; init; }
        public bool SimulateStaleRead { get; init; }

        public Task<IReadOnlyList<ProviderBatchItemCheckpoint>> GetItemCheckpointsAsync(Guid jobId,
            CancellationToken cancellationToken = default) =>
            SimulateStaleRead
                ? Task.FromResult<IReadOnlyList<ProviderBatchItemCheckpoint>>([])
                : store.GetItemCheckpointsAsync(jobId, cancellationToken);

        public async Task UpsertItemCheckpointAsync(ProviderBatchItemCheckpoint checkpoint,
            CancellationToken cancellationToken = default) {
            BeforeWrite?.Invoke(checkpoint);
            await store.UpsertItemCheckpointAsync(checkpoint, cancellationToken);
            AfterWrite?.Invoke(checkpoint);
        }
    }

    private static ProviderBatchJobRequest<int> CreateRequest(
        IReadOnlyList<ProviderBatchInput<int>> inputs,
        IReadOnlyList<ProviderBatchProviderSelection> providers,
        ProviderBatchExecutionPolicy policy)
    {
        return CreateRequest(
            Guid.NewGuid(),
            inputs,
            providers,
            policy);
    }

    private static ProviderBatchJobRequest<int> CreateRequest(
        Guid jobId,
        IReadOnlyList<ProviderBatchInput<int>> inputs,
        IReadOnlyList<ProviderBatchProviderSelection> providers,
        ProviderBatchExecutionPolicy policy)
    {
        return new ProviderBatchJobRequest<int>(
            jobId,
            inputs,
            providers,
            AgentProviderCapabilityKind.ChatCompletion,
            AgentProviderOperationKind.CompleteChat,
            Model: "batch-model",
            Policy: policy) { RecoveryOwner = new(Guid.NewGuid(), Guid.NewGuid()) };
    }

    private static IReadOnlyList<ProviderBatchInput<int>> CreateInputs(int count)
    {
        return Enumerable.Range(1, count)
            .Select(index => new ProviderBatchInput<int>(
                Guid.NewGuid(),
                index,
                $"source://page/{index}",
                index))
            .ToList();
    }

    private static ProviderProfile CreateProvider(
        string name,
        Guid id,
        ProviderKind kind = ProviderKind.Ollama,
        bool isEnabled = true,
        IReadOnlyList<string>? suggestedModels = null,
        string healthStatus = "Healthy")
    {
        return new ProviderProfile(
            id,
            name,
            kind,
            "http://localhost",
            string.Empty,
            "batch-model",
            ProviderTransportKind.ChatCompletions,
            isEnabled,
            SupportsStreaming: false,
            SupportsTools: false,
            PreferFrameworkManagedChatHistory: true,
            SupportsBackgroundResponses: false,
            ConfigurationJson: "{}",
            Notes: string.Empty,
            healthStatus,
            LastCheckedAtUtc: null,
            suggestedModels ?? ["batch-model"]);
    }

    private static ProviderRuntimePool CreateRuntimePool(
        IReadOnlyList<ProviderProfile> providers,
        IAgentProviderDriver driver)
    {
        var descriptors = providers.ToDictionary(
            provider => provider.Id,
            provider => ProviderRuntimeDescriptor.FromProfile(provider));
        var descriptorSource = new DictionaryDescriptorSource(descriptors);
        var factory = new AgentProviderDriverRegistryBuilder()
            .AddDriver(driver)
            .Build();

        return new ProviderRuntimePool(
            descriptorSource,
            new ProviderRuntimeHandleFactory(factory));
    }

    private static ProviderUsageObservation CreateUsageObservation(
        ProviderProfile provider,
        string model,
        Guid correlationId)
    {
        return new ProviderUsageObservation(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            provider.Name,
            provider.Kind,
            model,
            provider.Transport,
            ProviderUsageSourcePhases.AgentRuntime,
            ProviderUsageObservationStatus.Observed,
            InputTokens: 1,
            CachedInputTokens: 0,
            OutputTokens: 1,
            ReasoningTokens: 0,
            TotalTokens: 2,
            ToolCallCount: 0)
        {
            CorrelationId = correlationId.ToString("D")
        };
    }

    private sealed class DictionaryDescriptorSource(
        IReadOnlyDictionary<Guid, ProviderRuntimeDescriptor> descriptors) : IProviderRuntimeDescriptorSource
    {
        public Task<ProviderRuntimeDescriptor> GetRequiredAsync(
            Guid providerProfileId,
            CancellationToken cancellationToken = default)
        {
            if (descriptors.TryGetValue(providerProfileId, out var descriptor))
            {
                return Task.FromResult(descriptor);
            }

            throw new InvalidOperationException($"Missing descriptor for provider '{providerProfileId:D}'.");
        }
    }

    private sealed class FakeChatDriver(
        IReadOnlyDictionary<Guid, ProviderDispatchLimits> limitsByProviderId) : IProviderChatCompletionDriver
    {
        public ProviderKind ProviderKind => ProviderKind.Ollama;

        public IReadOnlySet<AgentProviderCapabilityKind> Capabilities { get; } =
            new HashSet<AgentProviderCapabilityKind> { AgentProviderCapabilityKind.ChatCompletion };

        public ProviderDispatchLimits GetDispatchLimits(ProviderDispatchQuery query)
        {
            return limitsByProviderId.TryGetValue(query.Provider.Id, out var limits)
                ? limits
                : ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(5));
        }

        public Task<ProviderChatCompletionResult> CompleteChatAsync(
            ProviderChatCompletionRequest request,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("Provider batch balancer tests dispatch through the runtime delegate.");
        }
    }
}
