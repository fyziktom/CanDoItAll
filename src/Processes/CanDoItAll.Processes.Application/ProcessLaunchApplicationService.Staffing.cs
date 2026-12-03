using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Runtime;

namespace CanDoItAll.Processes.Application;

public sealed partial class ProcessLaunchApplicationService {
    private static void ValidateStaffingMode(ProcessLaunchRequest request) {
        if (!Enum.IsDefined(request.StaffingMode)) {
            throw new ArgumentOutOfRangeException(nameof(request), "Unsupported process staffing mode.");
        }
        if (request.StaffingMode == ProcessStaffingMode.HrReviewed && (request.CallerIntentId is not { Value: var id } || id == Guid.Empty ||
            request.Authority?.Principal is not (ProcessLaunchPrincipal.LocalOperator or ProcessLaunchPrincipal.AuthenticatedOperator))) {
            throw new ArgumentException("HR staffing requires an operator and a non-empty caller intent ID.", nameof(request));
        }
    }

    private async Task<ProcessLaunchPreparation> PrepareHrReviewedTeamAsync(ProcessLaunchRequest request, string fingerprint,
        DateTimeOffset now, CancellationToken token) {
        var authority = RequireStaffingAuthority();
        var coordinator = staffingReview ?? throw new InvalidOperationException("HR staffing is unavailable.");
        await authority.RequireCurrentAsync(request.Authority!, token);
        var runId = ProcessRunId.New();
        var preview = await PrepareLaunchAsync(request with { IncludeStaffingCandidates = true, RunReadiness = true }, now, token, runId);
        if (preview.EarlyResult is not null) {
            return preview;
        }
        var plan = preview.LaunchPlan!;
        var steps = plan.Steps.Where(step => ProcessLaunchExecutorKinds.CanResolveAsAgent(step.ExecutorKind)).ToArray();
        if (steps.Length == 0) {
            return Block("This process has no agent steps for HR to review.", null);
        }
        var reviewIdentity = request.ProducerInputFingerprint is null ? fingerprint :
            ProcessLaunchIntentFingerprint.Compute(request with { Variables = new Dictionary<string, string>() });
        var review = await coordinator.ReviewAsync(request.CallerIntentId!.Value, reviewIdentity, plan, token);
        await authority.RequireCurrentAsync(request.Authority!, token);
        if (review.ReviewerAgentId == Guid.Empty || review.ExecutionRunId == Guid.Empty) {
            return Block("HR returned an assessment without a reviewer or execution identity.", review);
        }
        var assignments = request.ExecutorOverrides.ToDictionary(item => item.StepKey, StringComparer.OrdinalIgnoreCase);
        var choices = review.Recommendations.ToLookup(choice => choice.StepKey, StringComparer.OrdinalIgnoreCase);
        foreach (var step in steps) {
            var entries = choices[step.StepKey].ToArray();
            if (entries.Length != 1 || entries[0].AgentId is not { } id ||
                step.StaffingCandidates.FirstOrDefault(candidate => candidate.IsReady && candidate.AgentId == id) is not { } candidate) {
                return Block($"HR could not confirm an eligible agent for '{step.Title}'.", review);
            }
            if (assignments.TryGetValue(step.StepKey, out var manual) && (!Guid.TryParse(manual.ExecutorId, out var selected) || selected != id)) {
                return Block($"The HR recommendation for '{step.Title}' differs from the explicit assignment.", review);
            }
            assignments[step.StepKey] = new(step.StepKey, step.RoleKey, ProcessLaunchExecutorKinds.Agent, id.ToString("D"), candidate.DisplayName,
                $"Reviewed by HR execution {review.ExecutionRunId:D}.");
        }
        if (review.Recommendations.Count != steps.Length) {
            return Block("The HR assessment contains unexpected steps.", review);
        }
        var final = await PrepareLaunchAsync(request with { RunReadiness = true, ExecutorOverrides = assignments.Values.ToArray() }, now, token, runId, preview.Selected);
        if (final.EarlyResult is { } stopped) {
            var assessed = stopped.LaunchPlan with { StaffingReview = review };
            return final with { EarlyResult = new(stopped.DefinitionId, stopped.LaunchPlanId, stopped.RunId, stopped.Stage, stopped.Route,
                assessed, stopped.Warnings) { Observation = stopped.Observation } };
        }
        var verified = final.LaunchPlan!;
        foreach (var step in verified.Steps.Where(step => ProcessLaunchExecutorKinds.CanResolveAsAgent(step.ExecutorKind))) {
            if (!Guid.TryParse(step.ExecutorId, out var chosen) || choices[step.StepKey].SingleOrDefault()?.AgentId != chosen) {
                return Block("The current launch assignments differ from the team that HR reviewed.", review);
            }
        }
        return final with { LaunchPlan = verified with { StaffingReview = review } };

        ProcessLaunchPreparation Block(string message, ProcessStaffingHrReview? assessment) {
            var finding = new ProcessLaunchReadinessFinding(ProcessLaunchReadinessSeverity.Error, "process.launch.staffing_review_blocked", message) { MustBlockLaunch = true };
            var result = plan with { StaffingReview = assessment, ReadinessFindings = [.. plan.ReadinessFindings, finding] };
            return preview with { EarlyResult = new(plan.DefinitionId, plan.PlanId, null, ProcessLaunchStage.Blocked, string.Empty, result, [message]) };
        }
    }

    private IProcessLaunchAuthorityPolicy RequireStaffingAuthority() =>
        launchAuthorityPolicy ?? throw new InvalidOperationException("HR staffing requires launch authority validation.");
}
