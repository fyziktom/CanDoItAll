using Microsoft.Extensions.Logging;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Editing;
using CanDoItAll.Infrastructure.Editing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using CanDoItAll.Agents.Storage;
using CanDoItAll.Memory.SourceGateway;
using CanDoItAll.AgentFramework.Capabilities.Abstractions;
using CanDoItAll.AgentFramework.Capabilities.Access;
using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AgentFramework.WorkflowExecutors.Standard.Network;
using CanDoItAll.AgentFramework.Memory.DependencyInjection;
using CanDoItAll.AgentFramework.Mcp;
using CanDoItAll.AgentFramework.Mcp.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Persistence;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Runtime.Abstractions;
using CanDoItAll.AgentFramework.Tooling;
using CanDoItAll.AgentFramework.Tools;
using CanDoItAll.AgentFramework.Tools.Abstractions;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.AgentFramework.Usage;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Git;
using CanDoItAll.Modules.AgentFramework.Hosting;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace;
using CanDoItAll.Conversations.Shell;
using CanDoItAll.SharedKernel;
using CanDoItAll.SharedKernel.Streaming;
using CanDoItAll.SharedProviders.Abstractions;
using CanDoItAll.Tools.Documents;
using CanDoItAll.AgentFramework.Workflows.Templates;
using CanDoItAll.Memory.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Modules.AgentFramework;

