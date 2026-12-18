using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.Storage;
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
using AccessCapabilityKind = CanDoItAll.AgentFramework.Capabilities.Abstractions.CapabilityKind;
using CapabilityOperationClassification = CanDoItAll.AgentFramework.Capabilities.Abstractions.CapabilityOperationClassification;
using RuntimeToolName = CanDoItAll.AgentFramework.Capabilities.Abstractions.RuntimeToolName;

namespace CanDoItAll.Modules.Processes;


internal sealed class AgentFrameworkProcessLaunchExecutorResolver(
    IAgentReferenceDataProvider agentReferenceDataProvider,
    IProviderProfileService providerProfileService,
    IWorkflowCatalogService workflowCatalog,
    IWorkflowExecutorRuntimeAvailabilityCatalog? workflowExecutorAvailabilityCatalog = null,
    IProcessHostCapabilitySnapshotProvider? hostCapabilitySnapshotProvider = null,
    ICanDoItAllAgentWorkspaceFactory? workspaceFactory = null,
    IExternalTargetPathRegistryFactory? externalTargetRegistries = null,
    Func<IProcessRuntimeToolPreflightService>? runtimeToolPreflight = null) : IProcessLaunchExecutorResolver
{
    public async ValueTask<ProcessLaunchExecutorResolution> ResolveAsync(
        ProcessLaunchExecutorResolutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var templateStepByKey = request.Definition.Steps.ToDictionary(step => step.Key, StringComparer.OrdinalIgnoreCase);
        var hostCapabilitySnapshot = hostCapabilitySnapshotProvider is null
            ? ProcessHostCapabilitySnapshot.Unknown
            : await hostCapabilitySnapshotProvider.GetAsync(cancellationToken).ConfigureAwait(false);
        var hostCapabilityEvaluation = EvaluatePlanHostCapabilities(
            request,
            templateStepByKey,
            hostCapabilitySnapshot);
        if (hostCapabilityEvaluation.Findings.Count > 0)
        {
            return new ProcessLaunchExecutorResolution([], hostCapabilityEvaluation.Findings)
            {
                EffectiveHostCapabilitiesByStep = hostCapabilityEvaluation.EffectiveCapabilitiesByStep,
                EffectiveRuntimeToolNamesByStep = hostCapabilityEvaluation.EffectiveRuntimeToolNamesByStep,
                HostCapabilities = hostCapabilitySnapshot
            };
        }

        var referenceData = await agentReferenceDataProvider
            .GetAsync(AgentReferenceDataRequest.AgentsAndProviders() with {
                RequireCurrent = request.IncludeStaffingCandidates || request.ExecutorOverrides.Count > 0
            }, cancellationToken)
            .ConfigureAwait(false);
        var agents = referenceData.Agents;
        var providerById = referenceData.ProviderById;
        var roleByKey = request.Definition.RoleUsages.ToDictionary(role => role.Key, StringComparer.OrdinalIgnoreCase);
        var profileAssignmentByStep = request.LiveRunProfile?.Assignments
            .ToDictionary(assignment => assignment.StepKey, StringComparer.OrdinalIgnoreCase) ??
            new Dictionary<string, ProcessTemplateLiveRunAssignmentDocument>(StringComparer.OrdinalIgnoreCase);
        var overrideByStepKey = request.ExecutorOverrides
            .Where(item => !string.IsNullOrWhiteSpace(item.StepKey))
            .GroupBy(item => item.StepKey.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Last(),
                StringComparer.OrdinalIgnoreCase);
        var bindings = new List<ProcessLaunchExecutorBinding>();
        var findings = new List<ProcessLaunchReadinessFinding>();
        var effectiveHostCapabilitiesByStep = hostCapabilityEvaluation.EffectiveCapabilitiesByStep
            .ToDictionary(
                pair => pair.Key,
                pair => new HashSet<ProcessHostCapabilityId>(pair.Value),
                StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<CapabilityCatalogItem>? capabilityCatalog = null;
        var staffing = new Dictionary<string, IReadOnlyList<ProcessStaffingCandidate>>(StringComparer.OrdinalIgnoreCase);

        foreach (var planStep in request.Plan.Steps.Where(step => step.IsExecutable))
        {
            if (!templateStepByKey.TryGetValue(planStep.StepKey, out var templateStep))
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.step_template_missing",
                    $"Step '{planStep.StepKey}' has no source template step.",
                    planStep.StepKey));
                continue;
            }

            profileAssignmentByStep.TryGetValue(planStep.StepKey, out var profileAssignment);
            overrideByStepKey.TryGetValue(planStep.StepKey, out var executorOverride);
            var roleKey = ResolveRoleKey(templateStep, profileAssignment);
            var role = roleByKey.GetValueOrDefault(roleKey);
            var roleQuery = ResolveRoleQuery(roleKey, role);
            var requestedExecutorKind = ResolveExecutorKind(profileAssignment, role, executorOverride);
            if (request.Account is not null && (!ProcessLaunchExecutorKinds.IsWorkflow(requestedExecutorKind) ||
                    role?.WorkflowBinding?.WorkflowVersionId is null || profileAssignment is not null || executorOverride is not null)) {
                findings.Add(new(ProcessLaunchReadinessSeverity.Error, "process.launch.account_executor_unavailable",
                    "The step requires an explicitly assigned, versioned workflow.", planStep.StepKey, roleKey));
                continue;
            }
            if (ProcessLaunchExecutorKinds.IsWorkflow(requestedExecutorKind))
            {
                await ResolveWorkflowBindingAsync(
                    planStep.StepKey,
                    roleKey,
                    role,
                    profileAssignment,
                    executorOverride,
                    bindings,
                    findings,
                    cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (ResolveWorkflowBinding(role, profileAssignment, executorOverride) is not null)
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.workflow_binding_executor_mismatch",
                    $"Step '{planStep.StepKey}' role '{roleKey}' declares a workflow binding but executor kind '{requestedExecutorKind}' is not Workflow.",
                    planStep.StepKey,
                    roleKey));
                continue;
            }

            if (!ProcessLaunchExecutorKinds.CanResolveAsAgent(requestedExecutorKind))
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.executor_kind_unsupported",
                    $"Step '{planStep.StepKey}' role '{roleKey}' requested unsupported executor kind '{requestedExecutorKind}'.",
                    planStep.StepKey,
                    roleKey));
                continue;
            }

            if (!AddCapabilityScopeReadinessFindings(findings, planStep.StepKey, roleKey, templateStep.CapabilityScope))
            {
                continue;
            }

            if (!ValidateStepOperationContract(templateStep, roleKey, findings, planStep.StepKey))
            {
                continue;
            }

            var readinessRequest = CreateReadinessRequest(
                planStep.StepKey,
                templateStep,
                roleKey,
                role,
                ResolveStepVariables(request, planStep.StepKey));
            if (ProcessRequiredRuntimeToolNames.HasInvalidRuntimeToolContract(
                    readinessRequest.RequiredRuntimeToolNames))
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.runtime_tool_contract_invalid",
                    $"Step '{planStep.StepKey}' has an invalid runtime-tool requirement contract.",
                    planStep.StepKey,
                    roleKey)
                {
                    MustBlockLaunch = true
                });
                continue;
            }

            var requiredTools = readinessRequest.RequiredRuntimeToolNames ?? [];
            var needsBrowser = requiredTools.Any(tool => tool.StartsWith("browser_", StringComparison.OrdinalIgnoreCase));
            var requiredSkills = (readinessRequest.RequiredCapabilities ?? [])
                .Where(capability => capability.Kind == AccessCapabilityKind.Skill)
                .Select(skill => new AgentCapabilityRequirement(roleKey, CapabilityKind.Skill, skill.Key.Value, "Required by this process step."))
                .ToArray();
            if (needsBrowser || requiredSkills.Length > 0 || requiredTools.Count > 0 && runtimeToolPreflight is not null) {
                capabilityCatalog ??= workspaceFactory is null ? [] : await workspaceFactory.GetOrganizationWorkspaceService()
                    .ListCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
            }

            var stepVariables = ResolveStepVariables(request, planStep.StepKey);
            var folder = ProcessStaffingFolderReadiness.Evaluate(readinessRequest, stepVariables,
                request.AgentCeiling, externalTargetRegistries);
            var assessed = new List<AssessedCandidate>();
            var activeAgents = agents.Where(agent => !agent.IsTemplate && agent.Status == AgentLifecycleStatus.Active);
            if (!request.IncludeStaffingCandidates && executorOverride is not null) {
                Guid.TryParse(executorOverride.ExecutorId, out var pinnedId);
                activeAgents = activeAgents.Where(agent => agent.Id == pinnedId);
            }
            foreach (var agent in activeAgents) {
                cancellationToken.ThrowIfCancellationRequested();
                var assessment = Assess(agent, readinessRequest, folder, providerById, needsBrowser, hostCapabilitySnapshot, requiredSkills, capabilityCatalog ?? []);
                if (assessment.IsReady && runtimeToolPreflight is not null && requiredTools.Count > 0) {
                    var prospective = new ProcessRuntimeStepAssignment(request.ProspectiveRunId, request.Plan.Header.PlanId, planStep.StepInstanceId,
                        planStep.StepKey, roleKey, readinessRequest.RoleResourceKey, readinessRequest.RoleDisplayName, ProcessLaunchExecutorKinds.Agent,
                        agent.Id.ToString("D"), agent.Name, string.Empty, assessment.Readiness.ReadinessHash, string.Empty, [], [],
                        readinessRequest.AllowedOperations, readinessRequest.OperationTargetScope, stepVariables, null, request.Plan.Header.CreatedAtUtc) {
                        CapabilityScope = templateStep.CapabilityScope
                    };
                    var preflight = await runtimeToolPreflight().EvaluateAsync(new(prospective, agent, requiredTools, capabilityCatalog), cancellationToken);
                    if (!preflight.IsSatisfied) {
                        assessment = assessment with { Findings = [new ProcessLaunchReadinessFinding(ProcessLaunchReadinessSeverity.Error,
                            "process.launch.required_tools_unavailable", preflight.Summary, planStep.StepKey, roleKey) { MustBlockLaunch = true }] };
                    }
                }
                assessed.Add(assessment);
            }
            var candidates = assessed
                .OrderByDescending(candidate => candidate.IsReady)
                .ThenByDescending(candidate => candidate.Readiness.Score)
                .ThenBy(candidate => candidate.Agent.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(candidate => candidate.Agent.Id)
                .ToArray();
            if (request.IncludeStaffingCandidates) {
                staffing[planStep.StepKey] = candidates.Where(candidate => candidate.Readiness.HasRoleFit)
                    .Select(candidate => candidate.ToPublicCandidate()).ToArray();
            }

            var candidate = ChooseCandidate(candidates, executorOverride, roleQuery, planStep.StepKey, roleKey, findings);
            if (candidate is null) {
                continue;
            }
            if (!candidate.IsReady) {
                findings.AddRange(candidate.Findings);
                continue;
            }

            var effectiveCapabilities = effectiveHostCapabilitiesByStep.GetValueOrDefault(planStep.StepKey) ?? [];
            effectiveCapabilities.UnionWith(candidate.HostCapabilities);
            if (effectiveCapabilities.Count > ProcessHostCapabilitySnapshot.MaximumCapabilities) {
                findings.Add(new ProcessLaunchReadinessFinding(ProcessLaunchReadinessSeverity.Error, "process.launch.host_capability_limit_exceeded",
                    $"Step '{planStep.StepKey}' exceeds the effective process host capability limit.", planStep.StepKey, roleKey) { MustBlockLaunch = true });
                continue;
            }
            effectiveHostCapabilitiesByStep[planStep.StepKey] = effectiveCapabilities;

            bindings.Add(new ProcessLaunchExecutorBinding(
                planStep.StepKey,
                roleKey,
                ProcessLaunchExecutorKinds.Agent,
                candidate.Agent.Id.ToString("D"),
                candidate.Agent.Name,
                candidate.Readiness.ReadinessHash,
                ResolveAssignmentReason(profileAssignment, executorOverride, candidate, roleQuery, requestedExecutorKind)));
        }

        if (findings.All(finding => finding.Severity != ProcessLaunchReadinessSeverity.Error))
        {
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Info,
                "process.launch.readiness_ok",
                "All executable steps have explicit runnable executor bindings."));
        }

        return new ProcessLaunchExecutorResolution(bindings, findings)
        {
            StaffingCandidatesByStep = staffing,
            EffectiveHostCapabilitiesByStep = effectiveHostCapabilitiesByStep.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlySet<ProcessHostCapabilityId>)pair.Value,
                StringComparer.OrdinalIgnoreCase),
            EffectiveRuntimeToolNamesByStep = hostCapabilityEvaluation.EffectiveRuntimeToolNamesByStep,
            HostCapabilities = hostCapabilitySnapshot
        };
    }

    private async ValueTask ResolveWorkflowBindingAsync(
        string stepKey,
        string roleKey,
        ProcessTemplateDefinitionRoleUsageDocument? role,
        ProcessTemplateLiveRunAssignmentDocument? profileAssignment,
        ProcessLaunchExecutorOverride? executorOverride,
        ICollection<ProcessLaunchExecutorBinding> bindings,
        ICollection<ProcessLaunchReadinessFinding> findings,
        CancellationToken cancellationToken)
    {
        var workflowBinding = ResolveWorkflowBinding(role, profileAssignment, executorOverride);
        if (workflowBinding is null)
        {
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Error,
                "process.launch.workflow_selection_required",
                $"Step '{stepKey}' role '{roleKey}' requires one explicitly selected workflow id.",
                stepKey,
                roleKey));
            return;
        }

        var workflowId = new WorkflowId(workflowBinding.WorkflowId.Value);
        WorkflowDefinitionDetail? detail;
        if (workflowBinding.WorkflowVersionId is { } workflowVersionId)
        {
            detail = await workflowCatalog.GetDefinitionAsync(
                workflowId,
                new WorkflowVersionId(workflowVersionId.Value),
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            detail = await workflowCatalog.GetLatestDefinitionByStatusAsync(
                workflowId,
                WorkflowLifecycleStatus.Active,
                cancellationToken).ConfigureAwait(false);
        }

        if (detail is null)
        {
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Error,
                "process.launch.workflow_not_found",
                workflowBinding.WorkflowVersionId is { } versionId
                    ? $"Workflow '{workflowBinding.WorkflowId.Value:D}' version '{versionId.Value:D}' was not found."
                    : $"Workflow '{workflowBinding.WorkflowId.Value:D}' does not have an Active version.",
                stepKey,
                roleKey));
            return;
        }

        var definition = detail.Definition;
        var exactVersionMatches = workflowBinding.WorkflowVersionId is not { } selectedVersionId ||
            definition.VersionId.Value == selectedVersionId.Value;
        if (definition.Id != workflowId ||
            !exactVersionMatches ||
            definition.Status != WorkflowLifecycleStatus.Active ||
            !detail.Validation.Succeeded)
        {
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Error,
                "process.launch.workflow_not_runnable",
                $"Workflow '{workflowBinding.WorkflowId.Value:D}' resolved to version '{definition.VersionId.Value:D}', but the selected definition is not an Active validated production workflow.",
                stepKey,
                roleKey));
            return;
        }

        var requiredExecutorIds = definition.Graph.Nodes
            .Select(node => node.Settings.ExecutorId)
            .Where(executorId => executorId.HasValue)
            .Select(executorId => executorId.GetValueOrDefault())
            .Distinct()
            .OrderBy(executorId => executorId.Value, StringComparer.Ordinal)
            .ToArray();
        var executorAvailability = await ResolveWorkflowExecutorAvailabilityAsync(
            requiredExecutorIds,
            cancellationToken).ConfigureAwait(false);
        var unavailableExecutors = executorAvailability
            .Where(fact => !fact.IsRunnable)
            .ToArray();
        if (unavailableExecutors.Length > 0)
        {
            foreach (var unavailable in unavailableExecutors)
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.workflow_executor_capability_unavailable",
                    $"Workflow executor '{unavailable.ExecutorId}' is not runnable on this host ({unavailable.Availability}). Configure its host capability or select an alternate workflow before starting the process.",
                    stepKey,
                    roleKey)
                {
                    MustBlockLaunch = true
                });
            }

            return;
        }

        bindings.Add(new ProcessLaunchExecutorBinding(
            stepKey,
            roleKey,
            ProcessLaunchExecutorKinds.Workflow,
            workflowBinding.WorkflowId.Value.ToString("D"),
            definition.Name,
            ComputeWorkflowReadinessHash(definition, detail.Validation, executorAvailability),
            ResolveWorkflowAssignmentReason(profileAssignment, executorOverride, definition))
        {
            WorkflowBinding = workflowBinding
        });
    }

    private static LaunchHostCapabilityEvaluation EvaluatePlanHostCapabilities(
        ProcessLaunchExecutorResolutionRequest request,
        IReadOnlyDictionary<string, ProcessTemplateDefinitionStepDocument> templateStepByKey,
        ProcessHostCapabilitySnapshot snapshot)
    {
        var findings = new List<ProcessLaunchReadinessFinding>();
        var requirements = new List<(string StepKey, ProcessHostCapabilityId CapabilityId)>();
        var effectiveCapabilitiesByStep = new Dictionary<string, IReadOnlySet<ProcessHostCapabilityId>>(
            StringComparer.OrdinalIgnoreCase);
        var effectiveRuntimeToolNamesByStep = new Dictionary<string, IReadOnlyList<string>>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var planStep in request.Plan.Steps.Where(step => step.IsExecutable))
        {
            if (!templateStepByKey.TryGetValue(planStep.StepKey, out var templateStep))
            {
                continue;
            }

            var requiredRuntimeToolNames = ResolveLaunchReadinessRequiredRuntimeToolNames(
                ResolveStepVariables(request, planStep.StepKey),
                planStep.StepKey,
                templateStep.CapabilityScope,
                templateStep.ExecutionContract?.RequiredRuntimeToolNames);
            if (!ProcessRequiredRuntimeToolNames.IsValidBoundedContract(requiredRuntimeToolNames))
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.runtime_tool_contract_invalid",
                    $"Step '{planStep.StepKey}' has an invalid runtime-tool requirement contract.",
                    planStep.StepKey)
                {
                    MustBlockLaunch = true
                });
                continue;
            }

            effectiveRuntimeToolNamesByStep[planStep.StepKey] = requiredRuntimeToolNames;

            var stepRequirements = planStep.RequiredHostCapabilities
                .Concat(ProcessRuntimeToolHostCapabilityPolicy.ResolveAll(requiredRuntimeToolNames))
                .Distinct()
                .OrderBy(capabilityId => capabilityId.Value, StringComparer.Ordinal)
                .ToArray();
            if (stepRequirements.Length > ProcessHostCapabilitySnapshot.MaximumCapabilities)
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.host_capability_limit_exceeded",
                    $"Step '{planStep.StepKey}' requires more than {ProcessHostCapabilitySnapshot.MaximumCapabilities} effective process host capabilities.",
                    planStep.StepKey)
                {
                    MustBlockLaunch = true
                });
                continue;
            }

            effectiveCapabilitiesByStep[planStep.StepKey] = stepRequirements.ToHashSet();
            requirements.AddRange(stepRequirements.Select(capabilityId => (planStep.StepKey, capabilityId)));
        }

        if (findings.Count > 0 || requirements.Count == 0)
        {
            return new LaunchHostCapabilityEvaluation(
                findings,
                effectiveCapabilitiesByStep,
                effectiveRuntimeToolNamesByStep);
        }

        foreach (var requirement in requirements
                     .Distinct()
                     .OrderBy(item => item.StepKey, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(item => item.CapabilityId.Value, StringComparer.Ordinal))
        {
            if (snapshot.IsAvailable(requirement.CapabilityId))
            {
                continue;
            }

            snapshot.TryGet(requirement.CapabilityId, out var fact);
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Error,
                "process.launch.host_capability_unavailable",
                $"Step '{requirement.StepKey}' requires process host capability '{requirement.CapabilityId}', which is unavailable on profile '{snapshot.ProfileId}' ({fact?.Reason.ToString() ?? "NotReported"}). Configure the required host adapter or select a compatible process strategy before starting the process.",
                requirement.StepKey)
            {
                MustBlockLaunch = true
            });
        }

        return new LaunchHostCapabilityEvaluation(
            findings,
            effectiveCapabilitiesByStep,
            effectiveRuntimeToolNamesByStep);
    }

    private static IReadOnlyDictionary<string, string> ResolveStepVariables(
        ProcessLaunchExecutorResolutionRequest request,
        string stepKey)
        => request.StepVariablesByKey.TryGetValue(stepKey, out var variables)
            ? variables
            : request.Variables;

    private static BrowserHostCapabilityEvaluation EvaluateBrowserHostCapabilities(
        string stepKey,
        string roleKey,
        AgentDefinition agent,
        IReadOnlyList<string> requiredRuntimeToolNames,
        IReadOnlyList<CapabilityCatalogItem> capabilityCatalog,
        ProcessHostCapabilitySnapshot snapshot)
    {
        var transport = BrowserRuntimeToolPreflightContribution.ResolveMcpTransportRequirement(
            agent,
            requiredRuntimeToolNames,
            capabilityCatalog);
        if (transport is BrowserMcpTransportRequirement.NotApplicable or BrowserMcpTransportRequirement.Remote)
        {
            return new BrowserHostCapabilityEvaluation(null, new HashSet<ProcessHostCapabilityId>());
        }

        if (transport == BrowserMcpTransportRequirement.Invalid)
        {
            return new BrowserHostCapabilityEvaluation(
                new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.browser_mcp_transport_invalid",
                    $"Step '{stepKey}' has an ambiguous or invalid browser MCP transport configuration.",
                    stepKey,
                    roleKey)
                {
                    MustBlockLaunch = true
                },
                new HashSet<ProcessHostCapabilityId>());
        }

        var requiredCapabilities = transport == BrowserMcpTransportRequirement.LocalStdioNode
            ? new[]
            {
                ProcessHostCapabilityIds.LocalStdioMcp,
                ProcessHostCapabilityIds.NodeRuntime,
                ProcessHostCapabilityIds.NodePackageManager
            }
            : [ProcessHostCapabilityIds.LocalStdioMcp];
        var unavailable = requiredCapabilities.FirstOrDefault(capabilityId => !snapshot.IsAvailable(capabilityId));
        if (string.IsNullOrWhiteSpace(unavailable.Value))
        {
            return new BrowserHostCapabilityEvaluation(null, requiredCapabilities.ToHashSet());
        }

        snapshot.TryGet(unavailable, out var fact);
        return new BrowserHostCapabilityEvaluation(
            new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Error,
                "process.launch.host_capability_unavailable",
                $"Step '{stepKey}' requires process host capability '{unavailable}', which is unavailable on profile '{snapshot.ProfileId}' ({fact?.Reason.ToString() ?? "NotReported"}). Configure the required host adapter or select a compatible process strategy before starting the process.",
                stepKey,
                roleKey)
            {
                MustBlockLaunch = true
            },
            requiredCapabilities.ToHashSet());
    }

    private sealed record LaunchHostCapabilityEvaluation(
        IReadOnlyList<ProcessLaunchReadinessFinding> Findings,
        IReadOnlyDictionary<string, IReadOnlySet<ProcessHostCapabilityId>> EffectiveCapabilitiesByStep,
        IReadOnlyDictionary<string, IReadOnlyList<string>> EffectiveRuntimeToolNamesByStep);

    private sealed record BrowserHostCapabilityEvaluation(
        ProcessLaunchReadinessFinding? Finding,
        IReadOnlySet<ProcessHostCapabilityId> RequiredCapabilities);

    private static ProcessWorkflowExecutorBinding? ResolveWorkflowBinding(
        ProcessTemplateDefinitionRoleUsageDocument? role,
        ProcessTemplateLiveRunAssignmentDocument? profileAssignment,
        ProcessLaunchExecutorOverride? executorOverride)
        => executorOverride?.WorkflowBinding ??
           profileAssignment?.WorkflowBinding ??
           role?.WorkflowBinding;

    private static string ResolveWorkflowAssignmentReason(
        ProcessTemplateLiveRunAssignmentDocument? profileAssignment,
        ProcessLaunchExecutorOverride? executorOverride,
        WorkflowDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(executorOverride?.AssignmentReason))
        {
            return executorOverride.AssignmentReason.Trim();
        }

        if (!string.IsNullOrWhiteSpace(profileAssignment?.BindingReason))
        {
            return profileAssignment.BindingReason.Trim();
        }

        return $"Resolved explicit Active workflow '{definition.Name}' version '{definition.VersionId.Value:D}'.";
    }

    private static string ComputeWorkflowReadinessHash(
        WorkflowDefinition definition,
        WorkflowValidationResult validation,
        IReadOnlyList<ProcessWorkflowExecutorAvailabilityFact> executorAvailability)
    {
        var source = string.Join(
            ':',
            definition.Id.Value.ToString("N"),
            definition.VersionId.Value.ToString("N"),
            definition.Status,
            validation.Succeeded,
            string.Join(',', validation.Issues.Select(issue => issue.Code).OrderBy(code => code)),
            string.Join(',', executorAvailability.Select(fact =>
                $"{fact.ExecutorId.Value}:{fact.Availability}:{fact.IsRunnable}")));
        return "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant();
    }

    private async ValueTask<IReadOnlyList<ProcessWorkflowExecutorAvailabilityFact>> ResolveWorkflowExecutorAvailabilityAsync(
        IReadOnlyList<WorkflowExecutorId> requiredExecutorIds,
        CancellationToken cancellationToken)
    {
        if (requiredExecutorIds.Count == 0)
        {
            return [];
        }

        if (workflowExecutorAvailabilityCatalog is null)
        {
            return requiredExecutorIds
                .Select(executorId => new ProcessWorkflowExecutorAvailabilityFact(
                    executorId,
                    WorkflowExecutorAvailabilityKind.Unavailable,
                    false))
                .ToArray();
        }

        var descriptors = await workflowExecutorAvailabilityCatalog
            .ListExecutorsAsync(cancellationToken)
            .ConfigureAwait(false);
        var descriptorsById = descriptors
            .GroupBy(descriptor => descriptor.Id)
            .ToDictionary(group => group.Key, group => group.ToArray());
        return requiredExecutorIds
            .Select(executorId =>
            {
                if (!descriptorsById.TryGetValue(executorId, out var matches) || matches.Length != 1)
                {
                    return new ProcessWorkflowExecutorAvailabilityFact(
                        executorId,
                        WorkflowExecutorAvailabilityKind.Unavailable,
                        false);
                }

                return new ProcessWorkflowExecutorAvailabilityFact(
                    executorId,
                    matches[0].Availability.Kind,
                    matches[0].CanExecute);
            })
            .ToArray();
    }

    private sealed record ProcessWorkflowExecutorAvailabilityFact(
        WorkflowExecutorId ExecutorId,
        WorkflowExecutorAvailabilityKind Availability,
        bool IsRunnable);

    private static bool AddCapabilityScopeReadinessFindings(
        List<ProcessLaunchReadinessFinding> findings,
        string stepKey,
        string roleKey,
        ProcessCapabilityScope? capabilityScope)
    {
        var normalized = ProcessCapabilityScope.Normalize(capabilityScope);
        var hasErrors = false;
        foreach (var directive in normalized.Directives)
        {
            if (!TryValidateCapabilityScopeTarget(directive.Target, out var targetSummary, out var error))
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    "process.launch.capability_scope_invalid",
                    $"Step '{stepKey}' role '{roleKey}' has invalid capability-scope directive: {error}",
                    stepKey,
                    roleKey));
                hasErrors = true;
                continue;
            }

            var code = directive.Kind switch
            {
                ProcessCapabilityScopeDirectiveKind.Allow => "process.launch.capability_allowed",
                ProcessCapabilityScopeDirectiveKind.AllowOnly => "process.launch.capability_allow_only_scope",
                ProcessCapabilityScopeDirectiveKind.Deny => "process.launch.capability_suppressed",
                ProcessCapabilityScopeDirectiveKind.Require => "process.launch.capability_required",
                _ => "process.launch.capability_scope_directive"
            };
            var message = directive.Kind switch
            {
                ProcessCapabilityScopeDirectiveKind.AllowOnly =>
                    $"Step '{stepKey}' limits agent context to capability scope '{targetSummary}'.",
                ProcessCapabilityScopeDirectiveKind.Deny =>
                    $"Step '{stepKey}' suppresses capability scope '{targetSummary}'.",
                ProcessCapabilityScopeDirectiveKind.Require =>
                    $"Step '{stepKey}' requires capability scope '{targetSummary}'.",
                _ =>
                    $"Step '{stepKey}' allows capability scope '{targetSummary}'."
            };
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Info,
                code,
                AppendReason(message, directive.Reason),
                stepKey,
                roleKey));
        }

        foreach (var receipt in normalized.RequiredReceipts)
        {
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Info,
                "process.launch.required_tool_receipt",
                AppendReason(
                    $"Step '{stepKey}' requires tool receipt '{receipt.Key}' for {FormatRequiredReceiptSelector(receipt)}.",
                    receipt.Reason),
                stepKey,
                roleKey));
        }

        foreach (var fragment in normalized.InstructionFragments)
        {
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Info,
                "process.launch.scoped_instruction_fragment",
                $"Step '{stepKey}' adds scoped instruction fragment '{fragment.Key}'.",
                stepKey,
                roleKey));
        }

        return !hasErrors;
    }

    private static bool TryValidateCapabilityScopeTarget(
        ProcessCapabilityScopeTarget target,
        out string summary,
        out string error)
    {
        summary = string.Empty;
        error = string.Empty;
        if (target.Kind == ProcessCapabilityScopeTargetKind.Unspecified)
        {
            error = "target kind is required.";
            return false;
        }

        if (target.Kind != ProcessCapabilityScopeTargetKind.All &&
            string.IsNullOrWhiteSpace(target.Value))
        {
            error = $"target value is required for '{target.Kind}'.";
            return false;
        }

        if (target.Kind == ProcessCapabilityScopeTargetKind.CapabilityKind &&
            !Enum.TryParse<AccessCapabilityKind>(target.Value.Trim(), ignoreCase: true, out _))
        {
            error = $"target value '{target.Value}' is not a valid capability kind.";
            return false;
        }

        if (target.Kind == ProcessCapabilityScopeTargetKind.CapabilityIdentity &&
            !Enum.TryParse<AccessCapabilityKind>(target.Value.Trim(), ignoreCase: true, out _))
        {
            error = $"capability identity kind '{target.Value}' is not valid.";
            return false;
        }

        if (target.Kind == ProcessCapabilityScopeTargetKind.CapabilityIdentity &&
            string.IsNullOrWhiteSpace(target.SecondaryValue))
        {
            error = "capability identity target requires capability key in secondary value.";
            return false;
        }

        if (target.Kind == ProcessCapabilityScopeTargetKind.RuntimeToolName &&
            !RuntimeToolName.TryCreate(target.Value.Trim().Replace('-', '_'), out _))
        {
            error = $"target value '{target.Value}' is not a valid runtime tool name.";
            return false;
        }

        if (target.Kind == ProcessCapabilityScopeTargetKind.McpToolName &&
            string.IsNullOrWhiteSpace(target.SecondaryValue))
        {
            error = "MCP tool target requires server key and tool name.";
            return false;
        }

        if (target.Kind == ProcessCapabilityScopeTargetKind.OperationClassification &&
            !Enum.TryParse<CapabilityOperationClassification>(target.Value.Trim(), ignoreCase: true, out _))
        {
            error = $"target value '{target.Value}' is not a valid operation classification.";
            return false;
        }

        summary = target.Kind == ProcessCapabilityScopeTargetKind.All
            ? "All"
            : string.IsNullOrWhiteSpace(target.SecondaryValue)
                ? $"{target.Kind}:{target.Value.Trim()}"
                : $"{target.Kind}:{target.Value.Trim()}/{target.SecondaryValue.Trim()}";
        return true;
    }

    private static string FormatRequiredReceiptSelector(ProcessRequiredToolReceipt receipt)
    {
        return receipt.Kind switch
        {
            ProcessRequiredToolReceiptKind.RuntimeToolName => $"runtime tool '{receipt.ToolName}'",
            ProcessRequiredToolReceiptKind.RuntimeToolProviderKey => $"runtime tool provider '{receipt.RuntimeToolProviderKey}'",
            ProcessRequiredToolReceiptKind.RuntimeToolNameWithProvider => $"runtime tool '{receipt.ToolName}' from provider '{receipt.RuntimeToolProviderKey}'",
            ProcessRequiredToolReceiptKind.McpToolName => string.IsNullOrWhiteSpace(receipt.McpServerKey)
                ? $"MCP tool '{receipt.ToolName}'"
                : $"MCP tool '{receipt.ToolName}' on server '{receipt.McpServerKey}'",
            _ => "runtime tool receipt"
        };
    }

    private static string AppendReason(string message, string reason)
        => string.IsNullOrWhiteSpace(reason)
            ? message
            : $"{message} Reason: {reason.Trim()}";

    private static string ResolveRoleKey(
        ProcessTemplateDefinitionStepDocument step,
        ProcessTemplateLiveRunAssignmentDocument? assignment)
    {
        if (!string.IsNullOrWhiteSpace(assignment?.RoleKey))
        {
            return assignment.RoleKey.Trim();
        }

        return step.RoleAssignments
            .OrderBy(role => role.FallbackOrder)
            .Select(role => role.RoleKey)
            .FirstOrDefault(roleKey => !string.IsNullOrWhiteSpace(roleKey)) ?? string.Empty;
    }

    private static string ResolveExecutorKind(
        ProcessTemplateLiveRunAssignmentDocument? assignment,
        ProcessTemplateDefinitionRoleUsageDocument? role,
        ProcessLaunchExecutorOverride? executorOverride)
    {
        if (!string.IsNullOrWhiteSpace(executorOverride?.ExecutorKind))
        {
            return executorOverride.ExecutorKind.Trim();
        }

        if (!string.IsNullOrWhiteSpace(assignment?.ExecutorKind))
        {
            return assignment.ExecutorKind.Trim();
        }

        if (!string.IsNullOrWhiteSpace(role?.PreferredExecutorKind))
        {
            return role.PreferredExecutorKind.Trim();
        }

        return ProcessLaunchExecutorKinds.Agent;
    }

    private static ProcessRoleQuery ResolveRoleQuery(
        string roleKey,
        ProcessTemplateDefinitionRoleUsageDocument? role)
    {
        var matchKeys = new[]
            {
                roleKey,
                role?.RoleResourceKey
            }
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new ProcessRoleQuery(roleKey, matchKeys.Length == 0 ? [roleKey] : matchKeys);
    }

    private static string FormatMissingAgentMessage(
        ProcessRoleQuery roleQuery,
        string stepKey)
    {
        var aliases = roleQuery.MatchKeys
            .Where(key => !string.Equals(key, roleQuery.BindingRoleKey, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var aliasSummary = aliases.Length == 0
            ? string.Empty
            : $" Shared role aliases checked: {string.Join(", ", aliases)}.";

        return $"No active agent with an enabled governed-output-capable provider is available for role '{roleQuery.BindingRoleKey}' on step '{stepKey}'.{aliasSummary}";
    }

    private static string ResolveAssignmentReason(
        ProcessTemplateLiveRunAssignmentDocument? profileAssignment,
        ProcessLaunchExecutorOverride? executorOverride,
        AssessedCandidate candidate,
        ProcessRoleQuery roleQuery,
        string requestedExecutorKind)
    {
        if (!string.IsNullOrWhiteSpace(executorOverride?.AssignmentReason))
        {
            return $"{executorOverride.AssignmentReason.Trim()} {candidate.Readiness.ReadinessSummary}";
        }

        if (!string.IsNullOrWhiteSpace(profileAssignment?.BindingReason))
        {
            return $"{profileAssignment.BindingReason.Trim()} {candidate.Readiness.ReadinessSummary}";
        }

        if (string.Equals(requestedExecutorKind, ProcessLaunchExecutorKinds.Agent, StringComparison.OrdinalIgnoreCase))
        {
            return $"Resolved active agent '{candidate.Agent.Name}' by role '{roleQuery.BindingRoleKey}' using {candidate.Readiness.MatchSummary}. {candidate.Readiness.ReadinessSummary}";
        }

        return $"Resolved active agent '{candidate.Agent.Name}' by hybrid executor intent '{requestedExecutorKind}' for role '{roleQuery.BindingRoleKey}' using {candidate.Readiness.MatchSummary}. {candidate.Readiness.ReadinessSummary}";
    }

    private AssessedCandidate Assess(AgentDefinition agent, AgentProcessRoleReadinessRequest step, ProcessStaffingFolderReadiness folder,
        IReadOnlyDictionary<Guid, ProviderProfile> providers, bool needsBrowser, ProcessHostCapabilitySnapshot snapshot,
        IReadOnlyList<AgentCapabilityRequirement> requiredSkills, IReadOnlyList<CapabilityCatalogItem> catalog) {
        var readiness = AgentProcessReadinessEvaluator.Evaluate(agent, step);
        var issues = new List<ProcessLaunchReadinessFinding>();
        AddReadinessFindings(issues, readiness, step.StepKey, step.RoleKey);
        if (agent.ProviderProfileId is not { } providerId || !providers.TryGetValue(providerId, out var provider) ||
            !provider.IsEnabled || !ProcessProviderReadinessRules.CanExecuteGovernedProcessStep(provider, providerProfileService)) {
            issues.Add(new(ProcessLaunchReadinessSeverity.Error, "process.launch.override_provider_unavailable",
                $"Agent '{agent.Name}' has no enabled provider capable of governed process output.", step.StepKey, step.RoleKey));
        }
        var access = folder.ForAgent(agent);
        if (access == ProcessStaffingFolderAccess.Unavailable) {
            var (code, message) = folder switch {
                { RestrictedByLauncher: true } => ("process.launch.launcher_folder_denied",
                    "The initiating agent cannot delegate access to this external folder. A path in a message does not grant access. An authorized user can review the team and start the process directly from the project."),
                { Access: ProcessStaffingFolderAccess.Write } => ("process.launch.executor_folder_denied",
                    $"'{agent.Name}' needs tools and file write permission for this step. Select an authorized executor or ask an administrator."),
                { Access: ProcessStaffingFolderAccess.Read } => ("process.launch.executor_folder_denied",
                    $"'{agent.Name}' needs tools and file read permission for this step. Select an authorized executor or ask an administrator."),
                _ => ("process.launch.folder_access_unavailable",
                    "The external folder is unavailable. Check its host binding, the step's folder scope and file system access.")
            };
            issues.Add(new ProcessLaunchReadinessFinding(ProcessLaunchReadinessSeverity.Error, code, message,
                step.StepKey, step.RoleKey) { MustBlockLaunch = true });
        }
        if (requiredSkills.Count > 0) {
            foreach (var diagnostic in AgentCapabilityRequirementEvaluator.Evaluate(agent, catalog, requiredSkills).Diagnostics
                .Where(diagnostic => diagnostic.Code != AgentCapabilityDiagnosticCode.MissingRequiredCapability ||
                    readiness.Findings.All(finding => finding.Code != "agent.readiness.required-capability-missing"))) {
                issues.Add(new ProcessLaunchReadinessFinding(ProcessLaunchReadinessSeverity.Error, "process.launch.required_skill_unavailable",
                    diagnostic.Message, step.StepKey, step.RoleKey) { MustBlockLaunch = true });
            }
        }

        var browser = needsBrowser
            ? EvaluateBrowserHostCapabilities(step.StepKey, step.RoleKey, agent, step.RequiredRuntimeToolNames!, catalog, snapshot)
            : null;
        if (browser?.Finding is { } browserIssue) {
            issues.Add(browserIssue);
        }
        return new(agent, readiness, issues, access, browser?.RequiredCapabilities ?? new HashSet<ProcessHostCapabilityId>());
    }

    private static AssessedCandidate? ChooseCandidate(IReadOnlyList<AssessedCandidate> candidates, ProcessLaunchExecutorOverride? selected,
        ProcessRoleQuery roleQuery, string stepKey, string roleKey, List<ProcessLaunchReadinessFinding> findings) {
        if (selected is null) {
            var best = candidates.FirstOrDefault(candidate => candidate.Readiness.HasRoleFit);
            if (best is null) {
                findings.Add(new(ProcessLaunchReadinessSeverity.Error, "process.launch.agent_missing", FormatMissingAgentMessage(roleQuery, stepKey), stepKey, roleKey));
            }
            return best;
        }
        if (!Guid.TryParse(selected.ExecutorId, out var id) || id == Guid.Empty) {
            findings.Add(new(ProcessLaunchReadinessSeverity.Error, "process.launch.override_agent_invalid", "The selected agent identifier is invalid.", stepKey, roleKey));
            return null;
        }
        var candidate = candidates.FirstOrDefault(candidate => candidate.Agent.Id == id);
        if (candidate is null) {
            findings.Add(new(ProcessLaunchReadinessSeverity.Error, "process.launch.override_agent_unavailable",
                $"Step '{stepKey}' selected an agent that is missing, inactive or a template.", stepKey, roleKey));
        }
        return candidate;
    }

    private static AgentProcessRoleReadinessRequest CreateReadinessRequest(
        string stepKey,
        ProcessTemplateDefinitionStepDocument templateStep,
        string roleKey,
        ProcessTemplateDefinitionRoleUsageDocument? role,
        IReadOnlyDictionary<string, string> variables)
    {
        return new AgentProcessRoleReadinessRequest(
            stepKey,
            templateStep.Title,
            roleKey,
            role?.RoleResourceKey ?? string.Empty,
            role?.DisplayName ?? roleKey,
            NormalizeOperations(templateStep.AllowedOperations),
            NormalizeOptional(templateStep.OperationTargetScope),
            ResolveLaunchReadinessRequiredRuntimeToolNames(
                variables,
                stepKey,
                templateStep.CapabilityScope,
                templateStep.ExecutionContract?.RequiredRuntimeToolNames),
            AgentFrameworkProcessCapabilityScopeTranslator.Translate(templateStep.CapabilityScope).RequiredCapabilities,
            ProcessExecutorSpecializationPolicy.Resolve(variables)
                .Concat(templateStep.ExecutorPreferredSpecializationTags)
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Select(tag => tag.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .ToArray());
    }

    private static IReadOnlyList<string> ResolveLaunchReadinessRequiredRuntimeToolNames(
        IReadOnlyDictionary<string, string> variables,
        string stepKey,
        ProcessCapabilityScope capabilityScope,
        IReadOnlyList<string>? templateRequiredRuntimeToolNames)
    {
        var launchContextToolNames = ResolveLaunchRequiredRuntimeToolNames(variables, stepKey)
            .Where(toolName => !string.IsNullOrWhiteSpace(toolName))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return launchContextToolNames
            .Concat(ProcessRequiredRuntimeToolNames.NormalizeDeclaredRuntimeToolNames(templateRequiredRuntimeToolNames))
            .Concat(ProcessRequiredRuntimeToolNames.FromUnconditionalCapabilityScope(capabilityScope, launchContextToolNames))
            .Where(toolName => !string.IsNullOrWhiteSpace(toolName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(toolName => toolName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<string> ResolveLaunchRequiredRuntimeToolNames(
        IReadOnlyDictionary<string, string> variables,
        string stepKey)
    {
        return ProcessRequiredRuntimeToolNames.FromProductCompletionRequiredToolReceipts(
            ProcessProductCompletionRuleParser.ResolveUnconditionalProductCompletionRequiredToolReceipts(
                variables,
                stepKey));
    }

    private static bool ValidateStepOperationContract(
        ProcessTemplateDefinitionStepDocument templateStep,
        string roleKey,
        List<ProcessLaunchReadinessFinding> findings,
        string stepKey)
    {
        var operations = NormalizeOperations(templateStep.AllowedOperations);
        var targetScope = NormalizeOptional(templateStep.OperationTargetScope);
        var valid = true;

        if (IsSubprocessStep(templateStep))
        {
            if (!operations.Contains(ProcessOperationContractNames.ExecuteExternalAction, StringComparer.OrdinalIgnoreCase))
            {
                AddStructuralContractFinding(
                    findings,
                    stepKey,
                    roleKey,
                    $"Subprocess step '{stepKey}' must allow {ProcessOperationContractNames.ExecuteExternalAction} so the child process can be launched.");
                valid = false;
            }

            if (!string.Equals(targetScope, ProcessOperationContractNames.ExternalActionControlled, StringComparison.OrdinalIgnoreCase))
            {
                AddStructuralContractFinding(
                    findings,
                    stepKey,
                    roleKey,
                    $"Subprocess step '{stepKey}' must use {ProcessOperationContractNames.ExternalActionControlled} target scope.");
                valid = false;
            }
        }

        return valid;
    }

    private static void AddStructuralContractFinding(
        List<ProcessLaunchReadinessFinding> findings,
        string stepKey,
        string roleKey,
        string message)
    {
        findings.Add(new ProcessLaunchReadinessFinding(
            ProcessLaunchReadinessSeverity.Error,
            "process.launch.step_operation_contract_invalid",
            message,
            stepKey,
            roleKey));
    }

    private static void AddReadinessFindings(
        List<ProcessLaunchReadinessFinding> findings,
        AgentProcessRoleReadinessResult readiness,
        string stepKey,
        string roleKey)
    {
        foreach (var finding in readiness.Findings.Where(finding => finding.Severity == AgentProcessReadinessFindingSeverity.Error))
        {
            findings.Add(new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Error,
                finding.Code,
                finding.Message,
                stepKey,
                roleKey));
        }
    }

    private static IReadOnlyList<string> NormalizeOperations(IEnumerable<string> operations)
    {
        return operations
            .Where(operation => !string.IsNullOrWhiteSpace(operation))
            .Select(operation => operation.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(operation => operation, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsSubprocessStep(ProcessTemplateDefinitionStepDocument step)
    {
        return string.Equals(step.StepKind, ProcessTemplateStepKinds.Subprocess, StringComparison.OrdinalIgnoreCase) ||
               !string.IsNullOrWhiteSpace(step.SubprocessProcessKey);
    }

    private static string NormalizeOptional(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
    }

    private sealed record ProcessRoleQuery(string BindingRoleKey, IReadOnlyList<string> MatchKeys);

    private sealed record AssessedCandidate(AgentDefinition Agent, AgentProcessRoleReadinessResult Readiness,
        IReadOnlyList<ProcessLaunchReadinessFinding> Findings, ProcessStaffingFolderAccess FolderAccess,
        IReadOnlySet<ProcessHostCapabilityId> HostCapabilities) {
        public bool IsReady => Readiness.HasRoleFit && Findings.Count == 0;

        public ProcessStaffingCandidate ToPublicCandidate() => new(Agent.Id,
            ProcessPublicReceiptTextPolicy.NormalizePublicMessage(Agent.Name, "Agent"), IsReady, Readiness.Score,
            ProcessPublicReceiptTextPolicy.NormalizePublicMessage(Readiness.MatchSummary, "No matching evidence."), Findings) {
            Tools = PublicNames(Agent.Capabilities.Where(capability => capability.Kind == CapabilityKind.Tool).Select(capability => capability.CapabilityKey)
                .Concat(AgentProcessReadinessEvaluator.ResolveWorkspaceToolNames(Agent))),
            Skills = PublicNames(Agent.Capabilities.Where(capability => capability.Kind == CapabilityKind.Skill).Select(capability => capability.CapabilityKey)),
            FolderAccess = FolderAccess
        };

        private static IReadOnlyList<string> PublicNames(IEnumerable<string> values) =>
            values.Select(value => ProcessPublicReceiptTextPolicy.NormalizePublicToken(value, "unknown"))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
