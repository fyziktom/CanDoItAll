using Bunit;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.UI.Settings;
using CanDoItAll.AgentFramework.UiSandbox;
using CanDoItAll.Components.BaseLib;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class AgentSettingsSurfaceTests {
    [Fact]
    public void Voice_defaults_offer_only_enabled_models_and_speakers_for_the_selected_operation() {
        using var context = Context();
        var profile = new VoiceSettingsProvider(Guid.NewGuid(), "Split permissions", "chat") {
            Services = [
                new(AgentProviderOperationKind.SynthesizeSpeech, ["special-voice"], "special-voice", ["cedar"]),
                new(AgentProviderOperationKind.SynthesizeRealtimeSpeech, [AgentVoiceDefaults.OpenAiRealtimeSpeechModel],
                    AgentVoiceDefaults.OpenAiRealtimeSpeechModel, [AgentVoiceDefaults.OpenAiVoiceId])
            ]
        };
        var presentation = new VoiceSettingsPresentation(1, new(), [profile], VoiceSettingsStatus.Ready);
        var cut = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation));
        Assert.DoesNotContain(profile.Name, cut.Find("[data-testid='agents-voice-stt-provider']").TextContent);
        Assert.True(profile.CanSpeak(AgentVoiceDriverKind.OpenAiRealtime));
        Assert.False(profile.CanTranscribe(AgentVoiceDriverKind.OpenAiRealtime));
        cut.Find("[data-testid='agents-voice-tts-provider']").Change(profile.Id.ToString("D"));
        Assert.Contains("special-voice", cut.Find("[data-testid='agents-voice-tts-model']").TextContent);
        var speakers = cut.Find("[data-testid='agents-voice-default-voice']").TextContent;
        Assert.Contains("cedar", speakers);
        Assert.DoesNotContain("alloy", speakers);
    }

    [Fact]
    public void Independent_voice_routes_only_offer_compatible_profiles_and_do_not_reuse_cloud_defaults() {
        using var context = Context();
        var live = new VoiceSettingsProvider(Guid.NewGuid(), "OpenAI", "chat") { IsPublicOpenAi = true, SupportsRealtime = true };
        var files = new VoiceSettingsProvider(Guid.NewGuid(), "Files", "") { Audio = new() { TranscriptionModel = "local-stt" } };
        var speech = new VoiceSettingsProvider(Guid.NewGuid(), "Speech", "") { Audio = new() { SpeechModel = "local-tts", Voices = ["local-a"] } };
        var presentation = new VoiceSettingsPresentation(1, new(), [live, files, speech], VoiceSettingsStatus.Ready);
        var intents = new List<VoiceSettingsIntent>();
        var cut = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation).Add(x => x.Intent, intent => intents.Add(intent)));
        cut.Find("[data-testid='agents-voice-mic-mode']").Change(nameof(AgentVoiceMicrophoneMode.Live));
        cut.Find("[data-testid='agents-voice-live-enabled']").Change(true);
        cut.Find("[data-testid='agents-voice-live-provider']").Change(live.Id.ToString("D"));
        cut.Find("[data-testid='agents-voice-stt-driver']").Change(nameof(AgentVoiceDriverKind.VoiceHttp));
        cut.Find("[data-testid='agents-voice-tts-driver']").Change(nameof(AgentVoiceDriverKind.VoiceHttp));
        Assert.DoesNotContain("Speech", cut.Find("[data-testid='agents-voice-stt-provider']").TextContent);
        Assert.DoesNotContain("Files", cut.Find("[data-testid='agents-voice-tts-provider']").TextContent);
        cut.Find("[data-testid='agents-voice-stt-provider']").Change(files.Id.ToString("D"));
        cut.Find("[data-testid='agents-voice-tts-provider']").Change(speech.Id.ToString("D"));
        Assert.DoesNotContain("marin", cut.Find("[data-testid='agents-voice-default-voice']").TextContent);
        cut.Find("[data-testid='agents-voice-default-voice']").Change("local-a");
        cut.Find("[data-testid='agents-voice-test-file']").Click();
        cut.Find("[data-testid='agents-voice-test-live']").Click();
        cut.Find("[data-testid='agents-voice-test-speech']").Click();
        Assert.Equal(new[] { VoiceSettingsAction.PreviewFile, VoiceSettingsAction.PreviewLive, VoiceSettingsAction.PreviewSpeech },
            intents.Select(intent => intent.Action));
        Assert.All(intents, intent => {
            var draft = Assert.IsType<VoiceSettingsValues>(intent.Submission);
            Assert.Equal(live.Id, draft.LiveProviderId);
            Assert.Equal("local-stt", draft.SpeechModel);
            Assert.Equal("local-tts", draft.SynthesisModel);
            Assert.Equal("local-a", draft.VoiceId);
            Assert.Equal("wav", draft.ResponseFormat);
        });
    }

    [Theory]
    [InlineData(VoiceSettingsScenario.Loading)]
    [InlineData(VoiceSettingsScenario.Ready)]
    [InlineData(VoiceSettingsScenario.ProviderPartial)]
    [InlineData(VoiceSettingsScenario.SavedWarning)]
    public void Voice_scenarios_are_service_free(VoiceSettingsScenario scenario) {
        using var context = Context();
        var presentation = VoiceSettingsSandboxFixture.Create(scenario);
        var cut = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation));
        Assert.Contains(presentation.StatusText, cut.Markup, StringComparison.Ordinal);
        if (presentation.Source is not null) {
            Assert.Equal(presentation.Source.SampleText, cut.Find("[data-testid='agents-voice-sample-text']").GetAttribute("value"));
        }
        if (scenario == VoiceSettingsScenario.ProviderPartial) {
            Assert.Equal(presentation.Source!.SynthesisProviderId!.Value.ToString("D"), cut.Find("[data-testid='agents-voice-tts-provider']").GetAttribute("value"));
            Assert.Contains("Existing provider (unavailable in current catalog)", cut.Markup, StringComparison.Ordinal);
        }
    }
    [Theory]
    [InlineData(FloatingChatSettingsScenario.Loading)]
    [InlineData(FloatingChatSettingsScenario.Ready)]
    [InlineData(FloatingChatSettingsScenario.Error)]
    [InlineData(FloatingChatSettingsScenario.SavedWarning)]
    public void Floating_scenarios_are_service_free(FloatingChatSettingsScenario scenario) {
        using var context = Context();
        var presentation = FloatingChatSettingsSandboxFixture.Create(scenario);
        var cut = context.Render<FloatingChatSettingsSurface>(p => p.Add(x => x.Presentation, presentation));
        Assert.Contains(presentation.StatusText, cut.Markup, StringComparison.Ordinal);
        if (presentation.Source is not null) {
            Assert.Equal("12", cut.Find("[data-testid='floating-agent-chat-maximum-active']").GetAttribute("value"));
            Assert.Contains("Live runtime agents, credentials, tool clients, and execution sessions remain per-run", cut.Markup, StringComparison.Ordinal);
        }
    }
    [Fact]
    public void Voice_edits_are_independent_immutable_submissions_and_status_updates_preserve_draft() {
        using var context = Context();
        var presentation = VoiceSettingsSandboxFixture.Create(VoiceSettingsScenario.Ready);
        var intents = new List<VoiceSettingsIntent>();
        var cut = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation).Add(x => x.Intent, value => intents.Add(value)));
        cut.Find("[data-testid='agents-voice-stt-enabled']").Change(true);
        cut.Find("[data-testid='agents-voice-tts-enabled']").Change(true);
        cut.Find("[data-testid='agents-voice-stt-provider']").Change("");
        cut.Find("[data-testid='agents-voice-stt-model']").Change("edited transcription");
        cut.Find("[data-testid='agents-voice-stt-language']").Change("en");
        cut.Find("[data-testid='agents-voice-stt-prompt']").Change("edited prompt");
        cut.Find("[data-testid='agents-voice-tts-model']").Change("edited speech");
        cut.Find("[data-testid='agents-voice-default-voice']").Change("alloy");
        cut.Find("[data-testid='agents-voice-format']").Change("wav");
        cut.Find("[data-testid='agents-voice-sample-text']").Change("edited sample");
        cut.Render(p => p.Add(x => x.Presentation, presentation with { Status = VoiceSettingsStatus.SaveFailed }));
        cut.Find("[data-testid='agents-voice-save']").Click();
        var saved = Assert.Single(intents);
        Assert.Equal(presentation.Source! with { SpeechEnabled = true, SynthesisEnabled = true, SpeechProviderId = null, SpeechModel = "edited transcription", Language = "en", Prompt = "edited prompt", SynthesisModel = "edited speech", VoiceId = "alloy", ResponseFormat = "wav", SampleText = "edited sample" }, saved.Submission);
        cut.Find("[data-testid='agents-voice-sample-text']").Change("later sample");
        cut.Find("[data-testid='agents-voice-play-sample']").Click();
        Assert.Equal("edited sample", saved.Submission!.SampleText);
        Assert.Equal(VoiceSettingsAction.PlaySample, intents[1].Action);
        Assert.Equal("later sample", intents[1].Submission!.SampleText);
        Assert.All(intents, intent => Assert.Equal(presentation.Generation, intent.Generation));
    }
    [Fact]
    public void Floating_all_fields_submit_one_snapshot_and_do_not_change_the_accepted_source() {
        using var context = Context();
        var presentation = FloatingChatSettingsSandboxFixture.Create(FloatingChatSettingsScenario.Ready);
        var intents = new List<FloatingChatSettingsIntent>();
        var cut = context.Render<FloatingChatSettingsSurface>(p => p.Add(x => x.Presentation, presentation).Add(x => x.Intent, value => intents.Add(value)));
        cut.Find("[data-testid='floating-agent-chat-retention']").Input("25");
        cut.Find("[data-testid='floating-agent-chat-maximum-active']").Input("9");
        cut.Find("[data-testid='floating-agent-chat-maximum-prepared']").Input("7");
        cut.Find("[data-testid='floating-agent-chat-prepared-retention']").Input("30");
        cut.Find("[data-testid='floating-agent-chat-adaptive']").Change(false);
        cut.Find("[data-testid='floating-agent-chat-settings-save']").Click();
        Assert.Equal(new FloatingChatSettingsValues(25, 9, 7, false, 30), Assert.Single(intents).Submission);
        Assert.Equal(12, presentation.Source!.MaximumActiveChats);
        cut.Find("[data-testid='floating-agent-chat-maximum-active']").Input("5");
        Assert.Equal(9, intents[0].Submission!.MaximumActiveChats);
    }
    private static BunitContext Context() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        return context;
    }
}
