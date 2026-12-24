using System.Net;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.AgentFramework.Voice;
using Microsoft.AspNetCore.Components.Forms;
using Management = CanDoItAll.Modules.AgentFramework.ProviderManagement;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed partial class AgentVoiceTests {
    private const string TranscriptionId = "Systran/faster-whisper-small";
    private const string SpeechId = "speaches-ai/piper-cs_CZ-jirka-medium";
    private const string LocalRoot = "http://127.0.0.1:8000/inference/v1";
    private static readonly VoiceHttpConfiguration LocalVoice = new() {
        Authentication = VoiceHttpAuthentication.None,
        TranscriptionModel = TranscriptionId,
        SpeechModel = SpeechId,
        Voices = ["jirka"]
    };

    private static ProviderProfile AudioProfile(VoiceHttpConfiguration? settings = null) =>
        CreateProvider(ProviderProfilePurpose.Voice, ProviderKind.VoiceHttp, LocalRoot) with {
            DefaultModel = TranscriptionId,
            Transport = ProviderTransportKind.Audio,
            ConnectorPluginKey = VoiceHttpConfiguration.ConnectorKey,
            ConfigurationJson = (settings ?? LocalVoice).Write("{}"),
            ApiKeyEnvironmentVariable = string.Empty,
            SupportsStreaming = false,
            SupportsTools = false
        };

    private static AgentVoiceSettings AudioSettings(Guid providerId) => new() {
        SpeechToText = new() {
            ProviderProfileId = providerId,
            DriverKind = AgentVoiceDriverKind.VoiceHttp,
            IsEnabled = true,
            Model = TranscriptionId,
            Language = "cs"
        },
        TextToSpeech = new() {
            ProviderProfileId = providerId,
            DriverKind = AgentVoiceDriverKind.VoiceHttp,
            IsEnabled = true,
            Model = SpeechId,
            VoiceId = "jirka",
            ResponseFormat = AgentVoiceDefaults.WaveFormat
        }
    };

    [Fact]
    public async Task VoiceHttp_editor_switches_to_a_dedicated_profile_without_chat_or_discovery() {
        var profiles = new ProviderProfileService();
        var draft = ProviderEditorDraft.For(new EditContext(profiles.CreateEditor(CreateProvider())));
        draft.ChangeKind(ProviderKind.VoiceHttp);
        Assert.Empty(draft.Model.ApiKeyEnvironmentVariable);
        Assert.Empty(draft.Model.BaseUrl);
        Assert.False(await draft.ValidateAsync());
        draft.Model.BaseUrl = LocalRoot;
        draft.ChangeVoiceHttp(_ => LocalVoice);
        Assert.True(await draft.ValidateAsync());
        Assert.Equal(VoiceHttpConfiguration.ConnectorKey, Management.ProviderMetadata.ResolveConnectorPluginKey(draft.Model, null));
        var profile = profiles.CreateProfile(draft.Model);
        Assert.Equal(ProviderProfilePurpose.Voice, profile.Purpose);
        Assert.Equal(ProviderTransportKind.Audio, profile.Transport);
        Assert.Equal(TranscriptionId, profile.DefaultModel);
        Assert.False(profile.SupportsTools);
        Assert.False(profile.SupportsStreaming);
        Assert.Equal(SpeechId, VoiceHttpConfiguration.Read(profiles.CreateProfile(profiles.CreateEditor(profile))).SpeechModel);
        using var client = new HttpClient(new CapturingHandler(new(HttpStatusCode.OK)));
        var registry = new AgentProviderDriverRegistryBuilder()
            .AddDriver(new VoiceHttpProviderDriver(client, new NoVoiceCredentials()))
            .Build();
        Assert.Throws<UnsupportedProviderCapabilityException>(() => registry.Resolve<IProviderModelCatalogDriver>(ProviderKind.VoiceHttp));
        Assert.Throws<UnsupportedProviderCapabilityException>(() => registry.Resolve<IProviderChatCompletionDriver>(ProviderKind.VoiceHttp));
        draft.Model.Purpose = ProviderProfilePurpose.Chat;
        Assert.Throws<ProviderProfileValidationException>(() => profiles.CreateProfile(draft.Model));
    }

    [Fact]
    public void Registry_only_advertises_realtime_operations_for_drivers_that_support_them() {
        using var client = new HttpClient(new CapturingHandler(new(HttpStatusCode.OK)));
        var registry = new AgentProviderDriverRegistryBuilder()
            .AddDriver(new VoiceHttpProviderDriver(client, new NoVoiceCredentials()))
            .AddDriver(new OpenAiProviderDriver(client, new NoVoiceCredentials()))
            .Build();
        foreach (var kind in new[] { ProviderKind.VoiceHttp, ProviderKind.OpenAi }) {
            var capabilities = registry.ListCapabilities(kind);
            var input = capabilities.Single(item => item.Capability == AgentProviderCapabilityKind.SpeechToText).Operations;
            var output = capabilities.Single(item => item.Capability == AgentProviderCapabilityKind.TextToSpeech).Operations;
            Assert.Contains(AgentProviderOperationKind.TranscribeSpeech, input);
            Assert.Contains(AgentProviderOperationKind.SynthesizeSpeech, output);
            Assert.Equal(kind == ProviderKind.OpenAi, input.Contains(AgentProviderOperationKind.TranscribeRealtimeSpeech));
            Assert.Equal(kind == ProviderKind.OpenAi, output.Contains(AgentProviderOperationKind.SynthesizeRealtimeSpeech));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VoiceHttp_operations_are_independent_and_cannot_be_used_as_realtime_or_shared(bool transcription) {
        var settings = transcription
            ? LocalVoice with { SpeechModel = null, Voices = [] }
            : LocalVoice with { TranscriptionModel = null };
        var profile = AudioProfile(settings);
        Assert.Equal(transcription, ProviderAudioCapabilityPolicy.IsAvailable(profile, AgentProviderOperationKind.TranscribeSpeech));
        Assert.Equal(!transcription, ProviderAudioCapabilityPolicy.IsAvailable(profile, AgentProviderOperationKind.SynthesizeSpeech));
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(profile, AgentProviderOperationKind.TranscribeRealtimeSpeech));
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(profile, AgentProviderOperationKind.SynthesizeRealtimeSpeech));
        var imported = profile with { CredentialBinding = new(Guid.NewGuid(), ProviderCredentialPurpose.SourceAccessToken,
            ProviderCredentialConsumerKind.Source, Guid.NewGuid()) };
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(imported, AgentProviderOperationKind.TranscribeSpeech));
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(imported, AgentProviderOperationKind.SynthesizeSpeech));
    }

    [Theory]
    [InlineData("", VoiceHttpAuthentication.None, "")]
    [InlineData(LocalRoot, VoiceHttpAuthentication.Unspecified, "")]
    [InlineData(LocalRoot, VoiceHttpAuthentication.None, "OPENAI_API_KEY")]
    [InlineData("http://192.168.0.1:8000/v1", VoiceHttpAuthentication.None, "")]
    [InlineData("https://voice.example.org/v1", VoiceHttpAuthentication.None, "")]
    [InlineData("https://voice.example.org/v1", VoiceHttpAuthentication.Bearer, "")]
    [InlineData("https://voice.example.org/v1", VoiceHttpAuthentication.Bearer, "OPENAI_API_KEY")]
    [InlineData("http://127.0.0.1:8000/v1?token=value", VoiceHttpAuthentication.None, "")]
    [InlineData("http://user@localhost:8000/v1", VoiceHttpAuthentication.None, "")]
    [InlineData("http://localhost:8000/../v1", VoiceHttpAuthentication.None, "")]
    public void VoiceHttp_rejects_unapproved_endpoints_and_credentials(string root, VoiceHttpAuthentication auth, string secret) {
        var settings = LocalVoice with { Authentication = auth };
        Assert.Throws<InvalidOperationException>(() => settings.Validate(root, secret));
    }

    [Fact]
    public async Task VoiceHttp_preview_freezes_profile_and_draft_without_saving_or_resolving_a_key() {
        var provider = AudioProfile();
        var preview = AudioSettings(provider.Id);
        var handler = new CapturingHandler(new(HttpStatusCode.OK) {
            Content = new StringContent("""{"text":" Ahoj ","usage":{"input_tokens":12,"output_tokens":2}}""", Encoding.UTF8, "application/json")
        });
        using var client = new HttpClient(handler);
        await using var harness = CreateRuntimeVoiceDriverFactory(new VoiceHttpProviderDriver(client, new NoVoiceCredentials()));
        var service = new AgentVoiceService(new InMemoryWorkflowSettingsService(VoiceSettings(provider.Id, enabled: false)),
            new InMemoryProviderRegistry([provider]), harness, new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());
        var checks = 0;
        var request = new AgentVoiceTranscriptionRequest([1], "private.webm", "audio/webm;codecs=opus") {
            PreviewSettings = preview,
            PreviewProviderKey = ProviderRuntimeDescriptor.FromProfile(provider).Key,
            RevalidateAsync = _ => {
                checks++;
                preview.SpeechToText.Model = "changed";
                return ValueTask.CompletedTask;
            }
        };
        var result = await service.TranscribeAsync(request);
        Assert.Equal("Ahoj", result.Text);
        Assert.Equal(TranscriptionId, result.Model);
        Assert.True(checks >= 3);
        Assert.False((await service.GetSettingsAsync()).SpeechToText.IsEnabled);
        Assert.Equal(LocalRoot + "/audio/transcriptions", handler.Request!.RequestUri!.AbsoluteUri);
        Assert.Null(handler.Request.Headers.Authorization);
        Assert.Contains(TranscriptionId, handler.RequestBody, StringComparison.Ordinal);
        Assert.Contains("language", handler.RequestBody, StringComparison.Ordinal);
        Assert.DoesNotContain("private.webm", handler.RequestBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VoiceHttp_rejects_stale_preview_target_invalid_voice_and_revoked_access_before_sending() {
        var provider = AudioProfile();
        var handler = new CapturingHandler(new(HttpStatusCode.OK));
        using var client = new HttpClient(handler);
        await using var harness = CreateRuntimeVoiceDriverFactory(new VoiceHttpProviderDriver(client, new NoVoiceCredentials()));
        var settings = AudioSettings(provider.Id);
        var service = new AgentVoiceService(new InMemoryWorkflowSettingsService(settings),
            new InMemoryProviderRegistry([provider]), harness, new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());
        var preview = new AgentVoiceSynthesisRequest("Test") {
            PreviewSettings = settings,
            PreviewProviderKey = ProviderRuntimeDescriptor.FromProfile(provider with { BaseUrl = LocalRoot + "/other" }).Key,
            RevalidateAsync = _ => ValueTask.CompletedTask
        };
        var stale = await Assert.ThrowsAsync<AgentVoiceException>(() => service.SynthesizeAsync(preview));
        Assert.Equal(AgentVoiceFailureKind.AccessDenied, stale.Kind);
        var invalid = await Assert.ThrowsAsync<AgentVoiceException>(() =>
            service.SynthesizeAsync(new("Test", VoiceIdOverride: "marin")));
        Assert.Equal(AgentVoiceFailureKind.InvalidInput, invalid.Kind);
        var checks = 0;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SynthesizeAsync(new("Test") {
            RevalidateAsync = _ => ++checks == 2 ? ValueTask.FromException(new UnauthorizedAccessException()) : ValueTask.CompletedTask
        }));
        Assert.Null(handler.Request);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VoiceHttp_speech_sends_bearer_only_for_a_stored_secret_and_omits_unsupported_voice(bool hasVoice) {
        var provider = AudioProfile(LocalVoice with {
            Authentication = VoiceHttpAuthentication.Bearer, Voices = hasVoice ? ["jirka"] : []
        }) with { BaseUrl = "https://voice.example.org/company/v1/", ApiKeyEnvironmentVariable = $"secret:{Guid.NewGuid():D}" };
        var wave = Convert.FromHexString("524946462600000057415645666D74201000000001000100C05D000080BB00000200100064617461020000000000");
        var handler = new CapturingHandler(new(HttpStatusCode.OK) {
            Content = new ByteArrayContent(wave) { Headers = { ContentType = new("audio/wav") } }
        });
        using var client = new HttpClient(handler);
        var driver = new VoiceHttpProviderDriver(client, new FixedProviderDriverCredentialResolver("test-key"));
        var result = await driver.SynthesizeSpeechAsync(new(provider, SpeechId, "Ahoj", hasVoice ? "jirka" : "", "wav", ""));
        Assert.Equal(wave, result.AudioBytes);
        Assert.Equal("https://voice.example.org/company/v1/audio/speech", handler.Request!.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer test-key", handler.Request.Headers.Authorization!.ToString());
        using var body = JsonDocument.Parse(handler.RequestBody);
        Assert.Equal(hasVoice, body.RootElement.TryGetProperty("voice", out _));
        Assert.Equal(SpeechId, body.RootElement.GetProperty("model").GetString());
        Assert.Equal("wav", body.RootElement.GetProperty("response_format").GetString());
        Assert.False(body.RootElement.TryGetProperty("instructions", out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Native_http_voice_rejects_realtime_models_before_dispatch(bool transcribe) {
        var provider = CreateProvider();
        var settings = VoiceSettings(provider.Id);
        settings.SpeechToText.Model = AgentVoiceDefaults.OpenAiLiveTranscriptionModel;
        settings.TextToSpeech.Model = AgentVoiceDefaults.OpenAiRealtimeSpeechModel;
        var driver = new CapturingVoiceDriver([]);
        var service = new AgentVoiceService(new InMemoryWorkflowSettingsService(settings), new InMemoryProviderRegistry([provider]),
            new StaticVoiceDriverFactory(driver, driver), new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());
        var failure = await Assert.ThrowsAsync<AgentVoiceException>(() => InvokeVoiceAsync(service, transcribe));
        Assert.Equal(AgentVoiceFailureKind.InvalidInput, failure.Kind);
        Assert.Empty(driver.TranscriptionRequests);
        Assert.Empty(driver.SynthesisRequests);
    }

    [Fact]
    public async Task VoiceHttp_rejects_invalid_audio_and_never_includes_provider_error_content() {
        var provider = AudioProfile();
        using var invalid = new HttpClient(new CapturingHandler(new(HttpStatusCode.OK) {
            Content = new StringContent("sensitive response", Encoding.UTF8, "audio/wav")
        }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new VoiceHttpProviderDriver(invalid, new NoVoiceCredentials())
            .SynthesizeSpeechAsync(new(provider, SpeechId, "Ahoj", "jirka", "wav", "")));
        using var error = new HttpClient(new CapturingHandler(new(HttpStatusCode.Found) {
            Content = new StringContent("sensitive response")
        }));
        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => new VoiceHttpProviderDriver(error, new NoVoiceCredentials())
            .TranscribeSpeechAsync(new(provider, TranscriptionId, [new("input.webm", "audio/webm", [1])], "", "")));
        Assert.Equal(HttpStatusCode.Found, failure.StatusCode);
        Assert.DoesNotContain("sensitive", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void VoiceHttp_legacy_configuration_preserves_the_audio_contract_and_unknown_protocol_is_rejected() {
        const string legacy = """{"voiceHttp":{"authentication":"None","transcriptionModel":"local-v1"}}""";
        var original = AudioProfile() with { ConfigurationJson = legacy };
        Assert.Equal(VoiceHttpProtocol.OpenAiAudio, VoiceHttpConfiguration.Read(original).Protocol);
        var unknown = original with { ConfigurationJson = """{"voiceHttp":{"authentication":"None","protocol":"Missing","transcriptionModel":"local-v1"}}""" };
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(unknown, AgentProviderOperationKind.TranscribeSpeech));
        Assert.Throws<InvalidOperationException>(() => VoiceHttpConfiguration.Read(unknown));
    }

    [Fact]
    public void VoiceHttp_registration_requires_exact_capabilities_and_unique_drivers() {
        Assert.Equal(Enum.GetValues<VoiceHttpProtocol>().Length, VoiceHttpProtocols.All.Count);
        var registry = VoiceHttpAdapters.BuiltIn;
        foreach (var descriptor in VoiceHttpProtocols.All) {
            if (descriptor.Speech) {
                Assert.Equal(descriptor.Id, registry.Resolve<IVoiceSpeechAdapter>(descriptor.Id).Protocol);
            } else {
                Assert.Throws<InvalidOperationException>(() => registry.Resolve<IVoiceSpeechAdapter>(descriptor.Id));
            }
            if (descriptor.Transcription) {
                Assert.Equal(descriptor.Id, registry.Resolve<IVoiceRecordingAdapter>(descriptor.Id).Protocol);
            } else {
                Assert.Throws<InvalidOperationException>(() => registry.Resolve<IVoiceRecordingAdapter>(descriptor.Id));
            }
        }
        Assert.Throws<InvalidOperationException>(() => new VoiceHttpAdapters([new OpenAiAudioAdapter()]));
        Assert.Throws<ArgumentException>(() => new VoiceHttpAdapters([new PiperSpeechAdapter(), new PiperSpeechAdapter()]));
    }

    [Fact]
    public async Task VoiceHttp_whisper_cpp_uses_the_loaded_model_without_sending_a_model_path() {
        var profile = AudioProfile(LocalVoice with {
            Protocol = VoiceHttpProtocol.WhisperCpp, SpeechModel = null, Voices = []
        });
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(profile, AgentProviderOperationKind.SynthesizeSpeech));
        var handler = new CapturingHandler(new(HttpStatusCode.OK) {
            Content = new StringContent("""{"text":"Ahoj"}""", Encoding.UTF8, "application/json")
        });
        using var client = new HttpClient(handler);
        var driver = new VoiceHttpProviderDriver(client, new NoVoiceCredentials());
        var result = await driver.TranscribeSpeechAsync(new(profile, TranscriptionId,
            [new("private.wav", "audio/wav", [1])], "cs", "Slovník"));
        Assert.Equal(LocalRoot + "/inference", handler.Request!.RequestUri!.AbsoluteUri);
        Assert.Contains("response_format", handler.RequestBody);
        Assert.Contains("json", handler.RequestBody);
        Assert.Contains("Slovník", handler.RequestBody);
        Assert.Contains("recording.wav", handler.RequestBody);
        Assert.DoesNotContain("private.wav", handler.RequestBody);
        Assert.DoesNotContain(TranscriptionId, handler.RequestBody);
        Assert.Equal("Ahoj", result.Text);
        Assert.Equal(TranscriptionId, result.Model);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Karel")]
    public async Task VoiceHttp_piper_maps_the_configured_voice_and_optional_speaker_without_openai_fields(string speaker) {
        const string name = "cs_CZ-example-medium";
        var profile = AudioProfile(LocalVoice with {
            Protocol = VoiceHttpProtocol.Piper, SpeechModel = name, TranscriptionModel = null,
            Voices = speaker.Length == 0 ? [] : [speaker]
        });
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(profile, AgentProviderOperationKind.TranscribeSpeech));
        var wave = Convert.FromHexString("524946462600000057415645666D74201000000001000100C05D000080BB00000200100064617461020000000000");
        var handler = new CapturingHandler(new(HttpStatusCode.OK) {
            Content = new ByteArrayContent(wave) { Headers = { ContentType = new("audio/wav") } }
        });
        using var client = new HttpClient(handler);
        var driver = new VoiceHttpProviderDriver(client, new NoVoiceCredentials());
        var result = await driver.SynthesizeSpeechAsync(new(profile, name, "Ahoj", speaker, "wav", ""));
        Assert.Equal(LocalRoot + "/synthesize", handler.Request!.RequestUri!.AbsoluteUri);
        using var body = JsonDocument.Parse(handler.RequestBody);
        Assert.Equal(name, body.RootElement.GetProperty("voice").GetString());
        Assert.Equal("Ahoj", body.RootElement.GetProperty("text").GetString());
        Assert.Equal(speaker.Length > 0, body.RootElement.TryGetProperty("speaker", out var sent));
        if (speaker.Length > 0) {
            Assert.Equal(speaker, sent.GetString());
        }
        Assert.False(body.RootElement.TryGetProperty("input", out _));
        Assert.False(body.RootElement.TryGetProperty("model", out _));
        Assert.Equal(wave, result.AudioBytes);
    }

    [Theory]
    [InlineData(VoiceHttpProtocol.Piper)]
    [InlineData(VoiceHttpProtocol.WhisperCpp)]
    public void VoiceHttp_profile_cannot_claim_unsupported_operations(VoiceHttpProtocol protocol) {
        Assert.Throws<InvalidOperationException>(() =>
            (LocalVoice with { Protocol = protocol }).Validate(LocalRoot, string.Empty));
    }

    private sealed class NoVoiceCredentials : IProviderDriverCredentialResolver {
        public ProviderDriverCredential Resolve(ProviderProfile provider) =>
            throw new InvalidOperationException("Explicit no-key mode must not resolve credentials.");
    }
}
