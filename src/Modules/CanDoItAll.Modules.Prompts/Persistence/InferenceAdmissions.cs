using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Prompts;

public enum InferenceAdmissionStatus { Inspecting, Completed, Uncertain, Denied }

public sealed record InferenceAdmission(Guid RequestKey, Guid OwnerKey, PromptChannel Channel, string Fingerprint,
    DateTimeOffset CreatedAtUtc, Guid OperationId, InferenceAdmissionStatus Status, int? PolicyRevision);

internal sealed class InferenceAdmissionConfiguration : IEntityTypeConfiguration<InferenceAdmission> {
    public void Configure(EntityTypeBuilder<InferenceAdmission> builder) {
        builder.ToTable("Prompts_InferenceAdmissions");
        builder.HasKey(row => new { row.RequestKey, row.OwnerKey, row.Channel });
        builder.Property(row => row.Fingerprint).HasMaxLength(512).IsRequired();
        builder.Property(row => row.OperationId).IsConcurrencyToken();
        builder.Property(row => row.Status).IsConcurrencyToken();
        builder.HasIndex(row => row.OperationId).IsUnique();
        builder.HasIndex(row => new { row.Status, row.CreatedAtUtc });
    }
}

public sealed class InferenceAdmissions(IDbContextFactory<PromptsDbContext> factory, TimeProvider clock) {
    private static readonly SemaphoreSlim MemoryGate = new(1, 1);

    public async Task<(InferenceAdmission Admission, bool Acquired)> ClaimAsync(Guid requestKey, Guid ownerKey,
        PromptChannel channel, string fingerprint, CancellationToken token) {
        if (requestKey == Guid.Empty || string.IsNullOrWhiteSpace(fingerprint) || fingerprint.Length > 512 ||
            channel is not (PromptChannel.Decision or PromptChannel.AgentChatApi or PromptChannel.AgentRunApi) ||
            (channel == PromptChannel.Decision) != (ownerKey != Guid.Empty)) {
            throw new ArgumentException("Invalid inference admission identity.");
        }
        var proposed = new InferenceAdmission(requestKey, ownerKey, channel, fingerprint, clock.GetUtcNow(),
            Guid.CreateVersion7(), InferenceAdmissionStatus.Inspecting, null);
        await using var db = await factory.CreateDbContextAsync(token);
        if (db.Database.IsRelational()) {
            var inserted = await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Prompts_InferenceAdmissions"
                    ("RequestKey", "OwnerKey", "Channel", "Fingerprint", "CreatedAtUtc", "OperationId", "Status")
                VALUES ({requestKey}, {ownerKey}, {(int)channel}, {fingerprint}, {proposed.CreatedAtUtc},
                    {proposed.OperationId}, {(int)proposed.Status})
                ON CONFLICT ("RequestKey", "OwnerKey", "Channel") DO NOTHING
                """, token);
            return inserted == 1 ? (proposed, true) : (await ExistingAsync() ??
                throw new InvalidOperationException("The competing inference admission is missing."), false);
        }
        await MemoryGate.WaitAsync(token);
        try {
            if (await ExistingAsync() is { } existing) {
                return (existing, false);
            }
            db.Add(proposed);
            await db.SaveChangesAsync(token);
            return (proposed, true);
        } finally {
            MemoryGate.Release();
        }

        Task<InferenceAdmission?> ExistingAsync() => db.Set<InferenceAdmission>().AsNoTracking().SingleOrDefaultAsync(
            row => row.RequestKey == requestKey && row.OwnerKey == ownerKey && row.Channel == channel, token);
    }

    public async Task FinishAsync(InferenceAdmission admission, InferenceAdmissionStatus status, int? policyRevision,
        CancellationToken token) {
        if (admission.Status != InferenceAdmissionStatus.Inspecting || status == InferenceAdmissionStatus.Inspecting ||
            !Enum.IsDefined(status) || policyRevision is < 0) {
            throw new InvalidOperationException("Invalid inference admission transition.");
        }
        await using var db = await factory.CreateDbContextAsync(token);
        var entry = db.Attach(admission with { });
        entry.Property(row => row.Status).CurrentValue = status;
        entry.Property(row => row.PolicyRevision).CurrentValue = policyRevision;
        await db.SaveChangesAsync(token);
    }
}
