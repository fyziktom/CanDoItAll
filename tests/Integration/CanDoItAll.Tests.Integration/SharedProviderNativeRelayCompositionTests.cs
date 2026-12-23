using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Security;
using CanDoItAll.SharedProviders.Abstractions;
using CanDoItAll.SharedProviders.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PersistedProfile = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderProfile;
using SharedProviderConnectorPluginKeys = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderConnectorKeys;
using ProviderProfileEditorModel = CanDoItAll.AgentFramework.Models.ProviderProfileEditorModel;

namespace CanDoItAll.Tests.Integration;

[Trait("Category", "HostPlatform")]
public sealed class SharedProviderNativeRelayCompositionTests {
    [Fact]
    public async Task Native_administration_save_preserves_relay_dispatch_and_canonical_timeout() {
        const string model = "native-saved-model";
        const string credential = "fixture-only-saved-provider-credential";
        var upstream = new UpstreamHandler(SharedProviderRelayOperation.ChatCompletions);
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true,
            configureServices: services => services.AddHttpClient("SharedProviderRelay")
                .ConfigurePrimaryHttpMessageHandler(() => upstream));
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var (providerId, publication) = await SaveAndPublishAsync(services, model, credential);
        var relay = services.GetRequiredService<ISharedProviderRelayApplicationService>();
        var result = await relay.InvokeAsync(ChatRequest(publication.PublicId, model));

        Assert.IsType<SharedProviderRelayDispatchResult.Buffered>(result);
        Assert.Equal(1, upstream.Calls);
        Assert.Equal(model, upstream.Model);
        Assert.Equal($"Bearer {credential}", upstream.Authorization);
        var descriptor = await services.GetRequiredService<IProviderRuntimeDescriptorStore>().GetRequiredAsync(providerId);
        Assert.Equal(45, descriptor.TimeoutSeconds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Relay_projection_and_active_chat_and_decision_keep_the_same_canonical_profile(bool relayFirst) {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var upstream = new UpstreamHandler(SharedProviderRelayOperation.ChatCompletions) { Hold = release.Task };
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true,
            configureServices: services => services.AddHttpClient("SharedProviderRelay")
                .ConfigurePrimaryHttpMessageHandler(() => upstream));
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var (providerId, publication) = await SaveAndPublishAsync(services, ChatModel, Credential, mixed: true);
        var profile = await services.GetRequiredService<IProviderRuntimeProfileSource>().GetProviderAsync(providerId);
        Assert.NotNull(profile);
        Assert.True(DecisionModelPolicy.Supports(profile, new(providerId, DedicatedModel, DecisionProtocol.OpenAI)));
        var store = services.GetRequiredService<IProviderRuntimeDescriptorStore>();
        var pool = services.GetRequiredService<IProviderRuntimePool>();
        var relay = services.GetRequiredService<ISharedProviderRelayApplicationService>();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        Task<SharedProviderRelayDispatchResult>? sent = null;
        var chatStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var decisionStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> chat;
        Task<string> decision;
        IProviderRuntimeHandle canonical;
        try {
            if (relayFirst) {
                sent = relay.InvokeAsync(ChatRequest(publication.PublicId, RelayModel), token).AsTask();
                await upstream.Entered.Task.WaitAsync(token);
            }
            store.Upsert(profile, secretReferenceIdentity: profile.ApiKeyEnvironmentVariable);
            canonical = await pool.GetRequiredAsync(providerId, token);
            chat = HoldAsync(canonical, new(profile, AgentProviderCapabilityKind.ChatCompletion,
                AgentProviderOperationKind.CompleteChat, ChatModel), chatStarted);
            decision = HoldAsync(canonical, new(profile, AgentProviderCapabilityKind.Decision,
                AgentProviderOperationKind.Decide, DedicatedModel), decisionStarted);
            await Task.WhenAll(chatStarted.Task, decisionStarted.Task).WaitAsync(token);
            if (!relayFirst) {
                sent = relay.InvokeAsync(ChatRequest(publication.PublicId, RelayModel), token).AsTask();
                await upstream.Entered.Task.WaitAsync(token);
            }
        } finally {
            release.TrySetResult();
        }
        Assert.IsType<SharedProviderRelayDispatchResult.Buffered>(await sent!.WaitAsync(token));
        Assert.Equal([ChatModel, DedicatedModel], await Task.WhenAll(chat, decision).WaitAsync(token));
        Assert.Equal(1, upstream.Calls);
        Assert.Equal(RelayModel, upstream.Model);
        Assert.Equal($"Bearer {Credential}", upstream.Authorization);
        Assert.Equal(canonical.Key, (await store.GetRequiredAsync(providerId, token)).Key);
        Assert.Same(canonical, await pool.GetRequiredAsync(providerId, token));
        Assert.False(canonical.IsDisposed);

        Task<string> HoldAsync(IProviderRuntimeHandle handle, ProviderDispatchQuery query, TaskCompletionSource started) =>
            handle.DispatchAsync(new ProviderRuntimeDispatchRequest<int>(query, 0), async (context, cancellation) => {
                started.SetResult();
                await release.Task.WaitAsync(cancellation);
                return context.Query.Model;
            }, token);
    }

