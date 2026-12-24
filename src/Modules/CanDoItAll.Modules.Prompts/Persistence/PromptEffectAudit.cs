using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Prompts;

public readonly record struct PromptEffect(Guid InspectionId, Guid OperationId, int Revision,
    PromptChannel Channel, PromptEffectKind Kind);

public sealed class PromptEffectRecord {
    public required Guid OperationId { get; init; }
    public required PromptEffectStage Stage { get; init; }
    public required Guid InspectionId { get; init; }
    public required DateTimeOffset AtUtc { get; init; }
    public required int Revision { get; init; }
    public required PromptChannel Channel { get; init; }
    public required PromptEffectKind Kind { get; init; }
    public PromptProbeOutcome? Outcome { get; init; }
    public int? InputTokens { get; init; }
    public int? CachedInputTokens { get; init; }
    public int? OutputTokens { get; init; }
    public decimal? EstimatedCost { get; init; }
    public string? Currency { get; init; }
}

internal sealed class PromptEffectConfiguration : IEntityTypeConfiguration<PromptEffectRecord> {
    public void Configure(EntityTypeBuilder<PromptEffectRecord> builder) {
        builder.ToTable("Prompts_Effects");
        builder.HasKey(row => new { row.OperationId, row.Stage });
        builder.HasIndex(row => new { row.InspectionId, row.AtUtc });
        builder.Property(row => row.Currency).HasMaxLength(3);
    }
}

public sealed class PromptEffectAudit(IDbContextFactory<PromptsDbContext> factory, IClock clock) {
    public static PromptEffectHistory Summarize(IEnumerable<PromptEffectRecord> records) {
        var events = new Dictionary<(Guid, PromptEffectStage), PromptEffectEntry>();
        var operations = new Dictionary<Guid, PromptEffect>();
        var costs = new Dictionary<Guid, PromptProbeEvidence>();
        foreach (var row in records) {
            var identity = new PromptEffect(row.InspectionId, row.OperationId, row.Revision, row.Channel, row.Kind);
            if (!operations.TryAdd(row.OperationId, identity) && operations[row.OperationId] != identity) {
                throw new PromptPolicyUnavailableException();
            }
            var evidence = row.Outcome is { } outcome
                ? new PromptProbeEvidence(row.OperationId, outcome, row.InputTokens, row.CachedInputTokens,
                    row.OutputTokens, row.EstimatedCost, row.Currency) : null;
            var item = new PromptEffectEntry(row.OperationId, row.Revision, row.Channel, row.Kind, row.Stage, row.AtUtc, evidence);
            var key = (row.OperationId, row.Stage);
            if (!events.TryAdd(key, item)) {
                if (events[key] != item) {
                    throw new PromptPolicyUnavailableException();
                }
                continue;
            }
            if (evidence is not null && !costs.TryAdd(row.OperationId, evidence)) {
                throw new PromptPolicyUnavailableException();
            }
        }
        var priced = costs.Values.Where(entry => entry.EstimatedCost.HasValue && entry.Currency is not null).ToArray();
        var totals = priced.GroupBy(entry => entry.Currency!, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new PromptEffectTotal(group.Key, group.Sum(entry => entry.EstimatedCost!.Value))).ToArray();
        var unsent = costs.Values.Count(entry => entry.Outcome is PromptProbeOutcome.NotSent or PromptProbeOutcome.Capacity);
        return new(events.Values.ToArray(), operations.Count, operations.Count - priced.Length - unsent, totals);
    }

    public async Task RecordAsync(PromptEffect effect, PromptEffectStage stage, PromptProbeEvidence? usage, CancellationToken token) {
        var isTarget = effect.Kind == PromptEffectKind.DecisionTarget;
        var validStage = stage switch {
            PromptEffectStage.Prepared => usage is null,
            PromptEffectStage.Settled => !isTarget && usage is not null,
            PromptEffectStage.Suppressed => isTarget && usage is not null,
            PromptEffectStage.ReleaseAuthorized => isTarget && usage?.Outcome == PromptProbeOutcome.Completed,
            PromptEffectStage.ReleaseWithdrawn or PromptEffectStage.ResponseWritten or PromptEffectStage.WriteInterrupted =>
                isTarget && usage is null,
            _ => false
        };
        if (!validStage || !Enum.IsDefined(effect.Kind) || !Enum.IsDefined(effect.Channel) ||
            effect.OperationId == Guid.Empty || effect.InspectionId == Guid.Empty ||
            usage is not null && usage.OperationId != effect.OperationId ||
            usage is not null && (!Enum.IsDefined(usage.Outcome) || usage.CachedInputTokens > usage.InputTokens) ||
            usage is { EstimatedCost: < 0 } or { InputTokens: < 0 } or { OutputTokens: < 0 } or { CachedInputTokens: < 0 } ||
            usage is { EstimatedCost: not null, Outcome: PromptProbeOutcome.NotSent or PromptProbeOutcome.Capacity } ||
            usage?.Currency is { } currency && (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))) {
            throw new InvalidDataException("Invalid prompt effect identity or currency.");
        }
        try {
            await WriteAsync(effect, stage, usage, token);
        } catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested) {
            throw new PromptPolicyUnavailableException(error);
        }
    }

    private async Task WriteAsync(PromptEffect effect, PromptEffectStage stage, PromptProbeEvidence? usage, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        db.Add(new PromptEffectRecord {
            OperationId = effect.OperationId, Stage = stage, InspectionId = effect.InspectionId,
            Revision = effect.Revision, AtUtc = clock.GetUtcNow(), Channel = effect.Channel, Kind = effect.Kind,
            Outcome = usage?.Outcome, InputTokens = usage?.InputTokens, CachedInputTokens = usage?.CachedInputTokens,
            OutputTokens = usage?.OutputTokens, EstimatedCost = usage?.EstimatedCost, Currency = usage?.Currency
        });
        try {
            await db.SaveChangesAsync(token);
        } catch (Exception error) when (stage is not (PromptEffectStage.Prepared or PromptEffectStage.ReleaseAuthorized)
            && error is DbUpdateException or ArgumentException) {
            // Only an identical receipt is repeatable. A retry must never grant a new dispatch or release.
            await using var reader = await factory.CreateDbContextAsync(token);
            var receipt = await reader.Set<PromptEffectRecord>().AsNoTracking()
                .SingleOrDefaultAsync(row => row.OperationId == effect.OperationId && row.Stage == stage, token);
            if (receipt is null || receipt.InspectionId != effect.InspectionId || receipt.Revision != effect.Revision ||
                receipt.Channel != effect.Channel || receipt.Kind != effect.Kind || receipt.Outcome != usage?.Outcome ||
                receipt.InputTokens != usage?.InputTokens || receipt.CachedInputTokens != usage?.CachedInputTokens ||
                receipt.OutputTokens != usage?.OutputTokens || receipt.EstimatedCost != usage?.EstimatedCost ||
                receipt.Currency != usage?.Currency) {
                throw;
            }
        }
    }
}
