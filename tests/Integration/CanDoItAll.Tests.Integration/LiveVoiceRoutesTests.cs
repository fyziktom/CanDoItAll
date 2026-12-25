using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using Inventory = CanDoItAll.Modules.AgentFramework.ProviderManagement;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.AgentFramework;

internal sealed class LiveRouteFactAttribute : FactAttribute {
    public const string Local = "CANDOITALL_TEST_SPEACHES_ROOT";
    public const string Realtime = "CANDOITALL_TEST_REALTIME";

    public LiveRouteFactAttribute(bool cloud, bool requireHttps = false) {
        Skip = Environment.GetEnvironmentVariable(DecisionTestProvider.LiveGate) == "1" &&
            (!requireHttps || Environment.GetEnvironmentVariable("CANDOITALL_TEST_VOICE_HTTPS") == "1") &&
            (cloud ? Environment.GetEnvironmentVariable(Realtime) == "1" :
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Local)))
            ? null : "Enable the live provider gate and the selected voice route explicitly.";
    }
}

[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed partial class LiveVoiceRoutesTests(ITestOutputHelper output) {
    private const string Whisper = "Systran/faster-whisper-small";
    private const string Piper = "speaches-ai/piper-cs_CZ-jirka-medium";
    private const string LocalVoice = "jirka";
    private const string Sentence = "Dnes je středa. Zelené kolo stojí před domem.";
    private const string OllamaRoot = "CANDOITALL_TEST_OLLAMA_ROOT";

    [LiveRouteFact(false)]
    public Task LocalHttpVoiceRoundTrip() => ExerciseAsync(false);

    [LiveRouteFact(true)]
    public Task RealtimeVoiceRoundTrip() => ExerciseAsync(true);

    [LiveRouteFact(false, requireHttps: true)]
    public async Task SeparateHttpsProfilesSendOnlyTheirOwnCredentialAndAudioOperation() {
        var upstream = new Uri(Environment.GetEnvironmentVariable(LiveRouteFactAttribute.Local)!);
        Assert.True(upstream.IsLoopback);
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
        await using var host = await CreateHostAsync(Password(), useInMemoryDatabase: false);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var requests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        const string speech = "/audio/speech";
        const string transcription = "/audio/transcriptions";
        var speakKey = Guid.NewGuid().ToString("N");
        var listenKey = Guid.NewGuid().ToString("N");
        await using var speaker = Gateway(speech, speakKey);
        await using var listener = Gateway(transcription, listenKey);
        await speaker.StartAsync();
        await listener.StartAsync();
        var tts = await RegisterAsync(speaker, speakKey, Piper);
        var stt = await RegisterAsync(listener, listenKey, Whisper);
        Assert.NotEqual(tts, stt);
        var voice = services.GetRequiredService<IAgentVoiceService>();
        var settings = await voice.GetSettingsAsync();
        settings.SpeechToText = new() {
            IsEnabled = true, ProviderProfileId = stt, DriverKind = AgentVoiceDriverKind.VoiceHttp,
            Model = Whisper, Language = "cs"
        };
        settings.TextToSpeech = new() {
            IsEnabled = true, ProviderProfileId = tts, DriverKind = AgentVoiceDriverKind.VoiceHttp,
            Model = Piper, VoiceId = LocalVoice, ResponseFormat = AgentVoiceDefaults.WaveFormat
        };
        await voice.SaveSettingsAsync(settings);
        var client = host.Client;
        SetToken(client, host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "separate-voice-services", Scopes = [ApiAccessScopeNames.ExecuteAgents]
        }).Token);
        using var audio = await client.PostAsJsonAsync("/api/agents/voice/speech", new { text = Sentence });
        Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
        var wav = await audio.Content.ReadAsByteArrayAsync();
        Decode(wav);
        await speaker.StopAsync();
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "sample.wav");
        using var response = await client.PostAsync("/api/agents/voice/transcriptions", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<AgentVoiceTranscriptionResult>();
        Assert.Equal(Whisper, result!.Model);
        Assert.Contains("kolo", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([speech, transcription], requests.ToArray());

        WebApplication Gateway(string operation, string credential) {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration.Sources.Clear();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps()));
            var server = builder.Build();
            server.Run(async context => {
                if (!HttpMethods.IsPost(context.Request.Method) || context.Request.Path != operation ||
                    context.Request.Headers.Authorization.ToString() != $"Bearer {credential}") {
                    requests.Enqueue("unexpected");
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                requests.Enqueue(operation);
                using var request = new StreamContent(context.Request.Body);
                request.Headers.ContentType = MediaTypeHeaderValue.Parse(context.Request.ContentType!);
                using var reply = await http.PostAsync(upstream.AbsoluteUri.TrimEnd('/') + operation, request, context.RequestAborted);
                context.Response.StatusCode = (int)reply.StatusCode;
                context.Response.ContentType = reply.Content.Headers.ContentType?.ToString();
                await reply.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
            });
            return server;
        }

        async Task<Guid> RegisterAsync(WebApplication server, string credential, string model) {
            var secret = await services.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
                Name = $"Synthetic {model}", Kind = SecretKind.ApiKey, SecretValue = credential, Scope = "workspace"
            });
            Assert.True(secret.IsSuccess);
            var root = new UriBuilder(server.Urls.Single()) { Host = "localhost" };
            var profile = LocalProfile();
            profile.Name = $"HTTPS {model}";
            profile.BaseUrl = root.Uri.AbsoluteUri;
            profile.ApiKeyEnvironmentVariable = Inventory.ProviderMetadata.CreateSecretReference(secret.Value);
            profile.DefaultModel = model;
            profile.SuggestedModels = [model];
            profile.ConfigurationJson = new VoiceHttpConfiguration {
                Authentication = VoiceHttpAuthentication.Bearer,
                SpeechModel = model == Piper ? Piper : null,
                Voices = model == Piper ? [LocalVoice] : [],
                TranscriptionModel = model == Whisper ? Whisper : null
            }.Write("{}");
            return await services.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(profile);
        }
    }

    private async Task ExerciseAsync(bool cloud) {
        Assert.Equal("1", Environment.GetEnvironmentVariable(DecisionTestProvider.LiveGate));
        var password = Password();
        await using var host = await CreateHostAsync(password, useInMemoryDatabase: false);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<IProviderProfileRegistry>();
        var inspector = services.GetRequiredService<Inventory.IProviderModelInspector>();
        if (!cloud && Environment.GetEnvironmentVariable(OllamaRoot) is { Length: > 0 } address) {
            var endpoint = new Uri(address);
            Assert.True(endpoint.IsLoopback);
            var local = await registry.SaveProviderAsync(new() {
                Name = "Inventory only", Kind = ProviderKind.Ollama,
                Transport = ProviderTransportKind.ChatCompletions, BaseUrl = endpoint.AbsoluteUri,
                DefaultModel = "qwen3:4b", IsEnabled = true
            });
            var profileVersion = await registry.GetProviderObservationAsync(local);
            var tags = await inspector.InspectAsync(local, profileVersion.ExpectedConcurrencyToken,
                _ => ValueTask.CompletedTask, CancellationToken.None);
            Assert.Equal(Inventory.ProviderInventoryStatus.Complete, tags.Status);
            Assert.NotEmpty(tags.Models);
            Assert.All(tags.Models, item => Assert.False(string.IsNullOrWhiteSpace(item.Digest)));
            output.WriteLine($"Ollama: {tags.Models.Count} installed tags with digests.");
        }
        var profile = cloud ? await CreateCloudAsync(services) : LocalProfile();
        var id = await registry.SaveProviderAsync(profile);
        var voice = services.GetRequiredService<IAgentVoiceService>();
        var settings = await voice.GetSettingsAsync();
        settings.TextToSpeech = new() {
            IsEnabled = true, ProviderProfileId = id,
            Model = cloud ? AgentVoiceDefaults.OpenAiRealtimeSpeechModel : Piper,
            DriverKind = cloud ? AgentVoiceDriverKind.OpenAiRealtime : AgentVoiceDriverKind.VoiceHttp,
            VoiceId = cloud ? AgentVoiceDefaults.OpenAiVoiceId : LocalVoice,
            ResponseFormat = AgentVoiceDefaults.WaveFormat
        };
        if (cloud) {
            var observed = await registry.GetProviderObservationAsync(id);
            var inventory = await inspector.InspectAsync(id, observed.ExpectedConcurrencyToken,
                _ => ValueTask.CompletedTask, CancellationToken.None);
            Assert.Equal(Inventory.ProviderInventoryStatus.Complete, inventory.Status);
            Assert.Contains(inventory.Models, entry => entry.Id == AgentVoiceDefaults.OpenAiLiveTranscriptionModel);
            Assert.Contains(inventory.Models, entry => entry.Id == AgentVoiceDefaults.OpenAiRealtimeSpeechModel);
            output.WriteLine($"OpenAI catalog: {inventory.Models.Count} models, {inventory.Models.Count(m => m.Shutdown.HasValue)} retirements.");
            settings.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
            settings.LiveSpeechToText = new() {
                IsEnabled = true, ProviderProfileId = id, DriverKind = AgentVoiceDriverKind.OpenAiRealtime,
                Model = AgentVoiceDefaults.OpenAiLiveTranscriptionModel, Language = "cs"
            };
        }
        if (!cloud || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(LiveRouteFactAttribute.Local))) {
            var local = cloud ? await registry.SaveProviderAsync(LocalProfile()) : id;
            settings.SpeechToText = new() {
                IsEnabled = true, ProviderProfileId = local, DriverKind = AgentVoiceDriverKind.VoiceHttp,
                Model = Whisper, Language = "cs"
            };
        }
        var committed = await voice.SaveSettingsAsync(settings);
        var client = host.Client;
        client.Timeout = TimeSpan.FromMinutes(3);
        SetToken(client, host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "synthetic-voice-test", Scopes = [ApiAccessScopeNames.ExecuteAgents]
        }).Token);
        var start = Stopwatch.GetTimestamp();
        using var audio = await client.PostAsJsonAsync("/api/agents/voice/speech", new { text = Sentence });
        Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
        Assert.True(audio.Headers.CacheControl?.NoStore);
        Assert.Equal("audio/wav", audio.Content.Headers.ContentType?.MediaType);
        var wav = await audio.Content.ReadAsByteArrayAsync();
        var pcm = Decode(wav);
        output.WriteLine($"{settings.TextToSpeech.Model}: {wav.Length} bytes in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms.");
        start = Stopwatch.GetTimestamp();
        void Verify(AgentVoiceTranscriptionResult result) {
            output.WriteLine($"{result.Model}: {result.Text} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms.");
            Assert.Contains("kolo", result.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("domem", result.Text, StringComparison.OrdinalIgnoreCase);
        }
        if (cloud) {
            var checks = 0;
            var previews = 0;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var result = await services.GetRequiredService<IAgentLiveTranscriptionService>()
                .TranscribeAsync(Frames(pcm, timeout.Token), ct => {
                    ct.ThrowIfCancellationRequested();
                    checks++;
                    return ValueTask.CompletedTask;
                }, null, null, timeout.Token, partial: _ => previews++);
            Assert.True(checks > 3);
            Assert.Equal(AgentVoiceDefaults.OpenAiLiveTranscriptionModel, result.Model);
            output.WriteLine($"Partial events: {previews}, access checks: {checks}.");
            Verify(result);
        }
        if (settings.SpeechToText is { IsEnabled: true, DriverKind: AgentVoiceDriverKind.VoiceHttp }) {
            start = Stopwatch.GetTimestamp();
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(wav);
            file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(file, "file", "recording.wav");
            using var response = await client.PostAsync("/api/agents/voice/transcriptions", form);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<AgentVoiceTranscriptionResult>())!;
            Assert.Equal(Whisper, result.Model);
            Verify(result);
        }
        Assert.Equal(committed.UpdatedAtUtc, (await voice.GetSettingsAsync()).UpdatedAtUtc);
    }

    private static async IAsyncEnumerable<byte[]> Frames(byte[] pcm,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token) {
        foreach (var frame in pcm.Chunk(4800)) {
            await Task.Delay(100, token);
            yield return frame;
        }
    }

    internal static byte[] Decode(byte[] wav) {
        Assert.True(wav.AsSpan(0, 4).SequenceEqual("RIFF"u8));
        Assert.Equal(24000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        for (var offset = 12; offset <= wav.Length - 8;) {
            var length = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(offset + 4));
            Assert.InRange(length, 0, wav.Length - offset - 8);
            if (wav.AsSpan(offset, 4).SequenceEqual("data"u8)) {
                Assert.True(length > 24000);
                return wav.AsSpan(offset + 8, length).ToArray();
            }
            offset += 8 + length + length % 2;
        }
        throw new InvalidDataException("Missing PCM audio.");
    }

    private static ProviderProfileEditorModel LocalProfile() {
        var endpoint = new Uri(Environment.GetEnvironmentVariable(LiveRouteFactAttribute.Local)!);
        Assert.True(endpoint.IsLoopback);
        return new() {
            Name = "Synthetic local speech", Kind = ProviderKind.VoiceHttp,
            Purpose = ProviderProfilePurpose.Voice, Transport = ProviderTransportKind.Audio,
            BaseUrl = endpoint.AbsoluteUri, DefaultModel = Piper, SuggestedModels = [Piper, Whisper],
            ConfigurationJson = new VoiceHttpConfiguration {
                Authentication = VoiceHttpAuthentication.None, SpeechModel = Piper, TranscriptionModel = Whisper,
                Voices = [LocalVoice]
            }.Write("{}"),
            SupportsStreaming = false, SupportsTools = false, IsEnabled = true
        };
    }

    private static async Task<ProviderProfileEditorModel> CreateCloudAsync(IServiceProvider services) {
        Assert.Equal("1", Environment.GetEnvironmentVariable(LiveRouteFactAttribute.Realtime));
        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Assert.False(string.IsNullOrWhiteSpace(key));
        var result = await services.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Synthetic Realtime voice", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
        });
        Assert.True(result.IsSuccess);
        return new() {
            Name = "Synthetic Realtime voice", Kind = ProviderKind.OpenAi, BaseUrl = "https://api.openai.com/v1",
            ApiKeyEnvironmentVariable = Inventory.ProviderMetadata.CreateSecretReference(result.Value),
            DefaultModel = AgentVoiceDefaults.OpenAiRealtimeSpeechModel,
            SuggestedModels = [AgentVoiceDefaults.OpenAiRealtimeSpeechModel, AgentVoiceDefaults.OpenAiLiveTranscriptionModel],
            SupportsStreaming = false, SupportsTools = false, IsEnabled = true
        };
    }
}
