using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed partial class AgentVoiceTests {
    [Fact]
    public async Task Independent_agent_routes_do_not_change_or_require_workspace_voice_settings() {
        var profile = AudioProfile() with { IsPrivateProvider = true };
        var (voice, driver) = CreateVoiceService(profile, enabled: false, results: ["Hello"]);
        var route = new AgentVoiceRoute {
            IsEnabled = true, ProviderProfileId = profile.Id, DriverKind = AgentVoiceDriverKind.VoiceHttp
        };
        var access = new AgentVoiceAccessSettings {
            CanUseVoiceMode = true,
            Routing = new AgentVoiceRouting {
                Microphone = route,
                Files = route with { Model = TranscriptionId, Language = "cs" },
                Speech = route with { VoiceId = "jirka" }
            }
        };
        var saved = AgentVoiceAccessMetadata.Read(AgentVoiceAccessMetadata.Write("{}", access));
        Assert.True(access.Matches(saved));
        var microphone = await voice.PrepareMicrophoneAsync(saved, null, CancellationToken.None);
        Assert.True(microphone.RequiresReview);
        Assert.Equal(TranscriptionId, microphone.Settings.SpeechToText.Model);
        Assert.False((await voice.GetSettingsAsync()).SpeechToText.IsEnabled);
        var transcript = await voice.TranscribeAsync(new AgentVoiceTranscriptionRequest([1], "voice.wav", "audio/wav") {
            AgentVoiceAccess = saved
        });
        Assert.Equal("Hello", transcript.Text);
        Assert.Equal("cs", Assert.Single(driver.TranscriptionRequests).Settings.Language);
        var speech = await voice.SynthesizeAsync(new("Hello", saved));
        Assert.Equal("jirka", speech.VoiceId);
        Assert.Equal(SpeechId, speech.Model);
        await Assert.ThrowsAsync<AgentVoiceException>(() => voice.SynthesizeAsync(new("Hello", saved, "marin")));
        Assert.Single(driver.SynthesisRequests);
    }

    [Fact]
    public async Task Disabled_or_retired_routes_cannot_fall_back_to_workspace_settings() {
        var provider = CreateProvider();
        var (voice, driver) = CreateVoiceService(provider);
        var access = new AgentVoiceAccessSettings {
            CanUseVoiceMode = true,
            Routing = new AgentVoiceRouting {
                Microphone = new(),
                Files = new(),
                Speech = new() { IsEnabled = true, ProviderProfileId = Guid.NewGuid(), VoiceId = "marin" }
            }
        };
        await Assert.ThrowsAsync<AgentVoiceException>(() => voice.PrepareMicrophoneAsync(access, null, CancellationToken.None));
        await Assert.ThrowsAsync<AgentVoiceException>(() => voice.TranscribeAsync(new AgentVoiceTranscriptionRequest([1], "voice.wav", "audio/wav") {
            AgentVoiceAccess = access
        }));
        await Assert.ThrowsAsync<AgentVoiceException>(() => voice.SynthesizeAsync(new("Hello", access)));
        Assert.Empty(driver.SynthesisRequests);
        Assert.Empty(driver.TranscriptionRequests);
        access.Routing = new() { Files = new() { IsEnabled = true, ProviderProfileId = provider.Id, DriverKind = AgentVoiceDriverKind.OpenAiRealtime } };
        Assert.Throws<InvalidOperationException>(() => AgentVoiceAccessMetadata.Write("{}", access));
    }
}
