using CanDoItAll.AgentFramework.Usage;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.AgentFramework;

public sealed record AccountUsageGroup(AccountAgentActivity Activity, int Requests, long Tokens, decimal KnownUsd, int Unpriced);
public sealed record ProjectUsageDay(DateTime DateUtc, int Requests, long Tokens, decimal KnownUsd, int Unpriced);

public sealed class AccountAgentUsageStore(IDbContextFactory<AgentHistoryDbContext> factory, TimeProvider clock)
    : IBoundedProviderUsageProjectionSource {
    public string SourceName => "assigned-agent-chats";
    public ProviderUsageWorkloadKind WorkloadKind => ProviderUsageWorkloadKind.Agent;

    public async Task AppendAsync(AccountAgentUsage item, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        db.Add(item);
        await db.SaveChangesAsync(token);
    }

    public async Task<IReadOnlyList<AccountUsageGroup>> SummarizeAsync(Guid instance, Guid profile, Guid? account,
        DateTimeOffset since, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        return await Query(db, instance, profile, account, since).GroupBy(row => row.Activity)
            .Select(group => new AccountUsageGroup(group.Key, group.Count(),
                group.Sum(row => (long)row.InputTokens + row.OutputTokens), group.Sum(row => row.CostUsd ?? 0),
                group.Count(row => row.CostUsd == null)))
            .ToArrayAsync(token);
    }

    public async Task<IReadOnlyList<ProjectUsageDay>> ProjectHistoryAsync(Guid instance, Guid profile, Guid? account,
        Guid project, Guid lifetime, DateTimeOffset since, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        return await Query(db, instance, profile, account, since)
            .Where(row => row.Activity == AccountAgentActivity.Project && row.ResourceId == project && row.LifetimeOrRunId == lifetime)
            .GroupBy(row => new { row.CompletedAtUtc.Year, row.CompletedAtUtc.Month, row.CompletedAtUtc.Day })
            .OrderByDescending(group => group.Key.Year).ThenByDescending(group => group.Key.Month).ThenByDescending(group => group.Key.Day)
            .Select(group => new ProjectUsageDay(new DateTime(group.Key.Year, group.Key.Month, group.Key.Day, 0, 0, 0, DateTimeKind.Utc),
                group.Count(), group.Sum(row => (long)row.InputTokens + row.OutputTokens),
                group.Sum(row => row.CostUsd ?? 0), group.Count(row => row.CostUsd == null)))
            .ToArrayAsync(token);
    }

    public async Task<IReadOnlyList<ProjectUsageDay>> ProjectTotalsAsync(Guid instance, Guid profile, IReadOnlyDictionary<Guid, Guid> lifetimes,
        DateTimeOffset? from, DateTimeOffset through, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        var projects = lifetimes.Keys.ToArray();
        var versions = lifetimes.Values.ToArray();
        var query = db.Set<AccountAgentUsage>().Where(row => row.InstanceId == instance && row.ProfileId == profile &&
            row.Activity == AccountAgentActivity.Project && row.CompletedAtUtc <= through && row.ResourceId.HasValue &&
            projects.Contains(row.ResourceId.Value) && row.LifetimeOrRunId.HasValue && versions.Contains(row.LifetimeOrRunId.Value));
        if (from.HasValue) {
            query = query.Where(row => row.CompletedAtUtc >= from.Value);
        }
        var groups = await query.GroupBy(row => new { row.ResourceId, row.LifetimeOrRunId,
                row.CompletedAtUtc.Year, row.CompletedAtUtc.Month, row.CompletedAtUtc.Day })
            .Select(group => new {
                group.Key, Requests = group.Count(), Tokens = group.Sum(row => (long)row.InputTokens + row.OutputTokens),
                Cost = group.Sum(row => row.CostUsd ?? 0), Unpriced = group.Count(row => row.CostUsd == null)
            }).ToArrayAsync(token);
        return groups.Where(group => lifetimes[group.Key.ResourceId!.Value] == group.Key.LifetimeOrRunId)
            .GroupBy(group => new DateTime(group.Key.Year, group.Key.Month, group.Key.Day, 0, 0, 0, DateTimeKind.Utc))
            .OrderByDescending(day => day.Key)
            .Select(day => new ProjectUsageDay(day.Key, day.Sum(row => row.Requests), day.Sum(row => row.Tokens),
                day.Sum(row => row.Cost), day.Sum(row => row.Unpriced))).ToArray();
    }

    private static IQueryable<AccountAgentUsage> Query(AgentHistoryDbContext db, Guid instance, Guid profile, Guid? account, DateTimeOffset since) {
        var rows = db.Set<AccountAgentUsage>().Where(row =>
            row.InstanceId == instance && row.ProfileId == profile && row.CompletedAtUtc >= since);
        return account.HasValue ? rows.Where(row => row.AccountId == account) : rows;
    }

    public ValueTask<ProviderUsageSourceResult> ReadAsync(CancellationToken cancellationToken = default) =>
        ReadCoreAsync(null, cancellationToken);

    public ValueTask<ProviderUsageSourceResult> ReadWindowAsync(ProviderUsageWindow window, CancellationToken cancellationToken = default) =>
        ReadCoreAsync(window, cancellationToken);

    private async ValueTask<ProviderUsageSourceResult> ReadCoreAsync(ProviderUsageWindow? window, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        var rows = db.Set<AccountAgentUsage>().AsNoTracking();
        if (window is not null) {
            rows = rows.Where(x => x.CompletedAtUtc >= window.FromUtc && x.CompletedAtUtc < window.ToUtc);
        }
        var results = await rows.ToArrayAsync(token);
        return new(SourceName, WorkloadKind, ProviderUsageSourceState.Complete, results.Select(Map).ToArray(),
            results.Length == 0 ? DateTimeOffset.UnixEpoch : results.Max(item => item.CompletedAtUtc)) {
            Window = window, CoverageVerifiedAtUtc = clock.GetUtcNow()
        };
    }

    private ProviderUsageContribution Map(AccountAgentUsage row) {
        var total = (long)row.InputTokens + row.OutputTokens;
        return new($"{SourceName}:{row.Id:N}", WorkloadKind, ProviderUsageConsumerKind.Agent,
            row.AgentId.ToString("D"), "Assigned agent", row.ProviderId, row.ProviderName, row.ProviderKind,
            row.Model, row.Id.ToString("D"), ProviderUsageExecutionOutcome.Succeeded,
            total == 0 ? ProviderUsageCompleteness.UsageUnavailable : ProviderUsageCompleteness.Observed,
            row.CostUsd.HasValue ? ProviderUsagePricingCompleteness.CalculatedAtExecution : ProviderUsagePricingCompleteness.Unpriced,
            new(row.InputTokens, row.CachedInputTokens, 0, row.OutputTokens, 0, total), row.CostUsd, row.CompletedAtUtc);
    }
}
