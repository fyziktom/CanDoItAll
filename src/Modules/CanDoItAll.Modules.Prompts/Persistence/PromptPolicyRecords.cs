using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptPolicyRecord {
    public required int Revision { get; init; }
    public required string Definition { get; init; }
    public Guid? PublicationId { get; init; }
    public string? DraftDigest { get; init; }
}

public sealed class PromptPolicyAuthority {
    public const int ProtocolVersion = 1;
    public const int OutputProtocolVersion = 2;
    public const int Singleton = 1;
    public int Id { get; init; } = Singleton;
    public Guid DatasetId { get; init; } = Guid.NewGuid();
    public int Protocol { get; set; } = ProtocolVersion;
    public long Epoch { get; set; }
    public int Revision { get; set; }
    public Guid? TransitionId { get; set; }
    public Guid? OwnerId { get; set; }
    public string? DraftDigest { get; set; }
    public DateTimeOffset? DeadlineUtc { get; set; }
}

public sealed class PromptPolicyHostRecord {
    public required Guid Id { get; init; }
    public required Guid DatasetId { get; init; }
    public int Protocol { get; init; } = PromptPolicyAuthority.ProtocolVersion;
    public long Epoch { get; set; }
    public long Renewal { get; set; }
    public DateTimeOffset ValidUntilUtc { get; set; }
    public Guid? ClosedForTransition { get; set; }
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
        builder.HasIndex(item => item.PublicationId).IsUnique();
        builder.Property(item => item.DraftDigest).HasMaxLength(64);
    }
}

internal sealed class PromptPolicyAuthorityConfiguration : IEntityTypeConfiguration<PromptPolicyAuthority> {
    public void Configure(EntityTypeBuilder<PromptPolicyAuthority> builder) {
        builder.ToTable("Prompts_PolicyAuthority");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.DraftDigest).HasMaxLength(64);
    }
}

internal sealed class PromptPolicyHostConfiguration : IEntityTypeConfiguration<PromptPolicyHostRecord> {
    public void Configure(EntityTypeBuilder<PromptPolicyHostRecord> builder) {
        builder.ToTable("Prompts_PolicyHosts");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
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
