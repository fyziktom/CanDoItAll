using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using ProviderMetadata = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderMetadata;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.AgentFramework;

internal sealed class LiveVoiceFactAttribute : FactAttribute {
    public const string Speech = "CANDOITALL_LIVE_OPENAI_SPEECH_MODEL";
    public const string Transcription = "CANDOITALL_LIVE_OPENAI_TRANSCRIPTION_MODEL";

    public LiveVoiceFactAttribute() {
        if (Environment.GetEnvironmentVariable(DecisionTestProvider.LiveGate) != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Speech)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Transcription))) {
            Skip = $"Voice validation requires {DecisionTestProvider.LiveGate}=1, {Speech} and {Transcription}.";
        }
    }
}

[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed class LiveVoiceRoundTripTests(ITestOutputHelper output) {
    private const string Policy = "/api/prompt-firewall";
    private const string Sample = "A green bicycle is parked outside the library. The city bus carries a red umbrella.";

    [LiveVoiceFact]
    public async Task OpenAI_synthesizes_one_approved_WAV_and_transcribes_two_ordered_recordings() {
        Assert.Equal("1", Environment.GetEnvironmentVariable(DecisionTestProvider.LiveGate));
        var speechModel = RequiredModel(LiveVoiceFactAttribute.Speech);
        var transcriptionModel = RequiredModel(LiveVoiceFactAttribute.Transcription);
        var password = Password();
        await using var host = await CreateHostAsync(password, useInMemoryDatabase: false,
            firewallUntil: DateTimeOffset.UtcNow.AddMinutes(10));
        await ConfigureVoiceAsync(host, speechModel, transcriptionModel);
        var client = host.Client;
        client.Timeout = TimeSpan.FromMinutes(3);
        var administrator = (await LoginAsync(client, "admin", password)).Token;
        SetToken(client, administrator);
        using var policy = await client.PostAsJsonAsync(Policy, new PromptPolicyDraft(0, true, "Synthetic speech validation", []) {
            OutputRules = [new("speech", [PromptChannel.SpeechSynthesis], PromptProtection.Enforce)]
        });
        Assert.Equal(HttpStatusCode.OK, policy.StatusCode);
        SetToken(client, host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "synthetic-voice-runner", Scopes = [ApiAccessScopeNames.ExecuteAgents]
        }).Token);

        var start = Stopwatch.GetTimestamp();
        using var speech = await client.PostAsJsonAsync("/api/agents/voice/speech", new { text = Sample });
        Assert.Equal(HttpStatusCode.OK, speech.StatusCode);
        Assert.True(speech.Headers.CacheControl?.NoStore);
        Assert.Equal("audio/wav", speech.Content.Headers.ContentType?.MediaType);
        var wav = await speech.Content.ReadAsByteArrayAsync();
        var speechTime = Stopwatch.GetElapsedTime(start);
        var (first, second) = SplitRecording(wav);
        using var form = new MultipartFormDataContent();
        AddChunk(form, first, "first.wav");
        AddChunk(form, second, "second.wav");
        start = Stopwatch.GetTimestamp();
        using var response = await client.PostAsync("/api/agents/voice/transcriptions", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var result = (await response.Content.ReadFromJsonAsync<AgentVoiceTranscriptionResult>())!;
        var transcriptionTime = Stopwatch.GetElapsedTime(start);
        Assert.Equal(transcriptionModel, result.Model);
        var lines = result.Text.Split(Environment.NewLine, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("green bicycle", lines[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("red umbrella", lines[1], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("umbrella", lines[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bicycle", lines[1], StringComparison.OrdinalIgnoreCase);

        SetToken(client, administrator);
        var observations = (await client.GetFromJsonAsync<PromptObservation[]>(Policy + "/observations"))!;
        var inspection = Assert.Single(observations, row => row.Channel == PromptChannel.SpeechSynthesis);
        Assert.Equal(PromptOutputKind.SpeechText, inspection.OutputKind);
        Assert.Equal(PromptProtection.Enforce, inspection.Mode);
        Assert.Equal(PromptVerdict.Clear, inspection.Verdict);
        Assert.NotNull(inspection.OperationId);
        output.WriteLine(FormattableString.Invariant(
            $"OpenAI speech={speechModel} tts_ms={speechTime.TotalMilliseconds:F1} wav_bytes={wav.Length} transcription={transcriptionModel} stt_ms={transcriptionTime.TotalMilliseconds:F1} chunks={lines.Length}"));
    }

    private static string RequiredModel(string variable) {
        var name = Environment.GetEnvironmentVariable(variable)?.Trim();
        Assert.False(string.IsNullOrWhiteSpace(name));
        return name!;
    }

    private static async Task ConfigureVoiceAsync(ApiTestHost host, string speech, string transcription) {
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Assert.False(string.IsNullOrWhiteSpace(key));
        var secret = await services.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Synthetic voice validation", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var id = await services.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(new() {
            Name = "Synthetic voice validation", Kind = ProviderKind.OpenAi,
            Transport = ProviderTransportKind.Responses, BaseUrl = "https://api.openai.com/v1",
            ApiKeyEnvironmentVariable = ProviderMetadata.CreateSecretReference(secret.Value),
            DefaultModel = speech, SuggestedModels = [speech, transcription],
            SupportsStreaming = false, SupportsTools = false, IsEnabled = true
        });
        var voice = services.GetRequiredService<IAgentVoiceService>();
        var settings = await voice.GetSettingsAsync();
        settings.TextToSpeech = new() {
            IsEnabled = true, ProviderProfileId = id, Model = speech, VoiceId = "alloy", ResponseFormat = "wav"
        };
        settings.SpeechToText = new() {
            IsEnabled = true, ProviderProfileId = id, Model = transcription, Language = "en"
        };
        await voice.SaveSettingsAsync(settings);
        var active = await voice.GetSettingsAsync();
        Assert.Equal("wav", active.TextToSpeech.ResponseFormat);
        Assert.Equal(speech, active.TextToSpeech.Model);
        Assert.Equal(transcription, active.SpeechToText.Model);
    }

    private static void AddChunk(MultipartFormDataContent form, byte[] bytes, string name) {
        var audio = new ByteArrayContent(bytes);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "chunks", name);
    }

    private static (byte[] First, byte[] Second) SplitRecording(ReadOnlySpan<byte> wav) {
        Assert.True(wav.Length >= 44 && wav[..4].SequenceEqual("RIFF"u8) && wav[8..12].SequenceEqual("WAVE"u8));
        var rate = 0;
        for (var offset = 12; offset <= wav.Length - 8;) {
            var tag = wav.Slice(offset, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(wav[(offset + 4)..]);
            offset += 8;
            if (tag.SequenceEqual("data"u8)) {
                Assert.InRange(rate, 8000, 96000);
                // Streaming WAV writers may leave the data length unknown until the connection closes.
                var length = size == uint.MaxValue ? wav.Length - offset : checked((int)size);
                Assert.InRange(length, 2 * rate, wav.Length - offset);
                Assert.Equal(0, length % 2);
                var pcm = wav.Slice(offset, length);
                var split = FindPause(pcm, rate);
                return (Recording(pcm[..split], rate), Recording(pcm[split..], rate));
            }
            Assert.True(size <= wav.Length - offset);
            if (tag.SequenceEqual("fmt "u8)) {
                Assert.True(size >= 16);
                Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(wav[offset..]));
                Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(wav[(offset + 2)..]));
                Assert.Equal(16, BinaryPrimitives.ReadUInt16LittleEndian(wav[(offset + 14)..]));
                rate = BinaryPrimitives.ReadInt32LittleEndian(wav[(offset + 4)..]);
            }
            offset = checked(offset + (int)size + ((int)size & 1));
        }
        throw new InvalidDataException("No PCM data in the synthesized recording.");
    }

    private static int FindPause(ReadOnlySpan<byte> pcm, int rate) {
        var frames = pcm.Length / 2;
        var halfWindow = rate / 25;
        var split = frames / 2;
        var quietest = long.MaxValue;
        for (var center = frames * 2 / 5; center < frames * 3 / 5; center += rate / 100) {
            long amplitude = 0;
            for (var sample = center - halfWindow; sample < center + halfWindow; sample++) {
                amplitude += Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm[(sample * 2)..]));
            }
            if (amplitude < quietest) {
                quietest = amplitude;
                split = center;
            }
        }
        return split * 2;
    }

    private static byte[] Recording(ReadOnlySpan<byte> pcm, int rate) {
        var bytes = new byte[44 + pcm.Length];
        using var stream = new MemoryStream(bytes);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(bytes.Length - 8);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(pcm.Length);
        writer.Write(pcm);
        return bytes;
    }
}
