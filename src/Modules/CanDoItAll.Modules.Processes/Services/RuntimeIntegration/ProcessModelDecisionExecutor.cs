using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Builder;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Drivers.Abstractions;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Processes.Projections;
using CanDoItAll.SharedKernel;
using static CanDoItAll.Modules.Processes.ProcessExecutionResultFactory;

namespace CanDoItAll.Modules.Processes;

internal sealed class ProcessModelDecisionExecutor(
    IProcessRuntimeStateStore stateStore,
    IProcessRuntimeStepAssignmentStore assignmentStore,
    IProcessInstancePlanStore plans,
    IProcessProjectionClock clock,
    ProcessExecutionResultConverter converter,
    IDecisionInvocationPort? decisions = null,
    IPromptFirewall? firewall = null) {
    internal async ValueTask<ProcessExecutionAdapterResult?> InspectAsync(ProcessRuntimeStepAssignment assignment,
        string text, CancellationToken token) {
        if (firewall is null || !await firewall.AppliesAsync(PromptChannel.ProcessNode, token)) {
            return null;
        }
        var plan = await plans.LoadAsync(assignment.PlanId, token)
            ?? throw new InvalidOperationException("Process input inspection requires its admitted plan.");
        var state = await stateStore.LoadAsync(assignment.RunId, token)
            ?? throw new InvalidOperationException("Process input inspection requires its admitted run.");
        var check = await firewall.InspectAsync(new(PromptChannel.ProcessNode, text,
            AgentId: Guid.TryParse(assignment.ExecutorId, out var agentId) && assignment.WorkflowBinding is null ? agentId : null,
            ProjectId: state.ProjectAdmission?.ProjectId, ProcessId: plan.Definition.DefinitionId.Value), token);
        return check.Allowed ? null : Failed(check.Code, check.Message, assignment.StepKey);
    }

    internal async Task<ProcessExecutionAdapterResult> ExecuteAsync(ProcessExecutionAdapterRequest request,
        ProcessRuntimeStepAssignment assignment, string json, CancellationToken token) {
        const string invalid = "process.adapter.invalid_model_decision";
        var contract = request.StepContract;
        if (decisions is null || assignment.DecisionDataPolicy is not null || assignment.WorkflowBinding is not null ||
            !string.Equals(assignment.ExecutorKind, ProcessLaunchExecutorKinds.Agent, StringComparison.OrdinalIgnoreCase) ||
            !assignment.LaunchVariables.TryGetValue(ProcessRuntimeLaunchVariables.ProcessStepKind, out var stepKind) ||
            stepKind != nameof(ProcessDefinitionStepKind.Decision) || assignment.AllowedOperations.Count != 0 ||
            assignment.ProducedArtifactSlotIds.Count != 0 || assignment.RequiredArtifactSlotIds.Count != 0 ||
            contract.RequiredRuntimeToolNames.Count != 0 || contract.ExpectedProducedArtifacts.Count != 0 ||
            contract.RequiredArtifacts.Count != 0 || contract.SubprocessArtifactMappings.Count != 0 ||
            contract.ConfiguredBranchOutcomeIds.Count != 3 ||
            !assignment.LaunchVariables.TryGetValue(ProcessModelDecision.InputVariable, out var input) || string.IsNullOrWhiteSpace(input)) {
            return Failed(invalid, "The assigned step cannot perform a pure model decision.", assignment.StepKey);
        }
        try {
            var model = JsonSerializer.Deserialize<ProcessModelDecision>(json)
                ?? throw new InvalidOperationException("Missing assigned decision.");
            model.RequireValid();
            if (!new HashSet<string>([model.Yes, model.No, model.Uncertain], StringComparer.Ordinal)
                .SetEquals(contract.ConfiguredBranchOutcomeIds.Select(id => id.Value))) {
                return Failed(invalid, "Decision branches do not match the admitted contract.", assignment.StepKey);
            }
            await RevalidateAsync(token);
            var operation = Guid.NewGuid();
            var authorization = new PromptAuthorization(PromptInspection.Bypassed);
            if (firewall is not null) {
                authorization = await firewall.AuthorizeAsync(PromptChannel.ProcessNode, async ct => {
                    var plan = await plans.LoadAsync(assignment.PlanId, ct)
                        ?? throw new InvalidOperationException("The admitted decision plan is no longer available.");
                    var state = await stateStore.LoadAsync(assignment.RunId, ct)
                        ?? throw new InvalidOperationException("The admitted decision run is no longer available.");
                    return new(PromptChannel.ProcessNode, model.Question + "\n\n" + input,
                        AgentId: Guid.TryParse(assignment.ExecutorId, out var agentId) ? agentId : null,
                        ProjectId: state.ProjectAdmission?.ProjectId, ProcessId: plan.Definition.DefinitionId.Value) {
                        OperationId = operation, RevalidateAsync = RevalidateAsync
                    };
                }, token);
                if (!authorization.Inspection.Allowed) {
                    return Failed(authorization.Inspection.Code, authorization.Inspection.Message, assignment.StepKey);
                }
            }
            var target = new DecisionTarget(model.ProviderProfileId, model.Model, model.Protocol switch {
                ProcessDecisionProtocol.Ollama => DecisionProtocol.Ollama,
                ProcessDecisionProtocol.OpenAI => DecisionProtocol.OpenAI,
                ProcessDecisionProtocol.StructuredChat => DecisionProtocol.StructuredChat,
                _ => throw new InvalidOperationException("Unsupported process decision protocol.")
            });
            var question = new DecisionQuestion(WorkflowDecisionBinding.QuestionId, model.Question);
            async ValueTask VerifyAsync(CancellationToken ct) {
                await RevalidateAsync(ct);
                await authorization.RequireCurrentAsync(ct);
            }
            var result = await decisions.InvokeAsync(new(operation, target, input, [question]) {
                Workload = HistoryWorkload.Process, ConfirmPolicyAsync = VerifyAsync, RevalidateAsync = VerifyAsync
            }, token);
            await VerifyAsync(token);
            if (result.Target != target || result.OperationId != operation ||
                result.Answers is not [{ Id: WorkflowDecisionBinding.QuestionId, Kind: DecisionQuestionKind.Predicate, Probability: { } probability }]) {
                return Failed(invalid, "The response does not answer the admitted question.", assignment.StepKey);
            }
            var outcome = new ProcessStepOutcomeResult {
                Status = ProcessStepOutcomeStatus.Completed,
                Reason = "The model returned a validated predicate probability.",
                BranchOutcomeKey = model.Classify(probability)
            };
            if (!ProcessBranchOutcomeResolver.TryResolveExactConfiguredBranchOutcome(outcome, contract, out _)) {
                return Failed(invalid, "The result does not identify exactly one configured branch.", assignment.StepKey);
            }
            return converter.ToAdapterResult(assignment, outcome, ComputeHash(JsonSerializer.Serialize(new {
                operation, target, probability, outcome.BranchOutcomeKey
            })), toolReceipts: [], stepContract: contract);
        } catch (DecisionInvocationException ex) {
            return Failed("process.adapter.decision_provider_failed", $"Decision provider failure ({ex.Kind}).", assignment.StepKey);
        } catch (Exception ex) when (ex is InvalidOperationException or JsonException or ArgumentException) {
            return Failed(invalid, "The model decision, process claim or result is no longer valid.", assignment.StepKey);
        }

        async ValueTask RevalidateAsync(CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            var current = await assignmentStore.LoadAsync(assignment.RunId, assignment.StepInstanceId, ct);
            var state = await stateStore.LoadAsync(assignment.RunId, ct);
            if (current is null || current.ReadinessHash != assignment.ReadinessHash || current.PlanId != assignment.PlanId ||
                current.ExecutorId != assignment.ExecutorId || current.ExecutorKind != assignment.ExecutorKind ||
                current.DecisionDataPolicy is not null || current.WorkflowBinding is not null ||
                !current.LaunchVariables.TryGetValue(ProcessRuntimeLaunchVariables.ProcessStepModelDecisionJson, out var binding) || binding != json ||
                !current.LaunchVariables.TryGetValue(ProcessModelDecision.InputVariable, out var value) || value != input ||
                state is null || !IsCurrentClaim(state, assignment, request.DispatchClaimIdentity, clock.GetUtcNow())) {
                throw new InvalidOperationException("The decision assignment or claim expired.");
            }
            if (ProcessRuntimeLaunchVariables.TryReadParentStep(current.LaunchVariables, out var parent)) {
                var owner = await stateStore.LoadAsync(parent.RunId, ct);
                if (owner is null || owner.RootRunId != state.RootRunId || owner.Status is not (ProcessRuntimeStatus.Active or ProcessRuntimeStatus.Waiting) ||
                    !owner.Steps.Any(step => step.StepInstanceId == parent.StepInstanceId && step.Status == ProcessRuntimeStepStatus.Waiting)) {
                    throw new InvalidOperationException("The parent process is no longer waiting for this result.");
                }
            }
        }
    }

    internal static bool IsCurrentClaim(ProcessRuntimeStateSnapshot state, ProcessRuntimeStepAssignment assignment,
        ProcessDispatchClaimIdentity claim, DateTimeOffset now) =>
        state.PlanId == assignment.PlanId && state.RunId == assignment.RunId && state.Status == ProcessRuntimeStatus.Active &&
        state.Steps.Any(step => step.StepInstanceId == assignment.StepInstanceId && step.ActiveClaimToken?.Value == claim.Value &&
            step.Status is ProcessRuntimeStepStatus.Claimed or ProcessRuntimeStepStatus.Running) &&
        state.Claims.Any(item => item.StepInstanceId == assignment.StepInstanceId && item.ClaimToken.Value == claim.Value &&
            item.ExpiresAtUtc > now && item.Status is DispatchClaimStatus.Claimed or DispatchClaimStatus.LeaseRenewed or DispatchClaimStatus.Reclaimed);
}
