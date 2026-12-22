using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.Hosting;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Builder;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Core;
using CanDoItAll.Processes.Drivers.Abstractions;
using CanDoItAll.Processes.Drivers.Standard;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Processes.Templates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using static CanDoItAll.Modules.Processes.ProcessAgentExecutionRecoveryPolicy;
using static CanDoItAll.Modules.Processes.ProcessCompletionIssueResultFactory;
using static CanDoItAll.Modules.Processes.ProcessCompletionText;
using static CanDoItAll.Modules.Processes.ProcessExecutionMetadataBuilder;
using static CanDoItAll.Modules.Processes.ProcessExecutionResultConverter;
using static CanDoItAll.Modules.Processes.ProcessExecutionResultFactory;
using static CanDoItAll.Modules.Processes.ProcessManagedArtifactService;
using static CanDoItAll.Modules.Processes.ProcessManagedArtifactFormatter;
using static CanDoItAll.Modules.Processes.ProcessManagedArtifactOutcomeParser;
using static CanDoItAll.Modules.Processes.ProcessOutcomeGroundingValidator;
using static CanDoItAll.Modules.Processes.ProcessSubprocessCompletionPolicy;
using static CanDoItAll.Modules.Processes.ProcessSubprocessState;

namespace CanDoItAll.Modules.Processes;


internal sealed class AgentFrameworkProcessStepExecutor : IAgentFrameworkProcessStepExecutor {
    private readonly ICanDoItAllAgentWorkspaceFactory workspaceFactory;
    private readonly IAgentReferenceDataProvider agentReferenceDataProvider;
    private readonly IProcessRuntimeStepAssignmentStore assignmentStore;
    private readonly IProcessRuntimeStateStore stateStore;
    private readonly IProcessWorkflowStepExecutor workflowStepExecutor;
    private readonly IProcessRuntimeToolPreflightService runtimeToolPreflightService;
    private readonly ProcessRuntimeOwnedStepCoordinator runtimeOwnedStepCoordinator;
    private readonly ProcessSubprocessCoordinator subprocessCoordinator;
    private readonly ProcessStepCompletionCoordinator completionCoordinator;
    private readonly ProcessSubprocessContractResolver subprocessContractResolver;
    private readonly ProcessParentSubprocessArtifactContextHydrator parentArtifactContextHydrator;
    private readonly ProcessExecutionMetadataComposer executionMetadataComposer;
    private readonly IReadOnlyDictionary<ProcessDecisionExecutionContract, IProcessDecisionStepExecutor> decisionExecutors;
    private readonly ILogger<AgentFrameworkProcessStepExecutor> logger;
    private readonly ProcessModelDecisionExecutor? modelExecutor;

    public AgentFrameworkProcessStepExecutor(
        ICanDoItAllAgentWorkspaceFactory workspaceFactory,
        IAgentReferenceDataProvider agentReferenceDataProvider,
        IProcessRuntimeStepAssignmentStore assignmentStore,
        IProcessRuntimeStateStore stateStore,
        IProcessWorkflowStepExecutor workflowStepExecutor,
        IProcessRuntimeToolPreflightService runtimeToolPreflightService,
        ProcessRuntimeOwnedStepCoordinator runtimeOwnedStepCoordinator,
        ProcessSubprocessCoordinator subprocessCoordinator,
        ProcessStepCompletionCoordinator completionCoordinator,
        ProcessSubprocessContractResolver subprocessContractResolver,
        ProcessParentSubprocessArtifactContextHydrator parentArtifactContextHydrator,
        ProcessExecutionMetadataComposer executionMetadataComposer,
        ILogger<AgentFrameworkProcessStepExecutor> logger,
        IEnumerable<IProcessDecisionStepExecutor> decisionExecutors,
        ProcessModelDecisionExecutor? modelExecutor = null) {
        this.modelExecutor = modelExecutor;
        this.workspaceFactory = workspaceFactory;
        this.agentReferenceDataProvider = agentReferenceDataProvider;
        this.assignmentStore = assignmentStore;
        this.stateStore = stateStore;
        this.workflowStepExecutor = workflowStepExecutor ??
            throw new ArgumentNullException(nameof(workflowStepExecutor));
        this.runtimeToolPreflightService = runtimeToolPreflightService ??
            throw new ArgumentNullException(nameof(runtimeToolPreflightService));
        this.runtimeOwnedStepCoordinator = runtimeOwnedStepCoordinator;
        this.subprocessCoordinator = subprocessCoordinator;
        this.completionCoordinator = completionCoordinator;
        this.subprocessContractResolver = subprocessContractResolver;
        this.parentArtifactContextHydrator = parentArtifactContextHydrator;
        this.executionMetadataComposer = executionMetadataComposer ??
            throw new ArgumentNullException(nameof(executionMetadataComposer));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this.decisionExecutors = decisionExecutors.ToDictionary(executor => executor.Contract);
    }

