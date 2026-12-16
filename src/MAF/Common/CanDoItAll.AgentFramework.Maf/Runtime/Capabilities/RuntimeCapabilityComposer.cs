using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Tooling;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Tools.Documents;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.AgentFramework.Maf;

internal interface IRuntimeCapabilityComposer
{
    Task<RuntimeCapabilityState> CreateCapabilityStateAsync(
        AgentDefinition agent,
        ProviderProfile provider,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        IReadOnlyList<AgentMemoryRecord> memory,
        WorkspaceRuntimeServices workspaceRuntimeServices,
        Func<ExecutionState, string, string, Task> progressCallback,
        CancellationToken cancellationToken,
        bool suppressApprovalRequirements = false);

    Task<RuntimeCapabilityState> CreateCapabilityStateCoreAsync(
        AgentDefinition agent,
        ProviderProfile provider,
        string model,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        IReadOnlyList<AgentMemoryRecord> memory,
        Func<ExecutionState, string, string, Task> progressCallback,
        CancellationToken cancellationToken,
        bool suppressApprovalRequirements,
        WorkspaceScopeDescriptor contextWorkspaceScope,
        AgentRuntimeContextIntent contextIntent,
        WorkspaceRuntimeServices workspaceRuntimeServices,
        string runtimeSessionKey = "",
        IReadOnlyList<AgentChatContextAttachmentEnvelope>? contextAttachments = null,
        AgentExecutionGovernanceSnapshot? governance = null,
        AgentToolSessionReference? admittedToolSession = null,
        AgentToolAdmissionSupport toolAdmissionSupport = AgentToolAdmissionSupport.Recoverable);
}

internal sealed class RuntimeCapabilityComposer : IRuntimeCapabilityComposer
{
    private const int DefaultCompactionSlidingWindowTurns = 32;
    private const int DefaultCompactionTruncationTokenLimit = 64000;
    private const int DefaultToolCompactionMessageThreshold = 40;

    private static readonly ProviderProfileService ProviderFeatureService = new();

    private readonly string workspaceRoot;
    private readonly WorkspaceScopeDescriptor workspaceScope;
    private readonly IMafProviderCredentialService providerCredentialService;
    private readonly IAgentImageAnalysisService imageAnalysisService;
    private readonly IRuntimeToolProviderComposer runtimeToolProviderComposer;
    private readonly IMafRuntimeCompositionMetrics compositionMetrics;
    private readonly IPhysicalFileSystemPathPolicyFactory physicalPathPolicyFactory;
    private readonly ISpreadsheetDocumentService spreadsheetDocumentService;
    private readonly MafRuntimeCapabilityDependencies capabilityDependencies;
    private readonly RuntimeCapabilityDescriptorCatalog descriptorCatalog;
    private readonly RuntimeCapabilityAccessPlanner capabilityAccessPlanner;
    private readonly RuntimeRegisteredToolProviderAttacher registeredToolProviderAttacher;

