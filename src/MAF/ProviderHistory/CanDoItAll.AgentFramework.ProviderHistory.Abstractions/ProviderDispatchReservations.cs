namespace CanDoItAll.AgentFramework.ProviderHistory;

public enum ProviderChargeState { Reserved, NotSent, Uncertain, Settled, Disputed }

public sealed record ProviderSpendingLimit(Guid Id, string Currency, decimal Limit);
public sealed record ProviderSharedResource(Guid Id, int Capacity, int PerAccount, ProviderSpendingLimit? Budget,
    int? MaximumBillableTokens = null);
public sealed record ProviderAttemptCeiling(ProviderAttemptId Id, Guid BudgetId, string Currency, decimal Maximum, string TariffHash);
public sealed record ProviderTransferReservation(Guid ProviderId, Guid TransferId, Guid? AccountId, bool Background,
    IReadOnlyList<ProviderAttemptCeiling> Attempts);
public sealed record ProviderTransferCharge(string Currency, decimal? Total,
    IReadOnlyDictionary<ProviderAttemptId, decimal> Items);
public sealed record ProviderBudgetBalance(decimal Spent, decimal Reserved, decimal Remaining, bool Suspended, string Currency);
public sealed record ProviderDispatchReport(string Currency, decimal Amount, int Settled, int Pending, DateTimeOffset? OldestPendingUtc) {
    public bool Complete => Pending == 0;
}

public interface IProviderDispatchReports {
    Task<ProviderDispatchReport> ReadThroughAsync(Guid budgetId, DateTimeOffset throughUtc, CancellationToken cancellationToken);
}

public sealed class ProviderReservationRejectedException()
    : InvalidOperationException("Provider dispatch could not obtain a verified shared reservation.");

public interface IProviderDispatchReservations {
    ProviderSharedResource? Resolve(Guid providerId);
    Task<bool> TryReserveAsync(ProviderTransferReservation reservation, CancellationToken cancellationToken);
    Task ReleaseAsync(Guid transferId, bool sent, ProviderTransferCharge? charge, CancellationToken cancellationToken);
    Task<ProviderChargeState> ReconcileAsync(Guid transferId, ProviderTransferCharge charge, CancellationToken cancellationToken);
    Task<ProviderBudgetBalance> ReadBudgetAsync(Guid budgetId, CancellationToken cancellationToken);
}