    public async ValueTask<ProcessExecutionAdapterResult> ExecuteAsync(
        ProcessExecutionAdapterRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);

        if (request.DispatchClaimIdentity.Value == Guid.Empty) {
            return Failed(
                "process.adapter.dispatch_claim_missing",
                "The process execution adapter requires a concrete dispatch claim identity.",
                "dispatch-claim-missing");
        }

        if (request.StepId is not { } stepId) {
            return Failed("process.adapter.step_missing", "The process execution adapter requires a concrete step id.", "step-missing");
        }

        var assignment = await assignmentStore.LoadAsync(request.RunId, stepId, cancellationToken).ConfigureAwait(false);
        if (assignment is null) {
            return Failed("process.adapter.assignment_missing", $"No runtime assignment exists for step '{stepId}'.", stepId.ToString());
        }

        var hasModelDecision = assignment.LaunchVariables.TryGetValue(ProcessRuntimeLaunchVariables.ProcessStepModelDecisionJson, out var modelJson);
        if (hasModelDecision && (assignment.DecisionDataPolicy is not null || modelExecutor is null || assignment.WorkflowBinding is not null)) {
            return Failed("process.adapter.incompatible_model_decision", "A pure model decision cannot execute with this assignment.", assignment.StepKey);
        }
        if (!hasModelDecision && modelExecutor is not null &&
            await modelExecutor.InspectAsync(assignment, assignment.Prompt, cancellationToken) is { } blocked) {
            return blocked;
        }
        if (assignment.DecisionDataPolicy is { } policy) {
            if (policy.ExecutionContract is not { } contract || !decisionExecutors.TryGetValue(contract, out var executor)) {
                return Failed(ProcessExecutionAdapterDiagnosticCodes.DecisionDataPolicyUnsupported,
                    "This Process executor cannot execute an admitted decision-data policy.", stepId.ToString());
            }
            var result = await executor.ExecuteAsync(request, original => executionMetadataComposer.ComposeClaimedExecution(
                original, request.DispatchClaimIdentity, request.DispatchHostCapabilityEvidence), cancellationToken).ConfigureAwait(false);
            return AttachHostCapabilityEvidence(result, request.DispatchHostCapabilityEvidence);
        }

        if (!ProcessRequiredRuntimeToolNames.IsValidBoundedContract(
                request.StepContract.RequiredRuntimeToolNames)) {
            var invalidContractPreflight = await runtimeToolPreflightService
                .EvaluateStepHostCapabilitiesAsync(
                    request.StepContract.RequiredRuntimeToolNames,
                    request.StepContract.RequiredRuntimeToolNames,
                    request.StepContract.RequiredHostCapabilities,
                    cancellationToken)
                .ConfigureAwait(false);
            return CreateHostCapabilityFailureResult(assignment, invalidContractPreflight);
        }

        var currentRuntimeToolNames = ResolvePreflightRequiredRuntimeToolNames(
            assignment,
            request.StepContract);
        if (!currentRuntimeToolNames.SequenceEqual(
                request.StepContract.RequiredRuntimeToolNames,
                StringComparer.OrdinalIgnoreCase)) {
            return AttachHostCapabilityEvidence(
                CreateRuntimeToolContractChangedResult(assignment),
                request.DispatchHostCapabilityEvidence);
        }

        if (await subprocessCoordinator.TryResolveExistingSubprocessBridgeAsync(
                assignment,
                cancellationToken,
                request.StepContract).ConfigureAwait(false) is { } existingBridgeResult) {
            return existingBridgeResult;
        }

        ProcessHostCapabilityEvaluationEvidence? dispatchHostCapabilityEvidence =
            request.DispatchHostCapabilityEvidence;
        ProcessExecutionRunId? admittedExecutionRunId = null;