    public RuntimeCapabilityComposer(
        string workspaceRoot,
        WorkspaceScopeDescriptor workspaceScope,
        IMafProviderCredentialService providerCredentialService,
        IAgentImageAnalysisService imageAnalysisService,
        IRuntimeToolProviderComposer runtimeToolProviderComposer,
        IMafRuntimeCompositionMetrics compositionMetrics,
        IPhysicalFileSystemPathPolicyFactory physicalPathPolicyFactory,
        ISpreadsheetDocumentService spreadsheetDocumentService,
        MafRuntimeCapabilityDependencies capabilityDependencies)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot))
        {
            throw new ArgumentException("Workspace root must be provided.", nameof(workspaceRoot));
        }

        this.workspaceRoot = Path.GetFullPath(workspaceRoot);
        this.workspaceScope = workspaceScope;
        this.providerCredentialService = providerCredentialService ?? throw new ArgumentNullException(nameof(providerCredentialService));
        this.imageAnalysisService = imageAnalysisService ?? throw new ArgumentNullException(nameof(imageAnalysisService));
        this.runtimeToolProviderComposer = runtimeToolProviderComposer ?? throw new ArgumentNullException(nameof(runtimeToolProviderComposer));
        this.compositionMetrics = compositionMetrics ?? throw new ArgumentNullException(nameof(compositionMetrics));
        this.physicalPathPolicyFactory = physicalPathPolicyFactory ?? throw new ArgumentNullException(nameof(physicalPathPolicyFactory));
        this.spreadsheetDocumentService = spreadsheetDocumentService ?? throw new ArgumentNullException(nameof(spreadsheetDocumentService));
        this.capabilityDependencies = capabilityDependencies ?? throw new ArgumentNullException(nameof(capabilityDependencies));
        descriptorCatalog = new RuntimeCapabilityDescriptorCatalog(capabilityDependencies.ToolPolicies);
        capabilityAccessPlanner = new RuntimeCapabilityAccessPlanner(
            descriptorCatalog,
            capabilityDependencies.CapabilityAccessPolicyEvaluator,
            capabilityDependencies.ToolPolicies,
            capabilityDependencies.ContextPolicyContributors);
        registeredToolProviderAttacher = new RuntimeRegisteredToolProviderAttacher(runtimeToolProviderComposer);
    }

    public static RuntimeCapabilityComposer CreateDefault(
        string workspaceRoot,
        IServiceProvider serviceProvider,
        WorkspaceScopeDescriptor? workspaceScope = null)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        var effectiveWorkspaceScope = workspaceScope ?? WorkspaceScopeDescriptor.Sandbox;
        var capabilityDependencies = MafRuntimeCapabilityDependencies.FromServices(serviceProvider);
        var providerCredentialService = serviceProvider.GetService(typeof(IMafProviderCredentialService)) is IMafProviderCredentialService resolvedCredentialService
            ? resolvedCredentialService
            : new MafProviderCredentialService(
                serviceProvider.GetService(typeof(IAgentProviderCredentialResolver)) as IAgentProviderCredentialResolver,
                capabilityDependencies.A2AConfiguration);
        var imageAnalysisService = serviceProvider.GetService<IAgentImageAnalysisService>()
            ?? throw new InvalidOperationException(
                $"The MAF provider runtime service graph is incomplete. Missing: {nameof(IAgentImageAnalysisService)}. Register AddMafProviderRuntimeServices().");
        var toolPolicies = serviceProvider.GetService<AgentToolPolicyCatalog>()
            ?? new AgentToolPolicyCatalog(serviceProvider.GetServices<ToolCapabilityMetadata>());
        var runtimeToolProviderComposer = serviceProvider.GetService(typeof(IRuntimeToolProviderComposer)) is IRuntimeToolProviderComposer resolvedComposer
            ? resolvedComposer
            : new RuntimeToolProviderComposer(new RuntimeToolProviderAccessFilter(toolPolicies), toolPolicies);
        var compositionMetrics = serviceProvider.GetService(typeof(IMafRuntimeCompositionMetrics)) is IMafRuntimeCompositionMetrics resolvedMetrics
            ? resolvedMetrics
            : NoOpMafRuntimeCompositionMetrics.Instance;
        var spreadsheetDocumentService = serviceProvider.GetService(typeof(ISpreadsheetDocumentService)) as ISpreadsheetDocumentService
            ?? new ClosedXmlSpreadsheetDocumentService();
        var physicalPathPolicyFactory = serviceProvider.GetService(typeof(IPhysicalFileSystemPathPolicyFactory)) as IPhysicalFileSystemPathPolicyFactory
            ?? throw new InvalidOperationException(
                $"The MAF provider runtime service graph is incomplete. Missing: {nameof(IPhysicalFileSystemPathPolicyFactory)}.");

        return new RuntimeCapabilityComposer(
            workspaceRoot,
            effectiveWorkspaceScope,
            providerCredentialService,
            imageAnalysisService,
            runtimeToolProviderComposer,
            compositionMetrics,
            physicalPathPolicyFactory,
            spreadsheetDocumentService,
            capabilityDependencies);
    }

    public async Task<RuntimeCapabilityState> CreateCapabilityStateAsync(
        AgentDefinition agent,
        ProviderProfile provider,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        IReadOnlyList<AgentMemoryRecord> memory,
        WorkspaceRuntimeServices workspaceRuntimeServices,
        Func<ExecutionState, string, string, Task> progressCallback,
        CancellationToken cancellationToken,
        bool suppressApprovalRequirements = false)
    {
        var model = MafModelParametersBuilder.ResolveRuntimeModel(agent, provider);
        return await CreateCapabilityStateCoreAsync(
            agent,
            provider,
            model,
            capabilities,
            memory,
            progressCallback,
            cancellationToken,
            suppressApprovalRequirements,
            workspaceScope,
            AgentRuntimeContextIntent.Empty,
            workspaceRuntimeServices,
            runtimeSessionKey: string.Empty);
    }

    internal RuntimeCapabilityAccessPlan CreateRuntimeCapabilityAccessPlan(
        AgentDefinition agent,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        AgentWorkspaceToolAccessSettings workspaceToolAccess,
        AgentRuntimeContextIntent contextIntent,
        IReadOnlyList<RuntimeToolProviderRegistration> runtimeToolProviders)
        => capabilityAccessPlanner.CreateRuntimeCapabilityAccessPlan(
            agent,
            capabilities,
            workspaceToolAccess,
            contextIntent,
            runtimeToolProviders);

    public async Task<RuntimeCapabilityState> CreateCapabilityStateCoreAsync(
        AgentDefinition agent,
        ProviderProfile provider,
        string model,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        IReadOnlyList<AgentMemoryRecord> memory,
        Func<ExecutionState, string, string, Task> progressCallback,
        CancellationToken cancellationToken,
        bool suppressApprovalRequirements,
        WorkspaceScopeDescriptor contextWorkspaceScope,
        AgentRuntimeContextIntent contextIntent,
        WorkspaceRuntimeServices workspaceRuntimeServices,
        string runtimeSessionKey = "",
        IReadOnlyList<AgentChatContextAttachmentEnvelope>? contextAttachments = null,
        AgentExecutionGovernanceSnapshot? governance = null,
        AgentToolSessionReference? admittedToolSession = null,
        AgentToolAdmissionSupport toolAdmissionSupport = AgentToolAdmissionSupport.Recoverable)
    {
        ArgumentNullException.ThrowIfNull(workspaceRuntimeServices);
        var totalStopwatch = Stopwatch.StartNew();
        RuntimeCapabilityState? pendingState = null;
        try
        {
            if (contextIntent.WorkspaceScope is not null &&
                contextIntent.WorkspaceScope != contextWorkspaceScope)
            {
                throw new InvalidOperationException(
                    "Runtime context intent and execution options have conflicting workspace scopes.");
            }

            var effectiveContextWorkspaceScope = contextIntent.WorkspaceScope ?? contextWorkspaceScope;
            if (workspaceRuntimeServices.Scope.Scope != effectiveContextWorkspaceScope)
            {
                throw new WorkspaceRuntimeCompositionException(
                    $"The workspace runtime services bundle scope '{workspaceRuntimeServices.Scope.Scope.DisplayName}' does not match the execution scope '{effectiveContextWorkspaceScope.DisplayName}'.");
            }

            if (!contextIntent.ToolCapabilitiesEnabled)
            {
                return await CreateToolFreeCapabilityStateAsync(progressCallback);
            }

            var agentConfiguration = MafRuntimeJson.DeserializeConfiguration<AgentRuntimeConfiguration>(agent.ConfigurationJson) ?? new AgentRuntimeConfiguration();
            var configuredWorkspaceToolAccess = AgentWorkspaceToolAccessMetadata.Read(agent.ConfigurationJson);
            var workspaceToolAccess = ResolveWorkspaceToolAccessForRuntime(configuredWorkspaceToolAccess);
            var runtimeToolProviders = PrepareRuntimeToolProviders(configuredWorkspaceToolAccess, contextIntent);
            var capabilityAccessPlan = TrackResult(
                "capability.access-plan",
                () => capabilityAccessPlanner.CreateRuntimeCapabilityAccessPlan(
                    agent,
                    capabilities,
                    workspaceToolAccess,
                    contextIntent,
                    runtimeToolProviders));
            var effectiveCapabilities = capabilityAccessPlan.AllowedCatalogCapabilities;
            var composition = TrackResult(
                "capability.composition",
                () => CreateCapabilityComposition(
                    agent,
                    provider,
                    model,
                    effectiveCapabilities,
                    workspaceRuntimeServices,
                    contextIntent,
                    agentConfiguration,
                    workspaceToolAccess,
                    configuredWorkspaceToolAccess,
                    capabilityAccessPlan,
                    runtimeToolProviders));
            pendingState = composition.State;
            var admittedContext = CreateAdmittedToolProviderContext(composition, agent, provider, effectiveCapabilities,
                workspaceRuntimeServices, contextIntent, suppressApprovalRequirements, runtimeSessionKey,
                governance, admittedToolSession, toolAdmissionSupport);

            Task AttachProvidersAsync(AgentRuntimeToolAttachmentPhase phase) => registeredToolProviderAttacher.AttachAsync(
                composition, agent, provider, effectiveCapabilities, progressCallback, cancellationToken,
                suppressApprovalRequirements, ResolveContextPolicyKind(agent, suppressApprovalRequirements, contextIntent),
                effectiveContextWorkspaceScope, contextIntent, runtimeSessionKey, contextAttachments,
                governance, admittedToolSession, toolAdmissionSupport, phase);

            TrackAction(
                "capability.initial-access-state",
                () => RuntimeCapabilityAccessPlanner.AttachInitialCapabilityAccessState(composition.State, capabilityAccessPlan));

            await TrackAsync(
                "capability.workspace-memory",
                () => AttachWorkspaceMemoryAsync(composition, agent, memory, progressCallback));
            await TrackAsync(
                "capability.context-contributors",
                () => AttachContextContributorsAsync(
                    composition,
                    agent,
                    provider,
                    progressCallback,
                    suppressApprovalRequirements,
                    effectiveContextWorkspaceScope,
                    contextIntent));
            await TrackAsync(
                "capability.skills",
                () => AttachSkillsAsync(composition, effectiveCapabilities, progressCallback, suppressApprovalRequirements,
                    admittedContext));
            await TrackAsync(
                "capability.configured-workspace-tools",
                async () => {
                    await AttachConfiguredWorkspaceToolsAsync(composition, agent, effectiveCapabilities,
                        progressCallback, suppressApprovalRequirements);
                    await AttachProvidersAsync(AgentRuntimeToolAttachmentPhase.ConfiguredWorkspace);
                });
            await TrackAsync(
                "capability.runtime-tool-providers",
                () => AttachProvidersAsync(AgentRuntimeToolAttachmentPhase.RuntimeProviders));
            await TrackAsync(
                "capability.a2a-tools",
                () => AttachA2ARemoteAgentToolsAsync(composition, agent, progressCallback, cancellationToken, suppressApprovalRequirements));
            await TrackAsync(
                "capability.catalog-capabilities",
                () => AttachCatalogCapabilitiesAsync(
                    composition,
                    agent,
                    provider,
                    effectiveCapabilities,
                    progressCallback,
                    cancellationToken,
                    suppressApprovalRequirements));
            await TrackAsync(
                "capability.compaction",
                () => AttachCompactionAsync(
                    composition,
                    agent,
                    progressCallback,
                    suppressApprovalRequirements,
                    contextIntent));

            AttachWorkspaceResultDisclosure(composition, workspaceRuntimeServices, admittedContext);
            TrackAction("capability.deduplicate-tools", () => ValidateComposedToolNames(composition.State.Tools));
            TrackAction(
                "capability.effective-external-target-context",
                () => AttachEffectiveExternalTargetContext(composition.State, workspaceToolAccess));
            pendingState = null;
            return composition.State;
        }
        catch (Exception compositionException)
        {
            if (pendingState is not null)
            {
                var cleanupExceptions = await pendingState.DisposeAcquiredResourcesAsync().ConfigureAwait(false);
                if (cleanupExceptions.Count > 0)
                {
                    throw new AggregateException(
                        "Runtime capability composition failed and one or more acquired resources also failed cleanup.",
                        [compositionException, .. cleanupExceptions]);
                }
            }

            throw;
        }
        finally
        {
            RecordCompositionMetric("capability.total", totalStopwatch.Elapsed);
        }

        async Task TrackAsync(string stage, Func<Task> action)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await action();
            }
            finally
            {
                RecordCompositionMetric(stage, stopwatch.Elapsed);
            }
        }

        void TrackAction(string stage, Action action)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                action();
            }
            finally
            {
                RecordCompositionMetric(stage, stopwatch.Elapsed);
            }
        }

        TResult TrackResult<TResult>(string stage, Func<TResult> action)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                return action();
            }
            finally
            {
                RecordCompositionMetric(stage, stopwatch.Elapsed);
            }
        }
    }

    private static void AttachEffectiveExternalTargetContext(
        RuntimeCapabilityState state,
        AgentWorkspaceToolAccessSettings configuredAccess)
    {
        var recursiveFileDiscoveryAvailable = state.Tools.Any(tool =>
            string.Equals(tool.Name, ToolContractCatalog.WorkspaceListFiles, StringComparison.OrdinalIgnoreCase));
        var auditScope = WorkspaceExecutionAuditContext.Current;
        var accessScope = EffectiveExternalTargetAccessResolver.Resolve(
            configuredAccess,
            auditScope?.AllowedExternalTargetAliases,
            auditScope?.ReadOnlyExternalTargetAliases,
            auditScope?.InvocationExternalTargetScopeIsAuthoritative == true);
        var writeOperationsAvailable = auditScope?.ProcessAllowsProductMutation != false &&
                                       state.Tools.Any(tool =>
                                           state.ToolPolicies.TryResolve(tool.Name, out var capability) &&
                                           capability.CanMutateProduct);
        var content = EffectiveExternalTargetContextBuilder.Build(
            accessScope,
            recursiveFileDiscoveryAvailable,
            writeOperationsAvailable);
        if (string.IsNullOrWhiteSpace(content))
        {
            return;
        }

        state.ContextProviders.Add(new StaticMessageContextProvider(
            new ChatMessage(ChatRole.System, content),
            StaticMessageContextProvider.EffectiveExternalTargetsStateKey));
        state.ContextSources.Add(AgentRuntimeContextManifestSource.Included(
            AgentRuntimeContextSourceCategories.WorkspaceTools,
            "effective-external-target-access",
            "effective configured and invocation-scoped external targets exposed for structured workspace discovery",
            accessScope.WritableAliases.Count + accessScope.ReadOnlyAliases.Count,
            content.Length));
    }

    private static async Task<RuntimeCapabilityState> CreateToolFreeCapabilityStateAsync(
        Func<ExecutionState, string, string, Task> progressCallback)
    {
        const string reason = "all runtime tool and context capability attachment is disabled by execution context";
        var state = new RuntimeCapabilityState();
        state.ContextSources.AddRange(
        [
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.Memory, "workspace-memory", reason),
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.ContextContributor, "registered-context-contributors", reason),
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.Skills, "agent-skills-provider", reason),
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.WorkspaceTools, "configured-workspace-tools", reason),
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.RuntimeToolProvider, "registered-runtime-tool-providers", reason),
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.A2ARemoteAgents, "a2a-remote-agents", reason),
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.CatalogCapability, "catalog-capabilities", reason),
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.Compaction, "microsoft-agent-framework-compaction", reason),
            AgentRuntimeContextManifestSource.Excluded(AgentRuntimeContextSourceCategories.FrameworkTool, "framework-tools", reason)
        ]);
        await progressCallback(
            ExecutionState.Preparing,
            "Capability policy",
            "Skipped all runtime tool and context capability attachment because this execution is explicitly tool-free.");
        return state;
    }

    private RuntimeCapabilityComposition CreateCapabilityComposition(
        AgentDefinition agent,
        ProviderProfile provider,
        string model,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        WorkspaceRuntimeServices workspaceRuntimeServices,
        AgentRuntimeContextIntent contextIntent,
        AgentRuntimeConfiguration agentConfiguration,
        AgentWorkspaceToolAccessSettings workspaceToolAccess,
        AgentWorkspaceToolAccessSettings configuredWorkspaceToolAccess,
        RuntimeCapabilityAccessPlan capabilityAccessPlan,
        IReadOnlyList<RuntimeToolProviderRegistration> runtimeToolProviders)
    {
        var effectiveWorkspaceScope = workspaceRuntimeServices.Scope.Scope;
        var filesystemPlugin = new WorkspaceFilesystemRuntimePlugin(
            workspaceRuntimeServices.FileService,
            workspaceRoot,
            physicalPathPolicyFactory,
            effectiveWorkspaceScope,
            workspaceToolAccess);
        var workspacePlugin = new WorkspaceRuntimePlugin(
            workspaceRuntimeServices.CommandExecutionService,
            workspaceRuntimeServices.ArtifactToolService,
            workspaceRoot,
            physicalPathPolicyFactory,
            effectiveWorkspaceScope,
            workspaceToolAccess,
            provider,
            model,
            imageAnalysisService);
        var presentationPlugin = new WorkspacePresentationRuntimePlugin(
            workspaceRoot,
            physicalPathPolicyFactory,
            effectiveWorkspaceScope,
            workspaceToolAccess,
            workspaceRuntimeServices.ExternalTargetPathRegistry);
        var spreadsheetPlugin = new WorkspaceSpreadsheetRuntimePlugin(
            spreadsheetDocumentService,
            workspaceRoot,
            physicalPathPolicyFactory,
            effectiveWorkspaceScope,
            workspaceToolAccess,
            workspaceRuntimeServices.ExternalTargetPathRegistry);
        var skillBuilder = new SkillCapabilityBuilder(
            workspaceRoot,
            physicalPathPolicyFactory,
            capabilityDependencies.RegisteredCapabilityServices,
            capabilityDependencies.LoggerFactory);
        var contextBuilder = new ContextCapabilityBuilder(
            workspaceRoot,
            effectiveWorkspaceScope,
            physicalPathPolicyFactory,
            WorkspacePathScopeContribution.Resolve(effectiveWorkspaceScope, capabilityDependencies.WorkspacePathContributors));
        var contextContributors = capabilityDependencies.ContextContributors;
        var mcpBuilder = new McpCapabilityBuilder(
            capabilityDependencies.McpClientFactory,
            capabilityDependencies.SecretRuntimeResolver,
            workspaceRoot,
            effectiveWorkspaceScope,
            workspaceRuntimeServices,
            physicalPathPolicyFactory,
            providerCredentialService,
            descriptorCatalog.ResolveCatalogOperationClassifications,
            RuntimeCapabilityDescriptorCatalog.ResolveMcpServerKey,
            RuntimeCapabilityDescriptorCatalog.ResolveCapabilityDisplayName,
            RuntimeCapabilityDescriptorCatalog.ResolveCapabilityDescription,
            RuntimeCapabilityDescriptorCatalog.ResolveMcpAllowedTools,
            RuntimeCapabilityDescriptorCatalog.ResolveMcpApprovalMode,
            RuntimeCapabilityDescriptorCatalog.ResolveMcpTimeout,
            RuntimeCapabilityDescriptorCatalog.ResolveCatalogTags,
            RuntimeCapabilityDescriptorCatalog.ResolveMcpMessageFraming,
            capabilityDependencies.WorkspacePathContributors);
        var fileSkillExecutionPolicies = skillBuilder.ResolveScriptExecutionPolicies(capabilities);
        var toolBuilder = new ToolCapabilityBuilder(
            capabilityDependencies.RegisteredCapabilityServices,
            workspaceRoot,
            effectiveWorkspaceScope,
            providerCredentialService,
            filesystemPlugin,
            workspacePlugin,
            spreadsheetPlugin,
            presentationPlugin,
            workspaceRuntimeServices.CommandExecutionService,
            workspaceToolAccess,
            fileSkillExecutionPolicies,
            physicalPathPolicyFactory,
            capabilityAccessPlan);

        return new RuntimeCapabilityComposition(
            new RuntimeCapabilityState(),
            agentConfiguration,
            skillBuilder,
            contextBuilder,
            contextContributors,
            runtimeToolProviders,
            mcpBuilder,
            toolBuilder,
            capabilityAccessPlan,
            workspaceToolAccess,
            configuredWorkspaceToolAccess) {
            PublishedOutputCommands = workspaceRuntimeServices.CommandExecutionService is CanDoItAll.AgentFramework.Runtime.Abstractions.IWorkspacePublishedOutputCommands commands
                ? new WorkspacePublishedOutputRuntime(commands, new WorkspaceRuntimeFileAccessGuard(workspaceRoot, physicalPathPolicyFactory, effectiveWorkspaceScope, workspaceToolAccess), workspaceToolAccess)
                : null
        };
    }

    private IReadOnlyList<RuntimeToolProviderRegistration> PrepareRuntimeToolProviders(
        AgentWorkspaceToolAccessSettings workspaceToolAccess,
        AgentRuntimeContextIntent contextIntent) {
        return runtimeToolProviderComposer.ComposeRegistrations(capabilityDependencies.RuntimeToolProviders)
            .Select(registration => registration.Descriptor.AttachmentPhase == AgentRuntimeToolAttachmentPhase.ConfiguredWorkspace
                ? registration with {
                    ConfiguredWorkspacePolicy = registration.Provider.GetConfiguredWorkspacePolicy(workspaceToolAccess, contextIntent)
                        ?? throw new InvalidOperationException($"Configured provider '{registration.Descriptor.ProviderKey}' returned no capability policy.")
                }
                : registration)
            .ToArray();
    }

    private AgentRuntimeToolProviderContext? CreateAdmittedToolProviderContext(RuntimeCapabilityComposition composition, AgentDefinition agent,
        ProviderProfile provider, IReadOnlyList<CapabilityCatalogItem> capabilities, WorkspaceRuntimeServices workspace,
        AgentRuntimeContextIntent contextIntent, bool suppressApprovalRequirements, string runtimeSessionKey,
        AgentExecutionGovernanceSnapshot? governance, AgentToolSessionReference? admittedToolSession,
        AgentToolAdmissionSupport admissionSupport) {
        if (admittedToolSession is null || admissionSupport != AgentToolAdmissionSupport.Recoverable) {
            return null;
        }
        var purpose = ResolveContextPolicyKind(agent, suppressApprovalRequirements, contextIntent) switch {
            AgentRuntimeContextPolicyKind.InteractiveChat => AgentRuntimeToolProviderPurpose.InteractiveChat,
            AgentRuntimeContextPolicyKind.GovernedProcessAutomation => AgentRuntimeToolProviderPurpose.GovernedProcessAutomation,
            AgentRuntimeContextPolicyKind.AutoApprovedNonInteractive => AgentRuntimeToolProviderPurpose.AutoApprovedNonInteractive,
            AgentRuntimeContextPolicyKind.A2AEndpoint => AgentRuntimeToolProviderPurpose.A2AEndpoint,
            _ => throw new InvalidOperationException("The admitted workspace purpose is unsupported.")
        };
        return new AgentRuntimeToolProviderContext(agent, provider, capabilities, suppressApprovalRequirements,
            purpose, runtimeSessionKey, contextIntent with { WorkspaceScope = workspace.Scope.Scope },
            new Dictionary<string, string>()) {
            WorkspaceToolAccess = composition.WorkspaceToolAccess,
            Governance = governance,
            AdmittedToolSession = admittedToolSession,
            ToolAdmissionSupport = admissionSupport
        };
    }

    private void AttachWorkspaceResultDisclosure(RuntimeCapabilityComposition composition, WorkspaceRuntimeServices workspace,
        AgentRuntimeToolProviderContext? context) {
        if (context is null) {
            return;
        }
        var disclosure = new WorkspaceToolResultDisclosure(capabilityDependencies.WorkspaceToolResultSource, context, workspace,
            physicalPathPolicyFactory, (held, toolName) => {
                var configured = AgentWorkspaceToolAccessMetadata.Read(held.Agent.ConfigurationJson);
                var currentAccess = ResolveWorkspaceToolAccessForRuntime(configured);
                var assigned = held.Agent.Capabilities.Select(item => item.CapabilityId).ToHashSet();
                var currentCapabilities = held.Capabilities.Where(item => assigned.Contains(item.Id))
                    .Where(item => !AgentCapabilityRequirementEvaluator.IsRetiredCapability(item))
                    .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                var plan = capabilityAccessPlanner.CreateRuntimeCapabilityAccessPlan(held.Agent, currentCapabilities,
                    currentAccess, context.ContextIntent, PrepareRuntimeToolProviders(configured, context.ContextIntent));
                if (WorkspaceValidationToolProvider.Owns(toolName)) {
                    return currentAccess.CanRunValidationCommands && plan.InitialAllowedCapabilities.Any(capability => capability.RuntimeToolName?.Value == toolName) ? currentAccess : null;
                }
                return composition.ToolBuilder.CreateWorkspaceToolsForDisclosure(currentAccess, plan, currentCapabilities)
                    .Any(tool => tool.Name == toolName) ? currentAccess : null;
            });
        for (var index = 0; index < composition.State.Tools.Count; index++) {
            if (composition.State.Tools[index] is not AIFunction function ||
                    !(ToolContractCatalog.WorkspaceToolNames.Contains(function.Name) || WorkspaceValidationToolProvider.Owns(function.Name))) {
                continue;
            }
            var metadataIndex = composition.State.RuntimeToolMetadata.FindIndex(item => item.ToolName == function.Name);
            var metadata = metadataIndex >= 0 ? composition.State.RuntimeToolMetadata[metadataIndex]
                : WorkspaceToolSet.CreateResultMetadata(function, composition.State.ToolPolicies);
            metadata = metadata with { AuthorizeResultDisclosureAsync = disclosure.AuthorizeAsync };
            if (metadataIndex >= 0) {
                composition.State.RuntimeToolMetadata[metadataIndex] = metadata;
            } else {
                composition.State.RuntimeToolMetadata.Add(metadata);
            }
            composition.State.Tools[index] = disclosure.Wrap(function);
        }
    }

    private void RecordCompositionMetric(string stage, TimeSpan elapsed)
    {
        compositionMetrics.Record(new MafRuntimeCompositionMeasurement(
            stage,
            elapsed,
            nameof(RuntimeCapabilityComposer)));
    }

    private static AgentWorkspaceToolAccessSettings ResolveWorkspaceToolAccessForRuntime(
        AgentWorkspaceToolAccessSettings configured) {
        var overrideProfile = WorkspaceExecutionAuditContext.Current?.WorkspaceToolProfileOverride;
        if (!overrideProfile.HasValue)
        {
            return AgentWorkspaceToolAccessMetadata.Normalize(configured);
        }

        var processProfile = AgentWorkspaceToolAccessProfiles.CreateSettings(overrideProfile.Value);
        processProfile.AllowedExternalTargetAliases = configured.AllowedExternalTargetAliases.ToList();
        // The environment permission is the agent's own trust decision, not part of a tool profile.
        processProfile.CanScriptsReadEnvironment = configured.CanScriptsReadEnvironment;

        return AgentWorkspaceToolAccessMetadata.Normalize(processProfile);
    }

    private Task AttachWorkspaceMemoryAsync(
        RuntimeCapabilityComposition composition,
        AgentDefinition agent,
        IReadOnlyList<AgentMemoryRecord> memory,
        Func<ExecutionState, string, string, Task> progressCallback)
    {
        if (memory.Count == 0)
        {
            return Task.CompletedTask;
        }

        var memoryAccess = AgentMemoryAccessMetadata.Read(agent.ConfigurationJson);
        composition.State.ContextSources.Add(AgentRuntimeContextManifestSource.Excluded(
            AgentRuntimeContextSourceCategories.Memory,
            "workspace-memory",
            memoryAccess.InvocationMode == AgentMemoryInvocationMode.Disabled
                ? "agent memory invocation is disabled; legacy workspace memory injection is not permitted"
                : "generic agent memory provider invocation owns memory context for this run"));
        return Task.CompletedTask;
    }

    private async Task AttachContextContributorsAsync(
        RuntimeCapabilityComposition composition,
        AgentDefinition agent,
        ProviderProfile provider,
        Func<ExecutionState, string, string, Task> progressCallback,
        bool suppressApprovalRequirements,
        WorkspaceScopeDescriptor contextWorkspaceScope,
        AgentRuntimeContextIntent contextIntent)
    {
        if (composition.ContextContributors.Count == 0)
        {
            return;
        }

        var duplicateContributorIds = composition.ContextContributors
            .GroupBy(contributor => contributor.Descriptor.Id)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key.Value)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
        if (duplicateContributorIds.Count > 0)
        {
            throw new InvalidOperationException($"Agent context contributor id(s) must be unique: {string.Join(", ", duplicateContributorIds)}.");
        }

        var enabledContributors = composition.ContextContributors
            .Where(contributor => contributor.Descriptor.Enabled)
            .OrderBy(contributor => contributor.Descriptor.Order)
            .ThenBy(contributor => contributor.Descriptor.Id.Value, StringComparer.Ordinal)
            .ToList();
        if (enabledContributors.Count == 0)
        {
            return;
        }

        var policy = new AgentContextContributionPolicy(
            MapContextContributionExecutionMode(ResolveContextPolicyKind(agent, suppressApprovalRequirements, contextIntent)),
            suppressApprovalRequirements,
            contextWorkspaceScope);

        foreach (var contributor in enabledContributors)
        {
            composition.State.ContextSources.Add(AgentRuntimeContextManifestSource.Included(
                AgentRuntimeContextSourceCategories.ContextContributor,
                contributor.Descriptor.Id.Value,
                "enabled registered context contributor",
                1));
            composition.State.ContextProviders.Add(new MafAgentContextContributionProvider(
                contributor,
                agent,
                provider,
                policy,
                contextIntent,
                composition.State.ContextContributionTraceCollector));
        }

        await progressCallback(
            ExecutionState.Preparing,
            "Context contributors",
            $"Attached {enabledContributors.Count} registered agent context contributor(s) in deterministic order.");
    }

    private async Task AttachSkillsAsync(
        RuntimeCapabilityComposition composition,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        Func<ExecutionState, string, string, Task> progressCallback,
        bool suppressApprovalRequirements,
        AgentRuntimeToolProviderContext? admittedContext)
    {
        var skillRoots = composition.SkillBuilder.ResolveSkillRoots(capabilities, composition.AgentConfiguration);
        var originalSkillIds = capabilities.Where(item => item.Kind == CapabilityKind.Skill).Select(item => item.Id).ToHashSet();
        AgentToolSemanticDigest CurrentConfiguration(IAgentWorkspaceToolResultReadLease held, bool readOnly) {
            var configured = AgentWorkspaceToolAccessMetadata.Read(held.Agent.ConfigurationJson);
            var access = ResolveWorkspaceToolAccessForRuntime(configured);
            var assigned = held.Agent.Capabilities.Select(item => item.CapabilityId).ToHashSet();
            var currentCapabilities = held.Capabilities.Where(item => assigned.Contains(item.Id))
                .Where(item => !AgentCapabilityRequirementEvaluator.IsRetiredCapability(item))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            var plan = capabilityAccessPlanner.CreateRuntimeCapabilityAccessPlan(held.Agent, currentCapabilities,
                access, admittedContext!.ContextIntent, PrepareRuntimeToolProviders(configured, admittedContext!.ContextIntent));
            var configuration = MafRuntimeJson.DeserializeConfiguration<AgentRuntimeConfiguration>(held.Agent.ConfigurationJson)
                ?? new AgentRuntimeConfiguration();
            var retained = plan.AllowedCatalogCapabilities.Where(item => originalSkillIds.Contains(item.Id)).ToArray();
            var roots = composition.SkillBuilder.ResolveSkillRoots(retained, configuration);
            return readOnly ? MafSkillResultDisclosure.ConfigurationDigest(configuration, retained, roots, access)
                : MafSkillSourcePreparation.ConfigurationDigest(configuration, retained, roots, access);
        }
        MafSkillResultDisclosure? resultDisclosure = admittedContext is null ? null : new(
            capabilityDependencies.WorkspaceToolResultSource, admittedContext, workspaceRoot,
            admittedContext.ContextIntent.WorkspaceScope ?? throw MafContextToolSourceContract.MissingSource(),
            MafSkillResultDisclosure.ConfigurationDigest(composition.AgentConfiguration, capabilities, skillRoots, composition.WorkspaceToolAccess),
            held => CurrentConfiguration(held, readOnly: true), physicalPathPolicyFactory);
        MafSkillSourcePreparation? sourcePreparation = admittedContext is null ? null : new(
            capabilityDependencies.WorkspaceToolResultSource, admittedContext, workspaceRoot,
            admittedContext.ContextIntent.WorkspaceScope ?? throw MafContextToolSourceContract.MissingSource(),
            MafSkillSourcePreparation.ConfigurationDigest(composition.AgentConfiguration, capabilities, skillRoots, composition.WorkspaceToolAccess),
            held => CurrentConfiguration(held, readOnly: false)) { ResultDisclosure = resultDisclosure };
        var inlineSkills = composition.SkillBuilder.ResolveInlineSkills(capabilities, sourcePreparation is null
            ? null : (skill, capability) => MafPreparedSkill.Inline(skill, capability, sourcePreparation));
        var serviceSkills = composition.SkillBuilder.ResolveRegisteredSkills(capabilities, sourcePreparation is null
            ? null : (skill, capability) => MafPreparedSkill.Registered(skill, capability, sourcePreparation));

        if (skillRoots.Count == 0 && inlineSkills.Count == 0 && serviceSkills.Count == 0)
        {
            return;
        }

        var requiresSkillScriptApproval =
            !suppressApprovalRequirements &&
            capabilities.Any(composition.SkillBuilder.RequiresSkillScriptApproval);

        var skillsBuilder = new AgentSkillsProviderBuilder()
            .UseFileScriptRunner(composition.ToolBuilder.RunSkillScriptAsync)
            .UseOptions(options =>
            {
                options.DisableLoadSkillApproval = true;
                options.DisableReadSkillResourceApproval = true;
                options.DisableRunSkillScriptApproval = !requiresSkillScriptApproval;
            });

        foreach (var skillRoot in skillRoots)
        {
            if (sourcePreparation is null) {
                skillsBuilder.UseFileSkill(skillRoot);
            } else {
                skillsBuilder.UseSource(new MafPreparedSkillsSource(
                    new AgentFileSkillsSource(skillRoot, composition.ToolBuilder.RunSkillScriptAsync), skillRoot, sourcePreparation));
            }
        }

        if (inlineSkills.Count > 0)
        {
            skillsBuilder.UseSkills(inlineSkills);
        }

        if (serviceSkills.Count > 0)
        {
            skillsBuilder.UseSkills(serviceSkills);
        }

        if (requiresSkillScriptApproval)
        {
            composition.State.HasApprovalTools = true;
        }

        composition.State.ContextSources.Add(AgentRuntimeContextManifestSource.Included(
            AgentRuntimeContextSourceCategories.Skills,
            "agent-skills-provider",
            "agent capabilities or configuration resolved skills for this run",
            skillRoots.Count + inlineSkills.Count + serviceSkills.Count,
            skillRoots.Sum(path => path.Length)));
        if (sourcePreparation is not null) {
            skillsBuilder.UseFilter((skill, _) => sourcePreparation.Observe(skill));
        }
        var skillsProvider = skillsBuilder.Build();
        if (admittedContext is not null) {
            var registration = new MafContextToolRegistration([
                new(AgentSkillsProvider.LoadSkillToolName, false),
                new(AgentSkillsProvider.ReadSkillResourceToolName, false),
                new(AgentSkillsProvider.RunSkillScriptToolName, requiresSkillScriptApproval)
            ], sourcePreparation, resultDisclosure!.AuthorizeAsync);
            composition.State.ContextToolRegistrations.Add(registration);
            var provider = new MafSkillsContextProvider(skillsProvider, registration);
            composition.State.ContextProviders.Add(provider);
            composition.State.Disposables.Add(provider);
        } else {
            composition.State.ContextProviders.Add(skillsProvider);
        }
        composition.State.FrameworkToolNames.Add(AgentToolInvocationPolicyMetadata.LoadSkill);
        composition.State.FrameworkToolNames.Add(AgentToolInvocationPolicyMetadata.ReadSkillResource);
        composition.State.FrameworkToolNames.Add(AgentToolInvocationPolicyMetadata.RunSkillScript);
        await progressCallback(
            ExecutionState.Preparing,
            "Skills",
            $"Loaded {skillRoots.Count} file skill root(s), {inlineSkills.Count} inline skill(s), and {serviceSkills.Count} DI-provided skill(s) through AgentSkillsProvider.");
    }

    private async Task AttachCatalogCapabilitiesAsync(
        RuntimeCapabilityComposition composition,
        AgentDefinition agent,
        ProviderProfile provider,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        Func<ExecutionState, string, string, Task> progressCallback,
        CancellationToken cancellationToken,
        bool suppressApprovalRequirements)
    {
        foreach (var capability in capabilities)
        {
            if (composition.ToolBuilder.IsWorkspaceToolCapability(capability))
            {
                var participated = agent.Permissions.CanUseTools &&
                                   composition.ToolBuilder.CanWorkspaceToolCapabilityParticipate(
                                       capability,
                                       capabilities);
                RecordWorkspaceCatalogCapabilitySource(
                    composition.State,
                    capability,
                    participated);
                continue;
            }

            await AttachCapabilityAsync(
                composition,
                capability,
                agent,
                provider,
                progressCallback,
                cancellationToken,
                suppressApprovalRequirements);
        }
    }

    private async Task AttachConfiguredWorkspaceToolsAsync(
        RuntimeCapabilityComposition composition,
        AgentDefinition agent,
        IReadOnlyList<CapabilityCatalogItem> effectiveCapabilities,
        Func<ExecutionState, string, string, Task> progressCallback,
        bool suppressApprovalRequirements)
    {
        if (!agent.Permissions.CanUseTools)
        {
            return;
        }

        var tools = composition.ToolBuilder.CreateWorkspaceTools(
            effectiveCapabilities,
            suppressApprovalRequirements);
        if (tools.Count == 0)
        {
            composition.State.ContextSources.Add(AgentRuntimeContextManifestSource.Excluded(
                AgentRuntimeContextSourceCategories.WorkspaceTools,
                "configured-workspace-tools",
                "agent settings, catalog capabilities, or process context profile selected no workspace tools"));
            return;
        }

        composition.State.Tools.AddRange(tools);
        composition.State.RuntimeToolMetadata.AddRange(WorkspaceToolSet.CreateRecoveryMetadata(tools));
        composition.State.ContextSources.Add(AgentRuntimeContextManifestSource.Included(
            AgentRuntimeContextSourceCategories.WorkspaceTools,
            "configured-workspace-tools",
            "workspace tools composed once from agent settings, catalog capabilities, and context policy",
            tools.Count,
            MafContextManifestBuilder.EstimateToolSchemaChars(tools)));
        composition.State.HasApprovalTools |= tools.Any(tool => tool is ApprovalRequiredAIFunction);
        var overrideProfile = WorkspaceExecutionAuditContext.Current?.WorkspaceToolProfileOverride;
        var profileSuffix = overrideProfile.HasValue
            ? $" Process dispatch override profile: {AgentWorkspaceToolAccessProfiles.GetProfileKey(overrideProfile.Value)}."
            : string.Empty;
        await progressCallback(
            ExecutionState.Preparing,
            "Workspace tools",
            "Attached workspace and storage tools from the unified agent-settings, catalog, and context-policy composition." + profileSuffix);
    }

    private async Task AttachA2ARemoteAgentToolsAsync(
        RuntimeCapabilityComposition composition,
        AgentDefinition agent,
        Func<ExecutionState, string, string, Task> progressCallback,
        CancellationToken cancellationToken,
        bool suppressApprovalRequirements)
    {
        if (!agent.Permissions.CanUseTools ||
            !agent.Permissions.CanAskOtherAgents)
        {
            return;
        }

        var settings = AgentA2AMetadata.Read(agent.ConfigurationJson);
        var endpoints = settings.RemoteEndpoints
            .Where(endpoint => endpoint.Enabled && endpoint.ExposeSkillsAsTools)
            .ToList();
        if (endpoints.Count == 0)
        {
            return;
        }

        var validation = AgentA2AMetadata.Validate(settings);
        if (!validation.Succeeded)
        {
            throw new InvalidOperationException("Agent A2A configuration is invalid: " + string.Join(" ", validation.Errors));
        }

        var factory = new A2ARemoteAgentToolFactory(
            capabilityDependencies.A2AConfiguration,
            capabilityDependencies.LoggerFactory);
        var result = await factory.CreateSkillToolsAsync(endpoints, cancellationToken);
        var approvalRequired = agent.Permissions.RequiresApprovalForExternalCalls;
        var tools = ApplyApprovalRequirement(
                result.Tools,
                approvalRequired,
                suppressApprovalRequirements)
            .ToList();

        composition.State.Tools.AddRange(tools);
        composition.State.ContextSources.Add(AgentRuntimeContextManifestSource.Included(
            AgentRuntimeContextSourceCategories.A2ARemoteAgents,
            "a2a-remote-agent-tools",
            "enabled A2A remote endpoints exposed skills as tools",
            tools.Count,
            MafContextManifestBuilder.EstimateToolSchemaChars(tools)));
        composition.State.Disposables.AddRange(result.Disposables);
        composition.State.HasApprovalTools |= !suppressApprovalRequirements && approvalRequired;
        await progressCallback(
            ExecutionState.Preparing,
            "A2A",
            $"Attached {tools.Count} A2A skill tool(s) from {endpoints.Count} configured remote endpoint(s).");
    }

    private async Task AttachCapabilityAsync(
        RuntimeCapabilityComposition composition,
        CapabilityCatalogItem capability,
        AgentDefinition agent,
        ProviderProfile provider,
        Func<ExecutionState, string, string, Task> progressCallback,
        CancellationToken cancellationToken,
        bool suppressApprovalRequirements)
    {
        if (await TrySkipUnsupportedProviderNativeCapabilityAsync(capability, provider, progressCallback))
        {
            return;
        }

        switch (capability.Kind)
        {
            case CapabilityKind.Tool:
                var tools = composition.ToolBuilder.CreateTools(capability, provider, agent, suppressApprovalRequirements);
                foreach (var tool in tools)
                {
                    composition.State.Tools.Add(tool);
                }

                composition.State.RuntimeToolMetadata.AddRange(WorkspaceToolSet.CreateRecoveryMetadata(tools));
                RecordCatalogCapabilitySource(composition.State, capability, tools.Count, MafContextManifestBuilder.EstimateToolSchemaChars(tools));
                composition.State.HasApprovalTools |= composition.ToolBuilder.CapabilityHasApprovalTools(capability, suppressApprovalRequirements);
                break;
            case CapabilityKind.Plugin:
                var pluginTools = composition.ToolBuilder.CreatePluginTools(capability, provider, agent, suppressApprovalRequirements);
                foreach (var tool in pluginTools)
                {
                    composition.State.Tools.Add(tool);
                }

                RecordCatalogCapabilitySource(composition.State, capability, pluginTools.Count, MafContextManifestBuilder.EstimateToolSchemaChars(pluginTools));
                composition.State.HasApprovalTools |= !suppressApprovalRequirements
                    && DeserializeConfiguration<PluginCapabilityConfiguration>(capability.ConfigurationJson)?.ApprovalRequired == true;
                break;
            case CapabilityKind.McpServer:
                await composition.McpBuilder.AddMcpToolsAsync(
                    composition.State,
                    capability,
                    agent,
                    provider,
                    progressCallback,
                    cancellationToken,
                    suppressApprovalRequirements);
                break;
            case CapabilityKind.Rag:
                var ragProviderAdded = composition.ContextBuilder.AddRagProvider(
                    composition.State,
                    capability,
                    composition.AgentConfiguration);
                RecordCatalogCapabilitySource(
                    composition.State,
                    capability,
                    ragProviderAdded ? 1 : 0,
                    ragProviderAdded ? capability.Description.Length : 0);
                break;
            case CapabilityKind.AiContext:
                composition.ContextBuilder.AddConfiguredAiContextProvider(composition.State, capability);
                RecordCatalogCapabilitySource(composition.State, capability, 1, capability.Description.Length);
                break;
            case CapabilityKind.Memory:
                throw LegacyMemoryCapabilityPolicy.CreateException(capability.Name);
        }
    }

    private static void RecordCatalogCapabilitySource(
        RuntimeCapabilityState state,
        CapabilityCatalogItem capability,
        int itemCount,
        int estimatedChars)
    {
        if (itemCount <= 0)
        {
            state.ContextSources.Add(AgentRuntimeContextManifestSource.Excluded(
                AgentRuntimeContextSourceCategories.CatalogCapability,
                capability.Key,
                $"catalog capability '{capability.Name}' produced no runtime context or tools"));
            return;
        }

        state.ContextSources.Add(AgentRuntimeContextManifestSource.Included(
            AgentRuntimeContextSourceCategories.CatalogCapability,
            capability.Key,
            $"catalog capability '{capability.Name}' attached runtime context or tools",
            itemCount,
            estimatedChars));
    }

    private static void RecordWorkspaceCatalogCapabilitySource(
        RuntimeCapabilityState state,
        CapabilityCatalogItem capability,
        bool participated)
    {
        if (!participated)
        {
            state.ContextSources.Add(AgentRuntimeContextManifestSource.Excluded(
                AgentRuntimeContextSourceCategories.CatalogCapability,
                capability.Key,
                $"catalog workspace declaration '{capability.Name}' was disabled or could not participate in the effective workspace tool composition"));
            return;
        }

        state.ContextSources.Add(AgentRuntimeContextManifestSource.Included(
            AgentRuntimeContextSourceCategories.CatalogCapability,
            capability.Key,
            $"catalog workspace declaration '{capability.Name}' participated in the unified workspace tool composition",
            itemCount: 1,
            estimatedChars: capability.Description.Length));
    }

    private static async Task<bool> TrySkipUnsupportedProviderNativeCapabilityAsync(
        CapabilityCatalogItem capability,
        ProviderProfile provider,
        Func<ExecutionState, string, string, Task> progressCallback)
    {
        if (capability.Kind == CapabilityKind.Tool)
        {
            var configuration = DeserializeConfiguration<BuiltInToolConfiguration>(capability.ConfigurationJson) ?? new BuiltInToolConfiguration();
            var toolKey = configuration.Tool ?? capability.Key;
            if (ProviderNativeToolKeys.TryResolveFamily(toolKey, out var family))
            {
                var support = ProviderFeatureService.GetNativeToolSupport(provider, family);
                if (!support.IsSupported)
                {
                    await progressCallback(
                        ExecutionState.Preparing,
                        "Capability compatibility",
                        $"Skipping capability '{capability.Name}' for provider '{provider.Name}'. {support.Summary} {support.Remediation}");
                    return true;
                }
            }
        }
        else if (capability.Kind == CapabilityKind.McpServer)
        {
            var configuration = DeserializeConfiguration<McpCapabilityConfiguration>(capability.ConfigurationJson);
            if (configuration?.Hosted == true)
            {
                var support = ProviderFeatureService.GetNativeToolSupport(provider, ProviderNativeToolFamily.HostedMcpServer);
                if (!support.IsSupported)
                {
                    await progressCallback(
                        ExecutionState.Preparing,
                        "Capability compatibility",
                        $"Skipping capability '{capability.Name}' for provider '{provider.Name}'. {support.Summary} {support.Remediation}");
                    return true;
                }
            }
        }

        return false;
    }

    private async Task AttachCompactionAsync(
        RuntimeCapabilityComposition composition,
        AgentDefinition agent,
        Func<ExecutionState, string, string, Task> progressCallback,
        bool suppressApprovalRequirements,
        AgentRuntimeContextIntent contextIntent)
    {
        var decision = ResolveCompactionDecision(
            agent,
            composition.AgentConfiguration,
            suppressApprovalRequirements,
            contextIntent);
        if (!decision.ShouldAttachCompaction)
        {
            composition.State.ContextSources.Add(AgentRuntimeContextManifestSource.Excluded(
                AgentRuntimeContextSourceCategories.Compaction,
                "microsoft-agent-framework-compaction",
                decision.Message));
            await progressCallback(
                ExecutionState.Preparing,
                "Compaction",
                decision.Message);
            return;
        }

        composition.State.ContextProviders.Add(CreateCompactionProvider(composition.AgentConfiguration));
        composition.State.ContextSources.Add(AgentRuntimeContextManifestSource.Included(
            AgentRuntimeContextSourceCategories.Compaction,
            "microsoft-agent-framework-compaction",
            decision.Message,
            1));
        await progressCallback(
            ExecutionState.Preparing,
            "Compaction",
            $"Attached Microsoft Agent Framework compaction for {decision.PolicyKind} context with defaults of {DefaultCompactionSlidingWindowTurns} turns, {DefaultCompactionTruncationTokenLimit} tokens, and {DefaultToolCompactionMessageThreshold} tool messages unless overridden by agent configuration.");
    }

    private static RuntimeCompactionDecision ResolveCompactionDecision(
        AgentDefinition agent,
        AgentRuntimeConfiguration configuration,
        bool suppressApprovalRequirements,
        AgentRuntimeContextIntent contextIntent)
    {
        var policyKind = ResolveContextPolicyKind(agent, suppressApprovalRequirements, contextIntent);
        if (configuration.EnableCompaction.HasValue)
        {
            if (configuration.EnableCompaction.Value)
            {
                if (policyKind == AgentRuntimeContextPolicyKind.GovernedProcessAutomation)
                {
                    return RuntimeCompactionDecision.Skip(
                        policyKind,
                        "Skipped Microsoft Agent Framework compaction for governed process automation even though the agent requested compaction. Process-step prompts carry required artifact paths and tool-evidence rules, so they must not be summarized before the run starts.");
                }

                if (policyKind == AgentRuntimeContextPolicyKind.AutoApprovedNonInteractive)
                {
                    return RuntimeCompactionDecision.Skip(
                        policyKind,
                        "Skipped Microsoft Agent Framework compaction for auto-approved non-interactive execution even though the agent requested compaction. Compaction is optional and must not block unattended tool continuations before the agent session starts.");
                }

                return RuntimeCompactionDecision.Attach(
                    policyKind,
                    "Agent configuration explicitly enabled Microsoft Agent Framework compaction.");
            }

            return RuntimeCompactionDecision.Skip(
                policyKind,
                "Skipped Microsoft Agent Framework compaction because agent configuration explicitly disabled it.");
        }

        if (policyKind == AgentRuntimeContextPolicyKind.GovernedProcessAutomation)
        {
            return RuntimeCompactionDecision.Skip(
                policyKind,
                "Skipped Microsoft Agent Framework compaction for governed process automation. Process-step prompts are bounded and include required artifact paths, so compaction must not trim evidence context before the agent session starts.");
        }

        if (policyKind == AgentRuntimeContextPolicyKind.AutoApprovedNonInteractive)
        {
            return RuntimeCompactionDecision.Skip(
                policyKind,
                "Skipped Microsoft Agent Framework compaction for auto-approved non-interactive execution. Compaction is optional and must not block unattended runs before the agent session starts.");
        }

        if (agent.ChatHistoryMode == AgentChatHistoryMode.FrameworkManaged ||
            agent.Workload is AgentWorkloadKind.Programming or AgentWorkloadKind.Research)
        {
            return RuntimeCompactionDecision.Attach(
                policyKind,
                "Default context policy enables Microsoft Agent Framework compaction for framework-managed, programming, and research histories.");
        }

        return RuntimeCompactionDecision.Skip(
            policyKind,
            $"Skipped Microsoft Agent Framework compaction because the {policyKind} context policy does not require it for workload '{agent.Workload}'.");
    }

    private static AgentRuntimeContextPolicyKind ResolveContextPolicyKind(
        AgentDefinition agent,
        bool suppressApprovalRequirements,
        AgentRuntimeContextIntent contextIntent)
    {
        if (IsGovernedProcessAutomationRun() ||
            contextIntent.IsGovernedProcessStep ||
            contextIntent.Purpose == AgentRuntimeContextPurpose.GovernedProcessAutomation)
        {
            return AgentRuntimeContextPolicyKind.GovernedProcessAutomation;
        }

        var explicitPolicyKind = contextIntent.Purpose switch
        {
            AgentRuntimeContextPurpose.InteractiveChat => AgentRuntimeContextPolicyKind.InteractiveChat,
            AgentRuntimeContextPurpose.AutoApprovedNonInteractive => AgentRuntimeContextPolicyKind.AutoApprovedNonInteractive,
            AgentRuntimeContextPurpose.A2AEndpoint => AgentRuntimeContextPolicyKind.A2AEndpoint,
            AgentRuntimeContextPurpose.Unspecified => (AgentRuntimeContextPolicyKind?)null,
            _ => throw new ArgumentOutOfRangeException(
                nameof(contextIntent),
                contextIntent.Purpose,
                "Runtime context purpose is not supported.")
        };
        if (explicitPolicyKind.HasValue)
        {
            return explicitPolicyKind.Value;
        }

        if (suppressApprovalRequirements)
        {
            return AgentRuntimeContextPolicyKind.AutoApprovedNonInteractive;
        }

        var a2aSettings = AgentA2AMetadata.Read(agent.ConfigurationJson);
        return a2aSettings.Hosting.Enabled
            ? AgentRuntimeContextPolicyKind.A2AEndpoint
            : AgentRuntimeContextPolicyKind.InteractiveChat;
    }

    private static AgentContextExecutionMode MapContextContributionExecutionMode(AgentRuntimeContextPolicyKind policyKind)
        => policyKind switch
        {
            AgentRuntimeContextPolicyKind.GovernedProcessAutomation => AgentContextExecutionMode.GovernedProcessAutomation,
            AgentRuntimeContextPolicyKind.AutoApprovedNonInteractive => AgentContextExecutionMode.AutoApprovedNonInteractive,
            AgentRuntimeContextPolicyKind.A2AEndpoint => AgentContextExecutionMode.A2AEndpoint,
            AgentRuntimeContextPolicyKind.InteractiveChat => AgentContextExecutionMode.InteractiveChat,
            _ => AgentContextExecutionMode.InteractiveChat
        };

    internal static bool IsGovernedProcessAutomationRun()
    {
        var auditScope = WorkspaceExecutionAuditContext.Current;
        return auditScope is not null &&
               (!string.IsNullOrWhiteSpace(auditScope.ProcessRunId) ||
                !string.IsNullOrWhiteSpace(auditScope.ProcessStepId));
    }

    private static MafApprovalAwareCompactionProvider CreateCompactionProvider(AgentRuntimeConfiguration configuration)
    {
        var slidingWindowTurns = configuration.SlidingWindowTurns ?? DefaultCompactionSlidingWindowTurns;
        var truncationTokenLimit = configuration.TruncationTokenLimit ?? DefaultCompactionTruncationTokenLimit;
        var toolMessageThreshold = configuration.ToolCompactionMessageThreshold ?? DefaultToolCompactionMessageThreshold;

        var pipeline = new PipelineCompactionStrategy(
            new ToolResultCompactionStrategy(CompactionTriggers.MessagesExceed(toolMessageThreshold)),
            new SlidingWindowCompactionStrategy(CompactionTriggers.TurnsExceed(slidingWindowTurns)),
            new TruncationCompactionStrategy(CompactionTriggers.TokensExceed(truncationTokenLimit)));

        return new MafApprovalAwareCompactionProvider(pipeline);
    }

    /// <summary>
    /// SB10 replacement for the former silent first-wins tool deduplication. A tool name that is
    /// contributed more than once is legitimate only when every contribution is the same tool
    /// instance (the same tool object attached through more than one composition path); that
    /// narrow case collapses to one entry exactly as before. Distinct tools that collide on a
    /// name across capability sources now fail composition explicitly instead of one silently
    /// shadowing the other. Runtime tool providers are validated earlier by
    /// <see cref="RuntimeToolProviderComposer"/>, which rejects cross-provider collisions before
    /// the tools reach this list.
    /// </summary>
    internal static void ValidateComposedToolNames(List<AITool> tools)
    {
        var collisions = new List<string>();
        var deduplicated = new List<AITool>(tools.Count);
        foreach (var group in tools.GroupBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase))
        {
            var contributions = group.ToList();
            if (contributions.Skip(1).All(tool => ReferenceEquals(tool, contributions[0])))
            {
                deduplicated.Add(contributions[0]);
                continue;
            }

            collisions.Add(
                $"'{group.Key}' ({string.Join(" + ", contributions.Select(DescribeToolContribution))})");
        }

        if (collisions.Count > 0)
        {
            throw new InvalidOperationException(
                "Runtime capability composition produced conflicting tool names across capability sources: " +
                string.Join("; ", collisions) +
                ". Rename the colliding tool(s) or remove the duplicate capability so each tool name has exactly one owner.");
        }

        tools.Clear();
        tools.AddRange(deduplicated);
    }

    private static string DescribeToolContribution(AITool tool)
        => tool is ApprovalRequiredAIFunction
            ? $"{tool.GetType().Name} (approval-wrapped)"
            : tool.GetType().Name;

    private static IEnumerable<AITool> ApplyApprovalRequirement(
        IEnumerable<AITool> tools,
        bool approvalRequired,
        bool suppressApprovalRequirements = false)
    {
        if (!approvalRequired || suppressApprovalRequirements)
        {
            return tools;
        }

        return tools.Select(tool => tool is AIFunction function
            ? new ApprovalRequiredAIFunction(function)
            : tool);
    }

    private static ChatRole ParseChatRole(string? role)
    {
        if (string.Equals(role, nameof(ChatRole.User), StringComparison.OrdinalIgnoreCase))
        {
            return ChatRole.User;
        }

        if (string.Equals(role, nameof(ChatRole.Assistant), StringComparison.OrdinalIgnoreCase))
        {
            return ChatRole.Assistant;
        }

        return ChatRole.System;
    }

    private static TConfiguration? DeserializeConfiguration<TConfiguration>(string? json)
        where TConfiguration : class
        => MafRuntimeJson.DeserializeConfiguration<TConfiguration>(json);
}