public static class AgentFrameworkModuleServiceCollectionExtensions
{
    public static IServiceCollection AddAgentFrameworkModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddScoped<RemoteTemplatePublicationStore>();
        services.TryAddScoped<ILlmChatSharingReader>(provider => provider.GetRequiredService<RemoteTemplatePublicationStore>());
        services.TryAddScoped<RemoteTemplateProviderCatalog>();
        services.TryAddScoped<RemoteSimpleChatPublisher>();
        services.TryAddScoped<RemoteWorkflowCatalog>();
        services.AddPooledDbContextFactory<AgentProjectAccessDbContext>((provider, options) => {
            AppDbContextOptionsConfigurator.Configure(options, provider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile);
        });
        services.AddPooledDbContextFactory<AgentHistoryDbContext>((provider, options) => {
            AppDbContextOptionsConfigurator.Configure(options, provider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile);
        });
        services.AddPooledDbContextFactory<WorkflowDbContext>((provider, options) => {
            AppDbContextOptionsConfigurator.Configure(options, provider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile);
        });
        services.AddSingleton(AgentProjectAccessClaimOptions.Default);
        services.AddConversationShell();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectTransferTargetStateParticipant,
            AgentFrameworkProjectTransferTargetStateParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectDeletionParticipant,
            AgentProjectStructureAccessDeletionParticipant>());
        ArgumentNullException.ThrowIfNull(configuration);
        var backgroundWorkersEnabled = LocalRuntimeHostedWorkerPolicy.AreBackgroundHostedWorkersEnabled(
            configuration[LocalRuntimeHostedWorkerPolicy.LaneKindConfigurationKey],
            configuration["LaneKind"]);

        services.AddOptions<ProcessEnvironmentOptions>()
            .Bind(configuration.GetSection(ProcessEnvironmentOptions.SectionName));
        services.AddHostedService<ProcessEnvironmentSettingsInitializer>();
        services.AddOptions<ProcessMockAgentOptions>()
            .Bind(configuration.GetSection(ProcessMockAgentOptions.SectionName));
        services.AddOptions<WorkflowExampleCatalogSeedOptions>()
            .Bind(configuration.GetSection(WorkflowExampleCatalogSeedOptions.SectionName));
        services.AddAgentFrameworkVoice();
        services.AddAgentFrameworkMemory();
        services.AddSingleton<IProviderProfileService, ProviderProfileService>();
        services.AddSingleton<ICapabilityProofService, CapabilityProofService>();
        services.AddSingleton<IAgentProviderCredentialResolver, SecretStoreAgentProviderCredentialResolver>();
        services.AddMafProviderRuntimeServices();
        services.AddDataProtection();
        services.TryAddSingleton<IExternalTargetPathRegistryFactory, ExternalTargetPathRegistryFactory>();
        services.TryAddScoped<IExternalTargetPathRegistry, ExternalTargetPathRegistry>();
        services.TryAddSingleton<IPhysicalFileSystemPathPolicyFactory, PhysicalFileSystemPathPolicyFactory>();
        services.TryAddScoped<IExternalProcessRunner, WorkspaceExternalProcessRunner>();
        services.TryAddScoped<IGitCommandExecutor, WorkspaceGitCommandExecutor>();
        services.TryAddScoped<IExternalProcessToolInvoker, ExternalProcessToolInvoker>();
        services.TryAddScoped<IExternalHttpToolInvoker, ExternalHttpToolInvoker>();
        services.TryAddScoped<IToolSetupTestService, ToolSetupTestService>();
        services.TryAddScoped<IMcpClientFactory, LocalStdioMcpClientFactory>();
        services.TryAddScoped<IMcpSetupTestService, McpSetupTestService>();
        services.TryAddScoped<ICapabilityAccessPolicyEvaluator, CapabilityAccessPolicyEvaluator>();
        services.TryAddScoped<IAgentCapabilitySetupFlowService, AgentCapabilitySetupFlowService>();
        services.TryAddSingleton<AgentConfigurationWriteContext>();
        services.TryAddSingleton<EditingChangeFeed>();
        services.TryAddScoped<IEditingUiAccess, UnavailableEditingUiAccess>();
        services.TryAddScoped<AgentConfigurationChanges>(provider => {
            var database = provider.GetRequiredService<ICanonicalRuntimeDatabase>();
            return new(provider.GetRequiredService<EditingChangeFeed>(),
                () => new(EditingScopeKind.Dataset, database.Profile.Profile.Id, database.Generation),
                provider.GetRequiredService<IEditingUiAccess>(), provider.GetRequiredService<AgentConfigurationWriteContext>(),
                provider.GetRequiredService<ILogger<EditingObservation>>());
        });
        services.AddScoped<IAgentCatalogMutationPolicy>(serviceProvider => new AgentProjectAccessCatalogPolicy(
            serviceProvider.GetRequiredService<ProjectWriteAdmissionService>(),
            serviceProvider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile.Profile.Id,
            serviceProvider.GetRequiredService<AgentConfigurationWriteContext>()));
        services.AddScoped<ISandboxWorkspaceStore>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            var changes = serviceProvider.GetRequiredService<AgentConfigurationChanges>();
            return new FileSandboxWorkspaceStore(workspaceRoot, scope, serviceProvider.GetRequiredService<IAgentCatalogMutationPolicy>(),
                changes.Publisher(changes.Scope));
        });
        services.TryAddScoped<ISandboxWorkspaceHistoricalReadStore>(serviceProvider => {
            var state = serviceProvider.GetRequiredService<IDatabaseRuntimeState>();
            return new CanonicalAgentHistoricalReadStore(
                serviceProvider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile,
                AgentHistoricalReceiptReviewService.RequireInitialized(state), state,
                serviceProvider.GetRequiredService<IOptions<StorageOptions>>(),
                serviceProvider.GetRequiredService<IHostEnvironment>());
        });
        services.TryAddScoped<IAgentUsageTotalsQueryService, AgentUsageTotalsQueryService>();
        services.TryAddScoped<IWorkspaceFileService>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            return new WorkspaceFileService(
                workspaceRoot,
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
                scope,
                serviceProvider.GetRequiredService<IExternalTargetPathRegistry>());
        });
        services.TryAddScoped<WorkspaceFileInspectionScopeFactory>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            return new WorkspaceFileInspectionScopeFactory(
                workspaceRoot,
                scope,
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
                serviceProvider.GetRequiredService<IExternalTargetPathRegistryFactory>());
        });
        services.TryAddScoped<IPluginWorkspaceFiles, PluginWorkspaceFiles>();
        services.TryAddScoped<IWorkspacePathResolutionService>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            return new WorkspacePathResolutionService(
                workspaceRoot,
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
                scope,
                serviceProvider.GetRequiredService<IExternalTargetPathRegistry>());
        });
        services.TryAddScoped<IWorkspaceProcessHost, LocalWorkspaceProcessHost>();
        services.TryAddScoped<IWorkspaceLongRunningProcessHost>(serviceProvider =>
            serviceProvider.GetRequiredService<IWorkspaceProcessHost>() as IWorkspaceLongRunningProcessHost
            ?? throw new InvalidOperationException(
                "The configured workspace process host does not implement managed process sessions."));
        services.TryAddScoped<IWorkspaceCommandExecutionService>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            return new WorkspaceCommandExecutionService(
                workspaceRoot,
                serviceProvider.GetRequiredService<IWorkspaceProcessHost>(),
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
                scope,
                serviceProvider.GetServices<IWorkspaceCommandReceiptLifecycleFactExtractor>(),
                serviceProvider.GetRequiredService<IExternalTargetPathRegistry>());
        });
        services.TryAddScoped<IWorkspaceExecutionRunProcessLeaseCleanupScopeFactory>(serviceProvider =>
            new WorkspaceExecutionRunProcessLeaseCleanupScopeFactory(
                serviceProvider.GetServices<IWorkspaceCommandReceiptLifecycleFactExtractor>().ToList(),
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
                serviceProvider.GetRequiredService<IExternalTargetPathRegistryFactory>()));
        services.TryAddScoped<IWorkspaceExecutionRunProcessLeaseCleaner>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            IPhysicalFileSystemPathPolicyFactory pathPolicyFactory =
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>();
            return new WorkspaceExecutionRunProcessLeaseCleaner(
                serviceProvider.GetRequiredService<ISandboxWorkspaceExecutionRunStore>(),
                new WorkspaceExecutionScope(
                    workspaceRoot,
                    scope,
                    rootCaseSensitivity: pathPolicyFactory.Create(workspaceRoot).CaseSensitivity),
                serviceProvider.GetRequiredService<IWorkspaceExecutionRunProcessLeaseCleanupScopeFactory>());
        });
        services.TryAddScoped<IWorkspaceDocumentMarkdownConverter, ManagedCodeMarkItDownDocumentMarkdownConverter>();
        services.TryAddScoped<IWorkspaceImageOperationService>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            return new WorkspaceImageOperationService(
                workspaceRoot,
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
                scope,
                serviceProvider.GetRequiredService<IExternalTargetPathRegistry>());
        });
        services.TryAddScoped<IWorkspaceArtifactToolService>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            return new WorkspaceArtifactToolService(
                workspaceRoot,
                serviceProvider.GetRequiredService<IWorkspaceCommandExecutionService>(),
                serviceProvider.GetRequiredService<IWorkspaceDocumentMarkdownConverter>(),
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
                scope,
                serviceProvider.GetRequiredService<IWorkspaceImageOperationService>(),
                serviceProvider.GetRequiredService<IExternalTargetPathRegistry>());
        });
        services.TryAddScoped<IWorkspaceRuntimeServicesFactory>(serviceProvider => new WorkspaceRuntimeServicesFactory(
            serviceProvider.GetServices<IWorkspaceCommandReceiptLifecycleFactExtractor>().ToList(),
            serviceProvider.GetService<IWorkspaceDocumentMarkdownConverter>() ?? new ManagedCodeMarkItDownDocumentMarkdownConverter(),
            serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
            serviceProvider.GetRequiredService<IExternalTargetPathRegistryFactory>(),
            serviceProvider.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()));
        services.TryAddScoped<MafAgentRuntime>(serviceProvider =>
        {
            var (workspaceRoot, scope) = ResolveCurrentWorkspaceScope(serviceProvider);
            return new MafAgentRuntime(workspaceRoot, serviceProvider, scope);
        });
        // SB18: the four narrow runtime ports resolve directly to the native MAF adapters exposed
        // by the same MafAgentRuntime composition (one adapter set per runtime scope). No broad
        // runtime interface or compatibility facade is constructed by production registrations.
        services.TryAddScoped<IAgentExecutionRuntime>(serviceProvider =>
            serviceProvider.GetRequiredService<MafAgentRuntime>().ExecutionPort);
        services.TryAddScoped<IAgentContinuationRuntime>(serviceProvider =>
            serviceProvider.GetRequiredService<MafAgentRuntime>().ContinuationPort);
        services.TryAddScoped<IProviderDiagnosticsRuntime>(serviceProvider =>
            serviceProvider.GetRequiredService<MafAgentRuntime>().DiagnosticsPort);
        services.TryAddScoped<IProviderModelAdministrationRuntime>(serviceProvider =>
            serviceProvider.GetRequiredService<MafAgentRuntime>().ModelAdministrationPort);
        services.TryAddScoped<IProviderDiagnosticsService>(serviceProvider => new ProviderDiagnosticsService(
            serviceProvider.GetRequiredService<IProviderDiagnosticsRuntime>(),
            serviceProvider.GetRequiredService<IProviderModelAdministrationRuntime>()));
        services.TryAddScoped<ISandboxWorkspaceExecutionRunStore>(serviceProvider =>
            (ISandboxWorkspaceExecutionRunStore)serviceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        services.TryAddScoped<ISandboxWorkspaceProcessRunPageStore>(serviceProvider =>
            (ISandboxWorkspaceProcessRunPageStore)serviceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        services.TryAddScoped<ISandboxWorkspaceProcessRunIndexPreparation>(serviceProvider =>
            (ISandboxWorkspaceProcessRunIndexPreparation)serviceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        services.TryAddScoped<AgentInheritedPlanningStopper>(serviceProvider => {
            var store = serviceProvider.GetRequiredService<ISandboxWorkspaceStore>();
            return new((ISandboxWorkspaceExecutionRunStore)store, (ISandboxWorkspaceExecutionRunMutationStore)store,
                (ISandboxWorkspaceExecutionRunLeaseStore)store, serviceProvider.GetRequiredService<IAgentExecutionCancellationRegistry>(),
                serviceProvider.GetRequiredService<TimeProvider>());
        });
        services.TryAddScoped<AgentBackgroundExecutionStopper>(serviceProvider => {
            var store = serviceProvider.GetRequiredService<ISandboxWorkspaceStore>();
            return new((ISandboxWorkspaceExecutionRunStore)store, (ISandboxWorkspaceExecutionRunMutationStore)store,
                (ISandboxWorkspaceExecutionRunLeaseStore)store, serviceProvider.GetRequiredService<IAgentExecutionCancellationRegistry>(),
                serviceProvider.GetRequiredService<TimeProvider>());
        });
        services.TryAddScoped<AgentInheritedPlanningRunReader>(serviceProvider => {
            var store = serviceProvider.GetRequiredService<ISandboxWorkspaceStore>();
            var profile = serviceProvider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile.Profile;
            var journal = new AgentToolAdmissionJournal(store, new(profile.Id, profile.Runtime.Fingerprint,
                serviceProvider.GetRequiredService<IAgentExecutionProfileGenerationSource>().GetGeneration()),
                serviceProvider.GetRequiredService<TimeProvider>(),
                serviceProvider.GetServices<IAgentToolBackgroundSourcePolicy>(),
                serviceProvider.GetServices<IAgentChatContextAttachmentCodec>());
            return new((ISandboxWorkspaceExecutionRunStore)store, journal,
                serviceProvider.GetServices<IAgentInheritedPlanningParticipant>());
        });
        services.TryAddScoped<ISandboxWorkspaceExecutionStore>(serviceProvider =>
            serviceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        services.TryAddScoped<IAgentProviderUsageEvidenceStore>(serviceProvider =>
            (IAgentProviderUsageEvidenceStore)serviceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        services.TryAddScoped<IIndexedWorkspaceReadGuard>(serviceProvider =>
            (IIndexedWorkspaceReadGuard)serviceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        services.TryAddScoped<ISandboxWorkspaceCatalogStore>(serviceProvider =>
            serviceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProviderUsageProjectionSource,
            AgentProviderUsageProjectionSource>());
        services.TryAddScoped<ProviderUsageQueryService>();
        services.TryAddScoped<IProviderUsageReadContext, ProfileProviderUsageReadContext>();
        services.TryAddScoped<
            ISharedProviderImageCapabilityRelay,
            SharedProviderImageCapabilityRelay>();
        services.TryAddScoped<IAgentRecruitingEvidenceStore>(serviceProvider =>
            (IAgentRecruitingEvidenceStore)serviceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        services.TryAddScoped<IAgentRecruitingEvidenceService, AgentRecruitingEvidenceService>();
        services.TryAddSingleton<IAgentExecutionCancellationRegistry, AgentExecutionCancellationRegistry>();
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<
                IProviderProfileCommitObserver,
                SharedProviderCatalogProjectionCommitObserver>());
        services.TryAddSingleton<AgentReferenceDataInvalidationHub>();
        services.TryAddSingleton<IAgentReferenceDataCacheInvalidator>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentReferenceDataInvalidationHub>());
        services.TryAddScoped<AgentReferenceDataCache>();
        services.TryAddScoped<IAgentReferenceDataProvider, WorkspaceBackedAgentReferenceDataProvider>();
        services.TryAddSingleton(AgentExecutionPreparationCachePolicy.Default);
        services.TryAddScoped<AgentExecutionPreparationCache>();
        services.TryAddScoped<IAgentExecutionPreparationCache>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentExecutionPreparationCache>());
        services.TryAddScoped<
            IAgentExecutionProfileGenerationSource,
            DatabaseRuntimeAgentExecutionProfileGenerationSource>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddInferenceAvailability(configuration);
        services.TryAddSingleton<
            PartitionedSequencedStream<AgentExecutionActivityStreamId, AgentExecutionActivity>>(
            serviceProvider => new PartitionedSequencedStream<
                AgentExecutionActivityStreamId,
                AgentExecutionActivity>(
                PartitionedSequencedStreamPolicy.Default,
                serviceProvider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<AgentExecutionActivityCoordinator>();
        services.TryAddSingleton<IAgentExecutionActivityCoordinator>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentExecutionActivityCoordinator>());
        services.AddScoped<CurrentProfileAgentExecutionActivityReader>();
        services.AddScoped<IAgentExecutionActivityReader>(serviceProvider =>
            serviceProvider.GetRequiredService<CurrentProfileAgentExecutionActivityReader>());
        services.AddScoped<ICurrentProfileAgentExecutionActivityReader>(serviceProvider =>
            serviceProvider.GetRequiredService<CurrentProfileAgentExecutionActivityReader>());
        services.AddScoped<AgentChatContextRegistry>();
        services.AddScoped<IAgentChatContextRegistry>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentChatContextRegistry>());
        services.AddScoped<IAgentWorkspaceScopeAccessor, AgentChatWorkspaceScopeAccessor>();
        services.AddScoped<AgentChatExecutionNotificationHub>();
        services.AddScoped<IAgentChatExecutionNotificationHub>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentChatExecutionNotificationHub>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<
            IAgentExecutionSourceAuthorityProvider,
            AgentFrameworkAgentsExecutionAuthorityProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IAgentExecutionSourceAuthorityProvider,
            PromptGalleryExecutionAuthorityProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IAgentExecutionSourceAuthorityProvider,
            WorkflowsExecutionAuthorityProvider>());
        services.AddScoped<IAgentExecutionAuthorityResolver, CanonicalAgentExecutionAuthorityResolver>();
        services.AddScoped<IAgentHistoricalReceiptReviewService>(provider => {
            var state = provider.GetRequiredService<IDatabaseRuntimeState>();
            AgentHistoricalReceiptReviewService.RequireInitialized(state);
            var canonical = provider.GetRequiredService<ICanonicalRuntimeDatabase>();
            return new AgentHistoricalReceiptReviewService(canonical.Profile, state,
                provider.GetRequiredService<IOptions<StorageOptions>>(), provider.GetRequiredService<IHostEnvironment>(),
                provider.GetServices<IAgentHistoricalReceiptSourceAuthorityProvider>(),
                provider.GetRequiredService<Func<AgentHistoricalCatalogBasis, AgentHistoricalReceiptReadParticipants>>());
        });
        services.AddScoped<IAgentConversationContextService, AgentConversationContextService>();
        services.AddScoped<IAgentTurnContextCaptureService, AgentTurnContextCaptureService>();
        services.AddScoped<IAgentChatOperationExecutor, AgentChatOperationExecutor>();
        services.TryAddScoped<AgentChatAdmissionContext>();
        services.TryAddSingleton<IAgentChatExecutionScopeFactory, AgentChatExecutionScopeFactory>();
        services.TryAddSingleton<AgentChatBackgroundExecution>();
        services.TryAddSingleton<IAgentChatExecutionCatalog>(provider => provider.GetRequiredService<AgentChatBackgroundExecution>());
        services.AddSingleton<IHostedService>(provider => provider.GetRequiredService<AgentChatBackgroundExecution>());
        services.AddScoped<AgentChatRecoveryService>();
        services.AddScoped<IAgentChatExecutionOrchestrator, AgentChatExecutionOrchestrator>();
        services.AddScoped<ActiveAgentChatRegistry>();
        services.AddScoped<IActiveAgentChatRegistry>(serviceProvider =>
            serviceProvider.GetRequiredService<ActiveAgentChatRegistry>());
        services.AddScoped<AgentChatPreparationPool>();
        services.AddScoped<IAgentChatPreparationPool>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentChatPreparationPool>());
        services.AddScoped<IFloatingAgentChatSettingsService, FloatingAgentChatSettingsService>();
        services.AddScoped<FloatingAgentChatCoordinator>();
        services.AddScoped<IFloatingAgentChatCoordinator>(serviceProvider =>
            serviceProvider.GetRequiredService<FloatingAgentChatCoordinator>());
        services.AddScoped<AgentChatLauncherCompatibilityFacade>();
        services.AddScoped<IAgentChatLauncher>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentChatLauncherCompatibilityFacade>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IConversationShellContributor,
            AgentConversationShellContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            ILlmChatComposerActionContributor,
            PromptGalleryLlmChatComposerActionContributor>());
        services.Replace(
            ServiceDescriptor.Scoped<IPromptGalleryCuratorLauncher, AgentFrameworkPromptGalleryCuratorLauncher>());
        services.AddScoped<ICanDoItAllAgentWorkspaceFactory, CanDoItAllAgentWorkspaceFactory>();
        services.AddScoped<CanDoItAllAgentWorkspaceFactory>(serviceProvider =>
            (CanDoItAllAgentWorkspaceFactory)serviceProvider.GetRequiredService<ICanDoItAllAgentWorkspaceFactory>());
        services.AddScoped<CurrentProfileAgentFrameworkWorkspaceService>();
        services.AddScoped<AgentAssetCheckpointQuery>();
        services.AddScoped<WorkflowAssetCheckpointQuery>();
        services.AddScoped<IAgentFrameworkWorkspaceService>(serviceProvider =>
            serviceProvider.GetRequiredService<CurrentProfileAgentFrameworkWorkspaceService>());
        services.AddScoped<IAgentExecutionReportReader>(serviceProvider =>
            serviceProvider.GetRequiredService<CurrentProfileAgentFrameworkWorkspaceService>());
        services.AddScoped<IAgentFrameworkWorkspaceActivityExecutionService>(serviceProvider =>
            serviceProvider.GetRequiredService<CurrentProfileAgentFrameworkWorkspaceService>());
        services.AddScoped<IAgentInheritedPlanningWorkspaceService>(serviceProvider =>
            serviceProvider.GetRequiredService<CurrentProfileAgentFrameworkWorkspaceService>());
        services.AddScoped<IAgentChatAttachmentStagingService, AgentChatAttachmentStagingService>();
        services.AddScoped<WorkflowDocumentStagingService>();
        services.AddScoped<IAgentFrameworkOrganizationCatalogRepairService, AgentFrameworkOrganizationCatalogRepairService>();
        services.AddScoped<AgentFrameworkCatalogWarmupService>();
        services.TryAddScoped<AgentAvatarGenerationService>();
        services.TryAddScoped<IAvatarGenerationGateway, AgentAvatarGenerationGateway>();
        services.TryAddScoped<HrAgentAdministrationService>();
        services.TryAddScoped<HrAgentAvatarGenerationService>();
        services.TryAddScoped<HrAgentUsageAnalyticsService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectStructureTaskResourceCostStrategy,
            ProjectStructureAgentTaskResourceCostStrategy>());
        services.TryAddScoped<HrAgentProcessReviewService>();
        services.TryAddScoped<HrAgentRuntimeAuthorizationService>();
        services.TryAddScoped<PromptsCuratorAgentRuntimeAuthorizationService>();
        services.TryAddScoped<WorkflowCuratorAgentRuntimeAuthorizationService>();
        services.TryAddScoped<WorkflowAgentRuntimeAuthorizationService>();
        services.TryAddScoped<CapabilityCuratorAgentRuntimeAuthorizationService>();
        services.TryAddSingleton<CapabilityCuratorSetupAttestationStore>();
        services.TryAddScoped<ImageGenerationResultDisclosureService>();
        services.TryAddScoped<IAgentWorkspaceToolResultSource, WorkspaceToolResultSource>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, ImageGenerationAgentRuntimeToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, DecisionAgentRuntimeToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, WorkflowAgentRuntimeToolProvider>());
        services.TryAddSingleton<AgentToolPolicyCatalog>();
        foreach (var policy in PromptGalleryToolPolicy.Capabilities
            .Concat(HrAgentToolPolicy.Capabilities)
            .Concat(WorkflowToolPolicy.Capabilities)
            .Concat(WorkflowCuratorToolPolicy.Capabilities)
            .Concat(CapabilityCuratorToolPolicy.Capabilities)
            .Concat(ImageGenerationToolPolicy.Capabilities)
            .Concat(DecisionToolPolicy.Capabilities)) {
            if (!services.Any(descriptor => ReferenceEquals(descriptor.ImplementationInstance, policy))) {
                services.AddSingleton(policy);
            }
        }
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, PromptGalleryAgentRuntimeToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, PromptsCuratorAgentRuntimeToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, WorkflowCuratorAgentRuntimeToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, CapabilityCuratorAgentRuntimeToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, HrAgentRuntimeToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsRendererSource, WorkflowSettingsRendererSource>());
        services.AddWorkflowTemplateServices();
        services.AddScoped<WorkflowExampleCatalogSeedService>();
        services.AddScoped<WorkflowTemplateDraftService>();
        services.AddScoped<WorkflowPromptGalleryMigrationService>();
        services.AddHostedService<WorkflowPromptGalleryMigrationHostedService>();
        services.AddScoped<ProcessMockAgentCatalogService>();
        services.AddScoped<AgentFrameworkExecutionRecoveryService>();
        services.AddScoped<ScenarioHarnessService>();
        services.AddScoped<IDatabaseTransferHandler, AiAgentsDatabaseTransferHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IShellNavigationContributor, AgentFrameworkShellNavigationContributor>());
        services.AddScoped<AgentFrameworkProviderRuntimeGateway>();
        services.AddScoped<IProviderHealthCheckService>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentFrameworkProviderRuntimeGateway>());
        services.AddScoped<IProviderPromptExecutionService>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentFrameworkProviderRuntimeGateway>());
        services.AddScoped<IProviderInferenceRelayRuntime>(serviceProvider =>
            serviceProvider.GetRequiredService<AgentFrameworkProviderRuntimeGateway>());
        // Agents is the single writer of technical agent facts; the CRM legacy bridge is only a fallback for hosts
        // without this module and must never remain registered next to it.
        services.Replace(ServiceDescriptor.Scoped<IAiTechnicalAgentBridge, AgentFrameworkAiTechnicalAgentBridge>());
        services.TryAddScoped<IPluginStorageGateway, PluginStorageGateway>();
        services.AddAgentStorageTools();
        services.TryAddScoped<IProjectStructureRuntimeGateway, UnavailableProjectStructureRuntimeGateway>();
        services.TryAddScoped<ISpreadsheetDocumentService, ClosedXmlSpreadsheetDocumentService>();
        services.AddMafWorkflowAdapterServices(ServiceLifetime.Scoped);
        services.AddScoped<WorkflowHttpSecretHeaderApplier>();
        services.AddScoped<IWorkflowHttpSecretHeaderApplier>(provider => provider.GetRequiredService<WorkflowHttpSecretHeaderApplier>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkflowProviderDisclosurePolicy, WorkflowHttpProviderDisclosurePolicy>());
        services.TryAddScoped<WorkflowRuntimeSourceObservation>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkflowProviderDisclosurePolicy, WorkflowFileProviderDisclosurePolicy>());
        services.Replace(ServiceDescriptor.Scoped<
            IWorkflowExternalRequestAuthorizer,
            WorkflowExternalRequestAuthorizer>());
        services.Replace(ServiceDescriptor.Scoped<
            IWorkflowLaunchAuthorizationScopeResolver,
            WorkflowLaunchAuthorizationScopeResolver>());
        services.TryAddScoped<
            IWorkflowExternalResponseActorContextFactory,
            WorkflowExternalResponseActorContextFactory>();
        services.TryAddSingleton<EditingChangeFeed>();
        services.TryAddScoped<EditingOperationContext>();
        services.TryAddScoped<IEditingUiAccess, UnavailableEditingUiAccess>();
        services.TryAddScoped(provider => {
            var database = provider.GetRequiredService<ICanonicalRuntimeDatabase>();
            return new WorkflowChanges(provider.GetRequiredService<EditingChangeFeed>(),
                new(EditingScopeKind.Dataset, database.Profile.Profile.Id, database.Generation),
                provider.GetRequiredService<EditingOperationContext>(), provider.GetRequiredService<ILogger<WorkflowChanges>>());
        });
        services.TryAddScoped<PersistentWorkflowCatalogService>();
        services.TryAddScoped<IWorkflowCatalogService>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowCatalogService>());
        services.TryAddScoped<IWorkflowCatalogSearchService>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowCatalogService>());
        services.TryAddScoped<IWorkflowCatalogLookupService>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowCatalogService>());
        services.TryAddScoped<Pages.Authoring.WorkflowCatalogReader>();
        services.TryAddScoped<IWorkflowComponentLibraryService>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowCatalogService>());
        services.TryAddScoped<IWorkflowSettingsService>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowCatalogService>());
        services.AddScoped<PersistentWorkflowStructureOutputStore>();
        services.AddScoped<IWorkflowStructureOutputStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowStructureOutputStore>());
        services.TryAddScoped<IWorkflowProcessAssignmentRunQuery, PersistentWorkflowProcessAssignmentRunQuery>();
        services.TryAddScoped<IWorkflowProcessCancellationRecovery, PersistentWorkflowProcessCancellationRecovery>();
        services.TryAddScoped<PersistentWorkflowRunStore>();
        services.TryAddScoped<WorkflowActivityReader>();
        services.TryAddScoped<IWorkflowRunStore>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowRunStore>());
        services.TryAddScoped<IWorkflowOverviewStore>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowRunStore>());
        services.TryAddScoped<IWorkflowDashboardActivityStore>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowRunStore>());
        services.TryAddScoped<IWorkflowProjectStructureReportStore>(
            serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowRunStore>());
        services.TryAddScoped<IWorkflowArtifactStore>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowRunStore>());
        services.TryAddScoped<IWorkflowExternalRequestStore>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowRunStore>());
        services.TryAddScoped<IWorkflowCheckpointStore>(serviceProvider => serviceProvider.GetRequiredService<PersistentWorkflowRunStore>());
        services.TryAddScoped<PersistentWorkflowBackendCheckpointPayloadStore>();
        services.Replace(ServiceDescriptor.Scoped<IWorkflowBackendCheckpointPayloadStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowBackendCheckpointPayloadStore>()));
        services.TryAddScoped<PersistentWorkflowExternalRequestBoundaryStore>();
        services.Replace(ServiceDescriptor.Scoped<IWorkflowExternalRequestBoundaryStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowExternalRequestBoundaryStore>()));
        services.TryAddScoped<PersistentWorkflowExternalResponseOperationStore>();
        services.Replace(ServiceDescriptor.Scoped<IWorkflowExternalResponseOperationStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowExternalResponseOperationStore>()));
        services.TryAddScoped<PersistentWorkflowResumeBoundaryStore>();
        services.Replace(ServiceDescriptor.Scoped<IWorkflowResumeBoundaryStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowResumeBoundaryStore>()));
        services.TryAddScoped<PersistentWorkflowExecutorInvocationDeduplicationStore>();
        services.Replace(ServiceDescriptor.Scoped<IWorkflowExecutorInvocationDeduplicationStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowExecutorInvocationDeduplicationStore>()));
        services.AddWorkflowExecutorInvocationDeduplication();
        services.TryAddScoped<PersistentWorkflowLaunchIdempotencyStore>();
        services.Replace(ServiceDescriptor.Scoped<IWorkflowLaunchIdempotencyStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowLaunchIdempotencyStore>()));
        services.Replace(ServiceDescriptor.Scoped<IWorkflowLaunchIdempotencyQueryStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowLaunchIdempotencyStore>()));
        services.TryAddSingleton<WorkflowHistoryProjection>();
        services.AddSingleton<WorkflowHistorySource>();
        services.AddScoped<CanDoItAll.AgentFramework.ProviderHistory.Persistence.IHistoryTransferParticipant, AgentHistoryTransferParticipant>();
        services.AddSingleton<AgentHistoryPublicationStore>();
        services.AddSingleton<AccountAgentConversationStore>();
        services.AddSingleton<AgentFileHistorySource>();
        services.AddSingleton<CanDoItAll.AgentFramework.ProviderHistory.IProviderHistorySource>(provider => provider.GetRequiredService<AgentFileHistorySource>());
        services.AddSingleton<CanDoItAll.AgentFramework.ProviderHistory.Persistence.IHistorySourceMaintenance>(provider => provider.GetRequiredService<AgentFileHistorySource>());
        services.AddSingleton<CanDoItAll.AgentFramework.ProviderHistory.IProviderHistorySource>(provider => provider.GetRequiredService<WorkflowHistorySource>());
        services.AddSingleton<CanDoItAll.AgentFramework.ProviderHistory.Persistence.IHistorySourceMaintenance>(provider => provider.GetRequiredService<WorkflowHistorySource>());
        services.TryAddScoped<PersistentWorkflowUsageObservationStore>();
        services.Replace(ServiceDescriptor.Scoped<IWorkflowUsageObservationStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowUsageObservationStore>()));
        services.Replace(ServiceDescriptor.Scoped<IWorkflowUsageAnalyticsStore>(serviceProvider =>
            serviceProvider.GetRequiredService<PersistentWorkflowUsageObservationStore>()));
        services.AddFileWorkflowArtifactContentStore(ResolveCurrentWorkspaceScope);
        services.TryAddScoped<IWorkflowRuntimeEvidenceSourceProvider, WorkflowRuntimeEvidenceSourceProvider>();
        services.TryAddScoped<IProcessRuntimeEvidenceSourceProvider, UnavailableProcessRuntimeEvidenceSourceProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IMemorySourceGatewayAdapter, WorkflowRuntimeMemorySourceGatewayAdapter>());

        if (backgroundWorkersEnabled)
        {
            services.AddHostedService<AgentFrameworkCatalogWarmupWorker>();
            services.AddHostedService<AgentFrameworkExecutionRecoveryWorker>();
            services.AddHostedService<WorkflowExternalResponseRecoveryWorker>();
        }

        return services;
    }

    private static (string WorkspaceRoot, WorkspaceScopeDescriptor Scope) ResolveCurrentWorkspaceScope(IServiceProvider serviceProvider)
    {
        var workspaceRoot = serviceProvider.GetRequiredService<IWorkspacePathResolver>().ResolveWorkspaceRoot();
        var profile = serviceProvider.GetRequiredService<IDatabaseProfileRuntimeAccessor>().ResolveCurrentProfile();
        return (workspaceRoot, WorkspaceScopeDescriptor.Organization(profile.Profile.Id.ToString("N")));
    }
}

public static class AgentFrameworkModuleAssemblyMarker;
