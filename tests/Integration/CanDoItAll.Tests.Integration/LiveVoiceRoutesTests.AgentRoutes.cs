using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Extensions.DependencyInjection;
using Inventory = CanDoItAll.Modules.AgentFramework.ProviderManagement;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.AgentFramework;

public sealed partial class LiveVoiceRoutesTests {
    [LiveRouteFact(false)]
    public Task LocalAgentAndDirectVoiceServices() => ExerciseAgentRoutesAsync(false);

    [LiveRouteFact(true)]
    public Task RealtimeAgentAndDirectVoiceServices() => ExerciseAgentRoutesAsync(true);

    private async Task ExerciseAgentRoutesAsync(bool realtime) {
        await using var host = await CreateHostAsync(Password(), useInMemoryDatabase: false);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<IProviderProfileRegistry>();
        var workspace = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var voice = services.GetRequiredService<IAgentVoiceService>();
        var previous = await voice.GetSettingsAsync();
        var local = await registry.SaveProviderAsync(LocalProfile());
        var localRoute = new AgentVoiceRoute {
            IsEnabled = true, ProviderProfileId = local, DriverKind = AgentVoiceDriverKind.VoiceHttp
        };
        var localAccess = new AgentVoiceAccessSettings {
            CanUseVoiceMode = true,
            Routing = new() {
                Microphone = localRoute,
                Files = localRoute with { Language = "cs" },
                Speech = localRoute with { VoiceId = LocalVoice }
            }
        };
        var localId = await SaveAgentAsync("Local synthesis and transcription", localAccess);
        var agentId = localId;
        var direct = local;
        if (realtime) {
            var profile = await CreateCloudAsync(services);
            profile.ConfigurationJson = InferenceServices.Write(profile.ConfigurationJson, new(1, [
                new(AgentProviderOperationKind.TranscribeRealtimeSpeech,
                    [AgentVoiceDefaults.OpenAiLiveTranscriptionModel], AgentVoiceDefaults.OpenAiLiveTranscriptionModel),
                new(AgentProviderOperationKind.SynthesizeRealtimeSpeech,
                    [AgentVoiceDefaults.OpenAiRealtimeSpeechModel], AgentVoiceDefaults.OpenAiRealtimeSpeechModel,
                    [AgentVoiceDefaults.OpenAiVoiceId])
            ]));
            direct = await registry.SaveProviderAsync(profile);
            var observed = await registry.GetProviderObservationAsync(direct);
            var inventory = await services.GetRequiredService<Inventory.IProviderModelInspector>()
                .InspectAsync(direct, observed.ExpectedConcurrencyToken, _ => ValueTask.CompletedTask, CancellationToken.None);
            Assert.Contains(inventory.Models, model => model.Id == AgentVoiceDefaults.OpenAiLiveTranscriptionModel);
            Assert.Contains(inventory.Models, model => model.Id == AgentVoiceDefaults.OpenAiRealtimeSpeechModel);
            var cloud = new AgentVoiceRoute {
                IsEnabled = true, ProviderProfileId = direct, DriverKind = AgentVoiceDriverKind.OpenAiRealtime
            };
            agentId = await SaveAgentAsync("Realtime microphone, local files", new() {
                CanUseVoiceMode = true,
                Routing = new() {
                    Microphone = cloud with { Language = "cs" },
                    Files = localRoute with { Language = "cs" },
                    Speech = cloud with { VoiceId = AgentVoiceDefaults.OpenAiVoiceId }
                }
            });
        }

        var client = host.Client;
        client.Timeout = TimeSpan.FromMinutes(3);
        SetToken(client, host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "synthetic-agent-voice", Scopes = [ApiAccessScopeNames.ExecuteAgents, ApiAccessScopeNames.InvokeProviders]
        }).Token);
        var start = Stopwatch.GetTimestamp();
        using var speech = await client.PostAsJsonAsync("/api/agents/voice/speech", new { agentId, text = Sentence });
        Assert.Equal(HttpStatusCode.OK, speech.StatusCode);
        var wav = await speech.Content.ReadAsByteArrayAsync();
        var pcm = Decode(wav);
        output.WriteLine($"Agent speech: {(realtime ? AgentVoiceDefaults.OpenAiRealtimeSpeechModel : Piper)} · {wav.Length} bytes · {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms.");
        var path = $"/api/agents/{agentId}/voice";
        await TranscribeAsync(path + "/transcriptions", wav, false);
        if (realtime) {
            await StreamAsync(path + "/realtime/sessions", pcm, false);
            await StreamAsync($"/api/inference/{direct}/realtime/sessions", pcm, true);
        } else {
            using var response = await client.PostAsJsonAsync($"/api/inference/{direct}/audio/speech",
                new { model = Piper, input = Sentence, voice = LocalVoice, response_format = "wav" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadAsByteArrayAsync();
            Decode(result);
            await TranscribeAsync($"/api/inference/{direct}/audio/transcriptions", result, true);
        }
        Assert.True(localAccess.Matches((await workspace.GetAgentEditorAsync(localId)).VoiceAccess));
        Assert.Equal(previous.UpdatedAtUtc, (await voice.GetSettingsAsync()).UpdatedAtUtc);

        Task<Guid> SaveAgentAsync(string name, AgentVoiceAccessSettings access) =>
            workspace.SaveAgentAsync(new AgentEditorModel {
                Name = name, Instructions = "Synthetic voice routing check. Do not execute.", VoiceAccess = access
            });

        async Task StreamAsync(string endpoint, byte[] samples, bool provider) {
            var query = provider ? "?model=" + AgentVoiceDefaults.OpenAiLiveTranscriptionModel : string.Empty;
            using var issue = await client.PostAsync(endpoint + query, null);
            Assert.Equal(HttpStatusCode.OK, issue.StatusCode);
            var ticket = await issue.Content.ReadFromJsonAsync<LiveTicket>();
            using var content = new ByteArrayContent(samples);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var route = $"{endpoint}/{ticket!.SessionId}/audio";
            start = Stopwatch.GetTimestamp();
            using var response = await client.PostAsync(route, content);
            await VerifyAsync(response, AgentVoiceDefaults.OpenAiLiveTranscriptionModel);
            using var replay = await client.PostAsync(route, content);
            Assert.Equal(HttpStatusCode.Forbidden, replay.StatusCode);
        }

        async Task TranscribeAsync(string endpoint, byte[] bytes, bool provider) {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(file, "file", "recording.wav");
            if (provider) {
                form.Add(new StringContent(Whisper), "model");
                form.Add(new StringContent("cs"), "language");
            }
            start = Stopwatch.GetTimestamp();
            using var response = await client.PostAsync(endpoint, form);
            await VerifyAsync(response, Whisper);
        }

        async Task VerifyAsync(HttpResponseMessage response, string model) {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<AgentVoiceTranscriptionResult>())!;
            Assert.Equal(model, result.Model);
            output.WriteLine($"{result.Model}: {result.Text} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms.");
            Assert.Contains("kolo", result.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("domem", result.Text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed record LiveTicket(Guid SessionId);
}
