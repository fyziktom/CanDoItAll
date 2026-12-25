using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Extensions.DependencyInjection;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.AgentFramework;

[Trait("Category", "HostPlatform")]
public sealed class OfflineInferenceApiTests {
    [Fact]
    public async Task Offline_mode_filters_the_catalog_and_rejects_explicit_IDs_even_for_trusted_internet_models() {
        await using var host = await CreateHostAsync(Password(), configureServices: services =>
            services.AddSingleton(_ => new InferenceNetwork(offline: true)), useInMemoryDatabase: false);
        await using var scope = host.App.Services.CreateAsyncScope();
        var registry = scope.ServiceProvider.GetRequiredService<IProviderProfileRegistry>();
        const string model = "test:cloud";
        var id = await registry.SaveProviderAsync(new() {
            Name = "Private network gateway", Kind = ProviderKind.Ollama, BaseUrl = "http://127.0.0.1:1",
            Transport = ProviderTransportKind.ChatCompletions, DefaultModel = model, SuggestedModels = [model], IsPrivateProvider = true,
            ConfigurationJson = InferenceServices.Write("{}", new(InferenceServices.Version, [new(Op.CompleteChat, [model], model)]))
        });
        var client = host.Client;
        var token = host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "offline-inference", Scopes = [ApiAccessScopeNames.InvokeProviders]
        });
        SetToken(client, token.Token);
        var options = await client.GetFromJsonAsync<JsonElement[]>("/api/inference/options?operation=CompleteChat&withoutInternet=false");
        Assert.DoesNotContain(options!, item => item.GetProperty("providerId").GetGuid() == id);
        using var result = await client.PostAsJsonAsync($"/api/inference/{id:D}/chat/completions", new { model, prompt = "Check access" });
        Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
    }
}
