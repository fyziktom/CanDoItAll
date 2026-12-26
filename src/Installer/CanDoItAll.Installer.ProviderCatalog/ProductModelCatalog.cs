using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Installer.Contracts;

public static class ProductModelCatalog {
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) {
        Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    public static async Task<IReadOnlyList<string>> DiscoverAsync(ProductProviderKind kind, Uri endpoint,
        string? apiKey, CancellationToken token = default) {
        var models = await QueryAsync(kind, endpoint, apiKey, null, token);
        return kind == ProductProviderKind.OpenAi
            ? models.Where(id => OpenAiModelIds.SupportsChatTransport(id, ProviderTransportKind.Responses) &&
                !OpenAiModelSuggestions.IsRetiredChatModel(id)).ToArray()
            : models;
    }

    public static async Task<IReadOnlyList<string>> RequireAvailableAsync(ProductProvider provider, string? apiKey, CancellationToken token) {
        if (string.IsNullOrWhiteSpace(provider.Model) || provider.Kind == ProductProviderKind.OpenAi &&
            !OpenAiModelIds.SupportsChatTransport(provider.Model, ProviderTransportKind.Responses)) {
            throw new InvalidOperationException("Select a supported chat model.");
        }
        var models = await QueryAsync(provider.Kind, provider.Endpoint, apiKey, provider.Model, token);
        if (!models.Contains(provider.Model, StringComparer.Ordinal)) {
            throw new InvalidOperationException("The selected model is unavailable for chat on this provider. Reload its model catalog.");
        }
        return models;
    }

    private static async Task<IReadOnlyList<string>> QueryAsync(ProductProviderKind kind, Uri endpoint,
        string? apiKey, string? selectedModel, CancellationToken token) {
        if (!Enum.IsDefined(kind) || !endpoint.IsAbsoluteUri || endpoint.UserInfo.Length != 0 ||
            endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 ||
            !(endpoint.Scheme == Uri.UriSchemeHttps || endpoint.IsLoopback && endpoint.Scheme == Uri.UriSchemeHttp)) {
            throw new ArgumentException("Use an HTTPS provider endpoint or a local loopback HTTP endpoint.");
        }
        bool openAi = kind == ProductProviderKind.OpenAi;
        string baseUrl = endpoint.AbsoluteUri.TrimEnd('/');
        if (openAi && !baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) {
            baseUrl += "/v1";
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + (openAi ? "/models" : "/api/tags"));
        if (openAi) {
            if (string.IsNullOrWhiteSpace(apiKey)) {
                throw new ArgumentException("The OpenAI connector requires an API key.");
            }
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }
        using var catalog = await ReadAsync(request, deadline.Token);
        var list = catalog.RootElement.GetProperty(openAi ? "data" : "models");
        var models = list.EnumerateArray().Select(item => item.GetProperty(openAi ? "id" : "name").GetString())
            .OfType<string>().Where(id => id.Length is > 0 and <= 512 && !id.Any(char.IsControl) &&
                (openAi || selectedModel is null || id == selectedModel))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        if (openAi) {
            return models.ToArray();
        }

        var available = new List<string>();
        foreach (string model in models) {
            using var show = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/show") {
                Content = JsonContent.Create(new { model, verbose = false })
            };
            using var information = await ReadAsync(show, deadline.Token);
            if (information.RootElement.TryGetProperty("capabilities", out var capabilities) &&
                capabilities.ValueKind == JsonValueKind.Array && capabilities.EnumerateArray().Any(item => item.ValueEquals("completion"))) {
                available.Add(model);
            }
        }
        return available;
    }

    private static async Task<JsonDocument> ReadAsync(HttpRequestMessage request, CancellationToken token) {
        using var response = await Client.SendAsync(request, token);
        if (!response.IsSuccessStatusCode) {
            throw new InvalidOperationException($"The provider model catalog returned HTTP {(int)response.StatusCode}.");
        }
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
    }
}
