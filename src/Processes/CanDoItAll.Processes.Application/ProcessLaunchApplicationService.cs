using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Builder;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Core;
using CanDoItAll.Processes.Drivers.Abstractions;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Processes.Templates;
using CanDoItAll.SharedKernel;
using CanDoItAll.Infrastructure.Storage;

namespace CanDoItAll.Processes.Application;

public sealed partial class ProcessLaunchApplicationService(
    ProcessTemplatePackLoader templatePackLoader,
    IProcessProjectionClock clock,
    IProcessLaunchDriverCatalogProvider driverCatalogProvider,
    IProcessLaunchExecutorResolver executorResolver,
    IProcessInstancePlanStore planStore,
    IProcessRuntimeUnitOfWork unitOfWork,
    IProcessRuntimeStateStore stateStore,
    IProcessRuntimeStepAssignmentStore assignmentStore,
    IProcessLaunchArtifactInitializer artifactInitializer,
    IProcessStepBriefBuilder stepBriefBuilder,
    IProcessRuntimeDispatchQueue dispatchQueue,
    ProcessRuntimeProjectionCatchupService projectionCatchupService,
    ILaunchVariableTemplateResolver launchVariableTemplateResolver,
    IExternalTargetPathRegistry externalTargetPathRegistry,
    IProcessPreparedLaunchStore? preparedLaunchStore = null,
    IProcessLaunchAuthorityPolicy? launchAuthorityPolicy = null,
    ProcessExecutableDefinitionResolver? executableDefinitions = null,
    ProcessDecisionLaunchAdmissionCoordinator? decisionAdmissions = null,
    ProcessTeamHistory? teamHistory = null,
    ProcessLaunchStaffingReview? staffingReview = null,
    IPromptFirewall? firewall = null)
{
    private const string ProcessRunNodePrefix = "process-run:";
    private const string ProcessRunIdVariableName = "ProcessRunId";
    private const string ProcessRunNodeIdVariableName = "ProcessRunNodeId";
    private const string CurrentProcessRunIdVariableName = "CurrentProcessRunId";
    private const string CurrentProcessRunNodeIdVariableName = "CurrentProcessRunNodeId";
    private const string CurrentManagedArtifactRootVariableName = "CurrentManagedArtifactRoot";
    private const string ManagedArtifactRootVariableName = "ManagedArtifactRoot";
    private const string ProjectIdVariableName = ProcessRuntimeLaunchVariables.ProjectId;
    private const string OutputFolderVariableName = "OutputFolder";
    private const string OutputRootVariableName = "OutputRoot";
    private const string ProductRootVariableName = "ProductRoot";
    private const string ExternalTargetRootVariableName = "ExternalTargetRoot";
    private const string OutputRootAliasVariableName = "OutputRootAlias";
    private const string ProductRootAliasVariableName = "ProductRootAlias";
    private const string WorkspaceAliasVariableName = "WorkspaceAlias";
    private const string LegacyProcessRunIdVariableName = "processRunId";
    private const string LegacyManagedArtifactRootVariableName = "managedArtifactRoot";
    private const string ParentManagedArtifactRootVariableName = "ParentManagedArtifactRoot";
    private const string MultipleBranchGatesUnsupportedCode = "process.launch.multiple_branch_gates_unsupported";
    private const int MaximumLaunchLifecycleConcurrencyRetries = 3;
    private static readonly TimeSpan LaunchLifecycleConcurrencyRetryDelay = TimeSpan.FromMilliseconds(100);
    private readonly ProcessRetainedLaunchRecovery retainedLaunches = new(preparedLaunchStore, executableDefinitions);

    public async Task<ProcessLaunchResult> PreviewAsync(
        ProcessLaunchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateStaffingMode(request);
        ProcessDecisionLaunchAdmissionCoordinator.RequireRequest(request);
        if (UsesPreparedPreview(request)) {
            RequirePreparedStore();
            return await PreviewPreparedLaunchAsync(request, cancellationToken).ConfigureAwait(false);
        }

        var nowUtc = NormalizeUtc(clock.GetUtcNow());
        var preparation = await PrepareLaunchAsync(request, nowUtc, cancellationToken).ConfigureAwait(false);
        if (preparation.EarlyResult is not null)
        {
            return preparation.EarlyResult;
        }

        var plan = preparation.Plan ?? throw new InvalidOperationException("Prepared process launch did not include an instance plan.");
        var launchPlan = preparation.LaunchPlan ?? throw new InvalidOperationException("Prepared process launch did not include a launch plan view.");
        var stage = preparation.BlockingFindings.Count > 0
            ? ProcessLaunchStage.Blocked
            : ProcessLaunchStage.Planned;

        return new ProcessLaunchResult(
            plan.Definition.DefinitionId,
            plan.Header.PlanId,
            RunId: null,
            stage,
            Route: string.Empty,
            launchPlan,
            launchPlan.ReadinessFindings
                .Where(finding => finding.Severity != ProcessLaunchReadinessSeverity.Info)
                .Select(finding => finding.Message)
                .ToArray());
    }

    public async Task<ProcessLaunchResult> LaunchAsync(
        ProcessLaunchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateStaffingMode(request);
        request = request with { IncludeStaffingCandidates = false };
        ProcessDecisionLaunchAdmissionCoordinator.RequireRequest(request);
        if (preparedLaunchStore is not null) {
            return await LaunchPreparedAsync(request, cancellationToken).ConfigureAwait(false);
        }
        if (UsesPreparedPreview(request)) {
            RequirePreparedStore();
        }

        if (request.ProjectAdmission is { } admission && request.ProjectId != admission.ProjectId) {
            throw new InvalidOperationException("The prepared process project admission does not match the launch project.");
        }
        var nowUtc = NormalizeUtc(clock.GetUtcNow());
        var preparation = await PrepareLaunchAsync(request, nowUtc, cancellationToken).ConfigureAwait(false);
        if (preparation.EarlyResult is not null)
        {
            return preparation.EarlyResult;
        }

        var selected = preparation.Selected ?? throw new InvalidOperationException("Prepared process launch did not include a template selection.");
        var plan = preparation.Plan ?? throw new InvalidOperationException("Prepared process launch did not include an instance plan.");
        var assignments = preparation.Assignments;
        var launchPlan = preparation.LaunchPlan ?? throw new InvalidOperationException("Prepared process launch did not include a launch plan view.");

        var initialState = BuildInitialState(
            plan,
            selected.Definition,
            assignments,
            request.RootRunIdOverride,
            nowUtc) with { ProjectAdmission = request.ProjectAdmission };
        var createContext = CreateContext(request.RequestedBy, nowUtc);
        var createMutation = CreateAppliedMutation(
            initialState,
            createContext,
            ProcessRuntimeEventTypes.ProcessRunCreated,
            plan.PlanHash);
        var parentStepPrecondition = ProcessRuntimeLaunchVariables.TryReadParentStep(
            request.Variables,
            out var parentStep)
            ? parentStep
            : (ProcessRuntimeParentStepReference?)null;
        var createCommit = await unitOfWork.CommitAsync(
            new ProcessRuntimeCommitRequest(
                createContext.CommandId,
                initialState,
                createMutation,
                parentStepPrecondition,
                plan)
            {
                InitialAssignments = assignments
            },
            cancellationToken).ConfigureAwait(false);
        if (!createCommit.Succeeded)
        {
            return new ProcessLaunchResult(
                plan.Definition.DefinitionId,
                plan.Header.PlanId,
                RunId: null,
                ProcessLaunchStage.Failed,
                Route: string.Empty,
                launchPlan,
                createCommit.Diagnostics.Select(diagnostic => diagnostic.Message).ToArray());
        }

        return await ContinueInitialLaunchAsync(plan, launchPlan, request, initialState, cancellationToken).ConfigureAwait(false);
    }


    public async Task<ProcessLaunchResult?> FindExistingLaunchAsync(
        ProcessExistingLaunchLookupRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.DefinitionKey))
        {
            throw new ArgumentException("A process definition key is required for existing launch lookup.", nameof(request));
        }

        if (request.RequiredLaunchVariables.Count == 0)
        {
            throw new ArgumentException("At least one launch variable is required for existing launch lookup.", nameof(request));
        }

        var matchingAssignments = await assignmentStore
            .FindByLaunchVariablesAsync(ProcessRetainedLaunchRecovery.LookupVariables(request), cancellationToken)
            .ConfigureAwait(false);

        foreach (var runGroup in matchingAssignments
            .GroupBy(assignment => assignment.RunId)
            .OrderByDescending(group => group.Max(assignment => assignment.CreatedAtUtc)))
        {
            var state = await stateStore.LoadAsync(runGroup.Key, cancellationToken).ConfigureAwait(false);
            if (state is null)
            {
                throw new InvalidOperationException($"Existing launch lookup found assignments for missing process run '{runGroup.Key}'.");
            }

            var plan = await planStore.LoadAsync(state.PlanId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Existing launch lookup found process run '{state.RunId}' with missing plan '{state.PlanId}'.");
            if (!string.Equals(ProcessRetainedLaunchRecovery.DefinitionKey(plan), request.DefinitionKey.Trim(), StringComparison.OrdinalIgnoreCase)) {
                continue;
            }
            var retained = await retainedLaunches.ReadAsync(request.ProjectId, state, plan, cancellationToken);
            if (retained is null) {
                continue;
            }

            var assignments = await assignmentStore.LoadByRunAsync(state.RunId, cancellationToken).ConfigureAwait(false);
            if (!ProcessRetainedLaunchRecovery.MatchesProfile(request.LiveRunProfileKey, retained, state.RunId, assignments) ||
                    (request.StoppedOnly ? state.Status is not (ProcessRuntimeStatus.Failed or ProcessRuntimeStatus.Blocked)
                        : state.Status is ProcessRuntimeStatus.Failed or ProcessRuntimeStatus.Cancelled or ProcessRuntimeStatus.Blocked)) {
                continue;
            }
            ProcessLaunchReadinessFinding[] findings = [new(
                    ProcessLaunchReadinessSeverity.Info,
                    "process.launch.existing_reused",
                    $"Reused existing process run '{state.RunId.Value:D}' for matching launch variables.")];
            var launchPlan = retained.Review is { } review ? review with { ReadinessFindings = [.. review.ReadinessFindings, .. findings] }
                : plan.ExecutableDefinitions is { } captured ? CreateLaunchPlanView(
                    new("captured", ProcessExecutableDefinitionResolver.Decode(captured, captured.DefinitionKey).Definition, null, captured), plan, assignments, findings)
                : ProcessRetainedLaunchRecovery.LegacyReview(plan, assignments, findings);

            return new ProcessLaunchResult(
                plan.Definition.DefinitionId,
                plan.Header.PlanId,
                state.RunId,
                MapLaunchStage(state.Status),
                BuildRunRoute(state.RunId, request.ProjectId),
                launchPlan,
                [$"Reused existing process run '{state.RunId.Value:D}' for matching launch variables."]);
        }

        return null;
    }

    public async Task<ProcessAuthoringAddress?> ReadExistingLaunchOriginAsync(Guid? projectId, ProcessRuntimeStateSnapshot state, ProcessInstancePlan plan,
        CancellationToken cancellationToken = default)
        => (await retainedLaunches.ReadAsync(projectId, state, plan, cancellationToken))?.Origin;

    private async ValueTask InspectLaunchAsync(ProcessLaunchRequest request, ProcessDefinitionId definitionId, CancellationToken token) {
        if (firewall is null || request.Variables.Count == 0 || !await firewall.AppliesAsync(PromptChannel.Process, token)) {
            return;
        }
        var inspection = await firewall.InspectAsync(new(PromptChannel.Process, JsonSerializer.Serialize(request.Variables),
            ProjectId: request.ProjectId, ProcessId: definitionId.Value), token);
        if (!inspection.Allowed) {
            throw new InvalidOperationException($"{inspection.Code}: {inspection.Message}");
        }
    }

    private async Task<ProcessLaunchPreparation> PrepareLaunchAsync(
        ProcessLaunchRequest request,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken,
        ProcessRunId? prospectiveRunId = null,
        ProcessTemplateSelection? selection = null)
    {
        request = request with
        {
            RequestedBy = ProcessActorIdentityPolicy.Normalize(request.RequestedBy, "process-launch")
        };
        var selected = selection ?? await ResolveExecutableSelectionAsync(request, cancellationToken).ConfigureAwait(false);
        if (selection is null) {
            await InspectLaunchAsync(request, ProcessTemplateKernelBuilder.CreateDefinitionId(selected.Definition.Key), cancellationToken);
        }
        foreach (var step in selected.Definition.Steps) {
            step.RequireCompatibleModelDecision();
        }
        var driverCatalog = await driverCatalogProvider.LoadAsync(cancellationToken).ConfigureAwait(false);
        var kernelBuild = ProcessTemplateKernelBuilder.Build(
            selected.Definition,
            selected.ContentVersion,
            driverCatalog.StepExecutionStrategyId,
            selected.Closure is null ? null : ProcessExecutableDefinitionResolver.ExecutableIdentity(selected.Closure));
        var compileRequest = ProcessDefinitionCompilation.CreateRequest(
            kernelBuild,
            selected.Definition,
            selected.ContentVersion,
            driverCatalog);
        var compileResult = new ProcessInstancePlanCompiler().Compile(compileRequest);
        if (!compileResult.Succeeded || compileResult.Plan is null)
        {
            var findings = compileResult.Diagnostics
                .Select(diagnostic => new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    diagnostic.Code,
                    diagnostic.Message))
                .ToArray();
            var blockedPlanId = ProcessInstancePlanId.New();
            return new ProcessLaunchPreparation(
                new ProcessLaunchResult(
                    kernelBuild.Definition.DefinitionId,
                    blockedPlanId,
                    RunId: null,
                    ProcessLaunchStage.Blocked,
                    Route: string.Empty,
                    new ProcessLaunchPlanView(
                        blockedPlanId,
                        kernelBuild.Definition.DefinitionId,
                        kernelBuild.Definition.VersionId,
                        selected.Definition.Key,
                        selected.Definition.DisplayName,
                        selected.Definition.Summary,
                        selected.LiveRunProfile?.Key,
                        PlanHash: string.Empty,
                        Steps: [],
                        findings),
                    findings.Select(finding => finding.Message).ToArray()),
                Selected: null,
                Plan: null,
                Assignments: [],
                LaunchPlan: null,
                BlockingFindings: findings);
        }

        var plan = compileResult.Plan with { ExecutableDefinitions = selected.Closure };
        var executorOverrides = request.ExecutorOverrides;
        if (request.PreviousTeamRunId is { } previousRun) {
            var history = teamHistory ?? throw new InvalidOperationException("Process team history is unavailable.");
            var previousTeam = await history.ReadAsync(previousRun, plan.Definition.DefinitionId, request.ProjectId, request.ProjectAdmission, cancellationToken);
            var explicitSteps = executorOverrides.Select(item => item.StepKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
            executorOverrides = [.. previousTeam.Where(item => !explicitSteps.Contains(item.StepKey)), .. executorOverrides];
        }
        var runId = prospectiveRunId ?? ProcessRunId.New();
        var managedArtifactRoot = BuildManagedProcessArtifactRoot(runId);
        var scopedVariables = EnrichDefinitionLaunchVariables(EnrichLaunchScopeVariables(NormalizeLaunchVariables(request.Variables), request), selected.Definition);
        var effectiveLaunchVariables = EnrichRunLaunchVariables(scopedVariables, runId, managedArtifactRoot);
        var resolvedVariablesByStep = selected.Definition.Steps.ToDictionary(
            step => step.Key,
            step => launchVariableTemplateResolver.Resolve(EnrichStepLaunchVariables(effectiveLaunchVariables, step)),
            StringComparer.OrdinalIgnoreCase);
        var executorResolution = await executorResolver.ResolveAsync(
            new ProcessLaunchExecutorResolutionRequest(
                selected.Definition,
                plan,
                selected.LiveRunProfile,
                effectiveLaunchVariables)
            {
                ExecutorOverrides = executorOverrides,
                IncludeStaffingCandidates = request.IncludeStaffingCandidates,
                ProspectiveRunId = runId,
                Account = request.Authority?.Account,
                AgentCeiling = (request.Authority?.Principal as ProcessLaunchPrincipal.AgentExecution)?.Ceiling,
                StepVariablesByKey = resolvedVariablesByStep.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value.Variables,
                    StringComparer.OrdinalIgnoreCase)
            },
            cancellationToken).ConfigureAwait(false);
        var assignmentBuild = BuildAssignments(
            request,
            selected,
            kernelBuild,
            plan,
            executorResolution,
            nowUtc, runId, managedArtifactRoot, resolvedVariablesByStep);
        var assignments = assignmentBuild.Assignments;
        var teamFindings = request.PreviousTeamRunId is null ? [] : ProcessTeamHistory.CheckBindings(executorOverrides, executorResolution.Bindings);
        var readinessFindings = executorResolution.Findings.Concat(teamFindings)
            .Concat(assignmentBuild.Findings)
            .ToArray();
        var blockingFindings = readinessFindings
            .Where(finding => finding.Severity == ProcessLaunchReadinessSeverity.Error)
            .ToArray();
        var assignmentBlockingFindings = assignmentBuild.Findings
            .Where(finding => finding.Severity == ProcessLaunchReadinessSeverity.Error)
            .ToArray();
        var mandatoryBlockingFindings = blockingFindings
            .Where(finding => finding.MustBlockLaunch)
            .ToArray();
        if (assignmentBlockingFindings.Length > 0 ||
            mandatoryBlockingFindings.Length > 0 ||
            ((request.RunReadiness || request.PreviousTeamRunId is not null) && blockingFindings.Length > 0))
        {
            var blockedLaunchPlan = CreateLaunchPlanView(
                selected,
                plan,
                assignments,
                readinessFindings,
                executorResolution.StaffingCandidatesByStep);
            return new ProcessLaunchPreparation(
                new ProcessLaunchResult(
                    plan.Definition.DefinitionId,
                    plan.Header.PlanId,
                    RunId: null,
                    ProcessLaunchStage.Blocked,
                    Route: string.Empty,
                    blockedLaunchPlan,
                    blockingFindings.Select(finding => finding.Message).ToArray()),
                Selected: null,
                Plan: null,
                Assignments: [],
                LaunchPlan: null,
                BlockingFindings: blockingFindings);
        }

        plan = BindRuntimeToolRequirements(
            plan,
            executorResolution.EffectiveRuntimeToolNamesByStep,
            executorResolution.EffectiveHostCapabilitiesByStep,
            executorResolution.HostCapabilities);
        var launchPlan = CreateLaunchPlanView(
            selected,
            plan,
            assignments,
            readinessFindings,
            executorResolution.StaffingCandidatesByStep);

        return new ProcessLaunchPreparation(
            EarlyResult: null,
            Selected: selected,
            Plan: plan,
            Assignments: assignments,
            LaunchPlan: launchPlan,
            BlockingFindings: blockingFindings);
    }

    private ProcessTemplateSelection ResolveDefinition(ProcessLaunchRequest request)
    {
        var pack = templatePackLoader.Load();
        var liveProfiles = templatePackLoader.LoadLiveRunProfiles();
        var definitionKey = request.DefinitionKey;
        if (string.IsNullOrWhiteSpace(definitionKey) && request.ProcessDefinitionId is { } definitionId)
        {
            definitionKey = pack.Definitions
                .FirstOrDefault(definition => ProcessTemplateKernelBuilder.CreateDefinitionId(definition.Key) == definitionId)
                ?.Key;
            if (definitionKey is null) {
                throw new InvalidOperationException("The explicitly requested process definition is unavailable.");
            }
        }

        var liveProfile = ResolveLiveRunProfile(request, liveProfiles, definitionKey);
        if (string.IsNullOrWhiteSpace(definitionKey))
        {
            definitionKey = liveProfile?.ProcessTemplateKey;
        }

        if (string.IsNullOrWhiteSpace(definitionKey))
        {
            definitionKey = pack.Definitions.FirstOrDefault()?.Key;
        }

        if (string.IsNullOrWhiteSpace(definitionKey))
        {
            throw new InvalidOperationException("No process template definitions are available for launch.");
        }

        var definition = templatePackLoader.LoadDefinition(definitionKey);
        if (request.ProcessDefinitionId is { } expected && ProcessTemplateKernelBuilder.CreateDefinitionId(definition.Key) != expected) {
            throw new InvalidOperationException("The requested definition key and identity disagree.");
        }
        return new ProcessTemplateSelection(pack.Manifest.Version, definition, liveProfile, null);
    }

    public async Task<ProcessExecutableDefinitionClosure?> ResolveForPreparationAsync(string? key, ProcessDefinitionId? id, Guid? projectId,
        ProcessProjectAdmission? admission = null, CancellationToken cancellationToken = default, string? liveRunProfileKey = null) {
        if (executableDefinitions is null) {
            return null;
        }
        var scope = projectId is { } project ? ProcessWorkspaceShellScope.ForProject(project) : ProcessWorkspaceShellScope.Global;
        if (string.IsNullOrWhiteSpace(key)) {
            key = id is { } definitionId
                ? await executableDefinitions.ResolveKeyAsync(scope, definitionId, cancellationToken)
                : ResolveDefinition(new(null, null, liveRunProfileKey, projectId, null, "process-launch", new Dictionary<string, string>(), false, false)).Definition.Key;
        }
        key = await executableDefinitions.CanonicalizeKeyAsync(scope, key, cancellationToken);
        if (id is { } expected && ProcessTemplateKernelBuilder.CreateDefinitionId(key) != expected) {
            throw new InvalidOperationException("The requested definition key and identity disagree.");
        }
        if (!string.IsNullOrWhiteSpace(liveRunProfileKey)) {
            ResolveLiveRunProfile(new(key, id, liveRunProfileKey, projectId, null, "process-launch", new Dictionary<string, string>(), false, false),
                templatePackLoader.LoadLiveRunProfiles(), key);
        }
        return await executableDefinitions.ResolveAsync(scope, key, admission, cancellationToken);
    }

    public async Task<ProcessExecutableDefinitionClosure?> ResolveChildForPreparationAsync(ProcessRuntimeStepAssignment parent, string key,
        CancellationToken cancellationToken = default) {
        var plan = await planStore.LoadAsync(parent.PlanId, cancellationToken)
            ?? throw new InvalidOperationException("The parent process has no immutable execution plan.");
        if (plan.ExecutableDefinitions is not { } captured) {
            return null;
        }
        var document = ProcessExecutableDefinitionResolver.Decode(captured, captured.DefinitionKey).Definition;
        var step = document.Steps.Single(item => item.Key == parent.StepKey);
        var childKey = step.SubprocessContract?.DefinitionKey ?? step.SubprocessProcessKey;
        if (!string.Equals(childKey, key.Trim(), StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException("The child definition differs from the parent's captured executable contract.");
        }
        return ProcessExecutableDefinitionResolver.SelectCaptured(captured, childKey);
    }

    private async Task<ProcessTemplateSelection> ResolveExecutableSelectionAsync(ProcessLaunchRequest request, CancellationToken cancellationToken) {
        if (executableDefinitions is null) {
            return ResolveDefinition(request);
        }
        var key = request.DefinitionKey;
        var closure = request.ResolvedDefinitions ?? await ResolveForPreparationAsync(key, request.ProcessDefinitionId, request.ProjectId,
            request.ProjectAdmission, cancellationToken, request.LiveRunProfileKey) ?? throw new InvalidOperationException("Executable definition resolution is unavailable.");
        if (closure.ProjectId != (request.ProjectId ?? Guid.Empty) || !string.IsNullOrWhiteSpace(key) && !string.Equals(closure.DefinitionKey, key.Trim(), StringComparison.OrdinalIgnoreCase) ||
                request.ProcessDefinitionId is { } id && ProcessTemplateKernelBuilder.CreateDefinitionId(closure.DefinitionKey) != id ||
                request.ProjectAdmission is { } admission && (closure.ProjectLifetimeId != admission.LifetimeId || closure.DatabaseProfileId != admission.DatabaseProfileId)) {
            throw new InvalidOperationException("The captured executable content does not match the launch request.");
        }
        await executableDefinitions.RequireCurrentAsync(closure, cancellationToken);
        var identity = ProcessExecutableDefinitionResolver.ExecutableIdentity(closure);
        var profile = identity is null || !string.IsNullOrWhiteSpace(request.LiveRunProfileKey)
            ? ResolveLiveRunProfile(request, templatePackLoader.LoadLiveRunProfiles(), closure.DefinitionKey) : null;
        return new(identity ?? templatePackLoader.Load().Manifest.Version,
            ProcessExecutableDefinitionResolver.Decode(closure, closure.DefinitionKey).Definition, profile, closure);
    }

    private static ProcessTemplateLiveRunProfileDocument? ResolveLiveRunProfile(
        ProcessLaunchRequest request,
        IReadOnlyList<ProcessTemplateLiveRunProfileDocument> liveProfiles,
        string? definitionKey)
    {
        if (!string.IsNullOrWhiteSpace(request.LiveRunProfileKey))
        {
            var profile = liveProfiles.FirstOrDefault(profile =>
                string.Equals(profile.Key, request.LiveRunProfileKey.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Live-run profile '{request.LiveRunProfileKey}' is not available.");

            if (!string.IsNullOrWhiteSpace(definitionKey) &&
                !string.Equals(profile.ProcessTemplateKey, definitionKey.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Live-run profile '{profile.Key}' targets process template '{profile.ProcessTemplateKey}', not '{definitionKey.Trim()}'.");
            }

            return profile;
        }

        if (!string.IsNullOrWhiteSpace(definitionKey))
        {
            return liveProfiles.FirstOrDefault(profile =>
                string.Equals(profile.ProcessTemplateKey, definitionKey.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        return liveProfiles.FirstOrDefault();
    }

    private ProcessLaunchAssignmentBuildResult BuildAssignments(
        ProcessLaunchRequest request,
        ProcessTemplateSelection selection,
        ProcessTemplateKernelBuildResult kernelBuild,
        ProcessInstancePlan plan,
        ProcessLaunchExecutorResolution executorResolution,
        DateTimeOffset nowUtc, ProcessRunId runId, string managedArtifactRoot,
        IReadOnlyDictionary<string, LaunchVariableTemplateResolutionResult> resolvedVariablesByStep)
    {
        var executorByStepKey = executorResolution.Bindings.ToDictionary(
            binding => binding.StepKey,
            StringComparer.OrdinalIgnoreCase);
        var stepsByKey = selection.Definition.Steps.ToDictionary(step => step.Key, StringComparer.OrdinalIgnoreCase);
        var roleByKey = selection.Definition.RoleUsages.ToDictionary(role => role.Key, StringComparer.OrdinalIgnoreCase);
        var assignments = new List<ProcessRuntimeStepAssignment>();
        var findings = new List<ProcessLaunchReadinessFinding>();

        foreach (var planStep in plan.Steps.Where(step => step.IsExecutable))
        {
            if (!stepsByKey.TryGetValue(planStep.StepKey, out var templateStep))
            {
                continue;
            }

            executorByStepKey.TryGetValue(planStep.StepKey, out var binding);

            var requiredSlots = ResolveRequiredSlots(templateStep, kernelBuild);
            var producedSlots = ResolveProducedSlots(templateStep, kernelBuild);
            var roleKey = binding?.RoleKey ?? ResolvePrimaryRoleKey(templateStep);
            roleByKey.TryGetValue(roleKey, out var role);
            var resolution = resolvedVariablesByStep[templateStep.Key];
            var stepLaunchVariables = resolution.Variables;
            var assignmentVariables = stepLaunchVariables;
            if (templateStep.ModelDecision is { } decision) {
                if (binding?.WorkflowBinding is not null || !string.Equals(binding?.ExecutorKind, ProcessLaunchExecutorKinds.Agent, StringComparison.OrdinalIgnoreCase) ||
                    !request.Variables.TryGetValue(ProcessModelDecision.InputVariable, out var input) || string.IsNullOrWhiteSpace(input) ||
                    !stepLaunchVariables.TryGetValue(ProcessModelDecision.InputVariable, out var resolved) || resolved != input) {
                    findings.Add(new(ProcessLaunchReadinessSeverity.Error, "process.launch.model_decision_unavailable",
                        "A model decision needs an agent role and an explicit, unchanged DecisionInput launch variable.", planStep.StepKey, roleKey));
                }
                assignmentVariables = new Dictionary<string, string>(stepLaunchVariables, StringComparer.Ordinal) {
                    [ProcessRuntimeLaunchVariables.ProcessStepModelDecisionJson] = JsonSerializer.Serialize(decision)
                };
            }
            findings.AddRange(CreateLaunchVariableReadinessFindings(planStep.StepKey, roleKey, resolution.Diagnostics));
            var branchGateResolution = ProcessRuntimeBranchGateResolver.Resolve(templateStep);
            if (!branchGateResolution.IsSupported)
            {
                findings.Add(new ProcessLaunchReadinessFinding(
                    ProcessLaunchReadinessSeverity.Error,
                    MultipleBranchGatesUnsupportedCode,
                    branchGateResolution.Error!,
                    planStep.StepKey,
                    roleKey));
            }

            assignments.Add(new ProcessRuntimeStepAssignment(
                runId,
                plan.Header.PlanId,
                planStep.StepInstanceId,
                planStep.StepKey,
                roleKey,
                role?.RoleResourceKey ?? string.Empty,
                role?.DisplayName ?? roleKey,
                binding?.ExecutorKind ?? string.Empty,
                binding?.ExecutorId ?? string.Empty,
                binding?.ExecutorDisplayName ?? string.Empty,
                stepBriefBuilder.Build(new ProcessStepBriefBuildRequest(
                    request,
                    selection.Definition,
                    templateStep,
                    binding,
                    requiredSlots,
                    producedSlots,
                    kernelBuild.ArtifactSlotByStepExpectation,
                    runId,
                    managedArtifactRoot,
                    stepLaunchVariables)),
                binding?.ReadinessHash ?? ComputeHash($"missing:{planStep.StepKey}"),
                binding?.AssignmentReason ?? "No executor binding was resolved.",
                producedSlots,
                requiredSlots,
                NormalizeAllowedOperations(templateStep.AllowedOperations),
                NormalizeOperationTargetScope(templateStep.OperationTargetScope),
                assignmentVariables,
                branchGateResolution.BranchGate,
                nowUtc)
            {
                WorkflowBinding = binding?.WorkflowBinding,
                CapabilityScope = ProcessCapabilityScope.Normalize(templateStep.CapabilityScope)
            });
        }

        if (assignments.Count == 0)
        {
            return new ProcessLaunchAssignmentBuildResult(assignments, findings);
        }

        return new ProcessLaunchAssignmentBuildResult(assignments, findings);
    }

    private static IReadOnlyList<ProcessLaunchReadinessFinding> CreateLaunchVariableReadinessFindings(
        string stepKey,
        string roleKey,
        IReadOnlyList<LaunchVariableTemplateDiagnostic> diagnostics)
    {
        return diagnostics
            .Where(diagnostic => diagnostic.IsBlocking)
            .Select(diagnostic => new ProcessLaunchReadinessFinding(
                ProcessLaunchReadinessSeverity.Error,
                MapLaunchVariableDiagnosticCode(diagnostic.Kind),
                diagnostic.Message,
                stepKey,
                roleKey))
            .ToArray();
    }

    private static string MapLaunchVariableDiagnosticCode(LaunchVariableTemplateDiagnosticKind kind)
    {
        return kind switch
        {
            LaunchVariableTemplateDiagnosticKind.Cycle => "process.launch.variable_placeholder_cycle",
            LaunchVariableTemplateDiagnosticKind.MaximumPassesExceeded => "process.launch.variable_placeholder_max_passes",
            _ => "process.launch.variable_placeholder_unresolved"
        };
    }

    private static ProcessRuntimeStateSnapshot BuildInitialState(
        ProcessInstancePlan plan,
        ProcessTemplateDefinitionDocument definition,
        IReadOnlyList<ProcessRuntimeStepAssignment> assignments,
        ProcessRunId? rootRunIdOverride,
        DateTimeOffset nowUtc)
    {
        var assignmentByStep = assignments.ToDictionary(assignment => assignment.StepInstanceId);
        var stepKeyToInstanceId = plan.Steps.ToDictionary(step => step.StepKey, step => step.StepInstanceId, StringComparer.OrdinalIgnoreCase);
        var templateStepByKey = definition.Steps.ToDictionary(step => step.Key, StringComparer.OrdinalIgnoreCase);
        var runtimeSteps = new List<ProcessRuntimeStepState>(plan.Steps.Count);
        var runId = assignments.FirstOrDefault()?.RunId ?? ProcessRunId.New();

        foreach (var planStep in plan.Steps)
        {
            templateStepByKey.TryGetValue(planStep.StepKey, out var templateStep);
            assignmentByStep.TryGetValue(planStep.StepInstanceId, out var assignment);
            var dependencies = templateStep is null
                ? new HashSet<ProcessStepInstanceId>()
                : ResolveDependencyStepIds(templateStep, stepKeyToInstanceId);
            var status = assignment?.BranchGate is null
                ? ProcessRuntimeStepStatus.Pending
                : ProcessRuntimeStepStatus.Blocked;

            runtimeSteps.Add(new ProcessRuntimeStepState(
                planStep.StepInstanceId,
                planStep.StepDefinitionId,
                status,
                planStep.IsExecutable,
                AttemptNumber: 0,
                dependencies,
                assignment?.RequiredArtifactSlotIds.ToHashSet() ?? [],
                ActiveClaimToken: null,
                CompletedResultKey: null)
            {
                ProducedArtifactSlots = assignment?.ProducedArtifactSlotIds.ToHashSet() ?? [],
                RequiredRuntimeToolNames = planStep.RequiredRuntimeToolNames,
                RequiredHostCapabilities = planStep.RequiredHostCapabilities,
                ArtifactDescriptors = templateStep is null
                    ? []
                    : BuildRuntimeArtifactDescriptors(definition, templateStep, plan.ArtifactPlan.Slots, runId),
                SubprocessArtifactMappings = templateStep is null
                    ? []
                    : BuildSubprocessArtifactMappings(templateStep, plan.ArtifactPlan.Slots)
            });
        }

        return new ProcessRuntimeStateSnapshot(
            rootRunIdOverride ?? runId,
            runId,
            plan.Header.PlanId,
            plan.PlanHash,
            ProcessRuntimeStatus.Created,
            runtimeSteps,
            Claims: [],
            AppliedResults: [],
            plan.ArtifactPlan.InitialLedgerEntries.Select(entry => entry.SlotId).ToHashSet(),
            nowUtc)
        {
            ConnectedInputArtifacts = ProcessRuntimeArtifactContracts.BuildInitialInputArtifacts(
                assignments,
                plan.ArtifactPlan.InitialLedgerEntries)
        };
    }

    private static ProcessLaunchPlanView CreateLaunchPlanView(
        ProcessTemplateSelection selection,
        ProcessInstancePlan plan,
        IReadOnlyList<ProcessRuntimeStepAssignment> assignments,
        IReadOnlyList<ProcessLaunchReadinessFinding> findings,
        IReadOnlyDictionary<string, IReadOnlyList<ProcessStaffingCandidate>>? candidates = null)
    {
        var assignmentByStepKey = assignments.ToDictionary(assignment => assignment.StepKey, StringComparer.OrdinalIgnoreCase);
        var templateStepByKey = selection.Definition.Steps.ToDictionary(step => step.Key, StringComparer.OrdinalIgnoreCase);
        var roleByKey = selection.Definition.RoleUsages.ToDictionary(role => role.Key, StringComparer.OrdinalIgnoreCase);
        var stepViews = plan.Steps
            .Select(step =>
            {
                assignmentByStepKey.TryGetValue(step.StepKey, out var assignment);
                templateStepByKey.TryGetValue(step.StepKey, out var templateStep);
                ProcessTemplateDefinitionRoleUsageDocument? role = null;
                if (!string.IsNullOrWhiteSpace(assignment?.RoleKey))
                {
                    roleByKey.TryGetValue(assignment.RoleKey, out role);
                }

                var blockingFinding = findings.FirstOrDefault(finding =>
                    finding.Severity == ProcessLaunchReadinessSeverity.Error &&
                    string.Equals(finding.StepKey, step.StepKey, StringComparison.OrdinalIgnoreCase));
                return new ProcessLaunchStepView(
                    step.StepInstanceId,
                    step.StepKey,
                    templateStep?.Title ?? step.StepKey,
                    assignment?.RoleKey ?? string.Empty,
                    assignment?.ExecutorKind ?? string.Empty,
                    assignment?.ExecutorId ?? string.Empty,
                    assignment?.ExecutorDisplayName ?? string.Empty,
                    blockingFinding is not null,
                    blockingFinding?.Message,
                    assignment?.BranchGate)
                {
                    WorkflowBinding = assignment?.WorkflowBinding,
                    AllowedOperations = templateStep is null ? [] : NormalizeAllowedOperations(templateStep.AllowedOperations),
                    OperationTargetScope = templateStep is null ? string.Empty : NormalizeOperationTargetScope(templateStep.OperationTargetScope),
                    RoleResourceKey = FirstNonEmpty(assignment?.RoleResourceKey, role?.RoleResourceKey),
                    RoleDisplayName = FirstNonEmpty(assignment?.RoleDisplayName, role?.DisplayName, assignment?.RoleKey),
                    CapabilityScope = ProcessCapabilityScope.Normalize(templateStep?.CapabilityScope),
                    RequiredRuntimeToolNames = step.RequiredRuntimeToolNames,
                    StaffingCandidates = candidates?.GetValueOrDefault(step.StepKey) ?? []
                };
            })
            .ToArray();

        return new ProcessLaunchPlanView(
            plan.Header.PlanId,
            plan.Definition.DefinitionId,
            plan.Definition.VersionId,
            selection.Definition.Key,
            selection.Definition.DisplayName,
            selection.Definition.Summary,
            selection.LiveRunProfile?.Key,
            plan.PlanHash,
            stepViews,
            findings);
    }

    private static ProcessInstancePlan BindRuntimeToolRequirements(
        ProcessInstancePlan plan,
        IReadOnlyDictionary<string, IReadOnlyList<string>> effectiveRuntimeToolNamesByStep,
        IReadOnlyDictionary<string, IReadOnlySet<ProcessHostCapabilityId>> effectiveHostCapabilitiesByStep,
        ProcessHostCapabilitySnapshot? launchHostCapabilities)
    {
        var steps = plan.Steps
            .Select(step =>
            {
                var requiredHostCapabilities = effectiveHostCapabilitiesByStep.TryGetValue(step.StepKey, out var effectiveCapabilities)
                    ? step.RequiredHostCapabilities.Concat(effectiveCapabilities).ToHashSet()
                    : step.RequiredHostCapabilities;
                if (requiredHostCapabilities.Count > ProcessHostCapabilitySnapshot.MaximumCapabilities)
                {
                    throw new InvalidOperationException(
                        $"Step '{step.StepKey}' exceeds the bounded process host capability contract after launch resolution.");
                }

                return step with
                {
                    RequiredRuntimeToolNames = effectiveRuntimeToolNamesByStep.TryGetValue(
                        step.StepKey,
                        out var runtimeToolNames)
                        ? runtimeToolNames
                        : step.RequiredRuntimeToolNames,
                    RequiredHostCapabilities = requiredHostCapabilities
                };
            })
            .ToArray();
        var requiredHostCapabilityIds = steps
            .SelectMany(step => step.RequiredHostCapabilities)
            .Distinct()
            .OrderBy(capability => capability.Value, StringComparer.Ordinal)
            .ToArray();
        var hostCapabilities = launchHostCapabilities ?? new ProcessHostCapabilitySnapshot(
            plan.DriverStack.HostProfileId,
            plan.DriverStack.HostCapabilities);
        if (!hostCapabilities.IsStructurallyValid())
        {
            throw new InvalidOperationException(
                "The launch host capability snapshot is not structurally valid.");
        }

        var requiredHostCapabilityFacts = requiredHostCapabilityIds
            .Select(capabilityId => hostCapabilities.Capabilities.SingleOrDefault(capability => capability.Id == capabilityId))
            .ToArray();
        if (requiredHostCapabilityFacts.Any(capability =>
                capability is null ||
                capability.Availability != ProcessHostCapabilityAvailability.Available))
        {
            throw new InvalidOperationException(
                "The launch host capability snapshot does not contain every effective available process host capability.");
        }

        var sealedHostCapabilityFacts = requiredHostCapabilityFacts
            .Select(capability => capability!)
            .ToArray();

        var unsealedPlan = plan with
        {
            Steps = steps,
            DriverStack = plan.DriverStack with
            {
                HostProfileId = hostCapabilities.ProfileId,
                HostCapabilities = sealedHostCapabilityFacts
            },
            PlanHash = string.Empty
        };
        return unsealedPlan with
        {
            PlanHash = ProcessPlanHasher.Compute(unsealedPlan)
        };
    }

    private static IReadOnlyList<ArtifactSlotId> ResolveRequiredSlots(
        ProcessTemplateDefinitionStepDocument step,
        ProcessTemplateKernelBuildResult kernelBuild)
    {
        var slots = new List<ArtifactSlotId>();
        foreach (var input in step.ArtifactInputs)
        {
            if (kernelBuild.ArtifactSlotByStepExpectation.TryGetValue((input.SourceStepKey, input.ArtifactExpectationKey), out var slotId))
            {
                slots.Add(slotId);
            }
        }

        return slots;
    }

    private static IReadOnlyList<ArtifactSlotId> ResolveProducedSlots(
        ProcessTemplateDefinitionStepDocument step,
        ProcessTemplateKernelBuildResult kernelBuild)
    {
        var slots = new List<ArtifactSlotId>();
        foreach (var expectation in step.ArtifactExpectations)
        {
            if (kernelBuild.ArtifactSlotByStepExpectation.TryGetValue((step.Key, expectation.Key), out var slotId))
            {
                slots.Add(slotId);
            }
        }

        return slots;
    }

    private static HashSet<ProcessStepInstanceId> ResolveDependencyStepIds(
        ProcessTemplateDefinitionStepDocument templateStep,
        IReadOnlyDictionary<string, ProcessStepInstanceId> stepKeyToInstanceId)
    {
        var dependencies = new HashSet<ProcessStepInstanceId>();
        foreach (var dependency in ProcessTemplateKernelBuilder.EnumerateDependencies(templateStep)
                     .Where(dependency => string.IsNullOrWhiteSpace(dependency.BranchOutcomeKey)))
        {
            if (stepKeyToInstanceId.TryGetValue(dependency.StepKey, out var stepInstanceId))
            {
                dependencies.Add(stepInstanceId);
            }
        }

        return dependencies;
    }

    private static IReadOnlyList<ProcessArtifactSlotDescriptor> BuildRuntimeArtifactDescriptors(
        ProcessTemplateDefinitionDocument definition,
        ProcessTemplateDefinitionStepDocument step,
        IReadOnlyList<ArtifactSlotPlan> artifactSlots,
        ProcessRunId runId)
    {
        var descriptors = new Dictionary<ArtifactSlotId, ProcessArtifactSlotDescriptor>();
        var stepByKey = definition.Steps.ToDictionary(item => item.Key, StringComparer.OrdinalIgnoreCase);
        var slotByKey = artifactSlots.ToDictionary(slot => slot.SlotKey, StringComparer.OrdinalIgnoreCase);
        var managedArtifactRoot = BuildManagedProcessArtifactRoot(runId);

        foreach (var input in step.ArtifactInputs)
        {
            if (string.IsNullOrWhiteSpace(input.SourceStepKey) ||
                string.IsNullOrWhiteSpace(input.ArtifactExpectationKey) ||
                !stepByKey.TryGetValue(input.SourceStepKey, out var sourceStep) ||
                !slotByKey.TryGetValue(BuildArtifactSlotKey(input.SourceStepKey, input.ArtifactExpectationKey), out var slot))
            {
                continue;
            }

            var expectation = sourceStep.ArtifactExpectations.FirstOrDefault(candidate =>
                string.Equals(candidate.Key, input.ArtifactExpectationKey, StringComparison.OrdinalIgnoreCase));
            descriptors[slot.SlotId] = CreateArtifactSlotDescriptor(
                slot,
                sourceStep.Key,
                input.ArtifactExpectationKey,
                expectation,
                BuildManagedStepArtifactPath(managedArtifactRoot, sourceStep.Key),
                ProcessArtifactMaterializationMode.AgentWritten);
        }

        foreach (var expectation in step.ArtifactExpectations)
        {
            if (!slotByKey.TryGetValue(BuildArtifactSlotKey(step.Key, expectation.Key), out var slot))
            {
                continue;
            }

            descriptors[slot.SlotId] = CreateArtifactSlotDescriptor(
                slot,
                step.Key,
                expectation.Key,
                expectation,
                BuildManagedStepArtifactPath(managedArtifactRoot, step.Key),
                ResolveProducedArtifactMaterializationMode(step, expectation));
        }

        return descriptors.Values
            .OrderBy(descriptor => descriptor.StepKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(descriptor => descriptor.ArtifactExpectationKey, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static ProcessArtifactSlotDescriptor CreateArtifactSlotDescriptor(
        ArtifactSlotPlan slot,
        string stepKey,
        string expectationKey,
        ProcessTemplateDefinitionArtifactExpectationDocument? expectation,
        string primaryManagedRef,
        ProcessArtifactMaterializationMode materializationMode)
    {
        return new ProcessArtifactSlotDescriptor(
            slot.SlotId,
            slot.SlotKey,
            stepKey,
            expectationKey,
            FirstNonEmpty(expectation?.Title, expectationKey),
            FirstNonEmpty(expectation?.ArtifactKind, "Artifact"),
            primaryManagedRef,
            materializationMode)
        {
            PayloadSchema = expectation?.PayloadSchema?.Trim() ?? string.Empty
        };
    }

    private static ProcessArtifactMaterializationMode ResolveProducedArtifactMaterializationMode(
        ProcessTemplateDefinitionStepDocument step,
        ProcessTemplateDefinitionArtifactExpectationDocument expectation)
    {
        if (step.SubprocessContract is not { } contract ||
            !string.Equals(
                contract.ParentProducedArtifactExpectationKey,
                expectation.Key,
                StringComparison.OrdinalIgnoreCase))
        {
            return ProcessArtifactMaterializationMode.AgentWritten;
        }

        return contract.MaterializationMode == ProcessSubprocessMaterializationMode.RuntimeSynthesizedParentHandoff
            ? ProcessArtifactMaterializationMode.RuntimeSynthesizedParentHandoff
            : ProcessArtifactMaterializationMode.AgentWritten;
    }

    private static IReadOnlyList<SubprocessArtifactMappingDescriptor> BuildSubprocessArtifactMappings(
        ProcessTemplateDefinitionStepDocument step,
        IReadOnlyList<ArtifactSlotPlan> artifactSlots)
    {
        if (step.SubprocessContract is not { } contract ||
            string.IsNullOrWhiteSpace(contract.ParentProducedArtifactExpectationKey))
        {
            return [];
        }

        var parentSlot = artifactSlots.FirstOrDefault(slot =>
            string.Equals(slot.SlotKey, BuildArtifactSlotKey(step.Key, contract.ParentProducedArtifactExpectationKey), StringComparison.OrdinalIgnoreCase));
        if (parentSlot is null)
        {
            return [];
        }

        return
        [
            new SubprocessArtifactMappingDescriptor(
                parentSlot.SlotId,
                contract.ParentProducedArtifactExpectationKey,
                contract.DefinitionKey,
                contract.AcceptedChildOutputs.Select(CreateSubprocessChildMappingDescriptor).ToArray(),
                contract.NoGoChildOutputs.Select(CreateSubprocessChildMappingDescriptor).ToArray())
        ];
    }

    private static SubprocessChildArtifactMappingDescriptor CreateSubprocessChildMappingDescriptor(
        ProcessSubprocessChildOutputContract output)
        => new(
            output.StepKey,
            output.ArtifactExpectationKey,
            output.ArtifactTitle,
            output.BranchOutcomeKey);

    private static string BuildArtifactSlotKey(
        string stepKey,
        string expectationKey)
        => $"{stepKey}:{expectationKey}";

    private static string BuildManagedStepArtifactPath(
        string managedArtifactRoot,
        string stepKey)
        => $"{managedArtifactRoot}/steps/{SanitizeManagedArtifactPathSegment(stepKey)}.md";

    private static string SanitizeManagedArtifactPathSegment(string value)
    {
        var normalized = string.IsNullOrWhiteSpace(value)
            ? "step"
            : value.Trim();
        var builder = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            builder.Append(char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '-');
        }

        return builder.Length == 0 ? "step" : builder.ToString();
    }

    private static string ResolvePrimaryRoleKey(ProcessTemplateDefinitionStepDocument step)
    {
        return step.RoleAssignments
            .OrderBy(assignment => assignment.FallbackOrder)
            .Select(assignment => assignment.RoleKey)
            .FirstOrDefault(roleKey => !string.IsNullOrWhiteSpace(roleKey)) ?? string.Empty;
    }

    private static IReadOnlyList<string> NormalizeAllowedOperations(IEnumerable<string> operations)
    {
        return operations
            .Where(operation => !string.IsNullOrWhiteSpace(operation))
            .Select(operation => operation.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(operation => operation, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string NormalizeOperationTargetScope(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim();
    }

    private static string NormalizeOptional(string? value, string defaultValue)
        => string.IsNullOrWhiteSpace(value) ? defaultValue : value.Trim();

    private IReadOnlyDictionary<string, string> NormalizeLaunchVariables(
        IReadOnlyDictionary<string, string> variables)
    {
        if (variables.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var normalized = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in variables.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            normalized[key.Trim()] = value?.Trim() ?? string.Empty;
        }

        NormalizeProductRootSynonyms(normalized);
        return normalized;
    }

    private void NormalizeProductRootSynonyms(IDictionary<string, string> variables)
    {
        var productRoot = FirstNonEmpty(
            TryGetNonEmptyLaunchVariable(variables, ProductRootVariableName),
            TryGetNonEmptyLaunchVariable(variables, OutputRootVariableName),
            TryGetNonEmptyLaunchVariable(variables, OutputFolderVariableName));
        var externalTargetRoot = TryGetNonEmptyLaunchVariable(variables, ExternalTargetRootVariableName);
        if (string.IsNullOrWhiteSpace(productRoot) &&
            !IsExternalTargetAlias(externalTargetRoot))
        {
            productRoot = externalTargetRoot;
        }

        if (!string.IsNullOrWhiteSpace(productRoot))
        {
            SetCanonicalLaunchVariableIfMissing(variables, ProductRootVariableName, productRoot);
            SetCanonicalLaunchVariableIfMissing(variables, OutputRootVariableName, productRoot);
            SetCanonicalLaunchVariableIfMissing(variables, OutputFolderVariableName, productRoot);
        }

        var externalTargetAlias = FirstNonEmpty(
            NormalizeExternalTargetAlias(productRoot),
            NormalizeExternalTargetAlias(externalTargetRoot));
        if (string.IsNullOrWhiteSpace(externalTargetAlias))
        {
            return;
        }

        SetCanonicalLaunchVariable(variables, ExternalTargetRootVariableName, externalTargetAlias);
        SetCanonicalLaunchVariableIfMissing(variables, OutputRootAliasVariableName, externalTargetAlias);
        SetCanonicalLaunchVariableIfMissing(variables, ProductRootAliasVariableName, externalTargetAlias);
        SetCanonicalLaunchVariableIfMissing(variables, WorkspaceAliasVariableName, externalTargetAlias);
        var bindings = externalTargetPathRegistry.ExportBindings([externalTargetAlias]);
        if (bindings.Count > 0)
        {
            variables[ProcessRuntimeLaunchVariables.ExternalTargetRootBindings] =
                JsonSerializer.Serialize(bindings);
        }
    }

    private string NormalizeExternalTargetAlias(string? value)
    {
        var alias = ExternalTargetAliasCodec.NormalizeVersionedAlias(value);
        if (!string.IsNullOrWhiteSpace(alias))
        {
            return alias;
        }

        if (ExternalTargetAliasCodec.TryNormalizeLegacyAlias(value, out var legacyAlias))
        {
            return externalTargetPathRegistry.MigrateLegacyAliasForWrite(legacyAlias);
        }

        return !string.IsNullOrWhiteSpace(value) &&
               externalTargetPathRegistry.TryCreateAlias(value.Trim(), out alias)
            ? alias
            : string.Empty;
    }

    private static bool IsExternalTargetAlias(string? value)
    {
        return ExternalTargetAliasCodec.IsAnyAlias(value);
    }

    private static IReadOnlyDictionary<string, string> EnrichLaunchScopeVariables(
        IReadOnlyDictionary<string, string> variables,
        ProcessLaunchRequest request)
    {
        var enriched = new Dictionary<string, string>(variables, StringComparer.Ordinal);
        if (request.ProjectId is { } projectId && projectId != Guid.Empty)
        {
            SetCanonicalLaunchVariable(enriched, ProjectIdVariableName, projectId.ToString("D"));
        }

        if (!string.IsNullOrWhiteSpace(request.ProjectNodeId))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProjectNodeId,
                request.ProjectNodeId.Trim());
        }

        return enriched;
    }

    private static IReadOnlyDictionary<string, string> EnrichDefinitionLaunchVariables(
        IReadOnlyDictionary<string, string> variables,
        ProcessTemplateDefinitionDocument definition)
    {
        var enriched = new Dictionary<string, string>(variables, StringComparer.Ordinal);
        SetCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessDefinitionKey, definition.Key);
        SetCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessDefinitionName, definition.DisplayName);
        return enriched;
    }

    private static void SetCanonicalLaunchVariable(
        IDictionary<string, string> variables,
        string key,
        string value)
    {
        foreach (var existingKey in variables.Keys
            .Where(candidate => string.Equals(candidate, key, StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(candidate, key, StringComparison.Ordinal))
            .ToArray())
        {
            variables.Remove(existingKey);
        }

        variables[key] = value;
    }

    private static void SetCanonicalLaunchVariableIfMissing(
        IDictionary<string, string> variables,
        string key,
        string value)
    {
        var existingValue = TryGetNonEmptyLaunchVariable(variables, key);
        if (!string.IsNullOrWhiteSpace(existingValue))
        {
            SetCanonicalLaunchVariable(variables, key, existingValue);
            return;
        }

        SetCanonicalLaunchVariable(variables, key, value);
    }

    private static string TryGetNonEmptyLaunchVariable(
        IEnumerable<KeyValuePair<string, string>> variables,
        string key)
    {
        foreach (var (candidateKey, candidateValue) in variables)
        {
            if (string.Equals(candidateKey, key, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(candidateValue))
            {
                return candidateValue.Trim();
            }
        }

        return string.Empty;
    }

    private static IReadOnlyDictionary<string, string> EnrichRunLaunchVariables(
        IReadOnlyDictionary<string, string> variables,
        ProcessRunId runId,
        string managedArtifactRoot)
    {
        var enriched = new Dictionary<string, string>(variables, StringComparer.Ordinal);
        var runIdText = runId.Value.ToString("D");
        var runNodeId = BuildProcessRunNodeKey(runId.Value);

        PreservePreviousValue(
            enriched,
            LegacyManagedArtifactRootVariableName,
            ParentManagedArtifactRootVariableName,
            managedArtifactRoot);

        enriched[CurrentProcessRunIdVariableName] = runIdText;
        enriched[CurrentProcessRunNodeIdVariableName] = runNodeId;
        enriched[CurrentManagedArtifactRootVariableName] = managedArtifactRoot;
        enriched[ProcessRunIdVariableName] = runIdText;
        enriched[LegacyProcessRunIdVariableName] = runIdText;
        enriched[ManagedArtifactRootVariableName] = managedArtifactRoot;
        enriched[LegacyManagedArtifactRootVariableName] = managedArtifactRoot;

        if (!enriched.TryGetValue(ProcessRunNodeIdVariableName, out var processRunNodeId) ||
            string.IsNullOrWhiteSpace(processRunNodeId))
        {
            enriched[ProcessRunNodeIdVariableName] = runNodeId;
        }

        return enriched;
    }

    private static IReadOnlyDictionary<string, string> EnrichStepLaunchVariables(
        IReadOnlyDictionary<string, string> variables,
        ProcessTemplateDefinitionStepDocument step)
    {
        var enriched = new Dictionary<string, string>(variables, StringComparer.Ordinal);
        ApplyStepScopedLaunchVariablePrefixFilter(enriched, step.Key);
        var inheritedProductCompletionPaths = TryGetNonEmptyLaunchVariable(
            enriched,
            ProcessRuntimeLaunchVariables.ProductCompletionRequiredPaths);
        var inheritedProductCompletionFileContentChecks = TryGetNonEmptyLaunchVariable(
            enriched,
            ProcessRuntimeLaunchVariables.ProductCompletionRequiredFileContentChecks);
        var inheritedProductCompletionToolReceipts = TryGetNonEmptyLaunchVariable(
            enriched,
            ProcessRuntimeLaunchVariables.ProductCompletionRequiredToolReceipts);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessStepKind);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessStepSubprocessContractJson);
        RemoveCanonicalLaunchVariable(
            enriched,
            ProcessRuntimeLaunchVariables.ProcessStepDeterministicToolPlanDescriptorJson);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessStepScriptHelperDescriptorJson);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessStepRuntimeOwnedExecutorKey);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessStepModelDecisionJson);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessStepCompletionDispositionJson);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessStepSubprocessDefinitionKey);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ExecutorPreferredSpecializationTags);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProductCompletionRequiredPaths);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProductCompletionRequiredFileContentChecks);
        RemoveCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProductCompletionRequiredToolReceipts);

        if (!string.IsNullOrWhiteSpace(step.StepKind))
        {
            SetCanonicalLaunchVariable(enriched, ProcessRuntimeLaunchVariables.ProcessStepKind, step.StepKind.Trim());
        }

        var executorPreferredSpecializationTags = step.ExecutorPreferredSpecializationTags
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (executorPreferredSpecializationTags.Length > 0)
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ExecutorPreferredSpecializationTags,
                JsonSerializer.Serialize(executorPreferredSpecializationTags));
        }

        if (!string.IsNullOrWhiteSpace(step.SubprocessProcessKey))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProcessStepSubprocessDefinitionKey,
                step.SubprocessProcessKey.Trim());
        }

        if (step.SubprocessContract is not null)
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProcessStepSubprocessContractJson,
                ProcessRuntimeLaunchVariables.SerializeProcessStepSubprocessContract(step.SubprocessContract));
        }

        if (step.ExecutionContract?.DeterministicToolPlan is { } deterministicToolPlan)
        {
            var operationPolicies = deterministicToolPlan.Operations
                .Select(CreateOperationExecutionPolicy)
                .ToArray();
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProcessStepDeterministicToolPlanDescriptorJson,
                ProcessRuntimeLaunchVariables.SerializeProcessStepDeterministicToolPlanDescriptor(
                    new ProcessRuntimeDeterministicToolPlanDescriptor(
                        deterministicToolPlan.PlanKey.Trim(),
                        deterministicToolPlan.PlanKind.Trim(),
                        deterministicToolPlan.ExecutionPlanLaunchVariable.Trim(),
                        operationPolicies)));

            if (!string.IsNullOrWhiteSpace(deterministicToolPlan.ScriptLaunchVariable) &&
                !string.IsNullOrWhiteSpace(deterministicToolPlan.ScriptRefLaunchVariable))
            {
                SetCanonicalLaunchVariable(
                    enriched,
                    ProcessRuntimeLaunchVariables.ProcessStepScriptHelperDescriptorJson,
                    ProcessRuntimeLaunchVariables.SerializeProcessStepScriptHelperDescriptor(
                        new ProcessRuntimeScriptHelperDescriptor(
                            deterministicToolPlan.ScriptLaunchVariable.Trim(),
                            deterministicToolPlan.ScriptRefLaunchVariable.Trim(),
                            deterministicToolPlan.SideEffectManifestLaunchVariable.Trim(),
                            deterministicToolPlan.PlanKey.Trim(),
                            deterministicToolPlan.PlanKind.Trim(),
                            deterministicToolPlan.ExecutionPlanLaunchVariable.Trim(),
                            operationPolicies)));
            }
        }

        if (!string.IsNullOrWhiteSpace(step.ExecutionContract?.RuntimeOwnedExecutorKey))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProcessStepRuntimeOwnedExecutorKey,
                step.ExecutionContract.RuntimeOwnedExecutorKey.Trim());
        }

        var openIssueBranchOutcomeKeys = step.BranchOutcomes
            .Where(outcome => outcome.AllowsCompletedOutcomeWithOpenIssues)
            .Select(outcome => outcome.Key)
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (step.AllowsCompletedOutcomeWithOpenIssues || openIssueBranchOutcomeKeys.Length > 0)
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProcessStepCompletionDispositionJson,
                ProcessRuntimeLaunchVariables.SerializeProcessStepCompletionDisposition(
                    new ProcessRuntimeCompletionDisposition(
                        step.AllowsCompletedOutcomeWithOpenIssues,
                        openIssueBranchOutcomeKeys)));
        }

        if (TryResolveStepProductCompletionRequiredPaths(enriched, step.Key, out var stepProductCompletionPaths))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProductCompletionRequiredPaths,
                stepProductCompletionPaths);
        }
        else if (!string.IsNullOrWhiteSpace(inheritedProductCompletionPaths))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProductCompletionRequiredPaths,
                inheritedProductCompletionPaths);
        }

        if (TryResolveStepProductCompletionRequiredToolReceipts(enriched, step.Key, out var stepProductCompletionToolReceipts))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProductCompletionRequiredToolReceipts,
                stepProductCompletionToolReceipts);
        }
        else if (!string.IsNullOrWhiteSpace(inheritedProductCompletionToolReceipts))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProductCompletionRequiredToolReceipts,
                inheritedProductCompletionToolReceipts);
        }

        if (TryResolveStepProductCompletionRequiredFileContentChecks(enriched, step.Key, out var stepProductCompletionFileContentChecks))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProductCompletionRequiredFileContentChecks,
                stepProductCompletionFileContentChecks);
        }
        else if (!string.IsNullOrWhiteSpace(inheritedProductCompletionFileContentChecks))
        {
            SetCanonicalLaunchVariable(
                enriched,
                ProcessRuntimeLaunchVariables.ProductCompletionRequiredFileContentChecks,
                inheritedProductCompletionFileContentChecks);
        }

        if (step.CompletionPolicy is not null)
        {
            ProcessTemplateStepCompletionPolicyMaterializer.Apply(enriched, step);
        }

        return enriched;
    }

    private static ProcessToolOperationExecutionPolicy CreateOperationExecutionPolicy(
        ProcessTemplateToolPlanOperationDocument operation)
    {
        if (!ProcessToolOperationExecutionPolicyKeys.TryResolveIdempotency(
                operation.IdempotencyPolicyKey,
                out var idempotency))
        {
            throw new InvalidOperationException(
                $"Deterministic operation '{operation.Key}' has an unresolved idempotency policy.");
        }

        if (!ProcessToolOperationExecutionPolicyKeys.TryResolveFailureReconciliation(
                operation.FailureReconciliationPolicyKey,
                out var failureReconciliation))
        {
            throw new InvalidOperationException(
                $"Deterministic operation '{operation.Key}' has an unresolved failure reconciliation policy.");
        }

        return new ProcessToolOperationExecutionPolicy(
            operation.Key.Trim(),
            operation.ToolName.Trim(),
            idempotency,
            failureReconciliation);
    }

    private static void ApplyStepScopedLaunchVariablePrefixFilter(
        IDictionary<string, string> variables,
        string stepKey)
    {
        var mapJson = TryGetNonEmptyLaunchVariable(
            variables,
            ProcessRuntimeLaunchVariables.ProcessStepScopedLaunchVariablePrefixesByStep);
        RemoveCanonicalLaunchVariable(
            variables,
            ProcessRuntimeLaunchVariables.ProcessStepScopedLaunchVariablePrefixesByStep);
        if (string.IsNullOrWhiteSpace(mapJson) ||
            string.IsNullOrWhiteSpace(stepKey) ||
            !TryResolveStepScopedLaunchVariablePrefixes(
                mapJson,
                stepKey,
                out var scopedPrefixes,
                out var currentStepPrefixes))
        {
            return;
        }

        foreach (var key in variables.Keys.ToArray())
        {
            if (StartsWithAnyPrefix(key, scopedPrefixes) &&
                !StartsWithAnyPrefix(key, currentStepPrefixes))
            {
                variables.Remove(key);
            }
        }
    }

    private static bool TryResolveStepScopedLaunchVariablePrefixes(
        string mapJson,
        string stepKey,
        out IReadOnlyList<string> scopedPrefixes,
        out IReadOnlyList<string> currentStepPrefixes)
    {
        scopedPrefixes = [];
        currentStepPrefixes = [];

        try
        {
            using var document = JsonDocument.Parse(mapJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var allPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stepPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var propertyPrefixes = ReadStringArray(property.Value);
                foreach (var prefix in propertyPrefixes)
                {
                    allPrefixes.Add(prefix);
                }

                if (!string.Equals(property.Name, stepKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var prefix in propertyPrefixes)
                {
                    stepPrefixes.Add(prefix);
                }
            }

            if (allPrefixes.Count == 0)
            {
                return false;
            }

            scopedPrefixes = allPrefixes
                .OrderByDescending(prefix => prefix.Length)
                .ThenBy(prefix => prefix, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            currentStepPrefixes = stepPrefixes
                .OrderByDescending(prefix => prefix.Length)
                .ThenBy(prefix => prefix, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var value = element.GetString()?.Trim() ?? string.Empty;
            return string.IsNullOrWhiteSpace(value) ? [] : [value];
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return element
            .EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString()?.Trim() ?? string.Empty)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool StartsWithAnyPrefix(string value, IReadOnlyList<string> prefixes)
    {
        return prefixes.Any(prefix => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryResolveStepProductCompletionRequiredPaths(
        IReadOnlyDictionary<string, string> variables,
        string stepKey,
        out string paths)
    {
        paths = string.Empty;
        var mapJson = TryGetNonEmptyLaunchVariable(
            variables,
            ProcessRuntimeLaunchVariables.ProductCompletionRequiredPathsByStep);
        if (string.IsNullOrWhiteSpace(mapJson) ||
            string.IsNullOrWhiteSpace(stepKey))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(mapJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, stepKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                paths = FormatProductCompletionRequiredStringList(property.Value);
                return !string.IsNullOrWhiteSpace(paths);
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static bool TryResolveStepProductCompletionRequiredToolReceipts(
        IReadOnlyDictionary<string, string> variables,
        string stepKey,
        out string toolReceipts)
    {
        toolReceipts = string.Empty;
        var mapJson = TryGetNonEmptyLaunchVariable(
            variables,
            ProcessRuntimeLaunchVariables.ProductCompletionRequiredToolReceiptsByStep);
        if (string.IsNullOrWhiteSpace(mapJson) ||
            string.IsNullOrWhiteSpace(stepKey))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(mapJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, stepKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                toolReceipts = FormatProductCompletionRequiredStringList(property.Value);
                return !string.IsNullOrWhiteSpace(toolReceipts);
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static bool TryResolveStepProductCompletionRequiredFileContentChecks(
        IReadOnlyDictionary<string, string> variables,
        string stepKey,
        out string checks)
    {
        checks = string.Empty;
        var mapJson = TryGetNonEmptyLaunchVariable(
            variables,
            ProcessRuntimeLaunchVariables.ProductCompletionRequiredFileContentChecksByStep);
        if (string.IsNullOrWhiteSpace(mapJson) ||
            string.IsNullOrWhiteSpace(stepKey))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(mapJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, stepKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                checks = property.Value.GetRawText();
                return !string.IsNullOrWhiteSpace(checks);
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static string FormatProductCompletionRequiredStringList(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString()?.Trim() ?? string.Empty;
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        if (element.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.Object))
        {
            return element.GetRawText();
        }

        return string.Join(
            Environment.NewLine,
            element.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()?.Trim() ?? string.Empty)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static void RemoveCanonicalLaunchVariable(
        IDictionary<string, string> variables,
        string key)
    {
        foreach (var existingKey in variables.Keys
            .Where(candidate => string.Equals(candidate, key, StringComparison.OrdinalIgnoreCase))
            .ToArray())
        {
            variables.Remove(existingKey);
        }
    }

    private static void PreservePreviousValue(
        IDictionary<string, string> variables,
        string sourceKey,
        string targetKey,
        string replacementValue)
    {
        if (!variables.TryGetValue(sourceKey, out var value) ||
            string.IsNullOrWhiteSpace(value) ||
            string.Equals(value.Trim(), replacementValue, StringComparison.Ordinal))
        {
            return;
        }

        variables.TryAdd(targetKey, value.Trim());
    }

    public static string BuildManagedProcessArtifactRoot(ProcessRunId runId)
    {
        return $"artifacts/process-runs/{runId}";
    }

    private static string BuildProcessRunNodeKey(Guid runId)
    {
        return $"{ProcessRunNodePrefix}{runId:D}";
    }

    private static RuntimeCommandContext CreateContext(string requestedBy, DateTimeOffset occurredAtUtc)
    {
        return new RuntimeCommandContext(
            RuntimeCommandId.New(),
            new ProcessEventActor(
                ProcessEventActorKind.User,
                new ProcessActorId(ProcessActorIdentityPolicy.Normalize(requestedBy, "process-launch"))),
            new ProcessCorrelationId($"launch-{Guid.NewGuid():N}"),
            occurredAtUtc);
    }

    private static ProcessRuntimeMutation CreateAppliedMutation(
        ProcessRuntimeStateSnapshot state,
        RuntimeCommandContext context,
        ProcessEventType eventType,
        string payloadHash)
    {
        var runtimeEvent = new ProcessRuntimeEventEnvelope(
            RuntimeEventId.New(),
            state.RootRunId,
            state.RunId,
            context.CorrelationId,
            CausationId: null,
            context.Actor,
            ProcessContractVersions.RuntimeEventEnvelopeV1,
            ProcessEventSensitivity.Normal,
            context.OccurredAtUtc,
            eventType,
            payloadHash);
        var validation = ProcessRuntimeEventRules.Validate(runtimeEvent);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(validation.Failures[0].Message);
        }

        return new ProcessRuntimeMutation(
            ProcessRuntimeTransitionOutcome.Applied,
            state,
            [runtimeEvent],
            [new ProcessOutboxMessage(RuntimeOutboxMessageId.New(), runtimeEvent.EventId, ProcessOutboxSubscriberKind.RuntimeProjection, runtimeEvent.PayloadHash)],
            [],
            []);
    }

    private static DateTimeOffset NormalizeUtc(DateTimeOffset value)
    {
        return value.Offset == TimeSpan.Zero ? value : value.ToUniversalTime();
    }

    private async Task<ProcessLaunchResult> BuildFailedLifecycleLaunchResultAsync(
        ProcessInstancePlan plan,
        ProcessLaunchPlanView launchPlan,
        ProcessLaunchRequest request,
        ProcessRuntimeEngine engine,
        ProcessRuntimeCommitResult rejectedCommit,
        string lifecyclePhase,
        CancellationToken cancellationToken)
    {
        var diagnostics = new List<string>
        {
            $"Process launch stopped because {lifecyclePhase} was rejected."
        };
        diagnostics.AddRange(rejectedCommit.Diagnostics.Select(diagnostic =>
            $"{diagnostic.Code}: {diagnostic.Message}"));
        diagnostics.AddRange(await TryCancelFailedLaunchAsync(
            engine,
            rejectedCommit.State.RunId,
            request.RequestedBy,
            cancellationToken).ConfigureAwait(false));
        diagnostics.AddRange(await TryCatchUpFailedLaunchProjectionAsync(cancellationToken).ConfigureAwait(false));

        return new ProcessLaunchResult(
            plan.Definition.DefinitionId,
            plan.Header.PlanId,
            rejectedCommit.State.RunId,
            ProcessLaunchStage.Failed,
            BuildRunRoute(rejectedCommit.State.RunId, request.ProjectId),
            launchPlan,
            diagnostics);
    }

    private async Task<IReadOnlyList<string>> TryCancelFailedLaunchAsync(
        ProcessRuntimeEngine engine,
        ProcessRunId runId,
        string requestedBy,
        CancellationToken cancellationToken)
    {
        try
        {
            var cancellation = await ExecuteLaunchLifecycleTransitionWithConcurrencyRetryAsync(
                runId,
                state => engine.RequestCancellationAsync(
                    state,
                    CreateContext(requestedBy, NormalizeUtc(clock.GetUtcNow())),
                    cancellationToken),
                cancellationToken).ConfigureAwait(false);
            if (cancellation.Succeeded ||
                ProcessRuntimeTerminalStates.IsRunTerminal(cancellation.State.Status))
            {
                return [];
            }

            return cancellation.Diagnostics
                .Select(diagnostic =>
                    $"Failed-launch cleanup was rejected. {diagnostic.Code}: {diagnostic.Message}")
                .DefaultIfEmpty("Failed-launch cleanup was rejected without a diagnostic.")
                .ToArray();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return
            [
                $"Failed-launch cleanup could not terminate process run '{runId}': {exception.Message}"
            ];
        }
    }

    private async Task<IReadOnlyList<string>> TryCatchUpFailedLaunchProjectionAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            await projectionCatchupService.CatchUpAsync(cancellationToken).ConfigureAwait(false);
            return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return
            [
                $"Failed-launch projection catch-up did not complete: {exception.Message}"
            ];
        }
    }

    private async Task<ProcessRuntimeCommitResult> ExecuteLaunchLifecycleTransitionWithConcurrencyRetryAsync(
        ProcessRunId runId,
        Func<ProcessRuntimeStateSnapshot, Task<ProcessRuntimeCommitResult>> execute,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaximumLaunchLifecycleConcurrencyRetries; attempt++)
        {
            try
            {
                var state = await stateStore.LoadAsync(runId, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Process run '{runId}' was not found.");
                return await execute(state).ConfigureAwait(false);
            }
            catch (ProcessRuntimeOptimisticConcurrencyException) when (attempt < MaximumLaunchLifecycleConcurrencyRetries)
            {
                await Task.Delay(LaunchLifecycleConcurrencyRetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }

        var latestState = await stateStore.LoadAsync(runId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Process run '{runId}' was not found.");
        return await execute(latestState).ConfigureAwait(false);
    }

    private static string FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;

    private static string BuildRunRoute(ProcessRunId runId, Guid? projectId)
    {
        return projectId is { } scopedProjectId
            ? $"/projects/{scopedProjectId:D}/processes/live?runId={runId.Value:D}"
            : $"/processes/live?runId={runId.Value:D}";
    }

    private static ProcessLaunchStage MapLaunchStage(ProcessRuntimeStatus status)
    {
        return status switch
        {
            ProcessRuntimeStatus.Completed => ProcessLaunchStage.Completed,
            ProcessRuntimeStatus.Failed or ProcessRuntimeStatus.Cancelled => ProcessLaunchStage.Failed,
            ProcessRuntimeStatus.Blocked => ProcessLaunchStage.Blocked,
            _ => ProcessLaunchStage.Running
        };
    }

    private static string ComputeHash(string? value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty));
        return "sha256:" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private sealed record ProcessLaunchPreparation(
        ProcessLaunchResult? EarlyResult,
        ProcessTemplateSelection? Selected,
        ProcessInstancePlan? Plan,
        IReadOnlyList<ProcessRuntimeStepAssignment> Assignments,
        ProcessLaunchPlanView? LaunchPlan,
        IReadOnlyList<ProcessLaunchReadinessFinding> BlockingFindings);

    private sealed record ProcessLaunchAssignmentBuildResult(
        IReadOnlyList<ProcessRuntimeStepAssignment> Assignments,
        IReadOnlyList<ProcessLaunchReadinessFinding> Findings);

    private sealed record ProcessTemplateSelection(
        string ContentVersion,
        ProcessTemplateDefinitionDocument Definition,
        ProcessTemplateLiveRunProfileDocument? LiveRunProfile,
        ProcessExecutableDefinitionClosure? Closure);
}
