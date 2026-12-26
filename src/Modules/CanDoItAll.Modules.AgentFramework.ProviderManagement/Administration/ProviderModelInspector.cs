using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

using RuntimeProfile = CanDoItAll.AgentFramework.Models.ProviderProfile;
using RuntimeKind = CanDoItAll.AgentFramework.Models.ProviderKind;

internal sealed class ProviderModelInspector(IProviderProfileRegistry registry, IProviderRuntimeProfileSource runtime,
    IProviderDriverCredentialResolver credentials, IHttpClientFactory clients) : IProviderModelInspector {
    internal const string ClientName = "CanDoItAll.ModelInventory";
    private const int MaximumPages = 20;
    private const int MaximumModels = 10000;

    public async Task<ProviderInventory> InspectAsync(Guid providerId, Guid expectedConcurrencyToken,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(revalidate);
        await revalidate(token);
        var initial = await registry.GetProviderObservationAsync(providerId, token);
        var profile = await runtime.GetProviderAsync(providerId, token);
        if (initial.ExpectedConcurrencyToken != expectedConcurrencyToken || expectedConcurrencyToken == Guid.Empty ||
            profile is null || !SameRoute(initial.Profile, profile)) {
            throw Changed();
        }
        if (profile is { Kind: RuntimeKind.VoiceHttp, IsEnabled: true, IsSourceManaged: false, CredentialBinding: null }) {
            return await InspectSpeechAsync(profile, Check, token);
        }
        var openAi = ProviderLifecycleRules.IsPublicOpenAi(profile);
        if (!profile.IsEnabled || profile.IsSourceManaged || profile.CredentialBinding is not null ||
            !openAi && (profile.Kind != RuntimeKind.Ollama || profile.NetworkAccessPolicy == ProviderNetworkAccessPolicy.PublicOnly ||
                profile.ConnectorPluginKey is not ("" or ProviderConnectorKeys.Ollama or ProviderConnectorKeys.OllamaRemote))) {
            return new(ProviderInventoryStatus.Unsupported, [], DateTimeOffset.UtcNow);
        }
        var root = openAi ? "https://api.openai.com/v1/models" : profile.BaseUrl.TrimEnd('/') + "/api/tags";
        if (!Uri.TryCreate(root, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("http" or "https") || endpoint.UserInfo.Length + endpoint.Query.Length + endpoint.Fragment.Length > 0) {
            return new(ProviderInventoryStatus.Unsupported, [], DateTimeOffset.UtcNow);
        }
        async ValueTask Check(CancellationToken ct) {
            await revalidate(ct);
            var current = await registry.GetProviderObservationAsync(providerId, ct);
            var active = await runtime.GetProviderAsync(providerId, ct);
            if (current.Workspace != initial.Workspace || current.ExpectedConcurrencyToken != expectedConcurrencyToken ||
                active is null || active.RuntimeGeneration != profile.RuntimeGeneration || !SameRoute(active, profile)) {
                throw Changed();
            }
        }
        using var client = clients.CreateClient(ClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var rows = new Dictionary<string, ProviderInventoryModel>(StringComparer.Ordinal);
        ProviderInventory Result(ProviderInventoryStatus status) => new(status,
            status is ProviderInventoryStatus.Complete or ProviderInventoryStatus.Partial ? rows.Values.ToArray() : [], DateTimeOffset.UtcNow);

        async Task<ProviderInventory> ReadPages() {
            string? after = null;
            for (var page = 0; page < MaximumPages; page++) {
                await Check(timeout.Token);
                using var request = new HttpRequestMessage(HttpMethod.Get, after is null ? endpoint :
                    new Uri(endpoint, "?after=" + Uri.EscapeDataString(after)));
                if (openAi) {
                    var credential = credentials.Resolve(profile);
                    if (!credential.IsResolved) {
                        return Result(ProviderInventoryStatus.AccessDenied);
                    }
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
                }
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (!response.IsSuccessStatusCode) {
                    return Result(response.StatusCode switch {
                        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ProviderInventoryStatus.AccessDenied,
                        HttpStatusCode.TooManyRequests => ProviderInventoryStatus.Throttled,
                        _ => rows.Count > 0 ? ProviderInventoryStatus.Partial : ProviderInventoryStatus.Unavailable
                    });
                }
                await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, timeout.Token);
                using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
                after = ParsePage(body.RootElement, openAi, rows);
                if (after is null) {
                    return Result(ProviderInventoryStatus.Complete);
                }
            }
            return Result(ProviderInventoryStatus.Partial);
        }

        ProviderInventory result;
        try {
            result = await ReadPages();
        } catch (Exception error) when (error is JsonException or HttpRequestException or IOException ||
            error is OperationCanceledException && !token.IsCancellationRequested && timeout.IsCancellationRequested) {
            result = Result(rows.Count > 0 ? ProviderInventoryStatus.Partial : ProviderInventoryStatus.Unavailable);
        }
        await Check(token);
        return result;
    }

    private async Task<ProviderInventory> InspectSpeechAsync(RuntimeProfile profile,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken token) {
        if (!VoiceHttpProtocols.Get(VoiceHttpConfiguration.Read(profile).Protocol).Speech) {
            return new(ProviderInventoryStatus.Unsupported, [], DateTimeOffset.UtcNow);
        }
        using var client = VoiceHttpProviderDriver.CreateClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try {
            var models = await new VoiceHttpProviderDriver(client, credentials).ListSpeechModelsAsync(profile, revalidate, timeout.Token);
            // A speech catalog gives no evidence about missing transcription models.
            return new(ProviderInventoryStatus.Partial, models.Select(item => new ProviderInventoryModel(item.Id)).ToArray(),
                DateTimeOffset.UtcNow) { SpeechModels = models };
        } catch (Exception failure) when (failure is HttpRequestException or IOException or JsonException ||
            failure is OperationCanceledException && !token.IsCancellationRequested && timeout.IsCancellationRequested) {
            await revalidate(token);
            var status = (failure as HttpRequestException)?.StatusCode switch {
                HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed => ProviderInventoryStatus.Unsupported,
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ProviderInventoryStatus.AccessDenied,
                HttpStatusCode.TooManyRequests => ProviderInventoryStatus.Throttled,
                _ => ProviderInventoryStatus.Unavailable
            };
            return new(status, [], DateTimeOffset.UtcNow);
        }
    }

    private static bool SameRoute(RuntimeProfile a, RuntimeProfile b) => a.Id == b.Id && a.IsEnabled == b.IsEnabled &&
        a.Kind == b.Kind && a.BaseUrl == b.BaseUrl && a.Transport == b.Transport && a.Purpose == b.Purpose &&
        a.ConnectorPluginKey == b.ConnectorPluginKey && a.IsSourceManaged == b.IsSourceManaged;

    private static InvalidOperationException Changed() => new("Provider or workspace changed. Refresh before checking models.");

    internal static string? ParsePage(JsonElement root, bool openAi, Dictionary<string, ProviderInventoryModel> rows) {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(openAi ? "data" : "models", out var items) ||
            items.ValueKind != JsonValueKind.Array) {
            throw new JsonException();
        }
        string? last = null;
        foreach (var item in items.EnumerateArray()) {
            var id = StringField(item, openAi ? "id" : "name");
            DateOnly? shutdown = null;
            string? digest = null;
            var hasDate = false;
            if (openAi && item.TryGetProperty("shutdown_date", out var date)) {
                hasDate = true;
                if (date.ValueKind != JsonValueKind.Null) {
                    if (date.ValueKind != JsonValueKind.String ||
                        !DateOnly.TryParseExact(date.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) {
                        throw new JsonException();
                    }
                    shutdown = parsed;
                }
            }
            if (!openAi) {
                digest = StringField(item, "digest");
            }
            if (rows.Count >= MaximumModels || !rows.TryAdd(id, new(id, shutdown, digest, hasDate))) {
                throw new JsonException();
            }
            last = id;
        }
        if (!openAi) {
            return null;
        }
        if (!root.TryGetProperty("has_more", out var more) || more.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) {
            throw new JsonException();
        }
        if (!more.GetBoolean()) {
            return null;
        }
        return last != null && StringField(root, "last_id") == last ? last : throw new JsonException();
    }

    private static string StringField(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var field) &&
        field.ValueKind == JsonValueKind.String && field.GetString() is { Length: > 0 and <= 512 } value &&
        value == value.Trim() && !value.Any(char.IsControl) ? value : throw new JsonException();
}
