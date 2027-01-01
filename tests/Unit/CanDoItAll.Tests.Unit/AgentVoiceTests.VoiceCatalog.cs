using System.Net;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Tests.Support;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed partial class AgentVoiceTests {
    [Fact]
    public void New_OpenAI_profile_prefers_realtime_and_requires_draft_review() {
        var endpoint = ManagedSeedProviderFallbacks.OpenAiBaseUrl;
        var model = ManagedSeedProviderFallbacks.OpenAiDefaultModel;
        var config = OpenAiStarterServices.Configure("{}", endpoint, model,
            [model, OpenAiModelIds.DefaultImageModel, OpenAiModelIds.GptImage2, AgentVoiceDefaults.OpenAiSpeechModel,
                AgentVoiceDefaults.OpenAiTranscriptionModel, AgentVoiceDefaults.OpenAiLiveTranscriptionModel,
                AgentVoiceDefaults.OpenAiRealtimeSpeechModel]);
        var profile = new ProviderProfile(Guid.NewGuid(), "First profile", ProviderKind.OpenAi, endpoint, "", model,
            ProviderTransportKind.Responses, true, true, true, false, true, config, "", "", null, [model]);
        InferenceServices.Validate(profile);
        Assert.True(InferenceServices.Allows(profile, AgentProviderOperationKind.CompleteChat, model));
        Assert.True(InferenceServices.Allows(profile, AgentProviderOperationKind.AnalyzeImage, model));
        Assert.True(InferenceServices.Allows(profile, AgentProviderOperationKind.Decide, model));
        Assert.Equal([OpenAiModelIds.DefaultImageModel], InferenceServices.Models(profile, AgentProviderOperationKind.GenerateImage));
        Assert.Equal([OpenAiModelIds.DefaultImageModel], InferenceServices.Models(profile, AgentProviderOperationKind.EditImage));
        Assert.False(InferenceServices.Supports(profile, AgentProviderOperationKind.SynthesizeSpeech));
        var voice = Assert.IsType<AgentVoiceSettings>(OpenAiStarterServices.CreateVoiceDefaults(profile.Id, config));
        Assert.Equal(AgentVoiceMicrophoneMode.Live, voice.MicrophoneMode);
        Assert.False(voice.AutoSendRecording);
        Assert.Equal(AgentVoiceDefaults.OpenAiLiveTranscriptionModel, voice.LiveSpeechToText.Model);
        Assert.Equal(AgentVoiceDefaults.OpenAiRealtimeSpeechModel, voice.TextToSpeech.Model);
        Assert.Equal(AgentVoiceDefaults.WaveFormat, voice.TextToSpeech.ResponseFormat);
        Assert.True(voice.SpeechToText.IsEnabled && voice.LiveSpeechToText.IsEnabled && voice.TextToSpeech.IsEnabled);
        Assert.Equal(profile.Id, voice.SpeechToText.ProviderProfileId);
        Assert.Equal(profile.Id, voice.LiveSpeechToText.ProviderProfileId);
        Assert.Equal(profile.Id, voice.TextToSpeech.ProviderProfileId);
        Assert.Equal(AgentVoiceDriverKind.OpenAiRealtime, voice.TextToSpeech.DriverKind);
        Assert.Equal(AgentVoiceDefaults.OpenAiRealtimeVoiceIds,
            InferenceServices.Voices(profile, AgentProviderOperationKind.SynthesizeRealtimeSpeech, voice.TextToSpeech.Model));
        Assert.True(JsonSerializer.Deserialize<AgentVoiceSettings>(JsonSerializer.Serialize(voice))!.IsCompatible());
    }

    [Fact]
    public void Shared_demo_upgrades_its_own_old_routes_once_and_preserves_manual_or_disabled_ones() {
        var provider = CreateProvider(baseUrl: ManagedSeedProviderFallbacks.OpenAiBaseUrl);
        var settings = new AgentVoiceSettings {
            SpeechToText = new() { IsEnabled = true, ProviderProfileId = provider.Id, Language = "cs" },
            TextToSpeech = new() { IsEnabled = true, ProviderProfileId = provider.Id, VoiceId = "alloy" }
        };
        Assert.True(SharedConversationScenario.ApplyVoiceDefaults(settings, provider, initialize: false));
        Assert.Equal(AgentVoiceMicrophoneMode.Live, settings.MicrophoneMode);
        Assert.Equal(provider.Id, settings.LiveSpeechToText.ProviderProfileId);
        Assert.Equal("cs", settings.LiveSpeechToText.Language);
        Assert.Equal(AgentVoiceDefaults.OpenAiLiveTranscriptionModel, settings.LiveSpeechToText.Model);
        Assert.Equal(AgentVoiceDriverKind.OpenAiRealtime, settings.TextToSpeech.DriverKind);
        Assert.Equal(AgentVoiceDefaults.OpenAiRealtimeSpeechModel, settings.TextToSpeech.Model);
        Assert.Equal(AgentVoiceDefaults.WaveFormat, settings.TextToSpeech.ResponseFormat);
        Assert.Equal("alloy", settings.TextToSpeech.VoiceId);
        Assert.False(SharedConversationScenario.ApplyVoiceDefaults(settings, provider, initialize: false));
        Assert.False(SharedConversationScenario.ApplyVoiceDefaults(AgentVoiceSettings.Default, provider, initialize: false));
        var local = new AgentVoiceSettings {
            SpeechToText = new() { IsEnabled = true, DriverKind = AgentVoiceDriverKind.VoiceHttp, ProviderProfileId = Guid.NewGuid() },
            TextToSpeech = new() { IsEnabled = true, DriverKind = AgentVoiceDriverKind.VoiceHttp, ProviderProfileId = Guid.NewGuid() }
        };
        Assert.False(SharedConversationScenario.ApplyVoiceDefaults(local, provider, initialize: true));
        Assert.Equal(AgentVoiceMicrophoneMode.AfterStop, local.MicrophoneMode);
        Assert.Equal(AgentVoiceDriverKind.VoiceHttp, local.TextToSpeech.DriverKind);
    }

    [Fact]
    public void Starter_services_respect_restricted_accounts_and_compatible_endpoints() {
        var chat = OpenAiModelIds.Gpt62Sol;
        Assert.Equal(chat, OpenAiStarterServices.RecommendChat(["unknown", chat]));
        var config = OpenAiStarterServices.Configure("{}", ManagedSeedProviderFallbacks.OpenAiBaseUrl, chat, [chat]);
        Assert.Empty(DecisionModelPolicy.Read(config));
        Assert.Null(OpenAiStarterServices.CreateVoiceDefaults(Guid.NewGuid(), config));
        var filesOnly = OpenAiStarterServices.Configure("{}", ManagedSeedProviderFallbacks.OpenAiBaseUrl, chat,
            [chat, AgentVoiceDefaults.OpenAiTranscriptionModel]);
        var recorded = OpenAiStarterServices.CreateVoiceDefaults(Guid.NewGuid(), filesOnly)!;
        Assert.Equal(AgentVoiceMicrophoneMode.AfterStop, recorded.MicrophoneMode);
        Assert.True(recorded.SpeechToText.IsEnabled);
        Assert.False(recorded.LiveSpeechToText.IsEnabled);
        Assert.False(recorded.TextToSpeech.IsEnabled);
        Assert.Equal(AgentVoiceDefaults.OpenAiRealtimeSpeechModel, recorded.TextToSpeech.Model);
        var services = InferenceServices.Read(config)!.Services;
        Assert.Equal([AgentProviderOperationKind.CompleteChat, AgentProviderOperationKind.AnalyzeImage],
            services.Select(service => service.Operation));
        Assert.All(services, service => Assert.Equal([chat], service.Models));
        Assert.Equal("{}", OpenAiStarterServices.Configure("{}", "https://example.invalid/v1", chat, [chat]));
        var speech = AgentVoiceDefaults.OpenAiRealtimeSpeechModel;
        var restricted = InferenceServices.Write(config, new(InferenceServices.Version,
            [new(AgentProviderOperationKind.SynthesizeRealtimeSpeech, [speech], speech, ["cedar"])]));
        Assert.Equal("cedar", OpenAiStarterServices.CreateVoiceDefaults(Guid.NewGuid(), restricted)!.TextToSpeech.VoiceId);
    }

    [Fact]
    public async Task Voice_catalog_reads_Piper_speaker_names_and_keeps_single_speaker_models() {
        var profile = AudioProfile(LocalVoice with { Protocol = VoiceHttpProtocol.Piper, TranscriptionModel = null });
        var handler = CatalogResponse("""
            {
                "en_GB-multi": { "speaker_id_map": { "Ada": 2, "Bob": 0 }, "num_speakers": 3 },
                "cs_CZ-single": { "num_speakers": 1 },
                "pl_PL-default": { "speaker_id_map": {} }
            }
            """);
        using var client = new HttpClient(handler);
        var driver = new VoiceHttpProviderDriver(client, new NoVoiceCredentials());
        var models = await driver.ListSpeechModelsAsync(profile, _ => ValueTask.CompletedTask, CancellationToken.None);

        Assert.Equal(HttpMethod.Get, handler.Request!.Method);
        Assert.Equal($"{LocalRoot}/voices", handler.Request.RequestUri!.AbsoluteUri);
        Assert.Null(handler.Request.Headers.Authorization);
        Assert.Null(handler.Request.Content);
        Assert.Equal(["en_GB-multi", "cs_CZ-single", "pl_PL-default"], models.Select(model => model.Id));
        Assert.Equal(["Ada", "Bob"], models[0].Voices);
        Assert.Empty(models[1].Voices);
        Assert.Empty(models[2].Voices);
    }

    [Fact]
    public async Task Voice_catalog_reads_Speaches_per_model_without_mixing_transcription_and_speech() {
        var profile = AudioProfile(LocalVoice with { Authentication = VoiceHttpAuthentication.Bearer }) with {
            BaseUrl = "https://voice.example.org/company/v1/", ApiKeyEnvironmentVariable = $"secret:{Guid.NewGuid():D}"
        };
        var handler = CatalogResponse("""
            {"models": [
                {"id": "transcription-only"},
                {"id": "team/piper", "voices": [{"id": "Alice", "name": "Display name"}, {"id": "Bob"}]},
                {"id": "team/kokoro", "voices": [{"id": "Celia"}]}
            ]}
            """);
        using var client = new HttpClient(handler);
        var driver = new VoiceHttpProviderDriver(client, new FixedProviderDriverCredentialResolver("test-key"));
        using var lifetime = new CancellationTokenSource();
        var checks = new List<bool>();
        var models = await driver.ListSpeechModelsAsync(profile, token => {
            Assert.Equal(lifetime.Token, token);
            checks.Add(handler.Request is not null);
            return ValueTask.CompletedTask;
        }, lifetime.Token);

        Assert.Equal([false, true], checks);
        Assert.Equal(HttpMethod.Get, handler.Request!.Method);
        Assert.Equal("https://voice.example.org/company/v1/audio/models", handler.Request.RequestUri!.AbsoluteUri);
        Assert.Null(handler.Request.Content);
        Assert.Equal("Bearer test-key", handler.Request.Headers.Authorization!.ToString());
        Assert.Equal(["team/piper", "team/kokoro"], models.Select(model => model.Id));
        Assert.Equal(["Alice", "Bob"], models[0].Voices);
        Assert.Equal(["Celia"], models[1].Voices);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Voice_catalog_rejects_revoked_access_before_dispatch_and_before_return(bool afterDispatch) {
        var handler = CatalogResponse("""{"models":[{"id":"voice","voices":[{"id":"a"}]}]}""");
        using var client = new HttpClient(handler);
        var driver = new VoiceHttpProviderDriver(client, new NoVoiceCredentials());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => driver.ListSpeechModelsAsync(AudioProfile(),
            _ => (handler.Request is not null) == afterDispatch
                ? ValueTask.FromException(new UnauthorizedAccessException())
                : ValueTask.CompletedTask, CancellationToken.None));
        Assert.Equal(afterDispatch, handler.Request is not null);
    }

    [Fact]
    public async Task Voice_catalog_never_contacts_a_disabled_or_incompatible_profile() {
        var handler = CatalogResponse("""{"models":[]}""");
        using var client = new HttpClient(handler);
        var driver = new VoiceHttpProviderDriver(client, new NoVoiceCredentials());
        var whisper = AudioProfile(LocalVoice with { Protocol = VoiceHttpProtocol.WhisperCpp, SpeechModel = null, Voices = [] });
        foreach (var profile in new[] { AudioProfile() with { IsEnabled = false }, whisper, CreateProvider() }) {
            await Assert.ThrowsAsync<InvalidOperationException>(() => driver.ListSpeechModelsAsync(profile,
                _ => ValueTask.CompletedTask, CancellationToken.None));
        }
        Assert.Null(handler.Request);
    }

    [Theory]
    [InlineData(VoiceHttpProtocol.Piper, """{"voice":{"speaker_id_map":{"name":-1}}}""")]
    [InlineData(VoiceHttpProtocol.Piper, """{"voice":{"speaker_id_map":{"name":"0"}}}""")]
    [InlineData(VoiceHttpProtocol.Piper, """{"voice":{"speaker_id_map":{"one,two":0}}}""")]
    [InlineData(VoiceHttpProtocol.Piper, """{"voice":{},"voice":{}}""")]
    [InlineData(VoiceHttpProtocol.OpenAiAudio, """{"models":[{"id":"one","voices":[{"id":"a"},{"id":"a"}]}]}""")]
    [InlineData(VoiceHttpProtocol.OpenAiAudio, """{"models":[{"id":"one","voices":[]},{"id":"one","voices":[]}]}""")]
    [InlineData(VoiceHttpProtocol.OpenAiAudio, """{"models":[{"id":"one","voices":[{"id":"injected\nvalue"}]}]}""")]
    [InlineData(VoiceHttpProtocol.OpenAiAudio, """{"models":[{"id":"one","voices":[{"name":"missing-id"}]}]}""")]
    [InlineData(VoiceHttpProtocol.OpenAiAudio, """{"models":[{"id":"one","voices":["plain string"]}]}""")]
    [InlineData(VoiceHttpProtocol.OpenAiAudio, """{"models":[{"id":"one","voices":null}]}""")]
    [InlineData(VoiceHttpProtocol.OpenAiAudio, """{"data":[]}""")]
    public async Task Voice_catalog_rejects_malformed_or_ambiguous_entries(VoiceHttpProtocol protocol, string json) {
        var profile = AudioProfile(LocalVoice with { Protocol = protocol, TranscriptionModel = null });
        using var client = new HttpClient(CatalogResponse(json));
        var driver = new VoiceHttpProviderDriver(client, new NoVoiceCredentials());
        await Assert.ThrowsAsync<JsonException>(() => driver.ListSpeechModelsAsync(profile,
            _ => ValueTask.CompletedTask, CancellationToken.None));
    }

    [Theory]
    [InlineData(513, 0)]
    [InlineData(1, 257)]
    public async Task Voice_catalog_rejects_oversized_results_without_returning_a_partial_list(int count, int speakers) {
        var catalog = new {
            models = Enumerable.Range(0, count).Select(i => new {
                id = $"model-{i}", voices = Enumerable.Range(0, speakers).Select(j => new { id = $"speaker-{j}" })
            })
        };
        using var client = new HttpClient(CatalogResponse(JsonSerializer.Serialize(catalog)));
        var driver = new VoiceHttpProviderDriver(client, new NoVoiceCredentials());
        await Assert.ThrowsAsync<JsonException>(() => driver.ListSpeechModelsAsync(AudioProfile(),
            _ => ValueTask.CompletedTask, CancellationToken.None));
    }

    [Theory]
    [InlineData("tts-1")]
    [InlineData("tts-1-hd")]
    public void Voice_catalog_limits_legacy_OpenAI_models_and_respects_published_restrictions(string model) {
        const AgentProviderOperationKind operation = AgentProviderOperationKind.SynthesizeSpeech;
        var voices = InferenceServices.OpenAiVoices(operation, model, null);
        Assert.Equal(["alloy", "ash", "coral", "echo", "fable", "nova", "onyx", "sage", "shimmer"],
            voices.Order(StringComparer.Ordinal));
        Assert.Equal(["echo"], InferenceServices.OpenAiVoices(operation, model, ["echo", "marin", "unknown"]));
    }

    [Fact]
    public void Voice_catalog_distinguishes_Realtime_speech_from_modern_HTTP_and_transcription() {
        const AgentProviderOperationKind realtime = AgentProviderOperationKind.SynthesizeRealtimeSpeech;
        const string model = AgentVoiceDefaults.OpenAiRealtimeSpeechModel;
        var voices = InferenceServices.OpenAiVoices(realtime, model, null);
        Assert.Equal(["alloy", "ash", "ballad", "cedar", "coral", "echo", "marin", "sage", "shimmer", "verse"],
            voices.Order(StringComparer.Ordinal));
        Assert.Equal(["cedar"], InferenceServices.OpenAiVoices(realtime, model, ["nova", "cedar"]));
        Assert.Empty(InferenceServices.OpenAiVoices(realtime, model, []));
        Assert.Empty(InferenceServices.OpenAiVoices(AgentProviderOperationKind.TranscribeRealtimeSpeech, model, ["cedar"]));
        Assert.Equal(["nova", "cedar", "marin"], InferenceServices.OpenAiVoices(AgentProviderOperationKind.SynthesizeSpeech,
            AgentVoiceDefaults.OpenAiSpeechModel, ["nova", "cedar", "marin", "unknown"]));
    }

    [Fact]
    public async Task Empty_or_incompatible_speaker_selection_cannot_be_used_as_an_unrestricted_model() {
        const AgentProviderOperationKind operation = AgentProviderOperationKind.SynthesizeSpeech;
        const string current = AgentVoiceDefaults.OpenAiSpeechModel;
        const string legacy = "tts-1";
        var service = new InferenceService(operation, [current, legacy], current, ["marin"]);
        var provider = CreateProvider() with {
            ConfigurationJson = InferenceServices.Write("{}", new(InferenceServices.Version, [service]))
        };
        Assert.Equal([current], InferenceServices.Models(provider, operation));
        Assert.False(InferenceServices.Allows(provider, operation, legacy));

        var muted = provider with {
            ConfigurationJson = InferenceServices.Write("{}", new(InferenceServices.Version, [service with { Voices = [] }]))
        };
        Assert.Empty(InferenceServices.Models(muted, operation));
        var (voice, driver) = CreateVoiceService(muted);
        var error = await Assert.ThrowsAsync<AgentVoiceException>(() => InvokeVoiceAsync(voice, transcribe: false));
        Assert.Equal(AgentVoiceFailureKind.CapabilityUnavailable, error.Kind);
        Assert.Empty(driver.SynthesisRequests);
    }

    private static CapturingHandler CatalogResponse(string json) =>
        new(new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
}
