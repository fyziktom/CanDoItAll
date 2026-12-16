using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Usage;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Usage;

public sealed class SimpleChatProviderUsageProjectionSource(
    IDbContextFactory<SimpleChatsDbContext> dbContextFactory,
    ILogger<SimpleChatProviderUsageProjectionSource> logger) : IBoundedProviderUsageProjectionSource, ILlmChatUsage
{
    public const string SourceIdentity = "simple-chats-ef";

    public string SourceName => SourceIdentity;

    public async Task<LlmChatUsage> SummarizeAsync(Guid? owner, Guid? conversationId, DateTimeOffset since, CancellationToken token) {
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        var conversations = db.Set<LlmChatConversationRow>().AsNoTracking();
        if (owner.HasValue) {
            conversations = conversations.Where(row => row.OwnerAccountId == owner);
        }
        if (conversationId.HasValue) {
            conversations = conversations.Where(row => row.Id == conversationId);
        }
        var prices = from chat in conversations
                     join operation in db.Set<LlmChatOperationRow>() on chat.Id equals operation.ConversationId
                     join call in db.Set<LlmChatInvocationRecordRow>() on operation.Id equals call.OperationId
                     where call.CompletedAtUtc >= since
                     select new { Tokens = (long)call.InputTokens + call.OutputTokens, Cost = call.ProviderCostUsd ?? call.CalculatedCostUsd };
        return await prices.GroupBy(_ => 1).Select(group => new LlmChatUsage(group.Count(), group.Sum(item => item.Tokens),
            group.Sum(item => item.Cost ?? 0), group.Count(item => item.Cost == null))).SingleOrDefaultAsync(token);
    }

    public ProviderUsageWorkloadKind WorkloadKind => ProviderUsageWorkloadKind.SimpleChat;

    public ValueTask<ProviderUsageSourceResult> ReadAsync(
        CancellationToken cancellationToken = default)
        => ReadCoreAsync(null, cancellationToken);

    public ValueTask<ProviderUsageSourceResult> ReadWindowAsync(ProviderUsageWindow window, CancellationToken cancellationToken = default)
        => ReadCoreAsync(window ?? throw new ArgumentNullException(nameof(window)), cancellationToken);

    private async ValueTask<ProviderUsageSourceResult> ReadCoreAsync(ProviderUsageWindow? window, CancellationToken cancellationToken)
    {
        try
        {
            await using var dbContext = await dbContextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);
            var invocations = dbContext.Set<LlmChatInvocationRecordRow>().AsNoTracking();
            if (window is not null) {
                invocations = invocations.Where(invocation => invocation.CompletedAtUtc >= window.FromUtc && invocation.CompletedAtUtc < window.ToUtc);
            }
            var rows = await (
                    from invocation in invocations
                    join operation in dbContext.Set<LlmChatOperationRow>().AsNoTracking()
                        on invocation.OperationId equals operation.Id
                    join conversation in dbContext.Set<LlmChatConversationRow>().AsNoTracking()
                        on operation.ConversationId equals conversation.Id
                    join revision in dbContext.Set<LlmChatDefinitionRevisionRow>().AsNoTracking()
                        on new { conversation.DefinitionId, Revision = conversation.DefinitionRevision }
                        equals new { revision.DefinitionId, revision.Revision }
                    select new SimpleChatUsageRow(
                        invocation.OperationId,
                        invocation.Ordinal,
                        conversation.DefinitionId,
                        revision.Name,
                        invocation.ProviderProfileId,
                        invocation.ProviderName,
                        invocation.ProviderKind,
                        invocation.Model,
                        operation.Status,
                        invocation.UsageStatus,
                        invocation.PricingStatus,
                        invocation.InputTokens,
                        invocation.CachedInputTokens,
                        invocation.OutputTokens,
                        invocation.ProviderCostUsd,
                        invocation.CalculatedCostUsd,
                        invocation.CompletedAtUtc))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var updatedAtUtc = rows.Count == 0
                ? DateTimeOffset.UnixEpoch
                : rows.Max(row => row.CompletedAtUtc);
            return new(
                SourceIdentity,
                ProviderUsageWorkloadKind.SimpleChat,
                ProviderUsageSourceState.Complete,
                rows.Select(Map).ToList(),
                updatedAtUtc) { Window = window, CoverageVerifiedAtUtc = DateTimeOffset.UtcNow };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read the Simple Chat provider usage projection.");
            return ProviderUsageSourceResult.Failed(
                SourceIdentity,
                ProviderUsageWorkloadKind.SimpleChat,
                "simple_chat_usage_read_failed",
                "Simple Chat usage could not be read from the database.",
                DateTimeOffset.UnixEpoch) with { Window = window };
        }
    }

    private static ProviderUsageContribution Map(SimpleChatUsageRow row)
    {
        return new(
            $"{row.OperationId:N}:{row.Ordinal}",
            ProviderUsageWorkloadKind.SimpleChat,
            ProviderUsageConsumerKind.SimpleChatDefinition,
            row.DefinitionId.ToString("D"),
            row.DefinitionName,
            row.ProviderProfileId,
            row.ProviderName,
            row.ProviderKind,
            row.Model,
            row.OperationId.ToString("D"),
            MapOutcome(row.OperationStatus),
            MapUsage(row),
            MapPricing(row.PricingStatus),
            new(
                row.InputTokens,
                row.CachedInputTokens,
                CacheWriteTokens: 0,
                row.OutputTokens,
                ReasoningTokens: 0,
                (long)row.InputTokens + row.OutputTokens),
            row.ProviderCostUsd ?? row.CalculatedCostUsd,
            row.CompletedAtUtc);
    }

    private static ProviderUsageExecutionOutcome MapOutcome(LlmChatOperationStatus status)
    {
        return status switch
        {
            LlmChatOperationStatus.Succeeded => ProviderUsageExecutionOutcome.Succeeded,
            LlmChatOperationStatus.Failed => ProviderUsageExecutionOutcome.Failed,
            LlmChatOperationStatus.Cancelled => ProviderUsageExecutionOutcome.Cancelled,
            _ => ProviderUsageExecutionOutcome.Unknown
        };
    }

    private static ProviderUsageCompleteness MapUsage(SimpleChatUsageRow row)
    {
        return row.UsageStatus switch
        {
            LlmChatInvocationUsageEvidenceStatus.Observed => ProviderUsageCompleteness.Observed,
            LlmChatInvocationUsageEvidenceStatus.MissingAfterProviderActivity =>
                ProviderUsageCompleteness.MissingAfterProviderActivity,
            LlmChatInvocationUsageEvidenceStatus.UsageUnavailable => ProviderUsageCompleteness.UsageUnavailable,
            LlmChatInvocationUsageEvidenceStatus.LegacyKnownTokens
                when row.InputTokens > 0 || row.OutputTokens > 0 || row.CachedInputTokens > 0 =>
                ProviderUsageCompleteness.LegacyKnownTokens,
            LlmChatInvocationUsageEvidenceStatus.LegacyKnownTokens => ProviderUsageCompleteness.UsageUnavailable,
            _ => throw new ArgumentOutOfRangeException(
                nameof(row.UsageStatus),
                row.UsageStatus,
                "Unknown Simple Chat usage status.")
        };
    }

    private static ProviderUsagePricingCompleteness MapPricing(
        LlmChatInvocationPricingEvidenceStatus status)
    {
        return status switch
        {
            LlmChatInvocationPricingEvidenceStatus.ProviderReported =>
                ProviderUsagePricingCompleteness.ProviderReported,
            LlmChatInvocationPricingEvidenceStatus.CalculatedAtExecution =>
                ProviderUsagePricingCompleteness.CalculatedAtExecution,
            LlmChatInvocationPricingEvidenceStatus.Unpriced => ProviderUsagePricingCompleteness.Unpriced,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown Simple Chat pricing status.")
        };
    }

    private sealed record SimpleChatUsageRow(
        Guid OperationId,
        int Ordinal,
        Guid DefinitionId,
        string DefinitionName,
        Guid ProviderProfileId,
        string ProviderName,
        ProviderKind ProviderKind,
        string Model,
        LlmChatOperationStatus OperationStatus,
        LlmChatInvocationUsageEvidenceStatus UsageStatus,
        LlmChatInvocationPricingEvidenceStatus PricingStatus,
        int InputTokens,
        int CachedInputTokens,
        int OutputTokens,
        decimal? ProviderCostUsd,
        decimal? CalculatedCostUsd,
        DateTimeOffset CompletedAtUtc);
}
