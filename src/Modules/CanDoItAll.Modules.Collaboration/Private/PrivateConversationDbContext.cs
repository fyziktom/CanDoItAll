using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Collaboration;

public sealed class PrivateConversationDbContext(DbContextOptions<PrivateConversationDbContext> options) : DbContext(options) {
    internal IQueryable<MemberMessageText> MemberText() =>
        Set<PrivateMessage>().LeftJoin(Set<PrivateAttachment>(), message => message.Id, file => file.MessageId,
            (message, file) => new MemberMessageText {
                Id = message.Id, ConversationId = message.ConversationId, Sequence = message.Sequence,
                AuthorName = message.AuthorName, CreatedAtUtc = message.CreatedAtUtc,
                Body = file == null ? message.Body : file.Name,
                UploadName = file == null ? null : file.Name
            });

    protected override void OnModelCreating(ModelBuilder modelBuilder) {
        modelBuilder.ApplyConfiguration(new PrivateConversationConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateMembershipConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateThreadShareConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateMessageConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateAttachmentConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateMessageTagConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateStartReceiptConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateTaskReceiptConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateAgentShareConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateAgentParticipationConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateAgentActivityConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateChatAgentConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateVoicePreferenceConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateReviewReceiptConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateArchiveCopyConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateArchiveEntryConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateArchiveEventConfiguration());
        base.OnModelCreating(modelBuilder);
    }
}

