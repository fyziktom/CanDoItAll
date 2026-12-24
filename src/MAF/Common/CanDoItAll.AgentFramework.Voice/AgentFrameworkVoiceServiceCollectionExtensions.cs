using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.AgentFramework.Voice;

public static class AgentFrameworkVoiceServiceCollectionExtensions
{
    public static IServiceCollection AddAgentFrameworkVoice(this IServiceCollection services)
    {
        services.TryAddScoped<ProviderRuntimeVoiceDriver>();
        services.TryAddSingleton<AgentVoiceInputCapacity>();
        services.TryAddScoped<IAgentVoiceSpeechTextPreprocessor, AgentVoiceSpeechTextPreprocessor>();
        services.TryAddScoped<IAgentVoiceDriverFactory, AgentVoiceDriverFactory>();
        services.TryAddScoped<IAgentVoiceService, AgentVoiceService>();
        services.TryAddScoped<IAgentLiveTranscriptionService, AgentLiveTranscriptionService>();
        return services;
    }
}