    [Fact]
    public async Task Stale_chat_route_for_a_dedicated_model_is_refused_before_upstream_dispatch() {
        var upstream = new UpstreamHandler(SharedProviderRelayOperation.ChatCompletions);
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true,
            configureServices: services => services.AddHttpClient("SharedProviderRelay")
                .ConfigurePrimaryHttpMessageHandler(() => upstream));
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var (providerId, publication) = await SaveAndPublishAsync(services, ChatModel, Credential, mixed: true);
        var obsolete = new StaleRoute(new(publication.PublicId, providerId, DedicatedModel,
            SharedProviderPurpose.Chat, [SharedProviderCapability.ChatCompletions]));
        var relay = ActivatorUtilities.CreateInstance<SharedProviderRelayApplicationService>(services, obsolete);
        var result = await relay.InvokeAsync(ChatRequest(publication.PublicId, DedicatedModel));
        Assert.Equal(1, obsolete.Reads);
        Assert.Equal(SharedProviderFailureCategory.NotFound, Assert.IsType<SharedProviderRelayDispatchResult.Failed>(result).Failure.Category);
        Assert.Equal(0, upstream.Calls);

        var current = services.GetRequiredService<ISharedProviderRelayApplicationService>();
        Assert.IsType<SharedProviderRelayDispatchResult.Buffered>(await current.InvokeAsync(ChatRequest(publication.PublicId, ChatModel)));
        Assert.Equal(1, upstream.Calls);
        Assert.Equal(ChatModel, upstream.Model);
    }

    [Fact]
    public async Task Connector_edit_keeps_the_chat_restriction_without_authorizing_decisions_on_a_different_endpoint() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var (providerId, _) = await SaveAndPublishAsync(services, ChatModel, Credential, mixed: true);
        var administration = services.GetRequiredService<IProviderAdministrationService>();
        var source = services.GetRequiredService<IProviderRuntimeProfileSource>();
        var target = new DecisionTarget(providerId, DedicatedModel, DecisionProtocol.OpenAI);
        var original = await source.GetProviderAsync(providerId);
        Assert.NotNull(original);
        var binding = Assert.Single(DecisionModelPolicy.Read(original.ConfigurationJson));
        Assert.True(DecisionModelPolicy.Supports(original, target));
        var editor = await administration.GetProviderAsync(providerId);
        editor.Configuration.SetText(ProviderConnectorFieldKeys.BaseUrl, "https://replacement.example.test/v1");
        Assert.True((await administration.SaveProviderAsync(editor)).IsSuccess);

        var changed = await source.GetProviderAsync(providerId);
        Assert.NotNull(changed);
        Assert.NotEqual(original.BaseUrl, changed.BaseUrl);
        Assert.Equal(binding, Assert.Single(DecisionModelPolicy.Read(changed.ConfigurationJson)));
        Assert.False(DecisionModelPolicy.Supports(changed, target));
        Assert.False(DecisionModelPolicy.SupportsChat(changed, DedicatedModel));
        Assert.True(DecisionModelPolicy.SupportsChat(changed, ChatModel));
    }

    [Fact]
    public async Task Connector_edit_cannot_erase_invalid_decision_restrictions() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var (providerId, _) = await SaveAndPublishAsync(services, ChatModel, Credential, mixed: true);
        var administration = services.GetRequiredService<IProviderAdministrationService>();
        await using var db = await services.GetRequiredService<IDbContextFactory<ProvidersDbContext>>().CreateDbContextAsync();
        var row = await db.Set<PersistedProfile>().SingleAsync(item => item.Id == providerId);
        var settings = JsonNode.Parse(row.ExtraSettingsJson)!.AsObject();
        settings[DecisionModelPolicy.PropertyName] = new JsonArray(JsonValue.Create(42));
        row.ExtraSettingsJson = settings.ToJsonString();
        await db.SaveChangesAsync();
        var editor = await administration.GetProviderAsync(providerId);
        editor.Name = "Modified connector";
        Assert.False((await administration.SaveProviderAsync(editor)).IsSuccess);

        var retained = await db.Set<PersistedProfile>().AsNoTracking().SingleAsync(item => item.Id == providerId);
        Assert.Equal(row.ExtraSettingsJson, retained.ExtraSettingsJson);
        Assert.Equal(row.Name, retained.Name);
        Assert.Equal(row.ConcurrencyToken, retained.ConcurrencyToken);
    }

    private const string ChatModel = "native-chat";
    private const string DedicatedModel = "native-decision";
    private const string RelayModel = "native-relay";
    private const string Credential = "fixture-only-relay-credential";

    private static SharedProviderRelayApplicationRequest ChatRequest(SharedProviderPublicationId publication, string model) {
        var route = SharedProviderRoutingModelIdCodec.Create(publication, model);
        var payload = Encoding.UTF8.GetBytes($$"""{"model":"{{route.Value}}","messages":[{"role":"user","content":"hello"}]}""");
        return new(SharedProviderRelayOperation.ChatCompletions, payload,
            new($"native-{model}", "fixture-operator", null, "native-trace", "native-correlation"));
    }

    private sealed class StaleRoute(SharedProviderRoutingTarget target) : ISharedProviderRoutingResolver {
        public int Reads { get; private set; }

        public Task<SharedProviderRoutingTarget?> ResolveAsync(SharedProviderRoutingModelId routingModelId, CancellationToken cancellationToken = default) {
            Assert.Equal(SharedProviderRoutingModelIdCodec.Create(target.PublicationId, target.UpstreamModelId), routingModelId);
            Reads++;
            return Task.FromResult<SharedProviderRoutingTarget?>(target);
        }
    }

    private static async Task<(Guid, SharedProviderPublicationWriteResult)> SaveAndPublishAsync(
        IServiceProvider services, string model, string credential, bool mixed = false) {
        const string endpoint = "https://upstream.example.test/v1";
        const string configuration = """{"timeoutSeconds":45}""";
        var secret = await services.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Native relay credential", Kind = SecretKind.ApiKey, SecretValue = credential, Scope = "workspace", MetadataJson = "{}"
        });
        Assert.True(secret.IsSuccess);
        var runtime = services.GetRequiredService<IProviderRuntimeAdministrationService>();
        var binding = new DecisionModelBinding(DedicatedModel, DecisionProtocol.OpenAI, endpoint, DecisionOnly: true);
        var providerId = await runtime.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = "Native saved relay", Kind = CanDoItAll.AgentFramework.Models.ProviderKind.OpenAi,
            BaseUrl = endpoint, DefaultModel = model, SuggestedModels = mixed ? [model, DedicatedModel, RelayModel] : [model],
            ApiKeyEnvironmentVariable = ProviderMetadata.CreateSecretReference(secret.Value),
            Transport = ProviderTransportKind.ChatCompletions, IsEnabled = true, SupportsStreaming = true,
            SupportsTools = true, ConfigurationJson = mixed
                ? DecisionModelPolicy.Write(configuration, [binding])
                : configuration
        });
        var administration = services.GetRequiredService<IProviderAdministrationService>();
        if (mixed) {
            Assert.Equal(binding, Assert.Single(DecisionModelPolicy.Read((await runtime.GetProviderEditorAsync(providerId)).ConfigurationJson)));
        }
        var editor = await administration.GetProviderAsync(providerId);
        var saved = await administration.SaveProviderAsync(editor);
        Assert.True(saved.IsSuccess);
        if (mixed) {
            Assert.Equal(binding, Assert.Single(DecisionModelPolicy.Read((await runtime.GetProviderEditorAsync(providerId)).ConfigurationJson)));
        }
        var sharing = services.GetRequiredService<ISharedProviderManagementService>();
        var original = await sharing.GetProfileSharingAsync(providerId);
        var published = await sharing.SetPublicationAsync(providerId, SharedProviderPublicationAction.Publish, null, original.ProviderConcurrencyToken!.Value);
        return (providerId, Assert.IsType<SharedProviderPublicationWriteResult>(published.Publication));
    }

    [Theory]
    [InlineData(SharedProviderConnectorPluginKeys.OpenAi, SharedProviderPurpose.Chat, SharedProviderRelayOperation.ChatCompletions, "/v1/chat/completions")]
    [InlineData(SharedProviderConnectorPluginKeys.OpenAi, SharedProviderPurpose.Chat, SharedProviderRelayOperation.Responses, "/v1/responses")]
    [InlineData(SharedProviderConnectorPluginKeys.OpenAi, SharedProviderPurpose.ImageGeneration, SharedProviderRelayOperation.ImageGenerations, "/v1/images/generations")]
    [InlineData(SharedProviderConnectorPluginKeys.Ollama, SharedProviderPurpose.Chat, SharedProviderRelayOperation.ChatCompletions, "/v1/chat/completions")]
    public async Task Native_runtime_dispatches_exact_model_and_credential_through_registered_driver(
        string connector, SharedProviderPurpose purpose, SharedProviderRelayOperation operation, string expectedPath) {
        const string model = "native-relay-model";
        const string credential = "fixture-only-relay-credential";
        var upstream = new UpstreamHandler(operation);
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true,
            configureServices: services => services.AddHttpClient("SharedProviderRelay")
                .ConfigurePrimaryHttpMessageHandler(() => upstream));
        await using var scope = host.App.Services.CreateAsyncScope();
        var runtime = scope.ServiceProvider.GetRequiredService<IProviderInferenceRelayRuntime>();
        Assert.Equal("AgentFrameworkProviderRuntimeGateway", runtime.GetType().Name);
        var supportCatalog = scope.ServiceProvider.GetRequiredService<ISharedProviderRelaySupportCatalog>();
        Assert.True(supportCatalog.TryGet(connector, purpose, out var descriptor));
        var publicationId = new SharedProviderPublicationId(Guid.NewGuid());
        var routingId = SharedProviderRoutingModelIdCodec.Create(publicationId, model);
        var payload = operation switch {
            SharedProviderRelayOperation.Responses => $$"""{"model":"{{routingId.Value}}","input":"hello"}""",
            SharedProviderRelayOperation.ImageGenerations => $$"""{"model":"{{routingId.Value}}","prompt":"hello"}""",
            _ => $$"""{"model":"{{routingId.Value}}","messages":[{"role":"user","content":"hello"}]}"""
        };
        var normalized = Assert.IsType<SharedProviderRelayRequestPolicyResult.Accepted>(
            new SharedProviderRelayRequestPolicy().Normalize(operation, Encoding.UTF8.GetBytes(payload), descriptor.Support));
        var target = new SharedProviderRelayTarget(publicationId, Guid.NewGuid(), connector, purpose,
            new Uri("https://upstream.example.test/v1"), model, routingId, TimeSpan.FromSeconds(10), "{}",
            new SharedProviderRelayCredential(credential), descriptor.Support);
        var dispatcher = scope.ServiceProvider.GetRequiredService<ISharedProviderRelayDispatcher>();

        var result = await dispatcher.DispatchAsync(new(target, normalized.Request));

        Assert.IsType<SharedProviderRelayDispatchResult.Buffered>(result);
        Assert.Equal(1, upstream.Calls);
        Assert.Equal(expectedPath, upstream.Path);
        Assert.Equal(model, upstream.Model);
        Assert.Equal($"Bearer {credential}", upstream.Authorization);
    }

    private sealed class UpstreamHandler(SharedProviderRelayOperation operation) : HttpMessageHandler {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Hold { get; init; } = Task.CompletedTask;
        public int Calls { get; private set; }
        public string? Path { get; private set; }
        public string? Model { get; private set; }
        public string? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            Calls++;
            Path = request.RequestUri!.AbsolutePath;
            Authorization = request.Headers.Authorization?.ToString();
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Model = payload.RootElement.GetProperty("model").GetString();
            Entered.TrySetResult();
            await Hold.WaitAsync(cancellationToken);
            var response = operation switch {
                SharedProviderRelayOperation.Responses => $$"""{"id":"resp-native","object":"response","status":"completed","model":"{{Model}}","output":[]}""",
                SharedProviderRelayOperation.ImageGenerations => """{"created":1787533200,"data":[{"b64_json":"AQID"}]}""",
                _ => $$"""{"id":"chatcmpl-native","object":"chat.completion","model":"{{Model}}","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}]}"""
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