        ProcessExecutionAdapterResult CompleteWithDispatchHostEvidence(ProcessExecutionAdapterResult result)
            => AttachHostCapabilityEvidence(result.ExecutionRunId is null && admittedExecutionRunId is { } admitted
                ? result with { ExecutionRunId = admitted } : result, dispatchHostCapabilityEvidence);

        async ValueTask<ProcessExecutionAdapterResult?> EvaluateHostCapabilityGateAsync(
            CancellationToken gateCancellationToken) {
            var preflight = await runtimeToolPreflightService
                .EvaluateStepHostCapabilitiesAsync(
                    request.StepContract.RequiredRuntimeToolNames,
                    request.StepContract.RequiredRuntimeToolNames,
                    request.StepContract.RequiredHostCapabilities,
                    gateCancellationToken)
                .ConfigureAwait(false);
            if (!ProcessHostCapabilityEvidencePolicy.TryMerge(
                    dispatchHostCapabilityEvidence,
                    preflight.HostCapabilityEvidence,
                    out var mergedHostCapabilityEvidence)) {
                var inconsistentEvidence = ProcessHostCapabilityEvidencePolicy.CreateUnstableEvidence(
                    dispatchHostCapabilityEvidence,
                    preflight.HostCapabilityEvidence);
                var inconsistentPreflight = new ProcessRuntimeToolPreflightResult(
                    false,
                    ["host-capability-snapshot-changed"],
                    "Process host capability facts changed between dispatch checks. The step was rejected before execution; retry after the host profile is stable.") {
                    HostCapabilityEvidence = inconsistentEvidence
                };
                return CreateHostCapabilityFailureResult(assignment, inconsistentPreflight);
            }

            dispatchHostCapabilityEvidence = mergedHostCapabilityEvidence;
            if (!preflight.IsSatisfied) {
                return CreateHostCapabilityFailureResult(assignment, preflight);
            }

            return null;
        }

        if (ProcessLaunchExecutorKinds.IsWorkflow(assignment.ExecutorKind)) {
            var workflowResult = await workflowStepExecutor
                .ExecuteAsync(
                    assignment,
                    request.StepContract,
                    cancellationToken,
                    EvaluateHostCapabilityGateAsync,
                    request.DispatchClaimIdentity)
                .ConfigureAwait(false);
            return CompleteWithDispatchHostEvidence(workflowResult);
        }

        if (await EvaluateHostCapabilityGateAsync(cancellationToken).ConfigureAwait(false) is { } hostCapabilityFailure) {
            return hostCapabilityFailure;
        }

        if (hasModelDecision) {
            var result = await modelExecutor!.ExecuteAsync(request, assignment, modelJson!, cancellationToken);
            return CompleteWithDispatchHostEvidence(result);
        }

        if (await subprocessCoordinator.TryLaunchMappedSubprocessAsync(
                assignment,
                assignmentStore,
                stateStore,
                cancellationToken,
                request.StepContract).ConfigureAwait(false) is { } launchedSubprocessResult) {
            return CompleteWithDispatchHostEvidence(launchedSubprocessResult);
        }

        if (await runtimeOwnedStepCoordinator.TryExecuteRuntimeOwnedStepAsync(
                assignment,
                cancellationToken,
                request.StepContract).ConfigureAwait(false) is { } runtimeOwnedStepResult) {
            return CompleteWithDispatchHostEvidence(runtimeOwnedStepResult);
        }

