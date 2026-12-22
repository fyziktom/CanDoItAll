using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptTestSuiteRecord {
    public required string OwnerKey { get; init; }
    public Guid SuiteId { get; init; }
    public string Title { get; set; } = string.Empty;
    public int Revision { get; set; }
    public int LatestVersion { get; set; }
    public bool HasUnpublishedChanges { get; set; }
    public int CaseCount { get; set; }
    public string DraftJson { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class PromptTestSuiteVersionRecord {
    public required string OwnerKey { get; init; }
    public Guid SuiteId { get; init; }
    public int Version { get; init; }
    public required string ContentJson { get; init; }
    public DateTimeOffset PublishedAtUtc { get; init; }
}

internal sealed class PromptTestSuiteConfiguration : IEntityTypeConfiguration<PromptTestSuiteRecord> {
    public void Configure(EntityTypeBuilder<PromptTestSuiteRecord> builder) {
        builder.ToTable("Prompts_TestSuites");
        builder.HasKey(row => new { row.OwnerKey, row.SuiteId });
        builder.Property(row => row.OwnerKey).HasMaxLength(64);
        builder.Property(row => row.Title).HasMaxLength(PromptTestSuiteLimits.MaximumTitleLength);
        builder.Property(row => row.Revision).IsConcurrencyToken();
        builder.HasIndex(row => new { row.OwnerKey, row.UpdatedAtUtc, row.SuiteId })
            .IsDescending(false, true, false);
    }
}

internal sealed class PromptTestSuiteVersionConfiguration : IEntityTypeConfiguration<PromptTestSuiteVersionRecord> {
    public void Configure(EntityTypeBuilder<PromptTestSuiteVersionRecord> builder) {
        builder.ToTable("Prompts_TestSuiteVersions");
        builder.HasKey(row => new { row.OwnerKey, row.SuiteId, row.Version });
        builder.Property(row => row.OwnerKey).HasMaxLength(64);
        builder.HasOne<PromptTestSuiteRecord>()
            .WithMany()
            .HasForeignKey(row => new { row.OwnerKey, row.SuiteId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
