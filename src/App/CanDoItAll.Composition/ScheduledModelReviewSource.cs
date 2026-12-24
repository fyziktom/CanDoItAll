using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Processes.Application;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Modules.SchedulerPlanner.Pages;
using CanDoItAll.Modules.SchedulerPlanner.Presentation;
using CanDoItAll.SchedulerPlanner.UI;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Composition;

internal sealed class ScheduledModelReviewSource(ICanonicalRuntimeDatabase database,
    IDbContextFactory<SchedulerPlannerDbContext> contexts, Func<SchedulerProcessTargets> processTargets) : IScheduledModelReviewSource {
    private static string Href(Guid id) =>
        SchedulerUrlCodec.Instance.Href("/scheduler", new SchedulerRoute(SchedulerTab.Schedules, id));

    public async Task<ScheduledProcessReview> ReadProcessesAsync(Guid databaseProfileId, CancellationToken token) {
        RequireProfile(databaseProfileId);
        await using var context = await contexts.CreateDbContextAsync(token);
        var plans = await context.Set<SchedulerPlan>().AsNoTracking()
            .Where(plan => plan.TargetKind == SchedulerPlanTargetKind.Process)
            .OrderBy(plan => plan.Id)
            .ToListAsync(token);
        var uses = new List<ScheduledProcessUse>();
        var incomplete = false;
        foreach (var plan in plans) {
            token.ThrowIfCancellationRequested();
            RequireProfile(databaseProfileId);
            try {
                var closure = await processTargets().ReadScheduledDefinitionAsync(plan, databaseProfileId, token);
                var decisions = closure.Definitions.Values.SelectMany(source => ProcessModelReviewSource.Describe(
                    ProcessExecutableDefinitionResolver.Decode(closure, source.DefinitionKey), source.Revision, true, Href(plan.Id)))
                    .ToArray();
                uses.AddRange(decisions.Select(use => new ScheduledProcessUse(plan.Id, plan.DefinitionRevision, plan.Name, plan.IsEnabled, use)));
            } catch (Exception failure) when (failure is UnauthorizedAccessException or InvalidOperationException or
                ArgumentException or System.Text.Json.JsonException) {
                incomplete = true;
            }
        }
        RequireProfile(databaseProfileId);
        return new(uses, incomplete);
    }

    private void RequireProfile(Guid profileId) {
        if (database.Profile.Profile.Id != profileId) {
            throw new UnauthorizedAccessException();
        }
    }

    public async Task<IReadOnlyList<ScheduledWorkflowTarget>> ReadAsync(Guid databaseProfileId, CancellationToken token) {
        RequireProfile(databaseProfileId);
        await using var context = await contexts.CreateDbContextAsync(token);
        var plans = await context.Set<SchedulerPlan>().AsNoTracking()
            .Where(plan => plan.TargetKind == SchedulerPlanTargetKind.Workflow)
            .OrderBy(plan => plan.Id)
            .Select(plan => new { plan.Id, plan.DefinitionRevision, plan.Name, plan.IsEnabled, plan.TargetId, plan.TargetVersionId })
            .ToListAsync(token);
        RequireProfile(databaseProfileId);
        return plans.Select(plan => new ScheduledWorkflowTarget(plan.Id, plan.DefinitionRevision, plan.Name,
            Href(plan.Id),
            plan.IsEnabled, new WorkflowId(plan.TargetId),
            plan.TargetVersionId is { } version ? new WorkflowVersionId(version) : null)).ToArray();
    }
}
