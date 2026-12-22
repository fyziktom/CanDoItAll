using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptChangeRecord {
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required DateTimeOffset AtUtc { get; init; }
    public required Guid TargetId { get; init; }
    public string? SuiteOwner { get; init; }
    public required PromptChangeKind Kind { get; init; }
    public required int Version { get; init; }
    public int? Revision { get; init; }
    public required PromptActorKind ActorKind { get; init; }
    public string? ActorId { get; init; }
    public string? ActorName { get; init; }
    public string? PreviousDigest { get; init; }
    public required string Digest { get; init; }
}

internal sealed class PromptChangeConfiguration : IEntityTypeConfiguration<PromptChangeRecord> {
    public void Configure(EntityTypeBuilder<PromptChangeRecord> builder) {
        builder.ToTable("Prompts_Changes");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.SuiteOwner).HasMaxLength(64);
        builder.Property(row => row.PreviousDigest).HasMaxLength(64);
        builder.Property(row => row.Digest).HasMaxLength(64);
        builder.Property(row => row.ActorId).HasMaxLength(64);
        builder.HasIndex(row => new { row.SuiteOwner, row.TargetId, row.AtUtc, row.Id });
        builder.HasIndex(row => new { row.SuiteOwner, row.AtUtc, row.Id });
    }
}
