using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;

namespace CanDoItAll.Processes.Application;

public sealed record ProcessPreviousTeam(ProcessRunId RunId, DateTimeOffset EndedAtUtc, ProcessRunDisposition Disposition);
public sealed record ProcessPreviousTeamPage(IReadOnlyList<ProcessPreviousTeam> Teams, ProcessRunRecordCursor? NextCursor);

public sealed class ProcessTeamHistory(IProcessRunRecordStore records, IProcessRuntimeStepAssignmentStore assignments,
    IProcessProjectAdmissionPolicy projectAdmissions) {
    public async Task<ProcessPreviousTeamPage> ListAsync(ProcessDefinitionId definition, Guid? projectId, ProcessProjectAdmission? admission,
        ProcessRunRecordCursor? cursor = null, CancellationToken token = default) {
        var page = await records.ListAsync(ScopedQuery(definition, projectId, admission, 30) with { Cursor = cursor }, token);
        if (admission is not null) {
            await projectAdmissions.RequireCurrentAsync(admission, token);
        }
        return new(page.Records.Select(row => new ProcessPreviousTeam(row.Identity.RunId, row.Metrics.EndedAtUtc, row.Disposition)).ToArray(), page.NextCursor);
    }

    public async Task<IReadOnlyList<ProcessLaunchExecutorOverride>> ReadAsync(ProcessRunId run, ProcessDefinitionId definition,
        Guid? projectId, ProcessProjectAdmission? admission, CancellationToken token = default) {
        var page = await records.ListAsync(ScopedQuery(definition, projectId, admission, 1) with { RunIds = [run] }, token);
        if (page.Records.SingleOrDefault()?.Identity is not { } identity || identity.RunId != run ||
            identity.ProjectId != projectId || identity.DefinitionId != definition) {
            throw new InvalidOperationException("The previous team is unavailable for this definition and project scope.");
        }
        var previous = await assignments.LoadExecutorIdentitiesAsync(run, token);
        var team = previous.Where(a => a.ExecutorKind == ProcessLaunchExecutorKinds.Agent).Select(a => {
            if (!Guid.TryParse(a.ExecutorId, out var agentId) || agentId == Guid.Empty) {
                throw new InvalidOperationException("The previous team contains an unresolved agent assignment.");
            }
            return new ProcessLaunchExecutorOverride(a.StepKey, a.RoleKey, ProcessLaunchExecutorKinds.Agent, agentId.ToString("D"),
                string.Empty, $"Reused team from run {run.Value:D}.");
        }).ToArray();
        if (team.Length == 0 || team.Select(a => a.StepKey).Distinct(StringComparer.OrdinalIgnoreCase).Count() != team.Length) {
            throw new InvalidOperationException("The previous run has no unambiguous agent team to reuse.");
        }
        if (admission is not null) {
            await projectAdmissions.RequireCurrentAsync(admission, token);
        }
        return team;
    }

    private static ProcessRunRecordListQuery ScopedQuery(ProcessDefinitionId definition, Guid? projectId, ProcessProjectAdmission? admission, int take) {
        if (projectId != admission?.ProjectId) {
            throw new InvalidOperationException("Previous teams require the matching project admission.");
        }
        return new(take) {
            DefinitionId = definition, ProjectId = projectId, UnscopedOnly = projectId is null, RequireAssignedAgent = true,
            ProjectBinding = admission is null ? null : new(admission.DatabaseProfileId, admission.ProjectId, admission.LifetimeId)
        };
    }

    internal static IReadOnlyList<ProcessLaunchReadinessFinding> CheckBindings(IReadOnlyList<ProcessLaunchExecutorOverride> expected,
        IReadOnlyList<ProcessLaunchExecutorBinding> resolved) {
        var choices = expected.Where(item => ProcessLaunchExecutorKinds.CanResolveAsAgent(item.ExecutorKind))
            .ToLookup(item => item.StepKey, StringComparer.OrdinalIgnoreCase);
        var bindings = resolved.Where(item => ProcessLaunchExecutorKinds.CanResolveAsAgent(item.ExecutorKind))
            .ToLookup(item => item.StepKey, StringComparer.OrdinalIgnoreCase);
        var failures = new List<ProcessLaunchReadinessFinding>();
        foreach (var step in choices.Select(group => group.Key).Union(bindings.Select(group => group.Key), StringComparer.OrdinalIgnoreCase)) {
            var candidates = choices[step].ToArray();
            var current = bindings[step].ToArray();
            if (candidates.Length != 1 || current.Length != 1 || !string.Equals(candidates[0].RoleKey, current[0].RoleKey, StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParse(candidates[0].ExecutorId, out var original) || original == Guid.Empty || !Guid.TryParse(current[0].ExecutorId, out var actual) || original != actual) {
                var role = current.FirstOrDefault()?.RoleKey ?? candidates[0].RoleKey;
                failures.Add(new(ProcessLaunchReadinessSeverity.Error, "process.launch.previous_team_incompatible",
                    $"The previous team has no compatible assignment for step '{step}'. Select a current team or assign this step explicitly.",
                    step, role) { MustBlockLaunch = true });
            }
        }
        return failures;
    }
}