        if (!string.Equals(assignment.ExecutorKind, ProcessLaunchExecutorKinds.Agent, StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParse(assignment.ExecutorId, out var agentId)) {
            return CompleteWithDispatchHostEvidence(Failed(
                "process.adapter.executor_invalid",
                $"Step '{assignment.StepKey}' has invalid executor binding '{assignment.ExecutorKind}:{assignment.ExecutorId}'.",
                assignment.ExecutorId));
        }

        var referenceData = await agentReferenceDataProvider
            .GetAsync(new AgentReferenceDataRequest(AgentReferenceDataSections.Agents), cancellationToken)
            .ConfigureAwait(false);
        var agent = referenceData.Agents.FirstOrDefault(candidate => candidate.Id == agentId);
        if (agent is null) {
            return CompleteWithDispatchHostEvidence(NeedsManager(
                "process.adapter.executor_agent_missing",
                $"Step '{assignment.StepKey}' is assigned to missing agent '{agentId}'.",
                $"{assignment.RunId}:{assignment.StepInstanceId}:{agentId}"));
        }

        var readiness = AgentProcessReadinessEvaluator.Evaluate(agent, CreateRuntimeReadinessRequest(assignment));
        if (!readiness.IsExecutionReady || !readiness.HasRoleFit) {
            return CompleteWithDispatchHostEvidence(NeedsManager(
                "process.adapter.executor_readiness_failed",
                $"Step '{assignment.StepKey}' cannot run with assigned agent '{agent.Name}': {readiness.ReadinessSummary}",
                $"{assignment.RunId}:{assignment.StepInstanceId}:{agentId}:{readiness.ReadinessHash}"));
        }

        IAgentFrameworkWorkspaceService? workspaceService = null;
        var executionStage = ProcessAgentExecutionStage.RuntimeToolPreflight;
        try {
            var runtimeToolPreflight = await runtimeToolPreflightService
                .EvaluateAsync(
                    new ProcessRuntimeToolPreflightRequest(
                        assignment,
                        agent,
                        request.StepContract.RequiredRuntimeToolNames,
                        CapabilityCatalogResolver: ResolveAttachedCapabilityCatalogAsync),
                    cancellationToken)
                .ConfigureAwait(false);
            var gateHostCapabilityEvidence = dispatchHostCapabilityEvidence;
            if (!ProcessHostCapabilityEvidencePolicy.TryMerge(
                    gateHostCapabilityEvidence,
                    runtimeToolPreflight.HostCapabilityEvidence,
                    out var mergedHostCapabilityEvidence)) {
                var inconsistentEvidence = ProcessHostCapabilityEvidencePolicy.CreateUnstableEvidence(
                    gateHostCapabilityEvidence,
                    runtimeToolPreflight.HostCapabilityEvidence);
                var inconsistentPreflight = new ProcessRuntimeToolPreflightResult(
                    false,
                    ["host-capability-snapshot-changed"],
                    "Process host capability facts changed between dispatch checks. The step was rejected before agent execution; retry after the host profile is stable.") {
                    HostCapabilityEvidence = inconsistentEvidence
                };
                return CreateHostCapabilityFailureResult(assignment, inconsistentPreflight);
            }

            dispatchHostCapabilityEvidence = mergedHostCapabilityEvidence;

            if (!runtimeToolPreflight.IsSatisfied) {
                var issue = CreateRuntimeToolPreflightIssue(assignment, runtimeToolPreflight);
                return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(
                    assignment,
                    ComputeHash(issue.Evidence),
                    issue));
            }

            executionStage = ProcessAgentExecutionStage.ExecutionMetadataComposition;
            workspaceService ??= workspaceFactory.GetOrganizationWorkspaceService();
            var metadataJson = executionMetadataComposer.ComposeClaimedExecution(
                assignment,
                request.DispatchClaimIdentity,
                dispatchHostCapabilityEvidence);
            executionStage = ProcessAgentExecutionStage.ParentArtifactContextHydration;
            var parentArtifactContext = parentArtifactContextHydrator.Hydrate(assignment);
            if (parentArtifactContext.Issue is { } parentArtifactContextIssue) {
                return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(
                    assignment,
                    ComputeHash(parentArtifactContextIssue.Evidence),
                    parentArtifactContextIssue));
            }

