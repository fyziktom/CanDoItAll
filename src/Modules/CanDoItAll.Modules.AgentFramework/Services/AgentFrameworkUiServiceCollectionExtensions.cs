using CanDoItAll.AgentFramework.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Modules.AgentFramework;

public static class AgentFrameworkUiServiceCollectionExtensions
{
    public static IServiceCollection AddAgentFrameworkUi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddCascadingAuthenticationState();
        services.TryAddSingleton<AgentToolPolicyCatalog>();
        services.TryAddSingleton<ContextualAgentWorkspacePolicyCatalog>();
        services.TryAddScoped<IAgentsWorkspaceQuery, AgentsWorkspaceQuery>();
        services.TryAddScoped<IAgentGovernanceReads, AgentGovernanceReads>();
        services.TryAddScoped<IAgentDiagnosticsReads, AgentDiagnosticsReads>();
        services.TryAddScoped<IAgentCatalogOperations, AgentCatalogOperations>();
        services.TryAddScoped<RemoteAgentTemplateDiscovery>();
        services.TryAddScoped<RemoteTemplateConnectionReader>();
        services.TryAddScoped<RemoteTemplateImportCoordinator>();
        services.TryAddScoped<RemoteWorkflowDraftWriter>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IRemoteTemplateImportFeature, RemoteAgentTemplateImportFeature>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IRemoteTemplateImportFeature, RemoteSimpleChatImportFeature>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IRemoteTemplateImportFeature, RemoteWorkflowImportFeature>());
        services.TryAddScoped<IAgentCapabilitiesReads, AgentCapabilitiesReads>();
        services.TryAddScoped<IAgentCapabilityCommands, AgentCapabilityCommands>();
        services.TryAddScoped<AgentChatSubmissionRetention>();
        services.TryAddScoped<AgentCapabilityOperations>();
        services.TryAddScoped<CapabilityCuratorLaunch>();
        services.TryAddScoped<IAgentEditorReads, AgentEditorReads>();
        services.TryAddScoped<IProviderProfilesReads, ProviderProfilesReads>();
        services.TryAddScoped<IProviderEditorCommands, ProviderEditorCommands>();
        services.TryAddScoped<ProviderEditorRecovery>();
        services.TryAddScoped<SharedProviderRecovery>();
        services.TryAddScoped<IAgentEditorCommands, AgentEditorCommands>();
        services.TryAddScoped<ModelReviewService>();
        services.TryAddScoped<IProviderModelNotices, ModelReviewReminders>();
        services.TryAddScoped<IAgentEditorAccessQuery, AgentEditorAccessQuery>();
        services.TryAddScoped<IBoundAgentResourceQuery, BoundAgentResourceQuery>();
        services.TryAddScoped<
            IWorkflowExternalResponsePageActorContextProvider,
            WorkflowExternalResponsePageActorContextProvider>();
        return services;
    }
}
