using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Collaboration.Pages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Modules.Collaboration;

public static class CollaborationModuleServiceCollectionExtensions
{
    public static IServiceCollection AddAccountCollaborationWorkspace(this IServiceCollection services, Func<IServiceProvider, RequireCollaborationAccount> resolve) {
        services.AddScoped(resolve);
        services.Replace(ServiceDescriptor.Scoped<ICollaborationWorkspaceOwner, AccountCollaborationWorkspace>());
        return services.AddPrivateConversations();
    }

    public static IServiceCollection AddPrivateConversations(this IServiceCollection services) {
        services.AddScoped(provider => {
            var profile = provider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile.Profile;
            return new ConversationSearchScope(provider.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("CanDoItAll.Collaboration.PrivateSearch", profile.Id.ToString("N"), profile.Runtime.Fingerprint));
        });
        services.AddScoped<PrivateConversationService>();
        services.AddScoped<IPrivateConversations>(scope => scope.GetRequiredService<PrivateConversationService>());
        services.AddScoped<ConversationTaskOperations>();
        services.AddScoped<ConversationArchiveService>();
        services.AddScoped<ConversationAgentLedger>();
        services.AddScoped<ConversationReviewOperations>();
        return services;
    }

    public static IServiceCollection AddCollaborationModule(this IServiceCollection services)
    {
        services.AddPooledDbContextFactory<CollaborationDbContext>((serviceProvider, optionsBuilder) => {
            var database = serviceProvider.GetRequiredService<ICanonicalRuntimeDatabase>();
            AppDbContextOptionsConfigurator.Configure(optionsBuilder, database.Profile);
        });
        services.AddPooledDbContextFactory<PrivateConversationDbContext>((serviceProvider, optionsBuilder) => {
            var database = serviceProvider.GetRequiredService<ICanonicalRuntimeDatabase>();
            AppDbContextOptionsConfigurator.Configure(optionsBuilder, database.Profile);
        });
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectTransferTargetStateParticipant,
            CollaborationProjectTransferTargetStateParticipant>());
        services.AddScoped<CollaborationService>();
        services.AddScoped<ICollaborationWorkspaceOwner>(provider => provider.GetRequiredService<CollaborationService>());
        return services;
    }
}

public static class CollaborationModuleAssemblyMarker;