internal sealed class MemberMessageText {
    public string? UploadName { get; init; }
    public Guid Id { get; init; }
    public Guid ConversationId { get; init; }
    public long Sequence { get; init; }
    public required string AuthorName { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public required string Body { get; init; }
}

internal sealed class PrivateConversation {
    public Guid Id { get; init; } = Guid.NewGuid();
    public ConversationKind Kind { get; init; }
    public Guid OwnerId { get; init; }
    public string Title { get; init; } = string.Empty;
    public Guid? DirectFirst { get; init; }
    public Guid? DirectSecond { get; init; }
    public long LastSequence { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

internal sealed class PrivateConversationConfiguration : IEntityTypeConfiguration<PrivateConversation> {
    public void Configure(EntityTypeBuilder<PrivateConversation> builder) {
        builder.ToTable("Collaboration_Conversations", table =>
            table.HasCheckConstraint("CK_Conversations_Pair", """
                ("Kind" = 'Group' AND "DirectFirst" IS NULL AND "DirectSecond" IS NULL) OR
                ("Kind" = 'Direct' AND "DirectFirst" IS NOT NULL AND "DirectSecond" IS NOT NULL AND "DirectFirst" < "DirectSecond")
                """));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.Title).HasMaxLength(ConversationLimits.Title);
        builder.HasIndex(row => new { row.DirectFirst, row.DirectSecond }).IsUnique();
        builder.HasIndex(row => new { row.UpdatedAtUtc, row.Id });
    }
}

internal sealed class PrivateMembership {
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ConversationId { get; init; }
    public Guid UserId { get; init; }
    public string DisplayName { get; set; } = string.Empty;
    public ConversationMembership State { get; set; }
    public DateTimeOffset InvitedAtUtc { get; init; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public DateTimeOffset? EndedAtUtc { get; set; }
    public bool IncludeHistory { get; set; }
    public long JoinedAfter { get; set; }
    public long LastRead { get; set; }
    public bool Archived { get; set; }
}

internal sealed class PrivateMembershipConfiguration : IEntityTypeConfiguration<PrivateMembership> {
    public void Configure(EntityTypeBuilder<PrivateMembership> builder) {
        builder.ToTable("Collaboration_Memberships", table =>
            table.HasCheckConstraint("CK_Memberships_Read", "\"LastRead\" >= \"JoinedAfter\" AND \"JoinedAfter\" >= 0"));
        builder.HasKey(row => row.Id);
        builder.HasOne<PrivateConversation>().WithMany().HasForeignKey(row => row.ConversationId);
        builder.Property(row => row.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.DisplayName).HasMaxLength(CollaborationTextLimits.DisplayName);
        builder.HasIndex(row => new { row.ConversationId, row.UserId }).IsUnique().HasFilter("\"EndedAtUtc\" IS NULL");
        builder.HasIndex(row => new { row.UserId, row.State, row.Archived }).HasFilter("\"EndedAtUtc\" IS NULL");
    }
}

internal sealed class PrivateMessage {
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ConversationId { get; init; }
    public long Sequence { get; init; }
    public Guid AuthorId { get; init; }
    public Guid MembershipId { get; init; }
    public Guid? AgentId { get; init; }
    public string AuthorName { get; init; } = string.Empty;
    public Guid SubmissionId { get; init; }
    public string Body { get; init; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; init; }
    public ConversationTargetKind? TargetKind { get; init; }
    public Guid? TargetId { get; init; }
    public Guid? TargetProjectId { get; init; }
    public Guid? TargetLifetimeId { get; init; }
}

internal sealed class PrivateMessageConfiguration : IEntityTypeConfiguration<PrivateMessage> {
    public void Configure(EntityTypeBuilder<PrivateMessage> builder) {
        builder.ToTable("Collaboration_PrivateMessages", table => {
            table.HasCheckConstraint("CK_PrivateMessages_Sequence", "\"Sequence\" > 0");
            table.HasCheckConstraint("CK_PrivateMessages_Target", """
                ("TargetKind" IS NULL AND "TargetId" IS NULL AND "TargetProjectId" IS NULL AND "TargetLifetimeId" IS NULL) OR
                ("TargetKind" IS NOT NULL AND "TargetId" IS NOT NULL)
                """);
        });
        builder.HasKey(row => row.Id);
        builder.HasOne<PrivateConversation>().WithMany().HasForeignKey(row => row.ConversationId);
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.MembershipId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(row => row.AuthorName).HasMaxLength(CollaborationTextLimits.DisplayName);
        builder.Property(row => row.Body).HasMaxLength(ConversationLimits.Body);
        builder.Property(row => row.TargetKind).HasConversion<string>().HasMaxLength(32);
        builder.HasIndex(row => new { row.ConversationId, row.Sequence }).IsUnique();
        builder.HasIndex(row => new { row.AuthorId, row.SubmissionId }).IsUnique();
    }
}

internal sealed class PrivateMessageTag {
    public Guid MessageId { get; init; }
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public Guid AddedBy { get; init; }
}

internal sealed class PrivateMessageTagConfiguration : IEntityTypeConfiguration<PrivateMessageTag> {
    public void Configure(EntityTypeBuilder<PrivateMessageTag> builder) {
        builder.ToTable("Collaboration_PrivateTags");
        builder.HasKey(row => new { row.MessageId, row.Key });
        builder.HasOne<PrivateMessage>().WithMany().HasForeignKey(row => row.MessageId);
        builder.Property(row => row.Key).HasMaxLength(ConversationLimits.Tag);
        builder.Property(row => row.Label).HasMaxLength(ConversationLimits.Tag);
        builder.HasIndex(row => new { row.Key, row.MessageId });
    }
}

internal sealed class PrivateStartReceipt {
    public Guid UserId { get; init; }
    public Guid SubmissionId { get; init; }
    public Guid ConversationId { get; init; }
    public Guid[]? AgentIds { get; init; }
    public Guid[] Recipients { get; init; } = [];
    public Guid? SourceMembershipId { get; init; }
    public long? SourceThrough { get; init; }
}

internal sealed class PrivateStartReceiptConfiguration : IEntityTypeConfiguration<PrivateStartReceipt> {
    public void Configure(EntityTypeBuilder<PrivateStartReceipt> builder) {
        builder.ToTable("Collaboration_StartReceipts");
        builder.HasKey(row => new { row.UserId, row.SubmissionId });
        builder.HasOne<PrivateConversation>().WithMany().HasForeignKey(row => row.ConversationId);
    }
}

internal sealed class PrivateTaskReceipt {
    public Guid UserId { get; init; }
    public Guid OperationId { get; init; }
    public Guid ConversationId { get; init; }
    public Guid MembershipId { get; init; }
    public Guid ProjectId { get; init; }
    public Guid LifetimeId { get; init; }
    public string Title { get; init; } = string.Empty;
    public long StartUtcTicks { get; init; }
    public long DurationTicks { get; init; }
    public string? DetailsHash { get; init; }
    public string? TaskNodeId { get; set; }
    public Guid LinkSubmissionId { get; init; } = Guid.NewGuid();
    public Guid? LinkMessageId { get; set; }
}

internal sealed class PrivateTaskReceiptConfiguration : IEntityTypeConfiguration<PrivateTaskReceipt> {
    public void Configure(EntityTypeBuilder<PrivateTaskReceipt> builder) {
        builder.ToTable("Collaboration_TaskReceipts");
        builder.HasKey(row => new { row.UserId, row.OperationId });
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.MembershipId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(row => row.Title).HasMaxLength(200);
        builder.Property(row => row.DetailsHash).HasMaxLength(64);
        builder.HasIndex(row => row.LinkSubmissionId).IsUnique();
    }
}
