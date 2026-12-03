using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Processes.Runtime;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Processes;

internal sealed class ProcessesProjectTransferTargetStateParticipant(ProjectTransferTargetInspectionRunner inspections)
    : IProjectTransferTargetStateParticipant {
    private static readonly string ProjectIdJsonPropertyToken =
        $"\"{ProcessRuntimeLaunchVariables.ProjectId}\"";
    private static readonly string ProjectNodeIdJsonPropertyToken =
        $"\"{ProcessRuntimeLaunchVariables.ProjectNodeId}\"";

    public ProjectTransferTargetStateArea Area =>
        ProjectTransferTargetStateArea.Processes;

    public IReadOnlyCollection<Type> EntityTypesToLock { get; } =
    [
        typeof(ProcessRunRecordEntity),
        typeof(ProcessInstancePlanEntity),
        typeof(ProcessRuntimeStateEntity),
        typeof(ProcessCancellationRecoveryEntity),
        typeof(ProcessRuntimeStepAssignmentEntity),
        typeof(ProcessPreparedLaunchEntity),
        typeof(ProcessStaffingReviewEntity),
        typeof(ProcessAuthoringHeadEntity),
        typeof(ProcessAuthoringPublicationEntity),
        typeof(ProcessAuthoringReceiptEntity)
    ];

    public Task<IReadOnlyList<ProjectTransferTargetStateResidue>> FindResiduesAsync(
        ProjectTransferTargetInspection request, CancellationToken cancellationToken)
        => inspections.ReadOwnerAsync<ProcessPersistenceDbContext, IReadOnlyList<ProjectTransferTargetStateResidue>>(
            request, static options => new(options), ReadResiduesAsync, cancellationToken);

    private static async Task<IReadOnlyList<ProjectTransferTargetStateResidue>> ReadResiduesAsync(
        ProcessPersistenceDbContext dbContext, CancellationToken cancellationToken) {
        var residues = new List<ProjectTransferTargetStateResidue>();
        if (await dbContext.CancellationRecoveries.AsNoTracking().AnyAsync(item => !item.Completed, cancellationToken) ||
                await dbContext.RuntimeStates.AsNoTracking().AnyAsync(root => root.RootRunId == root.RunId &&
                    (root.Status == ProcessRuntimeStatus.CancelRequested || root.Status == ProcessRuntimeStatus.Cancelled) &&
                    !dbContext.CancellationRecoveries.Any(recovery => recovery.RootRunId == root.RunId), cancellationToken)) {
            residues.Add(new("unfinished Process cancellation recovery") { BlocksSourceTransfer = true });
        } else if (await dbContext.CancellationRecoveries.AsNoTracking().AnyAsync(cancellationToken)) {
            residues.Add(new("retained completed Process cancellation recovery"));
        }
        if (await dbContext.AuthoringHeads.AsNoTracking().AnyAsync(cancellationToken) ||
                await dbContext.AuthoringPublications.AsNoTracking().AnyAsync(cancellationToken) ||
                await dbContext.AuthoringReceipts.AsNoTracking().AnyAsync(cancellationToken)) {
            residues.Add(new("process authoring, publications or operation receipts affecting project definition selection") { BlocksSourceTransfer = true });
        }
        if (await dbContext.Set<ProcessStaffingReviewEntity>().AsNoTracking()
                .AnyAsync(review => !review.Failed && review.ReviewJson == null, cancellationToken)) {
            residues.Add(new("unfinished process HR staffing review"));
        }
        await foreach (var launch in dbContext.Set<ProcessPreparedLaunchEntity>().AsNoTracking()
                .AsAsyncEnumerable().WithCancellation(cancellationToken)) {
            if (launch.ReferencesProject()) {
                residues.Add(new("retained process prepared launches linked to projects"));
                break;
            }
        }
        if (await dbContext.Set<ProcessRunRecordEntity>()
                .AsNoTracking()
                .AnyAsync(item => item.ProjectId.HasValue, cancellationToken)) {
            residues.Add(new("process runs linked to projects"));
        }

        if (await dbContext.Set<ProcessRuntimeStateEntity>()
                .AsNoTracking()
                .AnyAsync(
                    item =>
                        item.Status != ProcessRuntimeStatus.Completed &&
                        item.Status != ProcessRuntimeStatus.Failed &&
                        item.Status != ProcessRuntimeStatus.Cancelled,
                    cancellationToken)) {
            residues.Add(new("nonterminal process runtime state"));
        }

        var launchVariables = await dbContext
            .Set<ProcessRuntimeStepAssignmentEntity>()
            .AsNoTracking()
            .Where(item =>
                item.LaunchVariablesJson.Contains(ProjectIdJsonPropertyToken) ||
                item.LaunchVariablesJson.Contains(ProjectNodeIdJsonPropertyToken))
            .Select(item => item.LaunchVariablesJson)
            .ToListAsync(cancellationToken);
        var hasProjectReference = false;
        var hasUnverifiableProjectReference = false;
        foreach (var launchVariablesJson in launchVariables) {
            try {
                var variables = JsonSerializer.Deserialize<Dictionary<string, string>>(
                    launchVariablesJson);
                if (variables is null) {
                    hasUnverifiableProjectReference = true;
                    continue;
                }

                var hasProjectId = variables.ContainsKey(
                    ProcessRuntimeLaunchVariables.ProjectId);
                var hasProjectNodeId = variables.ContainsKey(
                    ProcessRuntimeLaunchVariables.ProjectNodeId);
                if (!hasProjectId && !hasProjectNodeId) {
                    continue;
                }

                var hasValidProjectId = hasProjectId &&
                    ProcessRuntimeLaunchVariables.TryReadProjectId(
                        variables,
                        out _);
                var hasValidProjectNodeId = hasProjectNodeId &&
                    ProcessRuntimeLaunchVariables.TryReadProjectNodeId(
                        variables,
                        out _);
                if (hasValidProjectId || hasValidProjectNodeId) {
                    hasProjectReference = true;
                }

                if ((hasProjectId && !hasValidProjectId) ||
                    (hasProjectNodeId && !hasValidProjectNodeId)) {
                    hasUnverifiableProjectReference = true;
                }
            } catch (JsonException) {
                hasUnverifiableProjectReference = true;
            }
        }

        if (hasProjectReference) {
            residues.Add(new("process step assignments linked to projects"));
        }

        if (hasUnverifiableProjectReference) {
            residues.Add(new(
                "process step assignments with malformed project launch state"));
        }

        if (await dbContext.Set<ProcessRuntimeStateEntity>().AsNoTracking().AnyAsync(runtime =>
                runtime.LaunchAdmissionId.HasValue && !dbContext.Set<ProcessPreparedLaunchEntity>().Any(launch =>
                    launch.Id == runtime.LaunchAdmissionId.Value && launch.RunId == runtime.RunId), cancellationToken)) {
            residues.Add(new("process runtime state with missing or mismatched launch admission evidence"));
        }
        if (await dbContext.Set<ProcessRuntimeStateEntity>().AsNoTracking().AnyAsync(item =>
                item.ProjectAdmissionDatabaseProfileId.HasValue || item.ProjectAdmissionProjectId.HasValue ||
                item.ProjectAdmissionLifetimeId.HasValue, cancellationToken)) {
            residues.Add(new("retained process project admissions"));
        }
        return residues;
    }
}
