using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Editing;
using CanDoItAll.SharedKernel;
using CanDoItAll.Infrastructure.Editing;
using Microsoft.EntityFrameworkCore;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CanDoItAll.Modules.Prompts;

public static class PromptsModuleServiceCollectionExtensions
{
    public static IServiceCollection AddPromptsModule(this IServiceCollection services) {
        services.TryAddSingleton<EditingChangeFeed>();
        services.TryAddScoped<EditingOperationContext>();
        services.TryAddScoped<IPromptGalleryUiAccess, UnavailablePromptGalleryUiAccess>();
        services.TryAddScoped<IPromptTestSuiteAccess, UnavailablePromptTestSuiteAccess>();
        services.TryAddScoped<IPromptTestSuiteService, PromptTestSuiteService>();
        services.TryAddScoped<IPromptExperiments, PromptExperiments>();
        services.TryAddScoped<IPromptHistory, PromptHistory>();
        services.TryAddSingleton<PromptFirewall>();
        services.TryAddSingleton<PromptPolicyCoordinator>();
        services.AddHostedService<PromptPolicyRenewalService>();
        services.TryAddSingleton<PromptEffectAudit>();
        services.TryAddSingleton<InferenceAdmissions>();
        services.TryAddSingleton<IPromptFirewall>(provider => provider.GetRequiredService<PromptFirewall>());
        services.TryAddScoped<IPromptFirewallApiWindow, UnavailablePromptFirewallApiWindow>();
        services.TryAddScoped<IPromptPolicyAccess, UnavailablePromptPolicyAccess>();
        services.TryAddScoped<IPromptPolicyAdministration, PromptPolicyAdministration>();
        services.TryAddScoped<PromptTrainingService>();
        services.TryAddScoped<IPromptGalleryOverviewService, PromptGalleryOverviewService>();
        services.TryAddScoped(provider => {
            var database = provider.GetRequiredService<ICanonicalRuntimeDatabase>();
            var feed = provider.GetRequiredService<EditingChangeFeed>();
            return new PromptGalleryChanges(feed, feed,
                new(EditingScopeKind.Dataset, database.Profile.Profile.Id, database.Generation),
                provider.GetRequiredService<EditingOperationContext>());
        });
        services.AddPooledDbContextFactory<PromptsDbContext>((provider, options) => {
            AppDbContextOptionsConfigurator.Configure(options, provider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile);
        });
        services.TryAddScoped<IPromptArtifactProjectionQueryService, PromptArtifactProjectionQueryService>();
        services.TryAddScoped<IPromptGalleryMutationService, PromptGalleryMutationService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<
            IProjectTransferTargetStateParticipant,
            PromptsProjectTransferTargetStateParticipant>());
        services.TryAddScoped<IPromptGallerySearchDriver, EfPromptGallerySearchDriver>();
        services.TryAddSingleton<DisabledPromptGalleryProjectionDriver>();
        services.TryAddSingleton<IPromptGalleryProjectionDriver>(serviceProvider =>
            serviceProvider.GetRequiredService<DisabledPromptGalleryProjectionDriver>());
        services.TryAddSingleton<PromptGalleryCompatibilityEvaluator>();
        services.TryAddSingleton<PromptGallerySeedLoader>();
        services.TryAddScoped<PromptGallerySeedImporter>();
        services.TryAddScoped<PromptGalleryProjectionCoordinator>();
        services.TryAddScoped<IPromptGalleryProjectionCoordinator>(serviceProvider =>
            serviceProvider.GetRequiredService<PromptGalleryProjectionCoordinator>());
        services.TryAddScoped<PromptsService>();
        services.TryAddScoped<IPromptGalleryService>(serviceProvider =>
            serviceProvider.GetRequiredService<PromptsService>());
        services.TryAddScoped<IPromptGalleryImportService>(serviceProvider =>
            serviceProvider.GetRequiredService<PromptsService>());
        services.TryAddSingleton<IPromptGalleryCuratorLauncher, UnavailablePromptGalleryCuratorLauncher>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, PromptGallerySeedImportHostedService>());
        return services;
    }

    public static IServiceCollection AddPromptGallerySearchIndexProjection(this IServiceCollection services)
    {
        services.Replace(
            ServiceDescriptor.Scoped<IPromptGalleryProjectionDriver, SearchIndexPromptGalleryProjectionDriver>());
        return services;
    }
}

internal sealed class UnavailablePromptFirewallApiWindow : IPromptFirewallApiWindow {
    public bool Available => false;
    public DateTimeOffset? OpenUntilUtc => null;
    public ValueTask OpenAsync(CancellationToken token) => throw new NotSupportedException();
    public ValueTask CloseAsync(CancellationToken token) => throw new NotSupportedException();
}

internal sealed class UnavailablePromptPolicyAccess : IPromptPolicyAccess {
    public ValueTask<string> RequireAdministratorAsync(CancellationToken token) =>
        throw new UnauthorizedAccessException("Firewall administration requires an authenticated host.");
}

public static class PromptsModuleAssemblyMarker;

