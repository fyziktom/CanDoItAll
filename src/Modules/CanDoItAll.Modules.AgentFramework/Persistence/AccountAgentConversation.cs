using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.AgentFramework;

public readonly record struct AgentConversationOwner(Guid InstanceId, Guid ProfileId, Guid AccountId, Guid AgentId);

public sealed class AccountAgentConversation : IHasConcurrencyToken {
    public Guid InstanceId { get; init; }
    public Guid ProfileId { get; init; }
    public Guid AccountId { get; init; }
    public Guid AgentId { get; init; }
    public Guid SessionId { get; init; }
    public Guid? ProjectId { get; init; }
    public Guid? LifetimeId { get; init; }
    public Guid? NodeId { get; init; }
    public string? ContentHash { get; init; }
    public string? BindingHash { get; init; }
    public string Title { get; set; } = string.Empty;
    public string TurnsJson { get; set; } = "[]";
    public int TurnCount { get; set; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public Guid ConcurrencyToken { get; set; }
}

internal sealed class AccountAgentConversationConfiguration : IEntityTypeConfiguration<AccountAgentConversation> {
    public void Configure(EntityTypeBuilder<AccountAgentConversation> builder) {
        builder.ToTable("AgentFramework_AccountConversations");
        builder.HasKey(row => new { row.InstanceId, row.ProfileId, row.AccountId, row.AgentId, row.SessionId });
        builder.HasIndex(row => new { row.InstanceId, row.ProfileId, row.AccountId, row.AgentId, row.UpdatedAtUtc });
        builder.Property(row => row.Title).HasMaxLength(256);
        builder.Property(row => row.ConcurrencyToken).IsConcurrencyToken();
    }
}
