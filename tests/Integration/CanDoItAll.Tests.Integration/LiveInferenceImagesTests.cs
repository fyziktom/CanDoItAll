using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using Inventory = CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.AgentFramework;

[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed class LiveInferenceImagesTests(ITestOutputHelper output) {
    private const string ImageVariable = "CANDOITALL_LIVE_IMAGE_MODEL";

    [LiveDecisionFact(ImageVariable)]
    public async Task One_connection_can_generate_and_edit_an_image_without_exposing_the_chat_model() {
        var image = Environment.GetEnvironmentVariable(ImageVariable)!;
        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Assert.False(string.IsNullOrWhiteSpace(key));
        await using var host = await CreateHostAsync(Password(), useInMemoryDatabase: false);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        const string chat = OpenAiModelIds.Gpt54Mini;
        var secret = await services.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Synthetic image test", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var registry = services.GetRequiredService<IProviderProfileRegistry>();
        var id = await registry.SaveProviderAsync(new() {
            Name = "Image and chat", Kind = ProviderKind.OpenAi, BaseUrl = "https://api.openai.com/v1",
            ApiKeyEnvironmentVariable = Inventory.ProviderMetadata.CreateSecretReference(secret.Value),
            DefaultModel = chat, SuggestedModels = [chat], IsPrivateProvider = true,
            ConfigurationJson = InferenceServices.Write("{}", new(InferenceServices.Version, [
                new(Op.CompleteChat, [chat], chat), new(Op.GenerateImage, [image], image), new(Op.EditImage, [image], image)
            ]))
        });
        var profile = Assert.Single(await registry.ListProvidersAsync(), item => item.Id == id);
        Assert.True(profile.IsPrivateProvider);
        Assert.True(InferenceServices.Allows(profile, Op.CompleteChat, chat));
        Assert.False(InferenceServices.Allows(profile, Op.GenerateImage, chat));
        var client = host.Client;
        client.Timeout = TimeSpan.FromMinutes(4);
        var tokens = host.App.Services.GetRequiredService<IApiTokenService>();
        void Authorize(string permission) => SetToken(client, tokens.IssueToken(new() {
            Subject = "synthetic-image-test", Scopes = [permission]
        }).Token);
        var url = $"/api/inference/{id:D}/images";
        Authorize(ApiAccessScopeNames.ExecuteAgents);
        var optionsPath = "/api/inference/options?operation=GenerateImage&privateOnly=true";
        using var denied = await client.GetAsync(optionsPath);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(ApiAccessScopeNames.InvokeProviders);
        var options = await client.GetFromJsonAsync<JsonElement[]>(optionsPath);
        var option = Assert.Single(options!, item => item.GetProperty("providerId").GetGuid() == id);
        Assert.Equal(image, option.GetProperty("model").GetString());
        Assert.False(option.TryGetProperty("configurationJson", out _));
        Assert.False(option.TryGetProperty("baseUrl", out _));
        using var wrong = await client.PostAsJsonAsync($"{url}/generations", new { model = chat, prompt = "Invalid model" });
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        using var generated = await client.PostAsJsonAsync($"{url}/generations", new {
            model = image, prompt = "A single red ceramic cup on a plain white background. No text.", quality = "low", size = "1024x1024"
        });
        var bytes = await ReadPngAsync(generated, "generate");
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(image), "model");
        form.Add(new StringContent("Change only the color of the cup to blue."), "prompt");
        form.Add(new StringContent("low"), "quality");
        var part = new ByteArrayContent(bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(part, "image[]", "cup.png");
        using var edited = await client.PostAsync($"{url}/edits", form);
        var changed = await ReadPngAsync(edited, "edit");
        Assert.False(bytes.SequenceEqual(changed));

        async Task<byte[]> ReadPngAsync(HttpResponseMessage response, string operation) {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var data = Convert.FromBase64String(body.GetProperty("data")[0].GetProperty("b64_json").GetString()!);
            Assert.True(data.Length > 1000 && data.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
            output.WriteLine($"{operation} · {image} · {data.Length} PNG bytes");
            if (Environment.GetEnvironmentVariable("CANDOITALL_LIVE_IMAGE_PROOF") is { Length: > 0 } directory) {
                await File.WriteAllBytesAsync(Path.Combine(directory, $"{operation}.png"), data);
            }
            return data;
        }
    }
}
