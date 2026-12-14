using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.ReadModels;

internal sealed class LlmChatConversationOwnership(IDbContextFactory<SimpleChatsDbContext> factory) : ILlmChatConversationOwnership {
    public async Task<bool> ContainsAsync(Guid accountId, Guid? conversationId, Guid? operationId, CancellationToken token) {
        if (accountId == Guid.Empty || conversationId is null && operationId is null) {
            return false;
        }
        await using var db = await factory.CreateDbContextAsync(token);
        var owned = db.Set<LlmChatConversationRow>().Where(row => row.OwnerAccountId == accountId);
        if (conversationId is { } id) {
            owned = owned.Where(row => row.Id == id);
        }
        if (operationId is { } operation) {
            owned = owned.Where(row => db.Set<LlmChatOperationRow>().Any(op => op.Id == operation && op.ConversationId == row.Id));
        }
        return await owned.AnyAsync(token);
    }
}