            var executionPrompt = string.IsNullOrWhiteSpace(parentArtifactContext.PromptContribution)
                ? assignment.Prompt
                : $"{assignment.Prompt}{Environment.NewLine}{Environment.NewLine}{parentArtifactContext.PromptContribution}";
            var promptStepContract = request.StepContract;
            var subprocessContract = subprocessContractResolver.TryResolve(assignment, out var resolvedSubprocessContract)
                ? resolvedSubprocessContract
                : null;
            executionStage = ProcessAgentExecutionStage.ProcessStepPromptComposition;
            var processStepPrompt = ProcessStepContractPromptBuilder.Build(
                executionPrompt,
                promptStepContract,
                assignment.LaunchVariables,
                assignment.StepKey,
                subprocessContract);
            executionStage = ProcessAgentExecutionStage.AgentExecution;
            var result = await ProcessAgentExecutionAdmission.ExecuteAsync(workspaceService, assignment,
                    new ExecutionRunRequest(
                        agentId,
                        processStepPrompt,
                        AgentExecutionOperationId.New(),
                        Context: new ExecutionInvocationContext(
                            SourceKind: ProcessMockAgentCatalog.ProcessSourceKind,
                            SourceId: assignment.StepKey,
                            CorrelationId: request.RunId.ToString(),
                            CausationId: stepId.ToString(),
                            RequestedBy: "process-runtime",
                            RequestedByKind: "system",
                            MetadataJson: metadataJson,
                            ProcessRunId: request.RunId.ToString(),
                            ProcessStepId: stepId.ToString(),
                            Policy: new ExecutionInvocationPolicy(
                                MaxStructuredOutputRepairAttempts: ExecutionInvocationMetadata.DefaultGovernedRepairAttempts,
                                AllowRequiredFinalizerStructuredOutputRecovery: true)),
                        AutoApprovePendingToolCalls: true,
                        StructuredOutput: AgentStructuredOutputContracts.ProcessStepOutcomeResult),
                    cancellationToken, id => admittedExecutionRunId = id)
                .ConfigureAwait(false);
            executionStage = ProcessAgentExecutionStage.AgentOutputValidation;
            if (result.EffectContinuation is { } continuation) {
                var issue = EffectContinuationIssue(assignment, continuation);
                return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(assignment,
                    ComputeHash(issue.Evidence), issue) with { ExecutionRunId = new ProcessExecutionRunId(result.ExecutionRunId) });
            }
            var metric = result.Metric ?? throw new InvalidOperationException("A provider execution result requires its actual metric.");
            if (metric.Outcome == RunOutcome.Cancelled) {
                return CompleteWithDispatchHostEvidence(TerminalAgentFailure(
                    ProcessAgentFailureKind.Canceled, result.ExecutionRunId, result.ExecutionRunId.ToString("D")));
            }


            if (await subprocessCoordinator.TryResolveExistingSubprocessBridgeAsync(
                    assignment,
                    cancellationToken,
                    request.StepContract).ConfigureAwait(false) is { } bridgeResultAfterExecution) {
                return CompleteWithDispatchHostEvidence(bridgeResultAfterExecution);
            }

            if (TryBuildRetryableAgentTransientExecutionIssue(assignment, result, out var transientExecutionIssue)) {
                transientExecutionIssue = await AttestRetryableAgentTransientExecutionIssueAsync(
                        assignment,
                        workspaceService,
                        result.ExecutionRunId,
                        metric,
                        $"executionRunId={result.ExecutionRunId:D}; outcome={metric.Outcome}; provider={metric.ProviderName}; model={metric.Model}; detail={result.ResponseText}",
                        cancellationToken)
                    .ConfigureAwait(false);
                return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(
                    assignment,
                    string.Equals(
                        transientExecutionIssue.Code,
                        ProcessExecutionAdapterDiagnosticCodes.AgentTransientExecutionBeforeSideEffects,
                        StringComparison.Ordinal)
                        ? ComputeHash(transientExecutionIssue.Evidence)
                        : ComputeHash($"{result.ExecutionRunId:D}:{metric.Outcome}:{result.ResponseText}"),
                    transientExecutionIssue) with {
                    ExecutionRunId = new ProcessExecutionRunId(result.ExecutionRunId)
                });
            }

            if (metric.Outcome == RunOutcome.Failed) {
                return CompleteWithDispatchHostEvidence(TerminalAgentFailure(
                    ProcessRuntimeFailureClassifier.Classify(result.ResponseText), result.ExecutionRunId,
                    $"{result.ExecutionRunId:D}:{metric.Outcome}:{result.ResponseText}"));
            }

            var validation = AgentOutputJson.DeserializeAndValidate(
                result.ResponseText,
                new ProcessStepOutcomeValidator());

            if (!validation.Succeeded || validation.Output is null) {
                return CompleteWithDispatchHostEvidence(Failed(
                    "process.adapter.output_invalid",
                    FormatValidationErrors(validation.Validation.Errors),
                    BuildValidationEvidence(validation.RawOutputHash, validation.Validation.Errors)));
            }

            if (await subprocessCoordinator.TryResolveDeferredOrCompletedSubprocessOutputAsync(
                    assignment,
                    validation.Output,
                    assignmentStore,
                    stateStore,
                    cancellationToken,
                    request.StepContract).ConfigureAwait(false) is { } subprocessResult) {
                return CompleteWithDispatchHostEvidence(subprocessResult);
            }

            executionStage = ProcessAgentExecutionStage.ExecutionDetailLoading;
            var executionDetail = await workspaceService
                .GetExecutionRunDetailAsync(result.ExecutionRunId, cancellationToken)
                .ConfigureAwait(false);

            executionStage = ProcessAgentExecutionStage.OutcomeMaterialization;
            var materialization = completionCoordinator.Materialize(
                assignment,
                validation.Output,
                result.ExecutionRunId,
                executionDetail.ToolReceipts,
                request.StepContract);
            if (materialization.Issue is { } materializationIssue) {
                return CompleteWithDispatchHostEvidence(
                    NeedsManagerForCompletionIssue(assignment, validation.RawOutputHash, materializationIssue));
            }

            if (await subprocessCoordinator.TryResolveDeferredOrCompletedSubprocessOutputAsync(
                    assignment,
                    materialization.Output,
                    assignmentStore,
                    stateStore,
                    cancellationToken,
                    request.StepContract).ConfigureAwait(false) is { } materializedSubprocessResult) {
                return CompleteWithDispatchHostEvidence(materializedSubprocessResult);
            }

            if (await subprocessCoordinator.TryResolveExistingSubprocessBridgeAsync(
                    assignment,
                    cancellationToken,
                    request.StepContract).ConfigureAwait(false) is { } materializedBridgeResult) {
                return CompleteWithDispatchHostEvidence(materializedBridgeResult);
            }

            executionStage = ProcessAgentExecutionStage.CompletionReceiptLoading;
            var completionToolReceipts = await completionCoordinator.LoadCompletionToolReceiptsAsync(
                    workspaceService,
                    assignment,
                    result.ExecutionRunId,
                    materialization.ToolReceipts,
                    cancellationToken)
                .ConfigureAwait(false);

            executionStage = ProcessAgentExecutionStage.Completion;
            return CompleteWithDispatchHostEvidence(completionCoordinator.Complete(
                assignment,
                materialization,
                validation.RawOutputHash,
                result.ExecutionRunId,
                completionToolReceipts,
                appendRuntimeGateFindings: true,
                stepContract: request.StepContract));
        }
        catch (ProcessRuntimeDispatchInProgressException) {
            throw;
        }
        catch (AgentExecutionActivityPublicationException exception) when (exception.HasEffectOutcome) {
            var originalExecution = exception.EffectContinuation is { } continuation
                ? new ProcessExecutionRunId(continuation.ExecutionRunId) : admittedExecutionRunId;
            var issue = EffectActivityFinalizationIssue(assignment, exception, originalExecution);
            return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(assignment,
                ComputeHash(issue.Evidence), issue) with { ExecutionRunId = originalExecution });
        }
        catch (AgentEffectReconciliationIncompleteException exception) {
            var issue = EffectContinuationIssue(assignment, exception.Continuation);
            return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(assignment,
                ComputeHash(issue.Evidence), issue) with { ExecutionRunId = new ProcessExecutionRunId(exception.Continuation.ExecutionRunId) });
        }
        catch (AgentEffectReconciliationCleanupException exception) {
            var issue = EffectContinuationIssue(assignment, exception.Continuation);
            return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(assignment,
                ComputeHash(issue.Evidence), issue) with { ExecutionRunId = new ProcessExecutionRunId(exception.Continuation.ExecutionRunId) });
        }
        catch (AgentEffectReconciliationLeaseException exception) {
            var issue = EffectLeaseReleaseIssue(assignment, exception, admittedExecutionRunId);
            return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(assignment,
                ComputeHash(issue.Evidence), issue) with { ExecutionRunId = admittedExecutionRunId });
        }
        catch (ProcessSourceExecutionReconciliationException exception) {
            return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(assignment,
                ComputeHash($"{exception.ExecutionRunId.Value:D}:{exception.Code}"), new(exception.Code,
                    "A prior execution of this Process step must be recovered or reconciled before another provider request.",
                    $"{assignment.RunId}:{assignment.StepInstanceId}:{exception.ExecutionRunId.Value:D}",
                    assignment.ProducedArtifactSlotIds, ProcessDiagnosticRetrySafety.UnsafeToRetry,
                    ProcessDiagnosticIdempotencyClassification.NonIdempotent)) with { ExecutionRunId = exception.ExecutionRunId });
        }
        catch (ProcessRuntimeDispatchDeferredException) {
            throw;
        }
        catch (AgentExecutionCancelledException exception) {
            return CompleteWithDispatchHostEvidence(Canceled(
                "process.adapter.agent_execution_cancelled",
                $"Agent execution was cancelled for step '{assignment.StepKey}'. Review the restricted execution log using the recorded evidence hash if more detail is required.",
                $"{exception.ExecutionRunId:N}:{exception.ProcessRunId}:{exception.Message}"));
        }
        catch (Exception exception) when (exception is not OperationCanceledException) {
            if (exception is AgentRunFailedException admittedFailure && admittedFailure.ExecutionRunId != Guid.Empty) {
                admittedExecutionRunId = new(admittedFailure.ExecutionRunId);
            }
            var failureKind = ProcessRuntimeFailureClassifier.Classify(exception);
            if (failureKind == ProcessAgentFailureKind.Canceled) {
                return CompleteWithDispatchHostEvidence(TerminalAgentFailure(
                    failureKind, admittedExecutionRunId?.Value, exception.GetType().FullName + ":" + exception.Message));
            }
            if (await ParentSubprocessArtifactBridge.TryResolveExistingPendingChildRunAsync(
                    assignment,
                    assignmentStore,
                    stateStore,
                    CancellationToken.None).ConfigureAwait(false) is { } pendingChildRunId) {
                throw CreatePendingChildRunDeferredException(assignment, pendingChildRunId);
            }

            if (TryBuildRetryableAgentOutputContractIssue(assignment, exception, out var outputContractIssue)) {
                return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(
                    assignment,
                    ComputeHash(exception.GetType().FullName + ":" + exception.Message),
                    outputContractIssue));
            }

            if (TryBuildRetryableAgentTransientExecutionIssue(assignment, exception, out var transientExecutionIssue)) {
                if (exception is AgentRunFailedException agentRunFailedException &&
                    workspaceService is not null) {
                    transientExecutionIssue = await AttestRetryableAgentTransientExecutionIssueAsync(
                            assignment,
                            workspaceService,
                            agentRunFailedException.ExecutionRunId,
                            immediateMetric: null,
                            $"{exception.GetType().Name}: {exception.Message}",
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }

                return CompleteWithDispatchHostEvidence(NeedsManagerForCompletionIssue(
                    assignment,
                    string.Equals(
                        transientExecutionIssue.Code,
                        ProcessExecutionAdapterDiagnosticCodes.AgentTransientExecutionBeforeSideEffects,
                        StringComparison.Ordinal)
                        ? ComputeHash(transientExecutionIssue.Evidence)
                        : ComputeHash(exception.GetType().FullName + ":" + exception.Message),
                    transientExecutionIssue) with {
                    ExecutionRunId = exception is AgentRunFailedException failedException &&
                                     failedException.ExecutionRunId != Guid.Empty
                        ? new ProcessExecutionRunId(failedException.ExecutionRunId)
                        : null
                });
            }

            var evidenceHash = ComputeHash(exception.GetType().FullName + ":" + exception.Message);
            logger.LogError(
                "Process agent execution failed before an adapter result could be created. RunId={RunId} StepInstanceId={StepInstanceId} StepKey={StepKey} ExecutionStage={ExecutionStage} ExceptionType={ExceptionType} EvidenceHash={EvidenceHash}.",
                assignment.RunId,
                assignment.StepInstanceId,
                assignment.StepKey,
                executionStage,
                exception.GetType().FullName,
                evidenceHash);
            return CompleteWithDispatchHostEvidence(TerminalAgentFailure(
                failureKind, admittedExecutionRunId?.Value, evidenceHash));
        }

        async ValueTask<IReadOnlyList<CapabilityCatalogItem>> ResolveAttachedCapabilityCatalogAsync(
            CancellationToken token) {
            workspaceService ??= workspaceFactory.GetOrganizationWorkspaceService();
            var capabilityCatalog = await workspaceService
                .ListCapabilitiesAsync(token)
                .ConfigureAwait(false);
            var assignedCapabilityIds = agent.Capabilities
                .Select(capability => capability.CapabilityId)
                .ToHashSet();
            return capabilityCatalog
                .Where(capability => assignedCapabilityIds.Contains(capability.Id))
                .ToArray();
        }
    }

}
