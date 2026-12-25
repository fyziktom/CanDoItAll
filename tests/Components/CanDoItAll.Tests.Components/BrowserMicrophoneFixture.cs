using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;

namespace CanDoItAll.Tests.Components.AgentFramework;

internal sealed class BrowserMicrophoneFixture {
    public AgentVoiceSettings Settings { get; } = AgentVoiceSettings.Default;
    public ProviderRuntimeKey Key { get; } = new(Guid.NewGuid(), "fixture-configuration");
    public bool RequiresReview { get; set; }

    public BrowserMicrophoneFixture() {
        Settings.SpeechToText.IsEnabled = true;
        Settings.SpeechToText.ProviderProfileId = Key.ProviderProfileId;
        Settings.LiveSpeechToText.ProviderProfileId = Key.ProviderProfileId;
    }

    public Task<AgentMicrophoneTarget> PrepareAsync(AgentVoiceAccessSettings? access, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (access is not { CanUseVoiceMode: true } || access.Routing?.Microphone is not null) {
            throw new InvalidOperationException("This fixture expects the agent to use its workspace microphone.");
        }
        return Task.FromResult(new AgentMicrophoneTarget(AgentVoiceSettingsNormalizer.Normalize(Settings), Key, "Fixture microphone", RequiresReview));
    }
}
