using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;

namespace CanDoItAll.Tests.Integration.AgentFramework;

[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed class LiveInferenceAvailabilityTests(ITestOutputHelper output) {
    private const string LocalModel = "CANDOITALL_LIVE_OFFLINE_OLLAMA_MODEL";
    private const string ServiceRoot = "CANDOITALL_TEST_OLLAMA_ROOT";
    private const string LanService = "CANDOITALL_TEST_OFFLINE_LAN_OLLAMA_ROOT";
    private const AgentProviderOperationKind Chat = AgentProviderOperationKind.CompleteChat;

    [LiveDecisionFact(LocalModel)]
    public Task OfflineHostConfirmsInstalledModelAndCompletesRealLoopbackChat() {
        var endpoint = new Uri(Environment.GetEnvironmentVariable(ServiceRoot) ?? "http://127.0.0.1:11434");
        Assert.True(endpoint.IsLoopback);
        return ExerciseAsync(endpoint, InferenceLocation.Host);
    }

    [LiveDecisionFact(LanService)]
    public Task HostWithoutDefaultRouteCanUseVerifiedLanModel() {
        var endpoint = new Uri(Environment.GetEnvironmentVariable(LanService)!);
        Assert.True(IPAddress.TryParse(endpoint.DnsSafeHost, out var address));
        Assert.True(address.GetAddressBytes() is [172, >= 16 and <= 31, _, _] or [192, 168, _, _] or [10, _, _, _]);
        return ExerciseAsync(endpoint, InferenceLocation.Lan);
    }

    private async Task ExerciseAsync(Uri endpoint, InferenceLocation location) {
        var model = Environment.GetEnvironmentVariable(LocalModel);
        Assert.False(string.IsNullOrWhiteSpace(model));
        Assert.False(InferencePlacement.RemoteModel(model));
        var root = endpoint.AbsoluteUri.TrimEnd('/');
        var configuration = InferenceDeployment.Write("{}", new(location, [new(Chat, model, DateTimeOffset.UtcNow)], root));
        var profile = new ProviderProfile(Guid.NewGuid(), "Offline Ollama", ProviderKind.Ollama,
            root, "", model, ProviderTransportKind.ChatCompletions, true, false, false, false, false,
            configuration, "", "", null, [model]) { IsPrivateProvider = false };
        var cloud = profile with { Id = Guid.NewGuid(), Kind = ProviderKind.OpenAi, BaseUrl = "https://api.openai.com/v1", IsPrivateProvider = true };
        using var network = new InferenceNetwork(offline: location == InferenceLocation.Host);
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
        using var checks = new InferenceChecks(TimeProvider.System, NullLogger<InferenceChecks>.Instance);
        using var availability = new InferenceAvailability(new Profiles(profile, cloud), [new OllamaReadinessProbe(client)],
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()), network, checks, TimeProvider.System);
        var selection = await availability.ReadAsync(CancellationToken.None);
        Assert.True(availability.Offline);
        Assert.False(selection.Includes(profile.Id, Chat, model));
        Assert.False(selection.Includes(cloud.Id, Chat, model));
        var stopwatch = Stopwatch.StartNew();
        await availability.RefreshAsync(CancellationToken.None);
        var status = availability.Inspect(profile, Chat, model);
        Assert.True(status.State == InferenceState.Ready, status.Reason);
        Assert.True(selection.Includes(profile.Id, Chat, model));
        Assert.False(selection.Includes(cloud.Id, Chat, model));
        availability.Filter = InferenceCatalogFilter.Host;
        Assert.Equal(location == InferenceLocation.Host, selection.Includes(profile.Id, Chat, model));
        availability.Filter = InferenceCatalogFilter.Automatic;
        output.WriteLine($"Offline filter verified {model} on {location} in {stopwatch.ElapsedMilliseconds} ms. Private cloud excluded.");
        using var response = await client.PostAsJsonAsync($"{root}/api/chat", new {
            model,
            messages = new[] { new { role = "user", content = "Reply with one word: ready." } },
            stream = false,
            think = false,
            options = new { num_predict = 64, temperature = 0 }
        });
        response.EnsureSuccessStatusCode();
        using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.True(result.RootElement.GetProperty("done").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(result.RootElement.GetProperty("message").GetProperty("content").GetString()));
        output.WriteLine($"Explicit local chat completed in {stopwatch.ElapsedMilliseconds} ms including metadata.");
    }

    private sealed class Profiles(params ProviderProfile[] profiles) : IProviderRuntimeProfileSource {
        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProviderProfile>>(profiles);

        public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default)
            => Task.FromResult(profiles.SingleOrDefault(profile => profile.Id == providerId));
    }
}
