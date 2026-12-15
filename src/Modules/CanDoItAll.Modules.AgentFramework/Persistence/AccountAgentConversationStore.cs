using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.AgentFramework;

public sealed record AgentThreadContext(Guid? ProjectId, Guid? LifetimeId, Guid? NodeId, string? BindingHash, string? ContentHash);
public sealed record AgentThreadSummary(Guid SessionId, AgentThreadContext Context, string Title, DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc, int TurnCount);

public sealed class AccountAgentConversationStore(IDbContextFactory<AgentHistoryDbContext> factory) {
    private static IQueryable<AccountAgentConversation> Owned(AgentHistoryDbContext db, AgentConversationOwner owner) =>
        db.Set<AccountAgentConversation>().Where(row => row.AccountId == owner.AccountId && row.InstanceId == owner.InstanceId
            && row.ProfileId == owner.ProfileId && row.AgentId == owner.AgentId);

    public async Task<IReadOnlyList<AgentThreadSummary>> ListAsync(AgentConversationOwner owner, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        return await Owned(db, owner).OrderByDescending(row => row.UpdatedAtUtc).ThenBy(row => row.SessionId)
            .Select(row => new AgentThreadSummary(row.SessionId, new(row.ProjectId, row.LifetimeId, row.NodeId, row.BindingHash, row.ContentHash),
                row.Title, row.CreatedAtUtc, row.UpdatedAtUtc, row.TurnCount)).ToArrayAsync(token);
    }

    public async Task<AccountAgentConversation> ReadAsync(AgentConversationOwner owner, Guid sessionId, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        return await Owned(db, owner).AsNoTracking().SingleOrDefaultAsync(row => row.SessionId == sessionId, token)
            ?? throw new UnauthorizedAccessException();
    }

    public async Task<Guid> SaveAsync(AgentConversationOwner owner, Guid sessionId, Guid? expected, AgentThreadContext context,
        string title, string turnsJson, int turnCount, DateTimeOffset now, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        AccountAgentConversation row;
        if (expected is null) {
            row = new() {
                InstanceId = owner.InstanceId, ProfileId = owner.ProfileId, AccountId = owner.AccountId, AgentId = owner.AgentId,
                SessionId = sessionId, CreatedAtUtc = now, ProjectId = context.ProjectId, LifetimeId = context.LifetimeId,
                NodeId = context.NodeId, BindingHash = context.BindingHash, ContentHash = context.ContentHash
            };
            db.Add(row);
        } else {
            row = await Owned(db, owner).SingleOrDefaultAsync(item => item.SessionId == sessionId, token)
                ?? throw new UnauthorizedAccessException();
            if (row.ConcurrencyToken != expected) {
                throw new DbUpdateConcurrencyException("The conversation changed in another window.");
            }
            if (context != new AgentThreadContext(row.ProjectId, row.LifetimeId, row.NodeId, row.BindingHash, row.ContentHash)) {
                throw new UnauthorizedAccessException();
            }
        }
        row.Title = title;
        row.TurnCount = turnCount;
        row.TurnsJson = turnsJson;
        row.UpdatedAtUtc = now;
        await db.SaveChangesAsync(token);
        return row.ConcurrencyToken;
    }
}
