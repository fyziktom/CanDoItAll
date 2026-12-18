using Microsoft.EntityFrameworkCore;
using CanDoItAll.Memory.SourceGateway;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Tooling;
using CanDoItAll.AppComponents.FileTools;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.FileTools.FileInteraction.Components;
using CanDoItAll.FileTools.FileInteraction.Markdown;
using CanDoItAll.FileTools.FileInteraction.Spreadsheet;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.Memory.Application;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench.Pages;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.Modules.Workspace;
using CanDoItAll.Processes.Application;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tools.Documents;

namespace CanDoItAll.Modules.Workbench;

public static class WorkbenchModuleServiceCollectionExtensions
{
    public static IServiceCollection AddWorkbenchModule(
        this IServiceCollection services,
        IConfiguration? configuration = null) {
        services.AddPooledDbContextFactory<WorkbenchDbContext>((provider, options) => {
            AppDbContextOptionsConfigurator.Configure(options, provider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile);
        });
        var taskPlanOptions = services.AddOptions<ProjectTaskPlanOperationOptions>();
        if (configuration is not null) {
            taskPlanOptions.Bind(configuration.GetSection(ProjectTaskPlanOperationOptions.SectionName));
        }
        taskPlanOptions.Validate(static options => options.IsValid(), "Task-plan operation timing is invalid.").ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IFiniteOperationReceiptRetentionParticipant, ProjectTaskPlanReceiptRetention>());
        services.AddScoped<ProjectTaskPlanBasisCapture>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProcessDecisionMaterialCapturer, ProjectTaskPlanMaterialCapturer>());
        services.AddScoped<ProjectTaskPlanReceiptReader>();
        services.AddSingleton(new ProcessDecisionExecutionRegistration(ProjectTaskPlanProcessContract.Execution, ProjectTaskPlanProcessContract.Content));
        services.AddScoped(provider => new ProjectTaskPlanPublisher(
            provider.GetRequiredService<IDbContextFactory<WorkbenchDbContext>>(), provider.GetRequiredService<DatasetActivationService>(),
            provider.GetRequiredService<ProjectWriteAdmissionService>(), provider.GetRequiredService<CoordinatedDatabaseTransaction>(),
            provider.GetRequiredService<FiniteOperationEpochStore>(), provider.GetRequiredService<IOptions<ProjectTaskPlanOperationOptions>>().Value,
            provider.GetRequiredService<ProjectTaskPlanBasisCapture>(), provider.GetRequiredService<ProjectTaskPlanReceiptReader>(),
            provider.GetRequiredService<ProjectStructureChangeFeed>(), provider.GetRequiredService<ProjectStructureChangeSession>(),
            ProjectTaskPlanAgentParticipant.Capabilities.BudgetCeiling, provider.GetRequiredService<ILogger<ProjectTaskPlanPublisher>>()));
        services.AddScoped<ProjectTaskPlanAgentParticipant>();
        services.AddScoped<ProjectTaskPlanAgentAdmission>();
        services.AddScoped<ProjectTaskPlanProcessReadAuthority>();
        services.AddScoped<ProjectTaskPlanProcessBinding>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProcessDecisionStepExecutor, ProjectTaskPlanProcessExecutor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProcessDecisionLaunchPolicyProvider, ProjectTaskPlanProcessLaunchPolicyProvider>());
        services.AddScoped<ProjectTaskPlanProcessReviewService>();
        services.AddScoped<ProjectTaskPlanProcessReviewReader>();
        services.AddScoped<ProjectTaskPlanProcessReconciliationService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProcessDecisionChildOutcomeReader, ProjectTaskPlanProcessOutcomeReader>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProcessDecisionChildStopper, ProjectTaskPlanProcessChildStopper>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProcessDecisionRefreshChildStopper, ProjectTaskPlanProcessChildStopper>());
        services.AddScoped<ProjectTaskPlanAgentPublication>();
        services.AddScoped<ProjectTaskPlanProcessPublication>();
        services.AddScoped<ProjectTaskPlanSavedPublicationResolver>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentInheritedPlanningParticipant, ProjectTaskPlanProcessParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentPlanningParticipant, ProjectTaskPlanAgentParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, ProjectTaskPlanAgentToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentToolReceiptReconciliationProvider, ProjectTaskPlanAgentToolProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IAgentExecutionSourceAuthorityProvider,
            ProjectStructureExecutionAuthorityProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentHistoricalReceiptSourceAuthorityProvider,
            ProjectStructureExecutionAuthorityProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgentChatContextAttachmentCodec,
            ProjectStructure.ProjectStructureInvocationSnapshotCodec>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgentChatContextAttachmentCodec,
            AgentContext.ProjectStructureGanttObservationCodec>());
        services.TryAddSingleton<ContextualAgentWorkspacePolicyCatalog>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IContextualAgentWorkspacePolicy, ProjectStructure.ProjectStructureContextualWorkspacePolicy>());
        services.AddFileInteractionComponents(builder => builder
            .AddBuiltIns()
            .AddZoomPanRenderers()
            .AddMarkdown()
            .AddWorkbenchMermaid()
            .AddPresentationPreview()
            .AddMetadataFallback()
            .AddSpreadsheet());
        services.TryAddScoped<ISpreadsheetDocumentService, ClosedXmlSpreadsheetDocumentService>();
        services.TryAddScoped<ISpreadsheetWorkbookContentPreviewService>(serviceProvider =>
            serviceProvider.GetRequiredService<ISpreadsheetDocumentService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<
            IMarkdownFencedCodeComponentRegistration,
            WorkbenchMarkdownMermaidComponentRegistration>());
        services.AddHttpClient();
        services.AddHttpClient(ProjectStructureExternalAssetSourcePolicy.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(ProjectStructureExternalAssetSourceHttpClient.CreatePrimaryHandler);
        services.AddScoped<WorkbenchStateService>();
        services.AddScoped<ProjectCrossModuleMutationCoordinator>();
        services.AddScoped<ProjectManagedStoragePhysicalIdentityPolicy>();
        services.AddScoped<IStorageTransferProvenancePolicy, ProjectStorageTransferProvenancePolicy>();
        services.AddScoped<IProjectDeletionFileImpactQuery, ProjectDeletionFileImpactQuery>();
        services.AddScoped<ProjectManagedStorageDeletionPlanner>();
        services.AddScoped<ProjectManagedStorageDeletionService>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(ProjectCrossModuleMutationProcessingOptions.Default);
        services.AddScoped<ProjectCrossModuleMutationProcessor>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectDeletionParticipant,
            ProjectWorkbenchDeletionParticipant>());
        services.AddScoped<ProjectStructureMutationScopeFactory>();
        services.AddScoped<ProjectStructureNodeSnapshotReader>();
        services.AddScoped<ProjectStructureTaskSnapshotReader>();
        services.AddScoped<ProjectStructureTaskEditingSessions>();
        services.AddSingleton<ProjectStructureChangeFeed>();
        services.AddScoped<ProjectStructureChangeSession>();
        services.AddScoped<ProjectStructureProcessChanges>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProjectCommittedChangeSink, ProjectDefinitionStructureChanges>());
        services.AddScoped<ProjectWorkAssignmentStructureChanges>();
        services.AddScoped<IProjectWorkAssignmentCommands, ProjectWorkAssignmentService>();
        services.AddScoped<IProjectWorkAssignmentQueries, ProjectWorkAssignmentQueryService>();
        services.AddScoped<ISharedProjectContextReader, SharedProjectContextReader>();
        services.AddScoped<ProjectWorkbenchCommandService>();
        services.AddScoped<ProjectWorkbenchCrossModuleMutationService>();
        services.AddScoped<ProjectWorkbenchLifecycleService>();
        services.AddScoped<ProjectWorkbenchRelationService>();
        services.AddScoped<ProjectStructureAssemblyService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IAgentContextContributor,
            AgentContext.ProjectStructureRuntimeGuidanceContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IToolInvocationPolicyContextContributor,
            AgentContext.ProjectStructureRuntimeGuidanceContributor>());
        services.AddScoped<ProjectStructureGanttMutationService>();
        services.AddScoped<ProjectPartyPresentationWriter>();
        services.AddSingleton<ProjectStructureGanttProjectionAdapter>();
        services.AddScoped<ProjectStructureProjectionMaintenanceService>();
        services.AddScoped<IProjectStructureProjectionContributor, ProjectHierarchyProjectionContributor>();
        services.AddScoped<IProjectStructureProjectionContributor, ProjectResourceProjectionContributor>();
        services.AddScoped<IProjectStructureProjectionContributor, PromptGalleryProjectionContributor>();
        services.AddScoped<IProjectStructureProjectionContributor, TestPlanProjectionContributor>();
        services.AddScoped<ProjectStructureProcessRunRecordProjector>();
        services.AddScoped<IProjectStructureProjectionContributor, ProjectStructureProcessProjectionContributor>();
        services.AddScoped<ProjectAssetStorageService>();
        services.AddScoped<ProjectStoragePlacementRecoveryQuery>();
        services.AddScoped<ProjectProcessAssetReceiptRecoveryQuery>();
        services.AddScoped(serviceProvider =>
            ActivatorUtilities.CreateInstance<ProjectWorkbenchService>(
                serviceProvider,
                serviceProvider.GetRequiredService<ProjectAssetStorageService>()));
        services.Replace(ServiceDescriptor.Scoped<IProjectNodeAssignmentPolicyBridge, ProjectNodeAssignmentPolicyBridge>());
        services.Replace(ServiceDescriptor.Scoped<IProjectNodeScopeBridge, ProjectNodeScopeBridge>());
        services.Replace(ServiceDescriptor.Scoped<IProjectNodeDetailsBridge, ProjectNodeDetailsBridge>());
        services.AddScoped<ProjectStructureLeaseService>();
        services.AddScoped<ProjectStructureAnalyticsService>();
        services.AddScoped<IProjectStructureAnalyticsService>(serviceProvider =>
            serviceProvider.GetRequiredService<ProjectStructureAnalyticsService>());
        services.AddSingleton<ProjectPlanSummaryCalculator>();
        services.AddScoped<ProjectPlanAnalyticsQueryService>();
        services.AddScoped<ProjectManagerSummaryScopeResolver>();
        services.AddScoped<ProjectManagerSummaryQueryService>();
        services.AddScoped<ProjectManagerSummaryStateStore>();
        services.AddScoped<ProjectStructureAgentAuthorizationService>();
        services.AddScoped<ProjectStructureAgentAdmissionService>();
        services.AddScoped<ProjectStructureResultDisclosureService>();
        services.AddScoped<ProjectStructureAgentProjectCreationCoordinator>();
        services.AddScoped<ProjectStructureChecklistService>();
        services.AddScoped<ProjectStructureImportService>();
        services.AddScoped<ProjectStructureWorkItemAssigneeService>();
        services.AddScoped<ProjectStructureTaskResourceService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectStructureTaskResourceCostStrategy,
            ProjectStructurePersonTaskResourceCostStrategy>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectStructureTaskResourceCostStrategy,
            ProjectStructureWorkflowTaskResourceCostStrategy>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectStructureTaskResourceCostStrategy,
            ProjectStructureProcessTaskResourceCostStrategy>());
        services.AddScoped<ProjectStructureTaskResourceCostService>();
        services.AddScoped<ProjectStructureTaskEstimateRefreshService>();
        services.AddScoped<
            ProjectStructureWorkItemAssignmentRevisionService>();
        services.Replace(ServiceDescriptor.Scoped<
            IProjectWorkItemAssignmentMutationBridge>(
            serviceProvider => serviceProvider.GetRequiredService<
                ProjectStructureWorkItemAssignmentRevisionService>()));
        services.AddScoped<ProjectStructureTaskEditCompensationService>();
        services.AddScoped<ProjectStructureTaskApplicationService>();
        services.AddScoped<ProjectStructureTaskPricingCommitService>();
        services.AddScoped<ProjectStructureTaskPricingPersistenceService>();
        services.AddScoped<ProjectStructureTaskResourceAttachmentService>();
        services.AddScoped<ProjectStructureGanttRowOrderService>();
        services.AddScoped<ProjectStructureTaskCreationService>();
        services.AddScoped<ProjectStructureTaskDetailsService>();
        services.AddScoped<ProjectStructureGanttTaskEditCoordinator>();
        services.AddScoped<ProjectStructureCanvasTaskDialogCoordinator>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectAssetContentGenerator,
            ProjectTextAssetContentGenerator>());
        services.AddScoped<ProjectAssetContentGeneratorResolver>();
        services.AddScoped<ProjectAssetCreationService>();
        services.AddScoped<ProjectStructureTextAssetCreationCoordinator>();
        services.AddSingleton<ProjectStructureDeferredNodeCompletionQueue>();
        services.AddSingleton<IProjectStructureDeferredNodeCompletionQueue>(serviceProvider =>
            serviceProvider.GetRequiredService<ProjectStructureDeferredNodeCompletionQueue>());
        services.AddScoped<ProjectStructureDeferredNodeCompletionProcessor>();
        services.AddSingleton<ProjectStructureDeferredNodeCompletionWorker>();
        services.AddHostedService(serviceProvider =>
            serviceProvider.GetRequiredService<ProjectStructureDeferredNodeCompletionWorker>());
        services.TryAddScoped<IProcessLaunchVariablePreparer, ProcessLaunchVariablePreparationService>();
        services.AddScoped<ProjectStructureProcessNodeService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProcessSubprocessLaunchCoordinator, ProjectStructureProcessSubprocessLaunchCoordinator>());
        services.TryAddSingleton<ProjectStructureWorkflowLaunchIntentFactory>();
        services.AddScoped<ProjectStructureWorkflowAuthorityService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkflowProviderDisclosurePolicy, WorkflowStructureProviderDisclosurePolicy>());
        services.AddScoped<IWorkflowStructureAuthorityFactory>(serviceProvider =>
            serviceProvider.GetRequiredService<ProjectStructureWorkflowAuthorityService>());
        services.AddScoped<IWorkflowStructureLaunchPreparation>(serviceProvider =>
            serviceProvider.GetRequiredService<ProjectStructureWorkflowAuthorityService>());
        services.AddScoped<IWorkflowStructureSourceAuthorityPolicy>(serviceProvider =>
            serviceProvider.GetRequiredService<ProjectStructureWorkflowAuthorityService>());
        services.AddScoped<IWorkflowProcessToolSourceAuthority>(provider => provider.GetRequiredService<ProjectStructureWorkflowAuthorityService>());
        services.AddScoped<IWorkflowMappedProcessSourceAuthority>(provider => provider.GetRequiredService<ProjectStructureWorkflowAuthorityService>());
        services.AddScoped<ProjectWorkflowMutationService>();
        services.AddScoped<ProjectStructureWorkflowNodeService>();
        services.AddHostedService<ProjectStructureWorkflowDeliveryWorker>();
        services.TryAddScoped<IWorkspacePathResolutionService>(serviceProvider =>
        {
            var workspaceRoot = serviceProvider.GetRequiredService<IWorkspacePathResolver>().ResolveWorkspaceRoot();
            var profile = serviceProvider.GetRequiredService<IDatabaseProfileRuntimeAccessor>().ResolveCurrentProfile();
            var scope = WorkspaceScopeDescriptor.Organization(profile.Profile.Id.ToString("N"));
            return new WorkspacePathResolutionService(
                workspaceRoot,
                serviceProvider.GetRequiredService<IPhysicalFileSystemPathPolicyFactory>(),
                scope,
                serviceProvider.GetRequiredService<IExternalTargetPathRegistry>());
        });
        services.AddScoped<ProjectStructureSourceWorkspacePathResolver>();
        services.AddScoped<ProjectStructureSubprojectTransferCoordinator>();
        services.AddScoped<ProjectStructureBatchDeletionCoordinator>();
        services.AddScoped<ProjectStructureAssetContentReader>();
        services.AddScoped<ProjectStructureAgentService>();
        services.AddScoped<ProjectStructureAgentNodeCopyCoordinator>();
        services.TryAddSingleton<AgentToolPolicyCatalog>();
        foreach (var policy in ProjectStructureToolPolicy.Capabilities) {
            if (!services.Any(descriptor => ReferenceEquals(descriptor.ImplementationInstance, policy))) {
                services.AddSingleton(policy);
            }
        }
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAgentRuntimeToolProvider, ProjectStructureAgentRuntimeToolProvider>());
        services.AddScoped<WorkbenchProjectStructureRuntimeGateway>();
        services.AddScoped<IProjectStructureRuntimeGateway>(serviceProvider =>
            serviceProvider.GetRequiredService<WorkbenchProjectStructureRuntimeGateway>());
        services.AddScoped<IProjectStructureSourceSnapshotProvider, WorkbenchProjectStructureSourceSnapshotProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IMemorySourceGatewayAdapter, WorkbenchProjectStructureMemorySourceGatewayAdapter>());
        services.AddScoped<ProjectMemoryIngestionService>();
        services.AddScoped<IProjectStructureLocalFileOpener, ProjectStructureLocalFileOpener>();
        services.AddScoped<IProjectStructureDotNetProjectTargetResolver, ProjectStructureDotNetProjectTargetResolver>();
        services.TryAddSingleton(ProjectStructureRuntimeHostContext.CaptureCurrent());
        services.TryAddSingleton(
            configuration?.GetSection(ProjectStructureRuntimePresentationOptions.SectionName)
                .Get<ProjectStructureRuntimePresentationOptions>() ??
            ProjectStructureRuntimePresentationOptions.Default);
        services.TryAddSingleton<ProjectStructureRuntimePlanCompiler>();
        services.TryAddSingleton<WorkspaceExecutableLocator>();
        services.AddScoped<IProjectStructureExecutableResolver, ProjectStructureExecutableResolver>();
        services.AddScoped<ProjectStructureRuntimePathResolver>();
        services.TryAddSingleton<ProjectStructureRuntimeSessionRegistry>();
        services.TryAddSingleton<IProjectStructureRuntimeSessionRegistry>(serviceProvider =>
            serviceProvider.GetRequiredService<ProjectStructureRuntimeSessionRegistry>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, ProjectStructureRuntimeSessionRegistryHostedService>());
        services.AddScoped<IProjectStructureRuntimeExecutionAdapter, ProjectStructureRuntimeExecutionAdapter>();
        services.AddScoped<IProjectStructureTerminalPresenter, ProjectStructureTerminalPresenter>();
        services.AddScoped<IProjectStructureRuntimeElevationAdapter, ProjectStructureRuntimeElevationAdapter>();
        services.AddScoped<IProjectStructureRuntimeLauncher, ProjectStructureRuntimeLauncher>();
        services.AddHttpClient(ProjectStructureRuntimeReadinessProbe.HttpClientName);
        services.TryAddSingleton<ProjectStructureRuntimeReadinessProbe>();
        services.AddScoped<ProjectStructureRuntimeNodeMetadataBoundary>();
        services.AddScoped<IProjectStructureNodeFileScopeProvider, ProjectStructureFileScopeResolver>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IFileToolsDownloadNameSource, ProjectDownloadNameSource>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IFileToolsStorageBindingSource, ProjectStructureFileScopeResolver>());
        services.AddScoped<ProjectStructureKnownFileInteractionCoordinator>();
        services.AddScoped<IProjectStructureCurrentNodeResolver, ProjectStructureCurrentNodeResolver>();
        services.AddScoped<ProjectStructureLocalFileActionCoordinator>();
        services.AddScoped<ProjectStructureFileActionCoordinator>();
        services.AddScoped<IProjectWorkbenchSeedService>(serviceProvider => serviceProvider.GetRequiredService<ProjectWorkbenchService>());
        services.AddScoped<IAdmittedProjectWorkbenchSeedService>(serviceProvider => serviceProvider.GetRequiredService<ProjectWorkbenchService>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectTransferTargetStateParticipant,
            WorkbenchProjectTransferTargetStateParticipant>());
        services.AddScoped<ProjectTransferTargetStateGuard>();
        services.AddScoped<IDatabaseTransferHandler, ProjectsDatabaseTransferHandler>();
        services.AddScoped<IProjectPackageService, ProjectPackageService>();
        return services;
    }
}

public static class WorkbenchModuleAssemblyMarker;
