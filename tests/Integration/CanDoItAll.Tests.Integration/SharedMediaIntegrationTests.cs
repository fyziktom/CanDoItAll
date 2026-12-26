using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedProviders.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using Inventory = CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Operation = CanDoItAll.Modules.AgentFramework.ProviderManagement.SharedMediaOperation;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.AgentFramework;

internal sealed class LiveSharedImageFactAttribute : FactAttribute {
    public LiveSharedImageFactAttribute() {
        if (Environment.GetEnvironmentVariable(DecisionTestProvider.LiveGate) != "1" ||
            Environment.GetEnvironmentVariable("CANDOITALL_TEST_SHARED_IMAGE") != "1") {
            Skip = "Requires explicit approval for one billable image via two isolated hosts.";
        }
    }
}

[Trait("Category", "HostPlatform")]
public sealed partial class SharedMediaIntegrationTests(ITestOutputHelper output) {
    private const string Piper = "speaches-ai/piper-cs_CZ-jirka-medium";
    private const string Whisper = "Systran/faster-whisper-small";
    private const string Voice = "jirka";
    private const string Sentence = "Dnes je středa. Zelené kolo stojí před domem.";
    private enum Scenario { Permissions, Voice, Image, Edit, RealtimePermissions, Realtime, Duplex }

    [Fact]
    public Task Shared_media_requires_exact_scopes_assignment_local_approval_and_current_revision() =>
        ExerciseAsync(Scenario.Permissions);

    [Fact]
    public Task Shared_realtime_session_is_single_use_and_bound_to_the_assigned_machine_and_revision() =>
        ExerciseAsync(Scenario.RealtimePermissions);

    [LiveRouteFact(true)]
    [Trait("Category", "LiveProcess")]
    public Task Shared_media_live_realtime_voice_on_two_instances() => ExerciseAsync(Scenario.Realtime);

    [LiveRouteFact(true, requireHttps: true)]
    [Trait("Category", "LiveProcess")]
    public Task Shared_media_live_captions_arrive_before_the_two_instance_upload_finishes() => ExerciseAsync(Scenario.Duplex);

    [LiveRouteFact(false)]
    [Trait("Category", "LiveProcess")]
    public Task Shared_media_live_local_voice_on_two_instances() => ExerciseAsync(Scenario.Voice);

    [LiveSharedImageFact]
    [Trait("Category", "LiveProcess")]
    public Task Shared_media_live_image_on_two_instances() => ExerciseAsync(Scenario.Image);

    [LiveSharedImageFact]
    [Trait("Category", "LiveProcess")]
    public Task Shared_media_live_edit_on_two_instances() => ExerciseAsync(Scenario.Edit);

