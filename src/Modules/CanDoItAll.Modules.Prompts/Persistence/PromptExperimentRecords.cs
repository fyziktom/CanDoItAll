using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptExperimentRecord {
    public required string OwnerKey { get; init; }
    public Guid RunId { get; init; }
    public Guid SuiteId { get; init; }
    public int Version { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public required string PlanJson { get; init; }
    public string? RemoteJson { get; set; }
}

public sealed class PromptExperimentSlotRecord {
    public required string OwnerKey { get; init; }
    public Guid RunId { get; init; }
    public Guid CaseId { get; init; }
    public int Candidate { get; init; }
    public int Repeat { get; init; }
    public Guid OperationId { get; init; } = Guid.CreateVersion7();
    public PromptAttemptState State { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public long? DurationMilliseconds { get; set; }
    public string? ResponseJson { get; set; }
    public decimal? MaximumCostUsd { get; init; }
    public PromptAnswerGrade? Review { get; set; }
    public int Revision { get; set; }
}

internal sealed class PromptExperimentConfiguration : IEntityTypeConfiguration<PromptExperimentRecord> {
    public void Configure(EntityTypeBuilder<PromptExperimentRecord> builder) {
        builder.ToTable("Prompts_Experiments");
        builder.HasKey(row => new { row.OwnerKey, row.RunId });
        builder.Property(row => row.OwnerKey).HasMaxLength(64);
        builder.Property(row => row.RemoteJson).IsConcurrencyToken();
        builder.HasOne<PromptTestSuiteVersionRecord>().WithMany()
            .HasForeignKey(row => new { row.OwnerKey, row.SuiteId, row.Version }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OwnerKey, row.SuiteId, row.Version, row.CreatedAtUtc });
    }
}

internal sealed class PromptExperimentSlotConfiguration : IEntityTypeConfiguration<PromptExperimentSlotRecord> {
    public void Configure(EntityTypeBuilder<PromptExperimentSlotRecord> builder) {
        builder.ToTable("Prompts_ExperimentSlots");
        builder.HasKey(row => new { row.OwnerKey, row.RunId, row.CaseId, row.Candidate, row.Repeat });
        builder.Property(row => row.OwnerKey).HasMaxLength(64);
        builder.Property(row => row.Revision).IsConcurrencyToken();
        builder.HasOne<PromptExperimentRecord>().WithMany()
            .HasForeignKey(row => new { row.OwnerKey, row.RunId }).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(row => row.OperationId).IsUnique();
        builder.HasIndex(row => new { row.OwnerKey, row.RunId, row.State });
    }
}
