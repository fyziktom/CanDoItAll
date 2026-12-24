using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Voice;

public sealed class AgentVoiceDriverFactory(ProviderRuntimeVoiceDriver providerRuntimeVoiceDriver) : IAgentVoiceDriverFactory
{
    public ISpeechToTextVoiceDriver CreateSpeechToTextDriver(AgentVoiceDriverKind driverKind)
    {
        if (driverKind is not (AgentVoiceDriverKind.OpenAi or AgentVoiceDriverKind.VoiceHttp)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "This driver cannot transcribe recordings.");
        }
        return providerRuntimeVoiceDriver.For(driverKind);
    }

    public ITextToSpeechVoiceDriver CreateTextToSpeechDriver(AgentVoiceDriverKind driverKind)
    {
        if (driverKind is not (AgentVoiceDriverKind.OpenAi or AgentVoiceDriverKind.VoiceHttp or AgentVoiceDriverKind.OpenAiRealtime)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "This speech driver is not registered.");
        }
        return providerRuntimeVoiceDriver.For(driverKind);
    }
}
