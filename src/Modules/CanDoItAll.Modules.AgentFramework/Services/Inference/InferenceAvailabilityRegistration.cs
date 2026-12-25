using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Modules.AgentFramework;

internal static class InferenceAvailabilityRegistration {
    private const string Client = "inference-metadata";

    public static void AddInferenceAvailability(this IServiceCollection services, IConfiguration configuration) {
        services.TryAddSingleton(_ => new InferenceNetwork(configuration.GetValue<bool>("Inference:OfflineMode")));
        services.TryAddSingleton<InferenceChecks>();
        services.TryAddSingleton<IInferenceExecutionPolicy, InferenceExecutionPolicy>();
        services.AddHttpClient(Client).ConfigurePrimaryHttpMessageHandler(() => !AgentProviderHostCapabilities.SupportsNetworkMetadata
            ? throw new PlatformNotSupportedException("Service metadata checks run on the CanDoItAll host.")
            : new SocketsHttpHandler {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(1)
        });
        services.AddSingleton<IInferenceReadinessProbe>(sp =>
            new OllamaReadinessProbe(sp.GetRequiredService<IHttpClientFactory>().CreateClient(Client)));
        services.AddSingleton<IInferenceReadinessProbe>(sp =>
            new ComfyUiReadinessProbe(sp.GetRequiredService<IHttpClientFactory>().CreateClient(Client)));
        services.TryAddScoped<InferenceAvailability>();
        services.TryAddScoped<IInferenceAvailability>(sp => sp.GetRequiredService<InferenceAvailability>());
        services.TryAddScoped<IInferenceCatalog>(sp => sp.GetRequiredService<InferenceAvailability>());
    }
}
