using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed partial class AgentVoiceTests {
    [Fact]
    public void Legacy_voice_document_keeps_native_http_and_independent_live_settings_survive_a_round_trip() {
        var legacy = JsonSerializer.Deserialize<AgentVoiceSettings>("""
            {"speechToText":{"model":"old-file-model"},"textToSpeech":{"voiceId":"alloy"}}
            """, JsonSerializerOptions.Web)!;
        Assert.Equal(1, legacy.SchemaVersion);
        Assert.Equal(AgentVoiceDriverKind.OpenAi, legacy.SpeechToText.DriverKind);
        Assert.Equal(AgentVoiceMicrophoneMode.AfterStop, legacy.MicrophoneMode);
        Assert.False(legacy.LiveSpeechToText.IsEnabled);
        Assert.False(legacy.AutoSendRecording);
        var next = AgentVoiceSettingsNormalizer.Normalize(legacy);
        next.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
        next.AutoSendRecording = true;
        next.LiveSpeechToText.ProviderProfileId = Guid.NewGuid();
        next.LiveSpeechToText.IsEnabled = true;
        next.LiveSpeechToText.Language = "cs";
        var json = JsonSerializer.Serialize(next, JsonSerializerOptions.Web);
        var actual = JsonSerializer.Deserialize<AgentVoiceSettings>(json, JsonSerializerOptions.Web)!;
        Assert.Equal(AgentVoiceSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.Equal(AgentVoiceMicrophoneMode.Live, actual.MicrophoneMode);
        Assert.True(actual.AutoSendRecording);
        Assert.Equal(next.LiveSpeechToText.ProviderProfileId, actual.LiveSpeechToText.ProviderProfileId);
        Assert.Equal("cs", actual.LiveSpeechToText.Language);
        Assert.Equal("old-file-model", actual.SpeechToText.Model);
        Assert.Equal("alloy", actual.TextToSpeech.VoiceId);
    }

    [Theory]
    [InlineData(AgentVoiceDriverKind.VoiceHttp)]
    [InlineData(AgentVoiceDriverKind.OpenAiRealtime)]
    public void Other_voice_protocols_never_inherit_legacy_voice_model_or_mp3(AgentVoiceDriverKind driver) {
        var settings = AgentVoiceSettingsNormalizer.NormalizeTextToSpeech(new() { DriverKind = driver });
        Assert.Empty(settings.Model);
        Assert.Empty(settings.ResponseFormat);
        Assert.Empty(AgentVoiceSettingsNormalizer.ResolveEffectiveVoiceId(settings, null));
        Assert.Empty(AgentVoiceSettingsNormalizer.NormalizeSpeechToText(new() { DriverKind = driver }).Model);
    }

    [Theory]
    [InlineData("speechToText", "driverKind")]
    [InlineData("textToSpeech", "providerProfileId")]
    [InlineData("liveSpeechToText", "isEnabled")]
    public void Omitting_part_of_a_versioned_route_cannot_reset_a_binding(string route, string field) {
        var settings = AgentVoiceSettings.Default;
        settings.LiveSpeechToText.IsEnabled = true;
        settings.TextToSpeech.ProviderProfileId = Guid.NewGuid();
        settings.SpeechToText.DriverKind = AgentVoiceDriverKind.VoiceHttp;
        var json = JsonSerializer.SerializeToNode(settings, JsonSerializerOptions.Web)!;
        Assert.True(json[route]!.AsObject().Remove(field));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AgentVoiceSettings>(json, JsonSerializerOptions.Web));
    }

    [Theory]
    [InlineData("""{"schemaVersion":3}""")]
    [InlineData("""{"schemaVersion":2,"microphoneMode":1,"speechToText":{},"textToSpeech":{}}""")]
    [InlineData("""{"schemaVersion":2,"microphoneMode":0,"speechToText":{"driverKind":9},"textToSpeech":{},"liveSpeechToText":{"driverKind":2}}""")]
    [InlineData("""{"microphoneMode":1}""")]
    public void Incompatible_voice_documents_do_not_silently_change_protocol(string encoded) {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AgentVoiceSettings>(encoded, JsonSerializerOptions.Web));
    }
}
