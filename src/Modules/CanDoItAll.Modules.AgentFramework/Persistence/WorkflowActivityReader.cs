using CanDoItAll.SharedKernel;
using CanDoItAll.AgentFramework.Models;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.AgentFramework;

public sealed record WorkflowActivityEntry(Guid Id, Guid Workflow, string Name, WorkflowRunState State,
    DateTimeOffset Updated, long? Tokens, decimal? Cost, bool Incomplete);

public sealed record WorkflowActivityAudience(Guid Instance, Guid Profile, Guid User, bool Operator,
    IReadOnlySet<Guid> Workflows, IReadOnlySet<Guid> Processes) {
    public bool StandaloneOnly { get; init; }
}

public sealed class WorkflowActivityReader(IDbContextFactory<WorkflowDbContext> contexts) {
    public Task<IReadOnlyList<WorkflowActivityEntry>> ReadWorkspaceAsync(DateTimeOffset since, CancellationToken token) =>
        ReadAsync(since, null, null, token);

    public Task<IReadOnlyList<WorkflowActivityEntry>> ReadAssignedAsync(DateTimeOffset since, WorkflowActivityAudience audience,
        Guid? runId, CancellationToken token) => ReadAsync(since, audience ?? throw new ArgumentNullException(nameof(audience)), runId, token);

    public Task<IReadOnlyList<WorkflowActivityEntry>> ReadWorkspaceAccountChargesAsync(Guid instance, Guid profile,
        DateTimeOffset since, DateTimeOffset through, CancellationToken token) =>
        ReadAsync(since, new(instance, profile, Guid.Empty, true, new HashSet<Guid>(), new HashSet<Guid>()) { StandaloneOnly = true },
            null, token, through: through);

    public Task<IReadOnlyList<WorkflowActivityEntry>> ReadProjectChargesAsync(Guid instance, Guid profile, IReadOnlySet<ProjectCostScope> scopes,
        DateTimeOffset since, DateTimeOffset through, CancellationToken token) =>
        ReadAsync(since, new(instance, profile, Guid.Empty, true, new HashSet<Guid>(), new HashSet<Guid>()), null, token, scopes, through);

    private async Task<IReadOnlyList<WorkflowActivityEntry>> ReadAsync(DateTimeOffset since, WorkflowActivityAudience? audience,
        Guid? runId, CancellationToken token, IReadOnlySet<ProjectCostScope>? scopes = null, DateTimeOffset? through = null) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var runs = db.Set<WorkflowRunRecordEntity>().AsNoTracking().Where(row => row.UpdatedAtUtc >= since);
        if (runId is { } id) {
            runs = runs.Where(run => run.RunId == id);
        }
        if (through is not null) {
            runs = runs.Where(run => run.OriginProjectId == null && run.OriginKind == WorkflowLaunchOriginKind.Api &&
                run.UpdatedAtUtc <= through);
        } else if (audience is not null) {
            var ids = audience.Workflows.ToArray();
            runs = runs.Where(run => run.OriginProjectId == null && ids.Contains(run.WorkflowId));
        }
        var usage = from item in db.Set<WorkflowUsageObservationRecordEntity>()
                    join run in runs on new { item.RunId, item.WorkflowId } equals new { run.RunId, run.WorkflowId }
                    group item by item.RunId into totals
                    select new {
                        Run = totals.Key, Tokens = (long?)totals.Sum(item => (long)item.TotalTokens),
                        Priced = (int?)totals.Count(item => item.CostUsd != null), Samples = (int?)totals.Count(),
                        Cost = totals.Sum(item => item.CostUsd)
                    };
        var rows = from run in runs
                   join definition in db.Set<WorkflowDefinitionRecord>() on new { run.WorkflowId, run.VersionId }
                       equals new { definition.WorkflowId, definition.VersionId } into definitions
                   from definition in definitions.DefaultIfEmpty()
                   join item in usage on run.RunId equals item.Run into charges
                   from item in charges.DefaultIfEmpty()
                   orderby run.UpdatedAtUtc descending, run.RunId descending
                   select new { run.RunId, run.WorkflowId, definition.Name, run.State, run.UpdatedAtUtc,
                       Origin = audience == null ? null : run.OriginJson, item.Tokens, item.Cost, item.Priced, item.Samples };
        var visible = new List<WorkflowActivityEntry>();
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(token)) {
            if (audience is not null) {
                var source = WorkflowRunRecordEntity.ReadOrigin(row.Origin ?? string.Empty);
                if (source?.AccountAuthority is not { } account || account.InstanceId != audience.Instance ||
                    account.ProfileId != audience.Profile || !audience.Operator && account.AccountId != audience.User ||
                    through.HasValue && source is not WorkflowLaunchOrigin.Api ||
                    scopes is not null && (account.CostScope is null || !scopes.Contains(account.CostScope)) ||
                    account.ProcessDefinitionId is { } parent && (audience.StandaloneOnly || !audience.Processes.Contains(parent)) ||
                    source.StructureAuthority?.ProjectScope is not null) {
                    continue;
                }
            }
            visible.Add(new(row.RunId, row.WorkflowId, row.Name ?? row.WorkflowId.ToString("D"), row.State, row.UpdatedAtUtc,
                row.Tokens, row.Priced > 0 ? row.Cost : null, row.Samples is null || row.Samples != row.Priced));
        }
        return visible;
    }
}
