using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Providers;

internal sealed class ProviderSharedDispatchLease(
    IProviderDispatchReservations reservations,
    ProviderTransferReservation reservation,
    ProviderExecutionTariff? tariff) : IAsyncDisposable {
    private IAsyncDisposable? local;
    private ProviderTransferCharge? charge;
    private HistoryAttemptCollection? historyAttempts;
    private enum Delivery { NotSent, Unverified, HandedOff }
    private Delivery delivery;

    internal Guid? AccountId => reservation.AccountId;

    internal static ProviderSharedDispatchLease Prepare<T>(IProviderDispatchReservations reservations,
        ProviderSharedResource resource, ProviderRuntimeDispatchContext<T> context) {
        var history = context.Payload switch {
            ProviderChatCompletionRequest chat => chat.History,
            ProviderDecisionRequest decision => decision.History,
            ProviderImageGenerationRequest image => image.History,
            ProviderSpeechToTextRequest audio => audio.History,
            ProviderTextToSpeechRequest speech => speech.History,
            ProviderModelMaintenanceRequest maintenance => maintenance.History,
            ProviderModelCatalogRequest catalog => catalog.History,
            _ => null
        };
        var account = history?.Caller is { Kind: HistoryAuthenticationKind.ManagedCredential, CredentialId: { } credential }
            ? credential.Value : (Guid?)null;
        var query = context.Query;
        if (resource.PerAccount > 0 || resource.Budget is not null) {
            if (account is null || account == Guid.Empty) {
                throw new ProviderReservationRejectedException();
            }
        }
        ProviderExecutionTariff? tariff = null;
        ProviderAttemptCeiling[] items = [];
        if (resource.Budget is { } budget) {
            var supported = context.Payload switch {
                ProviderChatCompletionRequest chat => chat.Provider == query.Provider && chat.Model == query.Model &&
                    query.Operation == AgentProviderOperationKind.CompleteChat && chat.Attachments is null or { Count: 0 },
                ProviderDecisionRequest decision => decision.Provider == query.Provider && decision.Target.Model == query.Model &&
                    decision.Target.ProviderProfileId == query.Provider.Id && query.Operation == AgentProviderOperationKind.Decide &&
                    decision.Images.Count == 0,
                _ => false
            };
            if (!supported || budget.Currency != "USD") {
                throw new ProviderReservationRejectedException();
            }
            tariff = ProviderExecutionPricing.Freeze(query.Provider.Id, query.Model, query.Provider.ModelPrices,
                query.Provider.PricingSourceRevision ?? "unversioned-runtime-profile");
            var maximum = MaximumCost(tariff, resource.MaximumBillableTokens);
            items = [new(context.AttemptId, budget.Id, budget.Currency, maximum, tariff.ProfileHash)];
        }
        return new(reservations, new(query.Provider.Id, context.TransferId.Value, account, query.IsBackground, items), tariff);
    }

    private static decimal MaximumCost(ProviderExecutionTariff tariff, int? maximumBillableTokens) {
        var validation = ProviderExecutionPricing.Evaluate(tariff, 1, 0, 0, 1, true);
        if (validation.Kind == ProviderPriceEvidenceKind.ExplicitFree) {
            return 0m;
        }
        if (validation.Kind != ProviderPriceEvidenceKind.Calculated || tariff.Price is not { } price ||
            maximumBillableTokens is not > 0 ||
            ProviderExecutionPricing.Evaluate(tariff, maximumBillableTokens, 0, 0, maximumBillableTokens, true)
                .Kind != ProviderPriceEvidenceKind.Calculated) {
            throw new ProviderReservationRejectedException();
        }
        var inputRate = new[] {
            price.InputPerMillionTokensUsd, price.CachedInputPerMillionTokensUsd, price.CacheWritePerMillionTokensUsd ?? 0,
            price.LongContextInputPerMillionTokensUsd ?? 0, price.LongContextCachedInputPerMillionTokensUsd ?? 0,
            price.LongContextCacheWritePerMillionTokensUsd ?? 0
        }.Max();
        var outputRate = Math.Max(price.OutputPerMillionTokensUsd, price.LongContextOutputPerMillionTokensUsd ?? 0);
        return maximumBillableTokens.Value / 1_000_000m * (inputRate + outputRate);
    }

    internal async ValueTask<IAsyncDisposable> AcquireAsync(ValueTask<IAsyncDisposable> ticket, CancellationToken token) {
        var acquired = await ticket.ConfigureAwait(false);
        try {
            token.ThrowIfCancellationRequested();
            if (!await reservations.TryReserveAsync(reservation, token).ConfigureAwait(false)) {
                throw new ProviderDispatchCapacityException();
            }
            local = acquired;
            return this;
        } catch {
            await acquired.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal void Started() {
        if (delivery == Delivery.NotSent) {
            delivery = Delivery.Unverified;
        }
    }

    internal void Preparing() {
        if (delivery == Delivery.Unverified) {
            delivery = Delivery.NotSent;
        }
    }

    internal void HandOff() => delivery = Delivery.HandedOff;

    internal ProviderRuntimeDispatchContext<T> Start<T>(ProviderRuntimeDispatchContext<T> context) {
        Started();
        object? payload = context.Payload switch {
            ProviderChatCompletionRequest chat => chat with {
                SharedLease = this,
                ConfirmUsage = ObserveUsage,
                History = Link(chat.History),
                RevalidateAsync = Guard(chat.RevalidateAsync)
            },
            ProviderDecisionRequest decision => decision with {
                SharedLease = this,
                ConfirmUsage = ObserveUsage,
                History = Link(decision.History),
                AuthorizeProbeAsync = Guard(decision.AuthorizeProbeAsync),
                RevalidateAsync = Guard(decision.RevalidateAsync)
            },
            _ => context.Payload
        };
        return context with { Payload = (T)payload!, SharedLease = this };

        HistoryInvocationContext Link(HistoryInvocationContext history) {
            historyAttempts = history.Attempts;
            return history with { DispatchAttemptId = context.AttemptId };
        }
    }

    private Func<CancellationToken, ValueTask>? Guard(Func<CancellationToken, ValueTask>? check) =>
        check is null ? null : token => CheckBeforeSendAsync(check, token);

    private async ValueTask CheckBeforeSendAsync(Func<CancellationToken, ValueTask> check, CancellationToken token) {
        try {
            await check(token).ConfigureAwait(false);
        } catch {
            Preparing();
            throw;
        }
    }

    internal void Observe(object? result) {
        if (tariff is null) {
            return;
        }
        var usage = result switch {
            ProviderChatCompletionResult chat => chat.ObservedUsage ?? Counts(chat.InputTokens, chat.OutputTokens, chat.CachedInputTokens),
            ProviderChatCompleted chat => chat.ObservedUsage ?? Counts(chat.InputTokens, chat.OutputTokens, chat.CachedInputTokens),
            ProviderDecisionResult decision => Counts(decision.InputTokens, decision.OutputTokens, decision.CachedInputTokens,
                decision.CacheWriteTokens),
            _ => null
        };
        ObserveUsage(usage);
    }

    private void ObserveUsage(HistoryUsage? usage) {
        if (tariff is null) {
            return;
        }
        var complete = usage?.State == HistoryUsageState.Complete ? usage : null;
        var price = ProviderExecutionPricing.Evaluate(tariff, complete?.InputTokens, complete?.CachedInputTokens,
            complete?.CacheWriteTokens, complete?.OutputTokens, true);
        if (price is { Amount: { } amount, Currency: { } currency }) {
            charge = new(currency, amount, new Dictionary<ProviderAttemptId, decimal> { [reservation.Attempts[0].Id] = amount });
        }
    }

    private static HistoryUsage? Counts(int input, int output, int cached, int? written = null) =>
        input == 0 && output == 0 ? null : new(HistoryUsageState.Complete, input, output, cached, written);

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref local, null) is not { } acquired) {
            return;
        }
        try {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var sent = delivery != Delivery.NotSent;
            if (sent && tariff is not null &&
                historyAttempts?.CompletionFor(reservation.Attempts[0].Id) is { } evidence) {
                if (evidence.Price is { State: HistoryPriceState.ProviderReported, Amount: { } amount, Currency: { } currency }) {
                    charge = new(currency, amount, new Dictionary<ProviderAttemptId, decimal> { [reservation.Attempts[0].Id] = amount });
                } else if (evidence.Outcome == HistoryOutcome.Succeeded) {
                    ObserveUsage(evidence.Usage);
                }
            }
            await reservations.ReleaseAsync(reservation.TransferId, sent, charge, timeout.Token).ConfigureAwait(false);
        } finally {
            await acquired.DisposeAsync().ConfigureAwait(false);
        }
    }
}
