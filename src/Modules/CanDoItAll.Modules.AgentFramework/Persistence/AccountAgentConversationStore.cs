using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.AgentFramework;

public sealed record AgentThreadContext(Guid? ProjectId, Guid? LifetimeId, Guid? NodeId, string? BindingHash, string? ContentHash);
public sealed record AgentThreadSummary(Guid SessionId, AgentThreadContext Context, string Title, DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc, int TurnCount);
public sealed record AgentThreadSlice(Guid? ProjectId, Guid? LifetimeId, Guid? NodeId, string? BindingHash, string? ContentHash,
    Guid Revision, int TurnCount, int Start, string TurnsJson, string SourcesJson, bool RequiresGantt);

public sealed class AccountAgentConversationStore(IDbContextFactory<AgentHistoryDbContext> factory) {
    private static IQueryable<AccountAgentConversation> Owned(AgentHistoryDbContext db, AgentConversationOwner owner) =>
        db.Set<AccountAgentConversation>().Where(row => row.AccountId == owner.AccountId && row.InstanceId == owner.InstanceId
            && row.ProfileId == owner.ProfileId && row.AgentId == owner.AgentId);

    public async Task<IReadOnlyList<AgentThreadSummary>> ListAsync(AgentConversationOwner owner, CancellationToken token, int offset = 0) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await using var db = await factory.CreateDbContextAsync(token);
        return await Owned(db, owner).OrderByDescending(row => row.UpdatedAtUtc).ThenBy(row => row.SessionId).Skip(offset).Take(50)
            .Select(row => new AgentThreadSummary(row.SessionId, new(row.ProjectId, row.LifetimeId, row.NodeId, row.BindingHash, row.ContentHash),
                row.Title, row.CreatedAtUtc, row.UpdatedAtUtc, row.TurnCount)).ToArrayAsync(token);
    }

    public async Task<AgentThreadSlice> ReadSliceAsync(AgentConversationOwner owner, Guid sessionId, int? before, int count,
        CancellationToken token) {
        if (count is < 1 or > 10 || before is <= 0) {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
        await using var db = await factory.CreateDbContextAsync(token);
        // Validate dependencies across the original conversation, but only transfer the requested text and bounded proofs.
        var end = before ?? int.MaxValue;
        var row = await db.Database.SqlQuery<AgentThreadSlice>($"""
            WITH source AS (
                SELECT "ProjectId", "LifetimeId", "NodeId", "BindingHash", "ContentHash", "ConcurrencyToken" AS "Revision",
                       "TurnCount", "TurnsJson"::jsonb AS turns, LEAST("TurnCount", {end}) AS stop
                FROM "AgentFramework_AccountConversations"
                WHERE "InstanceId" = {owner.InstanceId} AND "ProfileId" = {owner.ProfileId} AND "AccountId" = {owner.AccountId}
                    AND "AgentId" = {owner.AgentId} AND "SessionId" = {sessionId}
            )
            SELECT "ProjectId", "LifetimeId", "NodeId", "BindingHash", "ContentHash", "Revision", "TurnCount",
                   GREATEST(stop - {count}, 0) AS "Start",
                   (SELECT jsonb_agg(jsonb_build_object('Question', item->'Question', 'Answer', item->'Answer') ORDER BY n)::text
                    FROM jsonb_array_elements(turns) WITH ORDINALITY AS t(item, n)
                    WHERE n > stop - {count} AND n <= stop) AS "TurnsJson",
                   COALESCE((SELECT jsonb_agg(proof)::text FROM
                       (SELECT DISTINCT proof FROM jsonb_path_query(turns, '$[*].Sources[*]') AS p(proof) LIMIT 51) proofs), '[]') AS "SourcesJson",
                   jsonb_path_exists(turns, '$[*] ? (@.UsedGantt == true)') AS "RequiresGantt"
            FROM source WHERE "TurnCount" > 0 AND jsonb_array_length(turns) = "TurnCount"
            """).SingleOrDefaultAsync(token);
        return row ?? throw new UnauthorizedAccessException();
    }

    public async Task<AccountAgentConversation> ReadAsync(AgentConversationOwner owner, Guid sessionId, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        return await Owned(db, owner).AsNoTracking().SingleOrDefaultAsync(row => row.SessionId == sessionId, token)
            ?? throw new UnauthorizedAccessException();
    }

    public async Task<bool> IsCurrentAsync(AgentConversationOwner owner, Guid sessionId, Guid revision, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        return await Owned(db, owner).AnyAsync(row => row.SessionId == sessionId && row.ConcurrencyToken == revision, token);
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
