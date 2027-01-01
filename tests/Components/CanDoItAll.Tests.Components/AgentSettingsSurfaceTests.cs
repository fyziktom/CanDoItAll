using Bunit;
using CanDoItAll.AgentFramework.Editor.UI;
using Microsoft.AspNetCore.Components.Forms;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.UI.Settings;
using CanDoItAll.AgentFramework.UiSandbox;
using CanDoItAll.Components.BaseLib;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class AgentSettingsSurfaceTests {
    [Fact]
    public void Workspace_auto_send_is_opt_in_and_agents_can_override_or_inherit_it_without_replacing_their_microphone() {
        using var context = Context();
        var presentation = new VoiceSettingsPresentation(1, new(), [], VoiceSettingsStatus.Ready);
        var settings = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation));
        Assert.False(presentation.Editor.Draft.AutoSendRecording);
        settings.Find("[data-testid='agents-voice-auto-send']").Change(true);
        Assert.True(presentation.Editor.Draft.AutoSendRecording);
        var model = new AgentEditorModel();
        model.VoiceAccess.CanUseVoiceMode = true;
        var route = new AgentVoiceRoute { IsEnabled = true, ProviderProfileId = Guid.NewGuid() };
        model.VoiceAccess.Routing = new() { Microphone = route };
        var state = new AgentEditorCoreState(new(Guid.NewGuid()), new EditContext(model)) {
            VoiceServices = [new(route, AgentProviderOperationKind.TranscribeSpeech, "Remote", false, "file", [])],
            VoiceDefaults = new("Remote", "Off", "Off", presentation.Editor.Draft.AutoSendRecording)
        };
        var agent = context.Render<AgentVoiceRouteFields>(p => p.Add(x => x.State, state)
            .Add(x => x.Slot, AgentVoiceRouteFields.VoiceSlot.Microphone));
        const string selector = "[data-testid='agents-catalog-voice-auto-send']";
        Assert.Contains("Workspace · Send automatically", agent.Find(selector).TextContent);
        foreach (bool? choice in new bool?[] { false, true, null }) {
            agent.Find(selector).Change(choice?.ToString().ToLowerInvariant() ?? string.Empty);
            var saved = AgentVoiceAccessMetadata.Read(AgentVoiceAccessMetadata.Write("{}", model.VoiceAccess));
            Assert.Equal(choice, saved.Routing!.AutoSendRecording);
            Assert.Equal(route, saved.Routing.Microphone);
        }
    }

    [Fact]
    public void Agent_microphone_language_can_be_selected_by_name_or_kept_as_a_driver_specific_code() {
        using var context = Context();
        var model = new AgentEditorModel();
        model.VoiceAccess.CanUseVoiceMode = true;
        var route = new AgentVoiceRoute { ProviderProfileId = Guid.NewGuid(), IsEnabled = true, DriverKind = AgentVoiceDriverKind.VoiceHttp };
        model.VoiceAccess.Routing = new() { Microphone = route with { Language = "pt-BR" } };
        var state = new AgentEditorCoreState(new(Guid.NewGuid()), new EditContext(model)) {
            VoiceServices = [new(route, AgentProviderOperationKind.TranscribeSpeech, "On site", true, "file-stt", [])]
        };
        var cut = context.Render<AgentVoiceRouteFields>(p => p.Add(x => x.State, state)
            .Add(x => x.Slot, AgentVoiceRouteFields.VoiceSlot.Microphone));
        const string picker = "[data-testid='agents-catalog-voice-microphone-language']";
        const string custom = "[data-testid='agents-catalog-voice-microphone-language-custom']";
        Assert.Equal("pt-BR", cut.Find(custom).GetAttribute("value"));
        Assert.Contains("Czech", cut.Find(picker + " option[value='cs']").TextContent);
        cut.Find(picker).Change("cs");
        Assert.Equal("cs", model.VoiceAccess.Routing.Microphone!.Language);
        Assert.Empty(cut.FindAll(custom));
        cut.Find(picker).Change(cut.Find(picker + " option:last-child").GetAttribute("value"));
        cut.Find(custom).Change("en-GB");
        Assert.Equal("en-GB", model.VoiceAccess.Routing.Microphone!.Language);
        cut.Find(picker).Change("");
        Assert.Empty(model.VoiceAccess.Routing.Microphone!.Language);
        Assert.Empty(cut.FindAll(custom));
    }

    [Fact]
    public void Agent_speakers_follow_the_workspace_or_selected_service_and_keep_stale_values_visible() {
        using var context = Context();
        var model = new AgentEditorModel();
        model.VoiceAccess.CanUseVoiceMode = true;
        model.VoiceAccess.PreferredVoiceId = "retired";
        var local = new AgentVoiceRoute { ProviderProfileId = Guid.NewGuid(), IsEnabled = true, DriverKind = AgentVoiceDriverKind.VoiceHttp };
        var live = new AgentVoiceRoute { ProviderProfileId = Guid.NewGuid(), IsEnabled = true, DriverKind = AgentVoiceDriverKind.OpenAiRealtime };
        var state = new AgentEditorCoreState(new(Guid.NewGuid()), new EditContext(model)) {
            SpeechVoices = ["workspace-speaker"],
            VoiceServices = [
                new(local, AgentProviderOperationKind.SynthesizeSpeech, "On site", true, "local-tts", ["local-speaker"]),
                new(live, AgentProviderOperationKind.SynthesizeRealtimeSpeech, "Remote", false, "realtime", ["marin", "cedar"])
            ]
        };
        var cut = context.Render<AgentVoiceRouteFields>(p => p.Add(x => x.State, state)
            .Add(x => x.Slot, AgentVoiceRouteFields.VoiceSlot.Speech));
        const string service = "[data-testid='agents-catalog-voice-speech']";
        const string picker = "[data-testid='agents-catalog-voice-override']";
        Assert.Contains("retired (unavailable)", cut.Find(picker).TextContent);
        Assert.Contains("workspace-speaker", cut.Find(picker).TextContent);
        Assert.Equal("retired", model.VoiceAccess.PreferredVoiceId);
        cut.Find(service).Change("2");
        Assert.Equal("local-speaker", model.VoiceAccess.Routing!.Speech!.VoiceId);
        Assert.DoesNotContain("workspace-speaker", cut.Find(picker).TextContent);
        cut.Find(service).Change("3");
        Assert.DoesNotContain("local-speaker", cut.Find(picker).TextContent);
        cut.Find(picker).Change("cedar");
        Assert.Equal("cedar", model.VoiceAccess.Routing.Speech!.VoiceId);
        cut.Find(service).Change("0");
        Assert.Null(model.VoiceAccess.Routing.Speech);
        Assert.Empty(model.VoiceAccess.PreferredVoiceId);
        Assert.Contains("workspace-speaker", cut.Find(picker).TextContent);
    }

    [Fact]
    public void Workspace_speakers_are_model_specific_and_shared_choices_are_authoritative() {
        using var context = Context();
        var local = new VoiceSettingsProvider(Guid.NewGuid(), "OpenAI", "chat") {
            Services = [new(AgentProviderOperationKind.SynthesizeSpeech, ["tts-1", AgentVoiceDefaults.OpenAiSpeechModel], "tts-1")]
        };
        var shared = new VoiceSettingsProvider(Guid.NewGuid(), "Shared", "chat") {
            IsShared = true,
            Services = [new(AgentProviderOperationKind.SynthesizeSpeech, ["remote-tts"], "remote-tts", ["remote-speaker"])]
        };
        var initial = new VoiceSettingsValues {
            SynthesisProviderId = local.Id, SynthesisDriver = AgentVoiceDriverKind.OpenAi, SynthesisModel = "tts-1", VoiceId = "alloy"
        };
        var presentation = new VoiceSettingsPresentation(1, initial, [local, shared], VoiceSettingsStatus.Ready);
        var cut = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation));
        const string picker = "[data-testid='agents-voice-default-voice']";
        Assert.DoesNotContain("marin", cut.Find(picker).TextContent);
        cut.Find("[data-testid='agents-voice-tts-model']").Change(AgentVoiceDefaults.OpenAiSpeechModel);
        Assert.Contains("marin", cut.Find(picker).TextContent);
        cut.Find("[data-testid='agents-voice-tts-provider']").Change(shared.Id.ToString("D"));
        Assert.Equal("remote-speaker", presentation.Editor.Draft.VoiceId);
        Assert.DoesNotContain("alloy", cut.Find(picker).TextContent);
    }

    [Fact]
    public void Selecting_a_public_profile_uses_realtime_and_all_supported_voices_without_changing_the_microphone() {
        using var context = Context();
        var provider = new VoiceSettingsProvider(Guid.NewGuid(), "OpenAI", "chat") { IsPublicOpenAi = true, SupportsRealtime = true };
        var initial = new VoiceSettingsValues { SynthesisEnabled = true };
        Assert.Equal(AgentVoiceDriverKind.OpenAiRealtime, initial.SynthesisDriver);
        Assert.Equal(AgentVoiceDefaults.OpenAiRealtimeSpeechModel, initial.SynthesisModel);
        Assert.Equal(AgentVoiceDefaults.WaveFormat, initial.ResponseFormat);
        var presentation = new VoiceSettingsPresentation(1, initial, [provider], VoiceSettingsStatus.Ready);
        var cut = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation));
        Assert.DoesNotContain(AgentVoiceDefaults.OpenAiSpeechModel, cut.Markup);
        cut.Find("[data-testid='agents-voice-tts-provider']").Change(provider.Id.ToString("D"));
        var draft = presentation.Editor.Draft;
        Assert.Equal(AgentVoiceDriverKind.OpenAiRealtime, draft.SynthesisDriver);
        Assert.Equal(AgentVoiceDefaults.OpenAiRealtimeSpeechModel, draft.SynthesisModel);
        Assert.Equal(AgentVoiceDefaults.WaveFormat, draft.ResponseFormat);
        Assert.Equal(AgentVoiceMicrophoneMode.AfterStop, draft.MicrophoneMode);
        Assert.False(draft.LiveEnabled);
        Assert.Equal(AgentVoiceDefaults.OpenAiRealtimeVoiceIds,
            cut.FindAll("[data-testid='agents-voice-default-voice'] option").Select(option => option.TextContent));
        Assert.DoesNotContain(AgentVoiceDefaults.OpenAiSpeechModel, cut.Markup);
    }

    [Fact]
    public void Retiring_saved_speech_is_visible_until_review_and_no_retiring_model_is_prefilled() {
        using var context = Context();
        var provider = new VoiceSettingsProvider(Guid.NewGuid(), "OpenAI", "chat") {
            IsPublicOpenAi = true,
            Services = [
                new(AgentProviderOperationKind.SynthesizeSpeech, [AgentVoiceDefaults.OpenAiSpeechModel], AgentVoiceDefaults.OpenAiSpeechModel),
                new(AgentProviderOperationKind.SynthesizeRealtimeSpeech, [AgentVoiceDefaults.OpenAiRealtimeSpeechModel],
                    AgentVoiceDefaults.OpenAiRealtimeSpeechModel, ["cedar"])
            ]
        };
        var initial = new VoiceSettingsValues {
            SynthesisEnabled = true, SynthesisProviderId = provider.Id, SynthesisDriver = AgentVoiceDriverKind.OpenAi,
            SynthesisModel = AgentVoiceDefaults.OpenAiSpeechModel
        };
        var presentation = new VoiceSettingsPresentation(1, initial, [provider], VoiceSettingsStatus.Ready);
        var cut = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation));
        Assert.Equal(initial, presentation.Editor.Draft);
        var retirement = ProviderLifecycleRules.FindPublic(AgentProviderOperationKind.SynthesizeSpeech, initial.SynthesisModel);
        Assert.NotNull(retirement);
        Assert.Contains(retirement.Description, cut.Markup);
        cut.Find("[data-testid='agents-voice-tts-driver']").Change(nameof(AgentVoiceDriverKind.OpenAiRealtime));
        Assert.Equal("cedar", presentation.Editor.Draft.VoiceId);
        Assert.Equal(AgentVoiceDefaults.WaveFormat, presentation.Editor.Draft.ResponseFormat);
        cut.Find("[data-testid='agents-voice-tts-driver']").Change(nameof(AgentVoiceDriverKind.OpenAi));
        Assert.Empty(presentation.Editor.Draft.SynthesisModel);
        Assert.True(cut.Find("[data-testid='agents-voice-save']").HasAttribute("disabled"));
        Assert.Equal(initial, presentation.Editor.Original);
    }

    [Fact]
    public void Workspace_file_and_live_language_hints_are_independent() {
        using var context = Context();
        var presentation = new VoiceSettingsPresentation(1, new() { LiveEnabled = true }, [], VoiceSettingsStatus.Ready);
        var cut = context.Render<VoiceSettingsSurface>(p => p.Add(x => x.Presentation, presentation));
        cut.Find("[data-testid='agents-voice-stt-language']").Change("cs");
        cut.Find("[data-testid='agents-voice-live-language']").Change("en");
        Assert.Equal("cs", presentation.Editor.Draft.Language);
        Assert.Equal("en", presentation.Editor.Draft.LiveLanguage);
    }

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
        Assert.Empty(cut.FindAll("[data-testid='agents-voice-stt-driver'], [data-testid='agents-voice-tts-driver']"));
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
        Assert.True(cut.Find("[data-testid='agents-voice-save']").HasAttribute("disabled"));
        cut.Find("[data-testid='agents-voice-stt-provider']").Change(presentation.Source!.SpeechProviderId!.Value.ToString("D"));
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
        Assert.Equal(presentation.Source! with { SpeechEnabled = true, SynthesisEnabled = true, SpeechModel = "edited transcription", Language = "en", Prompt = "edited prompt", SynthesisModel = "edited speech", VoiceId = "alloy", ResponseFormat = "wav", SampleText = "edited sample" }, saved.Submission);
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
