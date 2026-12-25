using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework;
using Microsoft.Extensions.Logging.Abstractions;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.Tests.Unit;

public sealed class InferenceAvailabilityTests {
    private const Op Chat = Op.CompleteChat;
    private const string Model = "office:latest";
    private const string Root = "http://127.0.0.1:11434";
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(100);

    [Fact]
    public void PlacementIsIndependentOfTrustAndBoundToTheExactEndpointOperationAndModel() {
        var profile = Local() with { IsPrivateProvider = false };
        var placement = InferencePlacement.Describe(profile, Chat, Model, null, Now);
        Assert.Equal(InferenceInternet.VerifiedOffline, placement.InternetRequirement);
        Assert.Equal(InferenceLocation.Host, placement.Location);
        Assert.False(placement.IsPrivateProvider);
        Assert.Equal(InferenceState.Unknown, placement.State);
        Assert.False(placement.Matches(false, true, true, true));
        Assert.Equal(InferenceInternet.Unknown, InferencePlacement.Describe(profile, Op.AnalyzeImage, Model, null, Now).InternetRequirement);
        Assert.Equal(InferenceInternet.Unknown, InferencePlacement.Describe(profile, Chat, "another", null, Now).InternetRequirement);
        Assert.Equal(InferenceLocation.Unknown, InferencePlacement.Describe(profile with { BaseUrl = "http://10.1.2.3" }, Chat, Model, null, Now).Location);
        Assert.Equal(InferenceInternet.Required, InferencePlacement.Describe(profile, Chat, "agent:cloud", null, Now).InternetRequirement);
        var cloud = profile with { BaseUrl = "https://api.openai.com/v1", Kind = ProviderKind.OpenAi, IsPrivateProvider = true };
        Assert.False(InferencePlacement.Describe(cloud, Chat, Model, null, Now).Matches(true, false, true, false));
        var shared = profile with {
            CredentialBinding = new(Guid.NewGuid(), ProviderCredentialPurpose.SourceAccessToken, ProviderCredentialConsumerKind.Source, Guid.NewGuid()),
            ModelSelectionConstraint = new([Model])
        };
        Assert.Equal(InferenceLocation.Unknown, InferencePlacement.Describe(shared, Chat, Model, null, Now).Location);
    }

    [Fact]
    public void DeploymentPreservesUnrelatedSettingsAndRejectsDuplicateOrInvalidProofs() {
        var proof = new OfflineVerification(Chat, Model, Now);
        var deployment = new InferenceDeployment(InferenceLocation.Lan, [proof], Root);
        var saved = InferenceDeployment.Write("""{"existing":{"x":42}}""", deployment);
        Assert.Equal(proof, Assert.Single(InferenceDeployment.Read(saved).Verified));
        using var json = JsonDocument.Parse(InferenceDeployment.Write(saved, InferenceDeployment.Unknown));
        Assert.Equal(42, json.RootElement.GetProperty("existing").GetProperty("x").GetInt32());
        Assert.False(json.RootElement.TryGetProperty(InferenceDeployment.Property, out _));
        Assert.Throws<InvalidOperationException>(() => InferenceDeployment.Write("{}", deployment with { Verified = [proof, proof] }));
        Assert.Throws<InvalidOperationException>(() => InferenceDeployment.Write("{}", deployment with { Endpoint = "http://token@localhost/" }));
        Assert.Throws<InvalidOperationException>(() => InferenceDeployment.Read("""{"inferenceDeployment":{"location":"Host","verified":null}}"""));
    }

