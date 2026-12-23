using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed partial class ProviderSharedDispatchTests {
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);
    private static readonly AgentProviderDriverRegistry Drivers = new([new ProviderHistoryTestDriver()]);
    private const string Model = "history-model";
    private readonly Guid credential = Guid.NewGuid();
    private readonly ProviderProfile profile = ProviderHistoryTestDriver.Provider() with {
        ModelPrices = [new(Model, 2, 1, 4) { CacheWritePerMillionTokensUsd = 3 }], PricingSourceRevision = "before"
    };
    private readonly Reservations store = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runtime_freezes_price_and_matches_one_receipt_to_the_actual_attempt(bool streaming) {
        var prices = profile.ModelPrices.ToArray();
        var provider = profile with { ModelPrices = prices };
        var expected = ProviderExecutionPricing.Freeze(provider.Id, Model, prices, "before");
        var usage = new HistoryUsage(HistoryUsageState.Complete, 1000, 50, 200, 100, 10);
        await using var handle = Handle(provider);
        await handle.DispatchAsync(Request(provider), (context, _) => {
            var transfer = Assert.Single(store.Accepted);
            Assert.Equal(credential, transfer.AccountId);
            Assert.Equal(context.TransferId.Value, transfer.TransferId);
            var item = Assert.Single(transfer.Attempts);
            Assert.Equal(context.AttemptId, item.Id);
            Assert.Equal(item.Id, context.Payload.History.DispatchAttemptId);
            Assert.Equal(.007m, item.Maximum);
            Assert.Equal(expected.ProfileHash, item.TariffHash);
            prices[0] = new(Model, 200, 100, 400);
            if (streaming) {
                context.ReportCompletion(new ProviderChatCompleted(Model, 1000, 50, "stop") { ObservedUsage = usage });
                return Task.FromResult<object>(true);
            }
            return Task.FromResult<object>(new ProviderChatCompletionResult(Model, "done", 1000, 50) { ObservedUsage = usage });
        });
        var settled = await store.Completion.Task.WaitAsync(Guard);
        Assert.True(settled.Sent);
        Assert.Equal(store.Accepted[0].TransferId, settled.Id);
        Assert.Equal("USD", settled.Charge?.Currency);
        Assert.Equal(.0021m, settled.Charge?.Total);
        Assert.Equal(.0021m, Assert.Single(settled.Charge!.Items).Value);
        Assert.Equal(1, store.Released);
    }

    [Fact]
    public void Explicit_free_reported_currency_missing_usage_and_missing_tariff_stay_distinct() {
        var priced = ProviderExecutionPricing.Freeze(profile.Id, Model, profile.ModelPrices, "test");
        var free = ProviderExecutionPricing.Freeze(profile.Id, Model,
            [new(Model, 0, 0, 0) { TariffKind = ProviderTariffKind.ExplicitFree }], "test");
        var missing = ProviderExecutionPricing.Freeze(profile.Id, Model, [], "test");
        var reported = ProviderExecutionPricing.Evaluate(missing, null, null, null, null, false, .03m, "EUR");
        Assert.Equal((ProviderPriceEvidenceKind.ProviderReported, (decimal?).03m, "EUR"),
            (reported.Kind, reported.Amount, reported.Currency));
        var zero = ProviderExecutionPricing.Evaluate(free, null, null, null, null, true);
        Assert.Equal((ProviderPriceEvidenceKind.ExplicitFree, (decimal?)0, "USD"), (zero.Kind, zero.Amount, zero.Currency));
        Assert.Equal(ProviderPriceEvidenceKind.MissingUsage,
            ProviderExecutionPricing.Evaluate(priced, null, null, null, null, true).Kind);
        Assert.Equal(ProviderPriceEvidenceKind.MissingTariff,
            ProviderExecutionPricing.Evaluate(missing, null, null, null, null, true).Kind);
    }

    public enum InvalidInput { UnknownCaller, Legacy, Disabled, Local, EmptyCredential, NoTariff, ZeroUnpriced, NoBound, InvalidRates, Image, WrongCurrency }

    [Theory]
    [InlineData(InvalidInput.UnknownCaller)]
    [InlineData(InvalidInput.Legacy)]
    [InlineData(InvalidInput.Disabled)]
    [InlineData(InvalidInput.Local)]
    [InlineData(InvalidInput.EmptyCredential)]
    [InlineData(InvalidInput.NoTariff)]
    [InlineData(InvalidInput.ZeroUnpriced)]
    [InlineData(InvalidInput.NoBound)]
    [InlineData(InvalidInput.InvalidRates)]
    [InlineData(InvalidInput.Image)]
    [InlineData(InvalidInput.WrongCurrency)]
    public async Task Budget_requires_a_proven_actor_rate_and_ceiling_before_acquiring_a_slot(InvalidInput invalid) {
        var provider = invalid switch {
            InvalidInput.NoTariff => profile with { ModelPrices = [] },
            InvalidInput.ZeroUnpriced => profile with { ModelPrices = [new(Model, 0, 0, 0)] },
            InvalidInput.InvalidRates => profile with { ModelPrices = [new(Model, -1, 0, 1)] },
            _ => profile
        };
        var request = Request(provider);
        if (invalid == InvalidInput.NoBound) {
            store.Resource = store.Resource with { MaximumBillableTokens = null };
        } else if (invalid == InvalidInput.WrongCurrency) {
            store.Resource = store.Resource with { Budget = new(Guid.NewGuid(), "EUR", 1) };
        }
        var payload = invalid switch {
            InvalidInput.UnknownCaller => request.Payload with { History = HistoryInvocationContext.Create() },
            InvalidInput.Legacy => request.Payload with { History = HistoryInvocationContext.Create(caller: new(HistoryAuthenticationKind.LegacyAuthenticated)) },
            InvalidInput.Disabled => request.Payload with { History = HistoryInvocationContext.Create(caller: new(HistoryAuthenticationKind.AuthenticationDisabled)) },
            InvalidInput.Local => request.Payload with { History = HistoryInvocationContext.Create(caller: new(HistoryAuthenticationKind.TrustedLocalOperator)) },
            InvalidInput.EmptyCredential => request.Payload with { History = Actor(Guid.Empty) },
            InvalidInput.Image => request.Payload with { Attachments = [new("pixel", "image/png", [1])] },
            _ => request.Payload
        };
        await using var handle = Handle(provider);
        var calls = 0;
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() =>
            handle.DispatchAsync(request with { Payload = payload }, (_, _) => Task.FromResult(++calls)));
        Assert.Equal(0, calls);
        Assert.Empty(store.Accepted);
        Assert.Equal(0, store.Released);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opaque_relay_batch_and_direct_MAF_gate_cannot_evade_account_or_budget_requirements(bool perAccountOnly) {
        if (perAccountOnly) {
            store.Resource = store.Resource with { Budget = null };
        }
        var gate = new ProviderDispatchLaneGate(Drivers, store);
        await using var handle = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(profile), Drivers, gate);
        var calls = 0;
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() =>
            handle.DispatchAsync(Relay(), (_, _) => Task.FromResult(++calls)));
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() =>
            handle.DispatchAsync(Batch(), (_, _) => Task.FromResult(++calls)));
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => gate.EnterAsync(Request(profile).Query).AsTask());
        Assert.Equal(0, calls);
        Assert.Empty(store.Accepted);
        Assert.Equal(0, gate.GetSnapshot().Active);
    }

    [Fact]
    public async Task Capacity_only_applies_to_relay_body_and_batch_action_even_without_a_billable_caller() {
        store.Resource = store.Resource with { Budget = null, PerAccount = 0 };
        await using var handle = Handle(profile);
        await using var body = await handle.DispatchAsync(Relay(), (_, _) =>
            Task.FromResult(new ProviderInferenceRelayTransportResponse(new HttpResponseMessage(), new MemoryStream())));
        var relay = Assert.Single(store.Accepted);
        Assert.Equal(body.TransferId!.Value.Value, relay.TransferId);
        Assert.Null(relay.AccountId);
        Assert.Empty(relay.Attempts);
        Assert.Equal(0, store.Released);
        var batch = handle.DispatchAsync(Batch(), (_, _) => Task.FromResult(1));
        Assert.False(batch.IsCompleted);
        await body.DisposeAsync();
        Assert.Equal(1, await batch.WaitAsync(Guard));
        Assert.Equal(2, store.Released);
        Assert.True(store.Accepted[1].Background);
        Assert.NotEqual(relay.TransferId, store.Accepted[1].TransferId);
    }

    [Fact]
    public async Task Remote_saturation_or_a_lost_commit_acknowledgement_does_not_send_or_repeat_an_attempt() {
        await using var handle = Handle(profile);
        var calls = 0;
        var request = Request(profile);
        store.Saturated = true;
        await Assert.ThrowsAsync<ProviderDispatchCapacityException>(() =>
            handle.DispatchAsync(request, (_, _) => Task.FromResult(++calls)));
        store.Saturated = false;
        store.LostAcknowledgement = true;
        await Assert.ThrowsAnyAsync<Exception>(() => handle.DispatchAsync(request, (_, _) => Task.FromResult(++calls)));
        Assert.Equal(0, calls);
        Assert.Single(store.Accepted);
        Assert.Equal(0, store.Released);
    }

    [Fact]
    public async Task Failed_final_authorization_confirms_not_sent_and_returns_the_reservation() {
        await using var handle = Handle(profile);
        var request = Request(profile);
        var payload = request.Payload with {
            RevalidateAsync = _ => ValueTask.FromException(new InvalidOperationException("Policy retired."))
        };
        var calls = 0;
        await Assert.ThrowsAnyAsync<Exception>(() => handle.DispatchAsync(request with { Payload = payload },
            async (context, token) => {
                await context.Payload.RevalidateAsync!(token);
                return ++calls;
            }));
        var release = await store.Completion.Task.WaitAsync(Guard);
        Assert.False(release.Sent);
        Assert.Null(release.Charge);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disconnect_holds_the_slot_until_transport_stops_and_records_only_verified_usage(bool receipt) {
        using var caller = new CancellationTokenSource();
        var finish = new TaskCompletionSource<ProviderChatCompletionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var handle = Handle(profile);
        var operation = handle.DispatchAsync(Request(profile), (_, _) => finish.Task, caller.Token);
        try {
            Assert.Single(store.Accepted);
            await caller.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(Guard));
            Assert.False(store.Completion.Task.IsCompleted);
        } finally {
            if (receipt) {
                finish.TrySetResult(new(Model, "late", 1000, 50) { ObservedUsage = new(HistoryUsageState.Complete, 1000, 50, 200, 100) });
            } else {
                finish.TrySetCanceled();
            }
        }
        var release = await store.Completion.Task.WaitAsync(Guard);
        Assert.True(release.Sent);
        Assert.Equal(receipt ? .0021m : (decimal?)null, release.Charge?.Total);
        Assert.Equal(1, store.Released);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task History_failure_is_distinct_from_a_synchronous_failure_inside_an_opaque_driver(bool streaming, bool failHistory) {
        var history = new RecordingProviderHistory { FailBegin = failHistory };
        var driver = new ProviderHistoryTestDriver { OnInvoke = () => throw new IOException("Unknown delivery.") };
        var factory = new HistoryProviderDriverFactory(new AgentProviderDriverRegistry([driver]), history, TimeProvider.System);
        await using var handle = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(profile), factory,
            new ProviderDispatchLaneGate(factory, store));
        var operation = handle.DispatchAsync(Request(profile), async (context, token) => {
            if (streaming) {
                var stream = factory.Resolve<IProviderStreamingChatCompletionDriver>(profile.Kind);
                await foreach (var update in stream.StreamChatAsync(context.Payload, token)) {
                    Assert.Fail("No output was expected.");
                }
            } else {
                await factory.Resolve<IProviderChatCompletionDriver>(profile.Kind).CompleteChatAsync(context.Payload, token);
            }
            return true;
        });
        if (failHistory) {
            await Assert.ThrowsAsync<ProviderHistoryException>(() => operation);
        } else {
            await Assert.ThrowsAsync<IOException>(() => operation);
        }
        var release = await store.Completion.Task.WaitAsync(Guard);
        Assert.Equal(!failHistory, release.Sent);
        Assert.Equal(failHistory ? 0 : 1, driver.Calls);
        Assert.Null(release.Charge);
        Assert.Equal(1, store.Released);
    }

    public enum DispatchFailure { MissingCredential, DeadlineBeforeSend, TimeoutAfterSend }

    [Theory]
    [InlineData(false, DispatchFailure.MissingCredential)]
    [InlineData(true, DispatchFailure.MissingCredential)]
    [InlineData(false, DispatchFailure.DeadlineBeforeSend)]
    [InlineData(true, DispatchFailure.DeadlineBeforeSend)]
    [InlineData(false, DispatchFailure.TimeoutAfterSend)]
    [InlineData(true, DispatchFailure.TimeoutAfterSend)]
    public async Task Only_failures_before_the_http_handoff_return_the_budget(bool streaming, DispatchFailure failure) {
        using var deadline = new CancellationTokenSource();
        using var transport = new ChatTransport(failure);
        using var client = new HttpClient(transport, disposeHandler: false);
        var driver = new OpenAiProviderDriver(client, transport);
        await using var handle = Handle(profile);
        var request = Request(profile);
        var checks = 0;
        var payload = request.Payload with {
            RevalidateAsync = _ => {
                checks++;
                if (failure == DispatchFailure.DeadlineBeforeSend) {
                    deadline.Cancel();
                }
                return ValueTask.CompletedTask;
            }
        };
        var operation = handle.DispatchAsync(request with { Payload = payload }, async (context, token) => {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
            if (streaming) {
                await foreach (var update in driver.StreamChatAsync(context.Payload, timeout.Token)) {
                    if (update is ProviderChatCompleted completed) {
                        context.ReportCompletion(completed);
                    }
                }
            } else {
                context.ReportCompletion(await driver.CompleteChatAsync(context.Payload, timeout.Token));
            }
            return true;
        });
        switch (failure) {
            case DispatchFailure.MissingCredential:
                Assert.Equal("Missing test credential.", (await Assert.ThrowsAsync<InvalidOperationException>(() => operation)).Message);
                break;
            case DispatchFailure.DeadlineBeforeSend:
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
                break;
            case DispatchFailure.TimeoutAfterSend:
                await Assert.ThrowsAsync<TimeoutException>(() => operation);
                break;
        }
        var sent = failure == DispatchFailure.TimeoutAfterSend;
        var settled = await store.Completion.Task.WaitAsync(Guard);
        Assert.Equal(Assert.Single(store.Accepted).TransferId, settled.Id);
        Assert.Equal(failure == DispatchFailure.MissingCredential ? 0 : 1, checks);
        Assert.Equal(sent ? 1 : 0, transport.Calls);
        Assert.Equal(sent, settled.Sent);
        Assert.Null(settled.Charge);
        Assert.Equal(1, store.Released);
    }

    private sealed class ChatTransport(DispatchFailure failure) : HttpMessageHandler, IProviderDriverCredentialResolver {
        public int Calls { get; private set; }

        public ProviderDriverCredential Resolve(ProviderProfile provider) => failure == DispatchFailure.MissingCredential
            ? ProviderDriverCredential.Missing("Missing test credential.")
            : ProviderDriverCredential.Resolved("test-only");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            Calls++;
            throw new TimeoutException("No chat response.");
        }
    }

    [Fact]
    public async Task Queue_allows_a_second_account_a_turn_ahead_of_a_dominant_backlog() {
        var gate = new ProviderDispatchLaneGate(Drivers, store);
        await using var handle = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(profile), Drivers, gate);
        var first = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var original = handle.DispatchAsync(Request(profile), (_, _) => first.Task);
        var order = new List<int>();
        var backlog = Enumerable.Range(0, 14).Select(i => handle.DispatchAsync(Request(profile), (_, _) => {
            order.Add(i);
            return Task.FromResult(i);
        })).ToArray();
        var incoming = Request(profile);
        var alternate = incoming with { Payload = incoming.Payload with { History = Actor(Guid.NewGuid()) } };
        var cold = handle.DispatchAsync(alternate, (_, _) => {
            order.Add(99);
            return Task.FromResult(99);
        });
        first.SetResult(0);
        await Task.WhenAll(backlog.Append(original).Append(cold)).WaitAsync(Guard);
        Assert.Equal(99, order[0]);
        Assert.Equal(16, store.Released);
        Assert.Equal(0, gate.GetSnapshot().Active);
    }

    private ProviderRuntimeHandle Handle(ProviderProfile provider) =>
        new(ProviderRuntimeDescriptor.FromProfile(provider), Drivers, new ProviderDispatchLaneGate(Drivers, store));

    private ProviderRuntimeDispatchRequest<ProviderChatCompletionRequest> Request(ProviderProfile provider) => new(
        new(provider, AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat, Model),
        new(provider, Model, "", [], "input") { History = Actor(credential) });

    private ProviderRuntimeDispatchRequest<ProviderInferenceRelayRequest> Relay() => new(Request(profile).Query,
        new(profile, Model, ProviderInferenceRelayOperation.ChatCompletions, "{}"u8, true, null));

    private ProviderRuntimeDispatchRequest<ProviderRemoteBatchRequest> Batch() => new(
        new(profile, AgentProviderCapabilityKind.RemoteBatch, AgentProviderOperationKind.RemoteBatch, Model) { IsBackground = true },
        new(profile, Model, Guid.NewGuid(), 100, ProviderRemoteBatchAction.Submit));

    private static HistoryInvocationContext Actor(Guid id) =>
        HistoryInvocationContext.Create(caller: new(HistoryAuthenticationKind.ManagedCredential, new ManagedCredentialId(id)));

    private sealed class Reservations : IProviderDispatchReservations {
        public ProviderSharedResource Resource { get; set; } = new(Guid.NewGuid(), 1, 1, new(Guid.NewGuid(), "USD", 1), 1000);
        public bool Saturated { get; set; }
        public bool LostAcknowledgement { get; set; }
        public List<ProviderTransferReservation> Accepted { get; } = [];
        public TaskCompletionSource<(Guid Id, bool Sent, ProviderTransferCharge? Charge)> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Released { get; private set; }
        public ProviderSharedResource? Resolve(Guid providerId) => Resource;

        public Task<bool> TryReserveAsync(ProviderTransferReservation reservation, CancellationToken cancellationToken) {
            if (Saturated) {
                return Task.FromResult(false);
            }
            Accepted.Add(reservation);
            if (LostAcknowledgement) {
                throw new IOException("Commit acknowledgement lost.");
            }
            return Task.FromResult(true);
        }

        public Task ReleaseAsync(Guid transferId, bool sent, ProviderTransferCharge? charge, CancellationToken cancellationToken) {
            Released++;
            Completion.TrySetResult((transferId, sent, charge));
            return Task.CompletedTask;
        }

        public Task<ProviderChargeState> ReconcileAsync(Guid transferId, ProviderTransferCharge charge, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderBudgetBalance> ReadBudgetAsync(Guid budgetId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
