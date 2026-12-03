using System.Text.Json;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Processes.Persistence;

internal sealed class ProcessStaffingReviewEntity {
    public Guid IntentId { get; set; }
    public required string RequestFingerprint { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; }
    public string? ReviewJson { get; set; }
    public bool Failed { get; set; }
}

internal sealed class ProcessStaffingReviewConfiguration : IEntityTypeConfiguration<ProcessStaffingReviewEntity> {
    public void Configure(EntityTypeBuilder<ProcessStaffingReviewEntity> builder) {
        builder.ToTable("process_staffing_reviews");
        builder.HasKey(item => item.IntentId);
        builder.Property(item => item.IntentId).ValueGeneratedNever();
        builder.Property(item => item.RequestFingerprint).HasMaxLength(71);
    }
}

public sealed class EfProcessStaffingReviewStore(IDbContextFactory<ProcessPersistenceDbContext> factory) : IProcessStaffingReviewStore {
    public async Task<ProcessStaffingHrReview> GetOrReviewAsync(ProcessLaunchIntentId intent, string fingerprint,
        Func<CancellationToken, Task<ProcessStaffingHrReview>> review, CancellationToken cancellationToken) {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var receipt = new ProcessStaffingReviewEntity { IntentId = intent.Value, RequestFingerprint = fingerprint, RequestedAtUtc = DateTimeOffset.UtcNow };
        await using (var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(cancellationToken) : null) {
            await EfProcessPreparedLaunchStore.LockIntentAsync(db, intent, cancellationToken);
            var receipts = db.Set<ProcessStaffingReviewEntity>();
            if (await receipts.AsNoTracking().SingleOrDefaultAsync(item => item.IntentId == intent.Value, cancellationToken) is { } saved) {
                return Read(saved, intent, fingerprint);
            }
            if (await db.PreparedLaunches.AnyAsync(item => item.CallerIntentId == intent.Value, cancellationToken)) {
                throw new ProcessLaunchIntentConflictException(intent, "The launch intent was already prepared without an HR assessment.");
            }
            receipts.Add(receipt);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) {
                await transaction.CommitAsync(cancellationToken);
            }
        }

        ProcessStaffingHrReview result;
        try {
            result = await review(cancellationToken);
        } catch (Exception error) {
            receipt.Failed = true;
            await db.SaveChangesAsync(CancellationToken.None);
            if (error is OperationCanceledException) {
                throw;
            }
            throw new ProcessStaffingReviewFailedException(error);
        }
        receipt.ReviewJson = JsonSerializer.Serialize(result);
        await db.SaveChangesAsync(CancellationToken.None);
        return result;
    }

    private static ProcessStaffingHrReview Read(ProcessStaffingReviewEntity receipt, ProcessLaunchIntentId intent, string fingerprint) {
        if (receipt.RequestFingerprint != fingerprint) {
            throw new ProcessLaunchIntentConflictException(intent, "This launch intent already belongs to a different staffing request.");
        }
        if (receipt.Failed) {
            throw new ProcessStaffingReviewFailedException();
        }
        if (receipt.ReviewJson is null) {
            throw new ProcessStaffingReviewPendingException();
        }
        return JsonSerializer.Deserialize<ProcessStaffingHrReview>(receipt.ReviewJson) ?? throw new InvalidDataException("The saved HR assessment is invalid.");
    }
}
