using CanDoItAll.AgentFramework.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.AgentFramework;

public enum AccountAgentActivity { Conversation, Project, WorkflowReview, ProcessReview }

public sealed class AccountAgentUsage {
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid InstanceId { get; init; }
    public required Guid ProfileId { get; init; }
    public required Guid AccountId { get; init; }
    public required Guid AgentId { get; init; }
    public required AccountAgentActivity Activity { get; init; }
    public Guid? ResourceId { get; init; }
    public Guid? LifetimeOrRunId { get; init; }
    public Guid? SessionId { get; init; }
    public required Guid ProviderId { get; init; }
    public required ProviderKind ProviderKind { get; init; }
    public required string ProviderName { get; init; }
    public required string Model { get; init; }
    public required int InputTokens { get; init; }
    public required int CachedInputTokens { get; init; }
    public required int OutputTokens { get; init; }
    public decimal? CostUsd { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
}

internal sealed class AccountAgentUsageConfiguration : IEntityTypeConfiguration<AccountAgentUsage> {
    public void Configure(EntityTypeBuilder<AccountAgentUsage> builder) {
        builder.ToTable("AgentFramework_AccountUsage");
        builder.HasKey(row => row.Id);
        builder.HasIndex(row => new { row.InstanceId, row.ProfileId, row.AccountId, row.CompletedAtUtc });
        builder.HasIndex(row => row.CompletedAtUtc);
    }
}
