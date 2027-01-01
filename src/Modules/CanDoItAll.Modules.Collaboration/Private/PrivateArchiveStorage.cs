using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Collaboration;

internal sealed class PrivateArchiveCopy {
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public Guid MembershipId { get; init; }
    public Guid Revision { get; set; } = Guid.NewGuid();
    public string Fingerprint { get; set; } = string.Empty;
    public int FormatVersion { get; set; }
    public int MessageCount { get; set; }
    public DateTimeOffset StoredAtUtc { get; set; }
    public DateTimeOffset? RemovedAtUtc { get; set; }
}

internal sealed class PrivateArchiveCopyConfiguration : IEntityTypeConfiguration<PrivateArchiveCopy> {
    public void Configure(EntityTypeBuilder<PrivateArchiveCopy> builder) {
        builder.ToTable("Collaboration_ArchiveCopies", table =>
            table.HasCheckConstraint("CK_ArchiveCopies_Count", "\"MessageCount\" >= 0 AND \"FormatVersion\" > 0"));
        builder.HasKey(row => row.Id);
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.MembershipId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(row => row.Revision).IsConcurrencyToken();
        builder.Property(row => row.Fingerprint).HasMaxLength(64);
        builder.HasIndex(row => new { row.UserId, row.MembershipId }).IsUnique();
        builder.HasIndex(row => new { row.UserId, row.StoredAtUtc, row.Id });
    }
}

internal sealed class PrivateArchiveEntry {
    public Guid CopyId { get; init; }
    public Guid MessageId { get; init; }
    public long Sequence { get; init; }
    public string Author { get; init; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; init; }
    public string Body { get; init; } = string.Empty;
    public string[] Tags { get; init; } = [];
}

internal sealed class PrivateArchiveEntryConfiguration : IEntityTypeConfiguration<PrivateArchiveEntry> {
    public void Configure(EntityTypeBuilder<PrivateArchiveEntry> builder) {
        builder.ToTable("Collaboration_ArchiveEntries");
        builder.HasKey(row => new { row.CopyId, row.Sequence });
        builder.HasOne<PrivateArchiveCopy>().WithMany().HasForeignKey(row => row.CopyId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(row => row.Author).HasMaxLength(CollaborationTextLimits.DisplayName);
        builder.Property(row => row.Body).HasMaxLength(ConversationLimits.Body);
        builder.HasIndex(row => new { row.CopyId, row.MessageId }).IsUnique();
    }
}

internal sealed class PrivateArchiveEvent {
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public Guid OperationId { get; init; }
    public Guid? CopyId { get; init; }
    public ConversationArchiveAction Action { get; init; }
    public int Count { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
}

public enum ConversationArchiveAction { Export, Import, Update, Unchanged, Remove, Restore, Purge }

internal sealed class PrivateArchiveEventConfiguration : IEntityTypeConfiguration<PrivateArchiveEvent> {
    public void Configure(EntityTypeBuilder<PrivateArchiveEvent> builder) {
        builder.ToTable("Collaboration_ArchiveEvents");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Action).HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(row => new { row.UserId, row.CreatedAtUtc, row.Id });
        builder.HasIndex(row => new { row.UserId, row.OperationId });
    }
}
