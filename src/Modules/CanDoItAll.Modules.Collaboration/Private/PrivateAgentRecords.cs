using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Collaboration;

internal sealed class PrivateAgentShare {
    public Guid Id { get; init; }
    public Guid OwnerMembershipId { get; init; }
    public Guid ReaderMembershipId { get; init; }
    public Guid AgentId { get; init; }
    public Guid SessionId { get; init; }
    public Guid Revision { get; init; }
    public int FirstTurn { get; init; }
    public int TurnCount { get; init; }
    public DateTimeOffset SharedAtUtc { get; init; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

internal sealed class PrivateAgentShareConfiguration : IEntityTypeConfiguration<PrivateAgentShare> {
    public void Configure(EntityTypeBuilder<PrivateAgentShare> builder) {
        builder.ToTable("Collaboration_AgentShares", table =>
            table.HasCheckConstraint("CK_AgentShares_Scope", """
                "OwnerMembershipId" <> "ReaderMembershipId" AND "FirstTurn" >= 0 AND "TurnCount" BETWEEN 1 AND 10
                """));
        builder.HasKey(row => row.Id);
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.OwnerMembershipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.ReaderMembershipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OwnerMembershipId, row.SharedAtUtc });
        builder.HasIndex(row => new { row.ReaderMembershipId, row.SharedAtUtc });
    }
}

internal sealed class PrivateAgentParticipation {
    public Guid MembershipId { get; init; }
    public Guid AgentId { get; init; }
}

internal sealed class PrivateAgentParticipationConfiguration : IEntityTypeConfiguration<PrivateAgentParticipation> {
    public void Configure(EntityTypeBuilder<PrivateAgentParticipation> builder) {
        builder.ToTable("Collaboration_AgentParticipants");
        builder.HasKey(row => new { row.MembershipId, row.AgentId });
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.MembershipId);
    }
}

public enum ConversationAgentStage { Proposed, Pending, Completed, Rejected }
public enum ConversationAgentVote { Helpful, Unhelpful }

internal sealed class PrivateAgentActivity {
    public Guid Id { get; init; }
    public Guid MembershipId { get; init; }
    public Guid AgentId { get; init; }
    public Guid BatchId { get; init; }
    public Guid[] MessageIds { get; init; } = [];
    public DateTimeOffset CreatedAtUtc { get; init; }
    public ConversationAgentStage Stage { get; set; }
    public string? RequestDigest { get; init; }
    public string? Answer { get; set; }
    public long? Tokens { get; set; }
    public decimal? CostUsd { get; set; }
    public ConversationAgentVote? Vote { get; set; }
}

internal sealed class PrivateAgentActivityConfiguration : IEntityTypeConfiguration<PrivateAgentActivity> {
    public void Configure(EntityTypeBuilder<PrivateAgentActivity> builder) {
        builder.ToTable("Collaboration_AgentActivities");
        builder.HasKey(row => row.Id);
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.MembershipId);
        builder.Property(row => row.Stage).HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.RequestDigest).HasMaxLength(64);
        builder.Property(row => row.Vote).HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(row => new { row.MembershipId, row.CreatedAtUtc });
        builder.HasIndex(row => new { row.MembershipId, row.BatchId, row.AgentId }).IsUnique();
    }
}

internal sealed class PrivateChatAgent {
    public Guid MembershipId { get; init; }
    public Guid AgentId { get; init; }
    public required string Name { get; set; }
}

internal sealed class PrivateChatAgentConfiguration : IEntityTypeConfiguration<PrivateChatAgent> {
    public void Configure(EntityTypeBuilder<PrivateChatAgent> builder) {
        builder.ToTable("Collaboration_ChatAgents");
        builder.HasKey(row => new { row.MembershipId, row.AgentId });
        builder.Property(row => row.Name).HasMaxLength(CollaborationTextLimits.DisplayName);
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.MembershipId);
    }
}
