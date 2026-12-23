using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.DatabaseTransfer;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Repositories;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.ReadModels;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Usage;
using CanDoItAll.AgentFramework.Usage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence;

public static class LlmChatsPersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddLlmChatsPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddDbContextFactory<SimpleChatsDbContext>((provider, options) => {
            var database = provider.GetRequiredService<ICanonicalRuntimeDatabase>();
            AppDbContextOptionsConfigurator.Configure(options, database.Profile);
        });
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<CanDoItAll.AgentFramework.ProviderHistory.Persistence.HistoryOutboxWriter>();
        services.TryAddSingleton<CanDoItAll.AgentFramework.ProviderHistory.Persistence.HistoryPartitionStore>();
        services.TryAddSingleton<ILlmChatRuntimeLeaseFactory, DatabaseProfileLlmChatRuntimeLeaseFactory>();
        services.AddScoped<EfLlmChatDefinitionRepository>();
        services.AddScoped<ILlmChatDefinitionRepository>(provider =>
            provider.GetRequiredService<EfLlmChatDefinitionRepository>());
        services.AddScoped<ILlmChatDefinitionCreateReceiptRepository>(provider =>
            provider.GetRequiredService<EfLlmChatDefinitionRepository>());
        services.AddScoped<EfLlmChatDefinitionReadStore>();
        services.AddScoped<ILlmChatDefinitionReadStore>(provider => provider.GetRequiredService<EfLlmChatDefinitionReadStore>());
        services.AddScoped<ILlmChatTemplateSummaryReader>(provider => provider.GetRequiredService<EfLlmChatDefinitionReadStore>());
        services.AddScoped<ILlmChatConversationRepository, EfLlmChatConversationRepository>();
        services.AddScoped<ILlmChatConversationReadStore, EfLlmChatConversationReadStore>();
        services.AddScoped<ILlmChatUsage, SimpleChatProviderUsageProjectionSource>();
        services.AddScoped<ILlmChatConversationOwnership, LlmChatConversationOwnership>();
        services.AddScoped<ILlmChatOperationRepository, EfLlmChatOperationRepository>();
        services.AddScoped<ILlmChatPromptClaimRepository, EfLlmChatPromptClaimRepository>();
        services.AddScoped<ILlmChatOperationReadStore, EfLlmChatOperationReadStore>();
        services.AddScoped<ILlmChatProjectStructureReportStore, EfLlmChatProjectStructureReportStore>();
        services.AddScoped<ILlmChatTurnStateRepository, EfLlmChatTurnStateRepository>();
        services.AddSingleton<LlmChatHistoryProjection>();
        services.AddSingleton<LlmChatHistorySource>();
        services.AddSingleton<CanDoItAll.AgentFramework.ProviderHistory.IProviderHistorySource>(provider => provider.GetRequiredService<LlmChatHistorySource>());
        services.AddSingleton<CanDoItAll.AgentFramework.ProviderHistory.Persistence.IHistorySourceMaintenance>(provider => provider.GetRequiredService<LlmChatHistorySource>());
        services.AddScoped<ILlmChatInvocationRecordRepository, EfLlmChatInvocationRecordRepository>();
        services.AddScoped<ILlmChatOperationEventRepository, EfLlmChatOperationEventRepository>();
        services.AddScoped<ILlmChatCommitFence, DatabaseProfileLlmChatCommitFence>();
        services.AddSingleton<ILlmChatExecutionLeaseHeartbeatStore,
            DatabaseProfileLlmChatExecutionLeaseHeartbeatStore>();
        services.AddScoped<ILlmChatUnitOfWork, EfLlmChatUnitOfWork>();
        services.AddScoped<ILlmChatRuntimePersistenceBoundary, DatabaseLlmChatRuntimePersistenceBoundary>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProviderUsageProjectionSource,
            SimpleChatProviderUsageProjectionSource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDatabaseTransferHandler, LlmChatsDatabaseTransferHandler>());
        return services;
    }

}
