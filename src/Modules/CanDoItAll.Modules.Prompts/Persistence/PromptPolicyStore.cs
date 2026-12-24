using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Prompts;

internal sealed record PromptPolicyStore(PromptsDbContext Db, PromptPolicyAuthority Authority, DateTimeOffset Now) {
    private static readonly SemaphoreSlim MemoryTransaction = new(1, 1);

    public static async Task<T> RunAsync<T>(IDbContextFactory<PromptsDbContext> factory, TimeProvider time,
        Func<PromptPolicyStore, Task<T>> action, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        if (!db.Database.IsRelational()) {
            await MemoryTransaction.WaitAsync(token);
            try {
                var state = await db.Set<PromptPolicyAuthority>().SingleOrDefaultAsync(token);
                if (state is null) {
                    state = new() { Revision = await LatestRevisionAsync(db, token) };
                    db.Add(state);
                }
                return await ApplyAsync(new(db, state, time.GetUtcNow()), action, token);
            } finally {
                MemoryTransaction.Release();
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var authority = await db.Set<PromptPolicyAuthority>()
            .FromSql($"""SELECT * FROM "Prompts_PolicyAuthority" WHERE "Id" = {PromptPolicyAuthority.Singleton} FOR UPDATE""")
            .SingleAsync(token);
        var now = await DatabaseTimeAsync(db, token);
        var result = await ApplyAsync(new(db, authority, now), action, token);
        await transaction.CommitAsync(token);
        return result;
    }

    private static async Task<T> ApplyAsync<T>(PromptPolicyStore store, Func<PromptPolicyStore, Task<T>> action,
        CancellationToken token) {
        var authority = store.Authority;
        if (authority.Id != PromptPolicyAuthority.Singleton ||
            authority.Protocol is not (PromptPolicyAuthority.ProtocolVersion or PromptPolicyAuthority.OutputProtocolVersion) ||
            authority.DatasetId == Guid.Empty || authority.TransitionId.HasValue != authority.OwnerId.HasValue ||
            authority.TransitionId.HasValue != authority.DeadlineUtc.HasValue ||
            authority.TransitionId.HasValue != (authority.DraftDigest is not null) ||
            authority.Revision < 0 || authority.Epoch < 0 ||
            authority.Revision != await LatestRevisionAsync(store.Db, token)) {
            throw new PromptPolicyUnavailableException();
        }
        if (authority.TransitionId.HasValue && authority.DeadlineUtc <= store.Now) {
            store.ClearTransition();
        }
        var result = await action(store);
        await store.Db.SaveChangesAsync(token);
        return result;
    }

    private static async Task<int> LatestRevisionAsync(PromptsDbContext db, CancellationToken token) {
        var latest = await db.Set<PromptPolicyRecord>().Select(row => (int?)row.Revision).MaxAsync(token);
        return latest switch {
            null => 0,
            <= 0 => throw new PromptPolicyUnavailableException(),
            _ => latest.Value
        };
    }

    private static Task<DateTimeOffset> DatabaseTimeAsync(PromptsDbContext db, CancellationToken token) =>
        db.Database.SqlQuery<DateTimeOffset>($"""SELECT clock_timestamp() AS "Value" """).SingleAsync(token);

    public async Task RequireUnexpiredAsync(TimeProvider time, CancellationToken token) {
        var now = Db.Database.IsRelational() ? await DatabaseTimeAsync(Db, token) : time.GetUtcNow();
        if (Authority.DeadlineUtc is not { } deadline || now >= deadline) {
            throw new PromptPolicyUnavailableException();
        }
    }

    public void ClearTransition() {
        Authority.TransitionId = null;
        Authority.OwnerId = null;
        Authority.DeadlineUtc = null;
        Authority.DraftDigest = null;
    }

    public async Task<PromptPolicy> ReadAsync(CancellationToken token) {
        if (Authority.Revision == 0) {
            return PromptPolicy.Initial;
        }
        var row = await Db.Set<PromptPolicyRecord>().AsNoTracking().SingleAsync(item => item.Revision == Authority.Revision, token);
        return PromptFirewall.Read(row);
    }

    public async Task<PromptPolicy?> ReplayAsync(Guid publicationId, string digest, CancellationToken token) {
        var row = await Db.Set<PromptPolicyRecord>().AsNoTracking().SingleOrDefaultAsync(item => item.PublicationId == publicationId, token);
        if (row is null) {
            return null;
        }
        if (row.DraftDigest != digest) {
            throw new PromptPolicyConflict();
        }
        return PromptFirewall.Read(row);
    }
}