    [LiveSharedImageFact]
    [Trait("Category", "LiveProcess")]
    public async Task Shared_media_live_vision_through_v1_on_two_instances() {
        var png = await ReadSourcePngAsync();
        var password = Password();
        await using var publisher = await CreateHostAsync(password, useInMemoryDatabase: false);
        await using var consumer = await CreateHostAsync(password, useInMemoryDatabase: false);
        await using var producerScope = publisher.App.Services.CreateAsyncScope();
        await using var clientScope = consumer.App.Services.CreateAsyncScope();
        var a = producerScope.ServiceProvider;
        var b = clientScope.ServiceProvider;
        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Assert.False(string.IsNullOrWhiteSpace(key));
        var credential = await a.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Shared vision provider", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
        });
        Assert.True(credential.IsSuccess);
        const string model = OpenAiModelIds.Gpt54Mini;
        var id = await a.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(new() {
            Name = "Shared vision", Kind = ProviderKind.OpenAi, BaseUrl = "https://api.openai.com/v1",
            ApiKeyEnvironmentVariable = Inventory.ProviderMetadata.CreateSecretReference(credential.Value),
            Transport = ProviderTransportKind.ChatCompletions, DefaultModel = model, SuggestedModels = [model],
            IsEnabled = true, SupportsStreaming = false, SupportsTools = false,
            ConfigurationJson = InferenceServices.Write("{}", new(InferenceServices.Version, [
                new(AgentProviderOperationKind.CompleteChat, [model], model),
                new(AgentProviderOperationKind.AnalyzeImage, [model], model)
            ]))
        });
        var sharing = a.GetRequiredService<Inventory.ISharedProviderManagementService>();
        var current = await sharing.GetProfileSharingAsync(id);
        Assert.True(current.Eligibility!.IsEligible, current.Eligibility.SanitizedReason);
        Assert.Contains(SharedProviderCapability.VisionInput, Assert.Single(current.Eligibility.Models).Capabilities);
        var published = await sharing.SetPublicationAsync(id, Inventory.SharedProviderPublicationAction.Publish,
            null, current.ProviderConcurrencyToken!.Value);
        var machine = a.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "paired-vision-consumer", Scopes = [ApiAccessScopeNames.ReadSharedProviderCatalog, ApiAccessScopeNames.InvokeSharedProviders]
        });
        var secret = await b.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Shared vision credential", Kind = SecretKind.Token, SecretValue = machine.Token, Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var source = await b.GetRequiredService<Inventory.SharedProviderSourceService>().CreateAsync(
            new("Vision publisher", publisher.Client.BaseAddress!, secret.Value, true, true));
        var sync = b.GetRequiredService<Inventory.SharedProviderSourceSyncService>();
        var result = await sync.SynchronizeAsync(source.Id, await sync.ObserveAsync(source.Id),
            new HashSet<SharedProviderPublicationId> { published.Publication!.PublicId });
        Assert.True(result.IsSuccessful, result.Failure?.Code.Value);
        await b.GetRequiredService<IProviderRuntimeProfileSnapshotInitializer>().InitializeAsync();
        var remoteId = Assert.Single(result.AffectedProviderProfileIds);
        var imported = (await b.GetRequiredService<IProviderRuntimeProfileSource>().GetProviderAsync(remoteId, CancellationToken.None))!;
        Assert.True(imported.IsSourceManaged);
        Assert.Null(imported.SharedMedia);
        Assert.True(InferenceServices.Allows(imported, AgentProviderOperationKind.AnalyzeImage, imported.DefaultModel));
        SetToken(consumer.Client, b.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "consumer-vision", Scopes = [ApiAccessScopeNames.InvokeProviders]
        }).Token);
        using var form = ImageForm(imported.DefaultModel, "What color is the cup? Answer in English with one color word.", png);
        using var response = await consumer.Client.PostAsync($"/api/inference/{remoteId:D}/images/analysis", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(imported.DefaultModel, data.GetProperty("model").GetString());
        var analysis = data.GetProperty("analysis").GetString();
        output.WriteLine($"Shared vision via version one: {png.Length} source bytes, result {analysis}.");
        Assert.Contains("red", analysis, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ExerciseAsync(Scenario scenario) {
        var image = scenario is Scenario.Image or Scenario.Edit;
        var imageOperation = scenario == Scenario.Edit ? Operation.EditImage : Operation.GenerateImage;
        var duplex = scenario == Scenario.Duplex;
        var realtime = scenario is Scenario.Realtime or Scenario.RealtimePermissions or Scenario.Duplex;
        var synthesis = realtime ? Operation.SynthesizeRealtimeSpeech : Operation.SynthesizeSpeech;
        var transcription = realtime ? Operation.TranscribeRealtimeSpeech : Operation.TranscribeSpeech;
        var transcribe = realtime ? AgentProviderOperationKind.TranscribeRealtimeSpeech : AgentProviderOperationKind.TranscribeSpeech;
        var speechModel = realtime ? AgentVoiceDefaults.OpenAiRealtimeSpeechModel : Piper;
        var textModel = realtime ? AgentVoiceDefaults.OpenAiLiveTranscriptionModel : Whisper;
        var voice = realtime ? AgentVoiceDefaults.OpenAiVoiceId : Voice;
        var password = Password();
        static void Https(IServiceCollection services) => services.Configure<KestrelServerOptions>(server =>
            server.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps()));
        await using var publisher = await CreateHostAsync(password, useInMemoryDatabase: false, configureServices: duplex ? Https : null);
        await using var consumer = await CreateHostAsync(password, useInMemoryDatabase: false, configureServices: duplex ? Https : null);
        await using var producerScope = publisher.App.Services.CreateAsyncScope();
        await using var clientScope = consumer.App.Services.CreateAsyncScope();
        var a = producerScope.ServiceProvider;
        var b = clientScope.ServiceProvider;
        var upstream = publisher.Client;
        var client = consumer.Client;
        if (duplex) {
            upstream.BaseAddress = new UriBuilder(upstream.BaseAddress!) { Host = "localhost" }.Uri;
            client.BaseAddress = new UriBuilder(client.BaseAddress!) { Host = "localhost" }.Uri;
        }
        client.Timeout = TimeSpan.FromMinutes(4);
        var administrator = (await LoginAsync(upstream, "admin", password)).Token;
        SetToken(upstream, administrator);
        SetToken(client, (await LoginAsync(client, "admin", password)).Token);
        if (scenario == Scenario.RealtimePermissions) {
            await VerifyVoiceContractAsync(upstream);
        }
        var issuer = a.GetRequiredService<IApiTokenService>();
        var machine = issuer.IssueToken(new() {
            Subject = "paired-consumer", Scopes = [ApiAccessScopeNames.ReadSharedProviderCatalog, ApiAccessScopeNames.InvokeSharedProviderServices]
        });
        var profile = await a.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(
            image ? await ImageAsync(a) : realtime ? await RealtimeAsync(a, scenario == Scenario.Realtime || duplex) : Local(scenario == Scenario.Voice));
        var grantPath = $"/api/access/shared-providers/{profile:D}/media";
        var assignments = (await upstream.GetFromJsonAsync<Inventory.SharedMediaAssignments>(grantPath))!;
        Assert.False(assignments.LegacySharingActive);
        Inventory.SharedMediaService[] selected = image
            ? [new(imageOperation, [OpenAiModelIds.GptImage2], OpenAiModelIds.GptImage2, [])]
            : [new(synthesis, [speechModel], speechModel, [voice]), new(transcription, [textModel], textModel, [])];
        var grant = new Inventory.SharedMediaGrant(machine.Registration!.Id, selected);
        assignments = await WriteAsync(upstream, grantPath, assignments, [grant]);
        SetToken(upstream, issuer.IssueToken(new() {
            Subject = "broad-test", Scopes = [ApiAccessScopeNames.Api, ApiAccessScopeNames.InvokeSharedProviders]
        }).Token);
        using (var rejected = await upstream.GetAsync(SharedProviderRoutes.ServicesCatalog)) {
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        }
        SetToken(upstream, issuer.IssueToken(new() {
            Subject = "same-label", Scopes = [ApiAccessScopeNames.ReadSharedProviderCatalog, ApiAccessScopeNames.InvokeSharedProviderServices]
        }).Token);
        var hidden = await upstream.GetFromJsonAsync<Inventory.SharedMediaCatalog>(SharedProviderRoutes.ServicesCatalog);
        Assert.Empty(hidden!.Publications);
        var secret = await b.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Shared media machine credential", Kind = SecretKind.Token, SecretValue = machine.Token, Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var source = await b.GetRequiredService<Inventory.SharedProviderSourceService>().CreateAsync(
            new("Authorized source", upstream.BaseAddress!, secret.Value, true, true));
        var connection = await b.GetRequiredService<Inventory.SharedProviderSourceSyncService>().TestAsync(source.Id);
        Assert.Equal(Inventory.SharedProviderSourceOperationOutcome.Succeeded, connection.Outcome);
        Assert.Empty(connection.Catalog!.Providers);
        var importPath = $"/api/access/shared-sources/{source.Id:D}/media";
        var preview = (await client.GetFromJsonAsync<Inventory.SharedMediaPreview>(importPath))!;
        Assert.Empty(preview.Local);
        var publication = Assert.Single(preview.Catalog.Publications);
        var primary = publication.Services.Single(item => item.Operation == (image ? imageOperation : synthesis));
        var approval = new Inventory.SharedMediaApproval(preview.SourceRevision, null, publication.PublicationId, publication.Revision,
            primary.DefaultModel, [primary]);
        var receipt = await ApproveAsync(client, importPath, approval);
        var runtime = b.GetRequiredService<IProviderRuntimeProfileSource>();
        var imported = (await runtime.GetProviderAsync(receipt.ProviderId, CancellationToken.None))!;
        Assert.True(imported.IsSourceManaged);
        Assert.False(InferenceServices.Supports(imported, transcribe));
        Assert.False(InferenceServices.Supports(imported, AgentProviderOperationKind.CompleteChat));
        Assert.DoesNotContain(machine.Token, imported.ConfigurationJson, StringComparison.Ordinal);
        if (!image) {
            var updated = await ApproveAsync(client, importPath,
                approval with { ImportRevision = receipt.ImportRevision, Enabled = publication.Services });
            Assert.Equal(receipt.ProviderId, updated.ProviderId);
            imported = (await runtime.GetProviderAsync(receipt.ProviderId, CancellationToken.None))!;
            Assert.True(InferenceServices.Supports(imported, transcribe));
        }
        var invoke = b.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "consumer-media", Scopes = [ApiAccessScopeNames.InvokeProviders]
        });
        SetToken(client, invoke.Token);
        var prefix = $"/api/inference/{receipt.ProviderId:D}";
        if (scenario is Scenario.Permissions or Scenario.RealtimePermissions) {
            var options = await client.GetFromJsonAsync<JsonElement[]>($"/api/inference/options?operation={synthesis}");
            var option = Assert.Single(options!, item => item.GetProperty("providerId").GetGuid() == receipt.ProviderId);
            Assert.Equal(primary.DefaultModel, option.GetProperty("model").GetString());
            Assert.Equal(voice, Assert.Single(option.GetProperty("voices").EnumerateArray()).GetString());
            var path = realtime ? SharedMediaRoute.RealtimeSpeech : "/audio/speech";
            using var denied = await client.PostAsJsonAsync(prefix + path, new { model = primary.DefaultModel, input = Sentence, voice = "echo" });
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        }
        if (scenario == Scenario.Voice) {
            await SpeakAsync(client, prefix, primary.DefaultModel, publication.Services.Single(item => item.Operation == Operation.TranscribeSpeech).DefaultModel);
        }
        if (realtime) {
            var model = publication.Services.Single(item => item.Operation == transcription).DefaultModel;
            Assert.False(InferenceServices.Supports(imported, AgentProviderOperationKind.TranscribeSpeech));
            Assert.Equal([voice], InferenceServices.Voices(imported, AgentProviderOperationKind.SynthesizeRealtimeSpeech, primary.DefaultModel));
            await VerifyReservationAsync(upstream, machine.Token, model, publication.Revision);
            if (scenario == Scenario.Realtime || duplex) {
                await StreamAsync(client, prefix, primary.DefaultModel, model, duplex);
            }
        }
        if (scenario == Scenario.Edit) {
            Assert.False(InferenceServices.Supports(imported, AgentProviderOperationKind.GenerateImage));
            Assert.True(InferenceServices.Allows(imported, AgentProviderOperationKind.EditImage, primary.DefaultModel));
            var input = await ReadSourcePngAsync();
            using var form = ImageForm(primary.DefaultModel, "Change only the color of the cup to blue.", input);
            form.Add(new StringContent("low"), "quality");
            using var edit = await client.PostAsync($"{prefix}/images/edits", form);
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            var response = await edit.Content.ReadFromJsonAsync<JsonElement>();
            var png = response.GetProperty("data")[0].GetProperty("b64_json").GetBytesFromBase64();
            Assert.True(png.Length > 1000 && png.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
            Assert.False(input.AsSpan().SequenceEqual(png));
            output.WriteLine($"Shared image edit: {input.Length} source bytes, {png.Length} PNG bytes.");
            return;
        }
        if (image) {
            using var response = await client.PostAsJsonAsync($"{prefix}/images/generations", new {
                model = primary.DefaultModel, prompt = "Simple blue ceramic cup on a wooden table, watercolor, no text.",
                size = "1024x1024", quality = "low", output_format = "png"
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var data = await response.Content.ReadFromJsonAsync<JsonElement>();
            var png = data.GetProperty("data")[0].GetProperty("b64_json").GetBytesFromBase64();
            Assert.True(png.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
            output.WriteLine($"Shared image: {png.Length} PNG bytes.");
            return;
        }
        SetToken(upstream, administrator);
        await WriteAsync(upstream, grantPath, assignments, []);
        SetToken(upstream, machine.Token);
        using var attempt = new HttpRequestMessage(HttpMethod.Post, SharedMediaRoute.Route + (realtime ? SharedMediaRoute.RealtimeSpeech : "/audio/speech"));
        attempt.Headers.Add(SharedMediaRoute.ModelHeader, primary.DefaultModel);
        attempt.Headers.Add(SharedMediaRoute.RevisionHeader, publication.Revision);
        attempt.Content = JsonContent.Create(new { model = primary.DefaultModel, voice, input = Sentence });
        using var revoked = await upstream.SendAsync(attempt);
        Assert.Equal(HttpStatusCode.Conflict, revoked.StatusCode);
    }

    private static async Task<byte[]> ReadSourcePngAsync() {
        var path = Environment.GetEnvironmentVariable("CANDOITALL_TEST_SHARED_PNG");
        Assert.False(string.IsNullOrWhiteSpace(path), "Specify the synthetic red cup PNG in CANDOITALL_TEST_SHARED_PNG.");
        await using var file = File.OpenRead(path!);
        Assert.InRange(file.Length, 1000L, 16L * 1024 * 1024);
        var png = new byte[checked((int)file.Length)];
        await file.ReadExactlyAsync(png);
        Assert.True(png.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
        return png;
    }

    private static MultipartFormDataContent ImageForm(string model, string prompt, byte[] png) {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(model), "model");
        form.Add(new StringContent(prompt), "prompt");
        var image = new ByteArrayContent(png);
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(image, "image", "cup.png");
        return form;
    }

    private static async Task VerifyReservationAsync(HttpClient publisher, string credential, string model, string revision) {
        var sessions = SharedMediaRoute.Route + SharedMediaRoute.RealtimeTranscriptions + "/sessions";
        async Task<HttpResponseMessage> SendAsync(string path, string version, bool audio = false) {
            using var request = new HttpRequestMessage(HttpMethod.Post, path);
            request.Headers.Add(SharedMediaRoute.ModelHeader, model);
            request.Headers.Add(SharedMediaRoute.RevisionHeader, version);
            if (audio) {
                request.Content = new ByteArrayContent(new byte[2]);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            }
            return await publisher.SendAsync(request);
        }
        using var denied = await SendAsync(sessions, revision);
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        SetToken(publisher, credential);
        using var stale = await SendAsync(sessions, new string('0', 64));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var reserved = await SendAsync(sessions, revision);
        Assert.Equal(HttpStatusCode.OK, reserved.StatusCode);
        var session = (await reserved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sessionId").GetGuid();
        var upload = $"{sessions}/{session:D}/audio";
        using var invalid = await SendAsync(upload, revision, true);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var replay = await SendAsync(upload, revision, true);
        Assert.Equal(HttpStatusCode.Forbidden, replay.StatusCode);
    }

    private static async Task VerifyVoiceContractAsync(HttpClient client) {
        var document = await client.GetFromJsonAsync<System.Text.Json.Nodes.JsonObject>("/openapi/v1.json");
        Assert.NotNull(document);
        var paths = document["paths"]!;
        var sessions = SharedMediaRoute.Route + SharedMediaRoute.RealtimeTranscriptions + "/sessions";
        Assert.NotNull(paths[SharedProviderRoutes.ServicesCatalog]?["get"]);
        Assert.NotNull(paths["/api/access/shared-providers/{id}/media"]?["put"]);
        Assert.NotNull(paths["/api/access/shared-sources/{id}/media"]?["put"]);
        foreach (var suffix in new[] { "/audio/transcriptions", "/audio/speech", SharedMediaRoute.RealtimeSpeech }) {
            Assert.NotNull(paths[SharedMediaRoute.Route + suffix]?["post"]);
        }
        Assert.NotNull(paths[sessions]?["post"]);
        var upload = paths[sessions + "/{sessionId}/audio"]?["post"];
        Assert.NotNull(upload);
        var content = upload["responses"]!["200"]!["content"]!;
        Assert.NotNull(content["application/json"]);
        Assert.NotNull(content[VoiceRealtimeEvent.ContentType]);
        var gaps = Api.OpenApiDescriptionCoverage.FindGaps(document, SharedMediaRoute.Route);
        Assert.True(gaps.Count == 0, string.Join(Environment.NewLine, gaps));
    }

    private async Task StreamAsync(HttpClient client, string prefix, string speech, string transcription, bool duplex) {
        using var audio = await client.PostAsJsonAsync(prefix + SharedMediaRoute.RealtimeSpeech,
            new { model = speech, input = Sentence, voice = AgentVoiceDefaults.OpenAiVoiceId, response_format = "wav" });
        Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
        var pcm = LiveVoiceRoutesTests.Decode(await audio.Content.ReadAsByteArrayAsync());
        output.WriteLine($"Shared Realtime speech: {pcm.Length} PCM bytes.");
        var sessions = $"{prefix}/realtime/sessions";
        using var ticket = await client.PostAsync($"{sessions}?model={Uri.EscapeDataString(transcription)}", null);
        Assert.Equal(HttpStatusCode.OK, ticket.StatusCode);
        var session = (await ticket.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sessionId").GetGuid();
        if (duplex) {
            await VerifyDuplexAsync(client, $"{sessions}/{session:D}/audio", pcm, transcription);
            return;
        }
        using var content = new ByteArrayContent(pcm);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var result = await client.PostAsync($"{sessions}/{session:D}/audio", content);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var data = await result.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(transcription, data.GetProperty("model").GetString());
        var text = data.GetProperty("text").GetString();
        output.WriteLine($"Shared Realtime transcription: {text}");
        Assert.Contains("kolo", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("domem", text, StringComparison.OrdinalIgnoreCase);
    }

    private async Task VerifyDuplexAsync(HttpClient client, string path, byte[] pcm, string model) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var content = new PacedAudio(pcm, timeout.Token);
        using var upload = new HttpRequestMessage(HttpMethod.Post, path) {
            Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionExact, Content = content
        };
        upload.Headers.Accept.Add(new(VoiceRealtimeEvent.ContentType));
        content.Headers.ContentType = new("application/octet-stream");
        using var response = await client.SendAsync(upload, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(VoiceRealtimeEvent.ContentType, response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
        var partials = 0;
        string? text = null;
        while (await reader.ReadLineAsync(timeout.Token) is { } line) {
            var update = JsonSerializer.Deserialize<VoiceRealtimeEvent>(line, JsonSerializerOptions.Web)!;
            Assert.Null(text);
            if (update.Type == VoiceRealtimeEvent.Partial) {
                Assert.False(string.IsNullOrWhiteSpace(update.Text));
                partials++;
                content.ReceivedPreview.TrySetResult();
            } else {
                Assert.Equal(VoiceRealtimeEvent.Final, update.Type);
                Assert.Equal(model, update.Model);
                text = update.Text;
            }
        }
        Assert.True(partials > 0);
        Assert.Contains("kolo", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("domem", text, StringComparison.OrdinalIgnoreCase);
        output.WriteLine($"Shared live events: {partials} previews including one before upload completion. Transcript: {text}");
    }

    private sealed class PacedAudio(byte[] pcm, CancellationToken token) : HttpContent {
        public TaskCompletionSource ReceivedPreview { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override bool TryComputeLength(out long length) {
            length = 0;
            return false;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) {
            foreach (var frame in pcm.Chunk(4800)) {
                await stream.WriteAsync(frame, token);
                await stream.FlushAsync(token);
                await Task.Delay(100, token);
            }
            await ReceivedPreview.Task.WaitAsync(TimeSpan.FromSeconds(6), token);
        }
    }

    private async Task SpeakAsync(HttpClient client, string prefix, string speech, string transcription) {
        using var audio = await client.PostAsJsonAsync($"{prefix}/audio/speech", new { model = speech, input = Sentence, voice = Voice, response_format = "wav" });
        Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
        var wav = await audio.Content.ReadAsByteArrayAsync();
        Assert.True(wav.Length > 24000 && wav.AsSpan().StartsWith("RIFF"u8));
        using var fields = new MultipartFormDataContent();
        fields.Add(new StringContent(transcription), "model");
        fields.Add(new StringContent("cs"), "language");
        var content = new ByteArrayContent(wav);
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        fields.Add(content, "file", "speech.wav");
        using var result = await client.PostAsync($"{prefix}/audio/transcriptions", fields);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var text = (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("text").GetString();
        Assert.Contains("kolo", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("domem", text, StringComparison.OrdinalIgnoreCase);
        output.WriteLine($"Shared voice: {wav.Length} WAV bytes. Transcript: {text}");
    }

    private static async Task<Inventory.SharedMediaAssignments> WriteAsync(HttpClient client, string path,
        Inventory.SharedMediaAssignments original, Inventory.SharedMediaGrant[] grants) {
        using var response = await client.PutAsJsonAsync(path,
            new Inventory.SharedMediaAssignmentChange(original.ProviderRevision, original.PublicationRevision, false, grants));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Inventory.SharedMediaAssignments>())!;
    }

    private static async Task<Inventory.SharedMediaSelection> ApproveAsync(HttpClient client, string path, Inventory.SharedMediaApproval approval) {
        using var response = await client.PutAsJsonAsync(path, approval);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Inventory.SharedMediaSelection>())!;
    }

    private static ProviderProfileEditorModel Local(bool live) {
        var endpoint = new Uri(live ? Environment.GetEnvironmentVariable(LiveRouteFactAttribute.Local)! : "http://127.0.0.1:1/v1");
        Assert.True(endpoint.IsLoopback);
        return new() {
            Name = "Shared speech", Kind = ProviderKind.VoiceHttp, Purpose = ProviderProfilePurpose.Voice,
            Transport = ProviderTransportKind.Audio, BaseUrl = endpoint.AbsoluteUri, DefaultModel = Piper, SuggestedModels = [Piper, Whisper],
            ConfigurationJson = new VoiceHttpConfiguration {
                Authentication = VoiceHttpAuthentication.None, SpeechModel = Piper, TranscriptionModel = Whisper, Voices = [Voice]
            }.Write("{}"),
            SupportsStreaming = false, SupportsTools = false, IsEnabled = true
        };
    }

    private static async Task<ProviderProfileEditorModel> RealtimeAsync(IServiceProvider services, bool live) {
        var key = live ? Environment.GetEnvironmentVariable("OPENAI_API_KEY") : Guid.NewGuid().ToString("N");
        Assert.False(string.IsNullOrWhiteSpace(key));
        var secret = await services.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Shared Realtime provider", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        const string speech = AgentVoiceDefaults.OpenAiRealtimeSpeechModel;
        const string text = AgentVoiceDefaults.OpenAiLiveTranscriptionModel;
        return new() {
            Name = "Shared live speech", Kind = ProviderKind.OpenAi, BaseUrl = "https://api.openai.com/v1",
            ApiKeyEnvironmentVariable = Inventory.ProviderMetadata.CreateSecretReference(secret.Value),
            ConfigurationJson = InferenceServices.Write("{}", new(InferenceServices.Version,
                [new(AgentProviderOperationKind.SynthesizeRealtimeSpeech, [speech], speech, [AgentVoiceDefaults.OpenAiVoiceId]),
                    new(AgentProviderOperationKind.TranscribeRealtimeSpeech, [text], text)])),
            DefaultModel = speech, SuggestedModels = [speech, text], SupportsStreaming = false, SupportsTools = false, IsEnabled = true
        };
    }

    private static async Task<ProviderProfileEditorModel> ImageAsync(IServiceProvider services) {
        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Assert.False(string.IsNullOrWhiteSpace(key));
        var secret = await services.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Shared image provider", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        const string model = OpenAiModelIds.GptImage2;
        return new() {
            Name = "Shared image", Kind = ProviderKind.OpenAi, Purpose = ProviderProfilePurpose.ImageGeneration,
            Transport = ProviderTransportKind.Responses, BaseUrl = "https://api.openai.com/v1",
            ApiKeyEnvironmentVariable = Inventory.ProviderMetadata.CreateSecretReference(secret.Value),
            ConfigurationJson = InferenceServices.Write("{}", new(InferenceServices.Version,
                [new(AgentProviderOperationKind.GenerateImage, [model], model),
                    new(AgentProviderOperationKind.EditImage, [model], model)])),
            DefaultModel = model, SuggestedModels = [model], SupportsStreaming = false, SupportsTools = false, IsEnabled = true
        };
    }
}
