using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Repositories;

public sealed class EfLlmChatConversationRepository(SimpleChatsDbContext dbContext) : ILlmChatConversationRepository
{
    public async Task<LlmChatConversation?> TryGetAsync(
        LlmChatConversationId id,
        CancellationToken cancellationToken = default)
    {
        var row = await dbContext.Set<LlmChatConversationRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id.Value, cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : LlmChatPersistenceMapper.ToDomain(row);
    }

    public async Task CreateAsync(LlmChatConversation conversation, CancellationToken cancellationToken = default, Guid? ownerAccountId = null)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        await LlmChatWriteAdmission.RequireCreateAsync(conversation.Id.Value, cancellationToken, LlmChatWriteResource.ConversationMetadata);
        var row = LlmChatPersistenceMapper.ToRow(conversation);
        row.OwnerAccountId = ownerAccountId;
        dbContext.Add(row);
    }

    public async Task ReplaceAsync(
        LlmChatConversation conversation,
        long expectedConcurrencyToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedConcurrencyToken);
        await LlmChatWriteAdmission.RequireTargetAsync(conversation.Id.Value, cancellationToken, LlmChatWriteResource.ConversationMetadata);
        var affected = await dbContext.Set<LlmChatConversationRow>()
            .Where(row => row.Id == conversation.Id.Value && row.ConcurrencyToken == expectedConcurrencyToken)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.Title, conversation.Title)
                .SetProperty(row => row.Status, conversation.Status)
                .SetProperty(row => row.UpdatedAtUtc, conversation.UpdatedAtUtc)
                .SetProperty(row => row.ConcurrencyToken, conversation.ConcurrencyToken),
                cancellationToken)
            .ConfigureAwait(false);
        if (affected != 1)
        {
            throw new LlmChatPersistenceConcurrencyException(LlmChatConcurrencyResource.Conversation);
        }
    }
}
