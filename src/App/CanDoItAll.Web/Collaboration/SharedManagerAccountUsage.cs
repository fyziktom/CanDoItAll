using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.SharedKernel;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedManagerAccountUsage(AccountAgentUsageStore usage, WorkflowActivityReader workflows,
    ProcessAccountActivityReader processes, TransferredProjectHistory history, SharedProjectWebSession session,
    SharedProjectPortfolio portfolio, ProjectWriteAdmissionService admissions, IOptions<WorkspaceHostingOptions> hosting)
    : IProjectManagerAccountUsage {
    public async Task<IReadOnlyList<ProjectAccountExpense>> ReadAsync(IReadOnlyList<Guid> projectIds, DateTimeOffset? from,
        DateTimeOffset through, CancellationToken token) {
        var host = hosting.Value;
        var actor = await session.RequireAccountAsync(token);
        var current = await admissions.CaptureManyAsync(projectIds, token);
        if (current.Count != projectIds.Count || current.Any(item => item.DatabaseProfileId != host.ProfileId)) {
            throw new UnauthorizedAccessException();
        }
        async Task RequireScopeAsync() {
            var viewer = await session.RequireAccountAsync(token);
            if (viewer.UserId != actor.UserId || viewer.IsAdministrator != actor.IsAdministrator) {
                throw new UnauthorizedAccessException();
            }
            if (!viewer.IsAdministrator) {
                if (current.Count != 1) {
                    throw new UnauthorizedAccessException();
                }
                var project = await portfolio.RequireProjectAsync(current[0].ProjectId, token);
                if (project.LifetimeId != current[0].LifetimeId || !project.EffectiveFeatures.HasFlag(ProjectWorkspaceFeatures.ManagerSummary)) {
                    throw new UnauthorizedAccessException();
                }
            }
        }
        await RequireScopeAsync();
        var scopes = current.Select(item => new ProjectCostScope(item.ProjectId, item.LifetimeId)).ToHashSet();
        var chats = usage.ProjectTotalsAsync(host.InstanceId, host.ProfileId,
            current.ToDictionary(item => item.ProjectId, item => item.LifetimeId), from, through, token);
        var workflow = workflows.ReadProjectChargesAsync(host.InstanceId, host.ProfileId, scopes, from ?? DateTimeOffset.MinValue, through, token);
        var process = processes.ReadProjectChargesAsync(host.InstanceId, host.ProfileId, scopes, from ?? DateTimeOffset.MinValue, through, token);
        var transferred = history.ReadAsync(scopes, from, through, token);
        await Task.WhenAll(chats, workflow, process, transferred);
        await RequireScopeAsync();
        var daily = (await chats).Select(day => new ProjectAccountExpense(ProjectManagerCostCategory.ChatsAndAgents,
            DateOnly.FromDateTime(day.DateUtc), day.Requests, day.Tokens, day.KnownUsd, day.Unpriced));
        var standalone = (await workflow).GroupBy(row => DateOnly.FromDateTime(row.Updated.UtcDateTime))
            .Select(group => new ProjectAccountExpense(ProjectManagerCostCategory.Workflows, group.Key, group.Count(),
                group.Sum(item => item.Tokens ?? 0), group.Sum(item => item.Cost ?? 0), group.Count(item => item.Incomplete)));
        var roots = (await process).GroupBy(row => DateOnly.FromDateTime(row.Updated.UtcDateTime))
            .Select(group => new ProjectAccountExpense(ProjectManagerCostCategory.Processes, group.Key, group.Count(),
                group.Sum(item => item.Tokens ?? 0), group.Sum(item => item.ActualCost ?? 0), group.Count(item => item.ActualCost is null)));
        return [.. daily, .. standalone, .. roots, .. await transferred];
    }
}