    [Fact]
    public async Task ForcedOfflineBlocksSavedAndExplicitRemoteTargetsBeforeAdmissionAndAllowsColdLocalDispatch() {
        var local = Local();
        const string remote = "https://inference.example.invalid";
        var external = local with {
            IsPrivateProvider = true, BaseUrl = remote,
            ConfigurationJson = InferenceDeployment.Write("{}", new(InferenceLocation.Host, [new(Chat, Model, Now)], remote))
        };
        using var fixture = new Fixture(local);
        using var client = new HttpClient(fixture.Handler);
        var drivers = new AgentProviderDriverRegistryBuilder().AddOllamaProviderDriver(client).Build();
        var gate = new ProviderDispatchLaneGate(drivers, executionPolicy: fixture.Execution);
        await using var handle = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(local), drivers, gate);
        var calls = 0;
        ProviderDispatchQuery Query(ProviderProfile target) => new(target, AgentProviderCapabilityKind.ChatCompletion, Chat, Model);
        Task<int> Dispatch(ProviderProfile target) => handle.DispatchAsync(
            new ProviderRuntimeDispatchRequest<ProviderProfile>(Query(target), target), (_, _) => Task.FromResult(++calls));

        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.EnterAsync(Query(external)).AsTask());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dispatch(external));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dispatch(local with { ConfigurationJson = "{}" }));
        Assert.Equal(0, gate.GetSnapshot().Admitted);
        Assert.Equal(1, await Dispatch(local));
        Assert.Empty(fixture.Handler.Paths);
        Task<int> queued;
        await using (await gate.EnterAsync(Query(local))) {
            queued = Dispatch(local);
            Assert.Equal(1, gate.GetSnapshot().Waiting);
            fixture.Handler.Remote = true;
            await fixture.Availability.CheckAsync(local, Chat, Model, null, default);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => queued);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dispatch(local));
        Assert.Equal(1, calls);
        Assert.Equal(0, gate.GetSnapshot().Active);
        Assert.Equal(3, gate.GetSnapshot().Admitted);
    }

    [Fact]
    public async Task OfflineRefreshOnlyReadsRequestedTargetsAndHonorsScopeRevisionAndExpiry() {
        var profile = Local();
        var unrelated = Local();
        using var fixture = new Fixture(profile, unrelated);
        var availability = fixture.Availability;
        var selection = await availability.ReadAsync(default);
        Assert.False(selection.Includes(profile.Id, Chat, Model));
        Assert.Empty(fixture.Handler.Paths);
        await availability.RefreshAsync(default);
        Assert.True(selection.Includes(profile.Id, Chat, Model));
        Assert.Equal(["/api/tags", "/api/show"], fixture.Handler.Paths);
        Assert.Equal(InferenceState.Unknown, availability.Inspect(unrelated, Chat, Model).State);
        Assert.Equal(InferenceState.Unknown, availability.Inspect(profile with { RuntimeGeneration = Guid.NewGuid() }, Chat, Model).State);
        using var isolated = fixture.CreateScope();
        Assert.Equal(InferenceState.Unknown, isolated.Inspect(profile, Chat, Model).State);
        await availability.RefreshAsync(default);
        Assert.Equal(2, fixture.Handler.Paths.Count);
        fixture.Clock.UtcNow = Now.AddMinutes(1);
        Assert.False(selection.Includes(profile.Id, Chat, Model));
    }

    [Fact]
    public async Task RateLimitAndRemoteModelsRemainUnavailableWithoutAnInferenceRequest() {
        var profile = Local();
        using var fixture = new Fixture(profile);
        fixture.Handler.Status = HttpStatusCode.TooManyRequests;
        var status = await fixture.Availability.CheckAsync(profile, Chat, Model, null, default);
        Assert.Equal(InferenceState.Limited, status.State);
        Assert.Equal(Now.AddMinutes(2), status.ExpiresAtUtc);
        fixture.Clock.UtcNow = Now.AddSeconds(60);
        fixture.Handler.Status = HttpStatusCode.OK;
        fixture.Handler.Remote = true;
        Assert.Equal(status, await fixture.Availability.CheckAsync(profile, Chat, Model, null, default));
        Assert.Single(fixture.Handler.Paths);
        fixture.Clock.UtcNow = Now.AddSeconds(121);
        var remote = await fixture.Availability.CheckAsync(profile, Chat, Model, null, default);
        Assert.Equal(InferenceLocation.Remote, remote.Location);
        Assert.Equal(InferenceInternet.Required, remote.InternetRequirement);
        Assert.Equal(InferenceState.Unavailable, remote.State);
        Assert.Equal(["/api/tags", "/api/tags", "/api/show"], fixture.Handler.Paths);
    }

    [Fact]
    public async Task ALocalClaimNeverProbesAPublicAddressAndSuccessDoesNotGrantOfflineCapability() {
        const string address = "https://inference.example.invalid";
        var profile = Local() with {
            BaseUrl = address,
            ConfigurationJson = InferenceDeployment.Write("{}", new(InferenceLocation.Host, [new(Chat, Model, Now)], address))
        };
        using var fixture = new Fixture(profile);
        var status = await fixture.Availability.CheckAsync(profile, Chat, Model, null, default);
        Assert.Equal(InferenceState.Unknown, status.State);
        Assert.Empty(fixture.Handler.Paths);
        var unverified = profile with { ConfigurationJson = "{}" };
        fixture.Availability.ObserveSuccess(unverified, Chat, Model);
        var observed = fixture.Availability.Inspect(unverified, Chat, Model);
        Assert.Equal(InferenceState.Ready, observed.State);
        Assert.False(observed.Matches(false, false, true, true));
    }

    private static ProviderProfile Local() => new(Guid.NewGuid(), "Office", ProviderKind.Ollama, Root, "", Model,
        ProviderTransportKind.ChatCompletions, true, false, false, false, false,
        InferenceDeployment.Write("{}", new(InferenceLocation.Host, [new(Chat, Model, Now)], Root)), "", "", null, [Model]);

    private sealed class TestClock : TimeProvider {
        public DateTimeOffset UtcNow { get; set; } = Now;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class Metadata : HttpMessageHandler {
        public List<string> Paths { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public bool Remote { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            var response = new HttpResponseMessage(Status) {
                Content = new StringContent(path switch {
                    "/api/tags" => """{"models":[{"name":"office:latest","digest":"test"}]}""",
                    "/api/show" when Remote => """{"remote_model":"hosted"}""",
                    "/api/show" => """{"capabilities":["completion"]}""",
                    _ => throw new InvalidOperationException("Unexpected metadata operation.")
                })
            };
            if (Status == HttpStatusCode.TooManyRequests) {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
            }
            return Task.FromResult(response);
        }
    }

    private sealed class Fixture : IDisposable, IProviderRuntimeProfileSource {
        private readonly ProviderProfile[] profiles;
        private readonly InferenceNetwork network = new(offline: true);
        private readonly DatabaseRuntimeState database = new(new DatabaseSwitchNotificationService());
        private readonly HttpClient client;
        private readonly InferenceChecks checks;
        public Metadata Handler { get; } = new();
        public TestClock Clock { get; } = new();
        public InferenceAvailability Availability { get; }
        public InferenceExecutionPolicy Execution { get; }

        public Fixture(params ProviderProfile[] profiles) {
            this.profiles = profiles;
            client = new(Handler);
            checks = new(Clock, NullLogger<InferenceChecks>.Instance);
            Execution = new(network, Clock, checks, database);
            Availability = CreateScope();
        }

        public InferenceAvailability CreateScope() => new(this, [new OllamaReadinessProbe(client)],
            database, network, checks, Clock);

        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProviderProfile>>(profiles);

        public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default)
            => Task.FromResult(profiles.SingleOrDefault(item => item.Id == providerId));

        public void Dispose() {
            Availability.Dispose();
            checks.Dispose();
            client.Dispose();
            network.Dispose();
        }
    }
}
