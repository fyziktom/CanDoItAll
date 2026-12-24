using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.AgentFramework.ProviderHistory.Persistence;

internal sealed class DispatchResourceRow {
    public Guid Id { get; init; }
    public required string ConfigurationHash { get; init; }
    public int Capacity { get; init; }
    public int PerAccount { get; init; }
    public Guid? BudgetId { get; init; }
}

internal sealed class DispatchBudgetRow {
    public Guid Id { get; init; }
    public required string Currency { get; init; }
    public decimal Limit { get; init; }
    public decimal Spent { get; set; }
    public decimal Reserved { get; set; }
    public bool Suspended { get; set; }
}

internal sealed class DispatchTransferRow {
    public Guid Id { get; init; }
    public Guid ResourceId { get; init; }
    public Guid HostId { get; init; }
    public Guid? AccountId { get; init; }
    public bool Background { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset? ReleasedAtUtc { get; set; }
    public ProviderChargeState State { get; set; }
    public decimal Reserved { get; init; }
    public decimal? Amount { get; set; }
    public string? Currency { get; set; }
    public decimal? ReportedTotal { get; set; }
    public DispatchReceipt? ConflictingReceipt { get; set; }
}

internal sealed record DispatchReceipt(DateTimeOffset ReceivedAtUtc, string? Currency, decimal? Total,
    int ItemCount, IReadOnlyDictionary<Guid, decimal> Items) {
    internal const int MaximumItems = 128;

    public static DispatchReceipt Capture(ProviderTransferCharge charge, DateTimeOffset now) {
        var currency = charge.Currency is { Length: 3 } code && code.All(char.IsAsciiLetterUpper) ? code : null;
        var count = charge.Items.Count;
        return new(now, currency, charge.Total, count,
            count <= MaximumItems ? charge.Items.ToDictionary(pair => pair.Key.Value, pair => pair.Value) : new Dictionary<Guid, decimal>());
    }

    public decimal? VerifiedAmount(List<DispatchAttemptRow> attempts) {
        if (ItemCount == 0) {
            return Total;
        }
        if (ItemCount != Items.Count || ItemCount != attempts.Count) {
            return null;
        }
        decimal sum = 0;
        foreach (var attempt in attempts) {
            if (!Items.TryGetValue(attempt.Id, out var amount) || amount < 0 || amount > decimal.MaxValue - sum ||
                attempt.Amount.HasValue && attempt.Amount != amount) {
                return null;
            }
            sum += amount;
        }
        return Total is null || Total == sum ? sum : null;
    }
}

internal sealed record DispatchReconciliation(Guid? ProviderId, Guid? OperationId, Guid? RequestId, string? Model,
    long? InputTokens, long? CachedInputTokens, long? CacheWriteTokens, long? OutputTokens,
    Guid? RemoteSourceId, string? RemoteRequestId) {
    internal static DispatchReconciliation Capture(HistoryEntryRow entry) =>
        new(entry.ProviderId, Guid.TryParse(entry.CorrelationId, out var id) ? id : null, entry.RequestId,
            entry.ResolvedModel ?? entry.RequestedModel, entry.InputTokens, entry.CachedInputTokens,
            entry.CacheWriteTokens, entry.OutputTokens, entry.RemoteSourceId, entry.RemoteRequestId);
}

internal sealed class DispatchAttemptRow {
    public Guid Id { get; init; }
    public Guid TransferId { get; init; }
    public decimal Ceiling { get; init; }
    public required string TariffHash { get; init; }
    public DispatchReconciliation? Reconciliation { get; set; }
    public decimal? Amount { get; set; }
}

internal sealed class DispatchResourceConfiguration : IEntityTypeConfiguration<DispatchResourceRow> {
    public void Configure(EntityTypeBuilder<DispatchResourceRow> b) {
        b.ToTable("ProviderHistory_DispatchResources", table => table.HasCheckConstraint(
            "CK_ProviderDispatch_Capacity", """("Capacity" > 0 AND "PerAccount" BETWEEN 0 AND "Capacity")"""));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.ConfigurationHash).HasMaxLength(64).IsFixedLength();
        b.HasOne<DispatchBudgetRow>().WithMany().HasForeignKey(x => x.BudgetId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DispatchBudgetConfiguration : IEntityTypeConfiguration<DispatchBudgetRow> {
    public void Configure(EntityTypeBuilder<DispatchBudgetRow> b) {
        b.ToTable("ProviderHistory_DispatchBudgets", table => table.HasCheckConstraint(
            "CK_ProviderDispatch_Budget", """("Limit" >= 0 AND "Spent" >= 0 AND "Reserved" >= 0)"""));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Currency).HasMaxLength(3);
        b.Property(x => x.Limit).HasColumnType("numeric");
        b.Property(x => x.Spent).HasColumnType("numeric");
        b.Property(x => x.Reserved).HasColumnType("numeric");
    }
}

internal sealed class DispatchTransferConfiguration : IEntityTypeConfiguration<DispatchTransferRow> {
    public void Configure(EntityTypeBuilder<DispatchTransferRow> b) {
        b.ToTable("ProviderHistory_DispatchTransfers", table => table.HasCheckConstraint(
            "CK_ProviderDispatch_Amount", """("Reserved" >= 0 AND ("Amount" IS NULL OR "Amount" >= 0))"""));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Reserved).HasColumnType("numeric");
        b.Property(x => x.Amount).HasColumnType("numeric");
        b.Property(x => x.ReportedTotal).HasColumnType("numeric");
        b.Property(x => x.ConflictingReceipt).HasColumnType("jsonb").HasConversion(
            value => JsonSerializer.Serialize(value, (JsonSerializerOptions?)null),
            value => JsonSerializer.Deserialize<DispatchReceipt>(value, (JsonSerializerOptions?)null)!);
        b.Property(x => x.Currency).HasMaxLength(3);
        b.HasOne<DispatchResourceRow>().WithMany().HasForeignKey(x => x.ResourceId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ResourceId, x.AccountId }).HasFilter("\"ReleasedAtUtc\" IS NULL");
        b.HasIndex(x => new { x.State, x.CreatedAtUtc });
    }
}

internal sealed class DispatchAttemptConfiguration : IEntityTypeConfiguration<DispatchAttemptRow> {
    public void Configure(EntityTypeBuilder<DispatchAttemptRow> b) {
        b.ToTable("ProviderHistory_DispatchAttempts", table => table.HasCheckConstraint(
            "CK_ProviderDispatch_Attempt", """("Ceiling" >= 0 AND ("Amount" IS NULL OR "Amount" >= 0))"""));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Ceiling).HasColumnType("numeric");
        b.Property(x => x.Amount).HasColumnType("numeric");
        b.Property(x => x.TariffHash).HasMaxLength(64);
        b.Property(x => x.Reconciliation).HasColumnType("jsonb").HasConversion(
            value => JsonSerializer.Serialize(value, (JsonSerializerOptions?)null),
            value => JsonSerializer.Deserialize<DispatchReconciliation>(value, (JsonSerializerOptions?)null)!);
        b.HasIndex(x => x.Id).HasFilter("\"Reconciliation\" IS NOT NULL");
        b.HasOne<DispatchTransferRow>().WithMany().HasForeignKey(x => x.TransferId).OnDelete(DeleteBehavior.Restrict);
    }
}
