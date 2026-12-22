using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptPolicyRecord {
    public required int Revision { get; init; }
    public required string Definition { get; init; }
}

public sealed class PromptInspectionRecord {
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required DateTimeOffset AtUtc { get; init; }
    public required int Revision { get; init; }
    public required string Observation { get; init; }
}

public sealed class PromptClassifierRecord {
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required DateTimeOffset AtUtc { get; init; }
    public required string Publisher { get; init; }
    public required string SourceDigest { get; init; }
    public required string Model { get; init; }
    public required string Report { get; init; }
}

internal sealed class PromptPolicyConfiguration : IEntityTypeConfiguration<PromptPolicyRecord> {
    public void Configure(EntityTypeBuilder<PromptPolicyRecord> builder) {
        builder.ToTable("Prompts_PolicyRevisions");
        builder.HasKey(item => item.Revision);
        builder.Property(item => item.Revision).ValueGeneratedNever();
    }
}

internal sealed class PromptInspectionConfiguration : IEntityTypeConfiguration<PromptInspectionRecord> {
    public void Configure(EntityTypeBuilder<PromptInspectionRecord> builder) {
        builder.ToTable("Prompts_Inspections");
        builder.HasKey(item => item.Id);
        builder.HasIndex(item => new { item.AtUtc, item.Id });
        builder.HasIndex(item => new { item.Revision, item.AtUtc });
    }
}

internal sealed class PromptClassifierConfiguration : IEntityTypeConfiguration<PromptClassifierRecord> {
    public void Configure(EntityTypeBuilder<PromptClassifierRecord> builder) {
        builder.ToTable("Prompts_Classifiers");
        builder.HasKey(item => item.Id);
        builder.HasIndex(item => item.AtUtc);
    }
}
