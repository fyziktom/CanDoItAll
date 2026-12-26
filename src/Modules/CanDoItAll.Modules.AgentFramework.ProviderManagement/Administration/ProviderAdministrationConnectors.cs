using System.Net.Http.Headers;
using System.Globalization;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

using AgentFrameworkProviderKind = CanDoItAll.AgentFramework.Models.ProviderKind;

public sealed record ProviderModelPricingDiscoveryResult(
    IReadOnlyList<ProviderDiscoveredModelPrice> Models,
    string Message) {
    public IReadOnlyList<string> AllModels { get; init; } = [];
    public IReadOnlyList<string> DecisionModels { get; init; } = [];
}

public static class ProviderConnectorFieldKeys
{
    public const string BaseUrl = "baseUrl";
    public const string DefaultModel = "defaultModel";
    public const string TimeoutSeconds = "timeoutSeconds";
    public const string ComfyUiWorkflowTemplateJson = "workflowTemplateJson";
    public const string ComfyUiWorkflowTemplatePath = "workflowTemplatePath";
    public const string ComfyUiPositivePromptNodeId = "positivePromptNodeId";
    public const string ComfyUiNegativePromptNodeId = "negativePromptNodeId";
    public const string ComfyUiOutputNodeId = "outputNodeId";
    public const string ComfyUiPollIntervalMilliseconds = "pollIntervalMilliseconds";
}

internal interface IProviderAdministrationConnector : IConnectorPlugin
{
    ProviderKind? LegacyProviderKind { get; }

    SharedProviderProfilePublicationMetadata? DefaultPublicationMetadata => null;
}

internal interface IProviderModelPricingSource
{
    Task<Result<ProviderModelPricingDiscoveryResult>> DiscoverModelPricingAsync(
        ProviderProfile profile,
        string? secretValue,
        CancellationToken cancellationToken = default);
}

internal sealed class ProviderAdministrationConnectorCatalog(IEnumerable<IProviderAdministrationConnector> connectors) :
    IConnectorManifestSource,
    IProviderManifestCatalog
{
    private readonly IReadOnlyDictionary<string, IProviderAdministrationConnector> connectorsByKey =
        connectors.ToDictionary(connector => connector.Manifest.PluginKey, StringComparer.OrdinalIgnoreCase);

    private readonly IReadOnlyDictionary<ProviderKind, IProviderAdministrationConnector> connectorsByLegacyKind = connectors
        .Where(connector => connector.LegacyProviderKind.HasValue)
        .GroupBy(connector => connector.LegacyProviderKind!.Value)
        .ToDictionary(group => group.Key, group => group.Last());

    public IProviderAdministrationConnector? Resolve(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (!string.IsNullOrWhiteSpace(profile.ConnectorPluginKey))
        {
            return Resolve(profile.ConnectorPluginKey);
        }

        return profile.ProviderKind.HasValue
            ? connectorsByLegacyKind.GetValueOrDefault(profile.ProviderKind.Value)
            : null;
    }

    public IProviderAdministrationConnector? Resolve(string? connectorPluginKey, ProviderKind? legacyProviderKind = null)
    {
        if (!string.IsNullOrWhiteSpace(connectorPluginKey) &&
            connectorsByKey.TryGetValue(connectorPluginKey.Trim(), out var pluginByKey))
        {
            return pluginByKey;
        }

        return string.IsNullOrWhiteSpace(connectorPluginKey) && legacyProviderKind.HasValue
            ? connectorsByLegacyKind.GetValueOrDefault(legacyProviderKind.Value)
            : null;
    }

    public bool TryResolve(string? connectorPluginKey, out IProviderAdministrationConnector connector)
        => TryResolve(connectorPluginKey, legacyProviderKind: null, out connector);

    public bool TryResolve(string? connectorPluginKey, ProviderKind? legacyProviderKind, out IProviderAdministrationConnector connector)
    {
        connector = null!;

        var resolved = Resolve(connectorPluginKey, legacyProviderKind);
        if (resolved is not null)
        {
            connector = resolved;
            return true;
        }

        return false;
    }

    public string? ResolveLegacyPluginKey(ProviderKind providerKind)
    {
        return connectorsByLegacyKind.TryGetValue(providerKind, out var connector)
            ? connector.Manifest.PluginKey
            : null;
    }

    public IReadOnlyCollection<ProviderKind> RegisteredLegacyKinds => connectorsByLegacyKind.Keys.ToArray();

    public IReadOnlyList<ConnectorPluginManifest> ListManifests()
    {
        return connectorsByKey.Values
            .Select(connector => connector.Manifest)
            .OrderBy(manifest => manifest.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public ConnectorPluginManifest? ResolveManifest(
        string? connectorPluginKey,
        ProviderKind? legacyProviderKind = null)
        => Resolve(connectorPluginKey, legacyProviderKind)?.Manifest;
}

internal sealed class OpenAiProviderAdministrationConnector(IHttpClientFactory httpClientFactory) : IProviderAdministrationConnector, IProviderModelPricingSource
{
    public const string PluginKey = ProviderConnectorKeys.OpenAi;
    public const string DefaultModel = ProviderConnectorDefaults.OpenAiModel;
    private static readonly string[] ModelIdPropertyNames = ["id", "model"];
    private static readonly string[] InputPricePropertyNames = ["inputPerMillionTokensUsd", "input_per_million_tokens_usd"];
    private static readonly string[] CachedInputPricePropertyNames = ["cachedInputPerMillionTokensUsd", "cached_input_per_million_tokens_usd"];
    private static readonly string[] OutputPricePropertyNames = ["outputPerMillionTokensUsd", "output_per_million_tokens_usd"];

    private static readonly ConnectorPluginManifest PluginManifest = new(
        PluginKey,
        "OpenAI provider",
        "1.0.0",
        ConnectorManifestCapability.ProviderExecution | ConnectorManifestCapability.AgentExposure,
        new ConnectorConfigurationSchema(
            "1.0",
            [
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.BaseUrl, "Base URL", ConnectorConfigFieldType.Url, true, "OpenAI-compatible API root."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.DefaultModel, "Default model", ConnectorConfigFieldType.Text, true, "Model name used when the request does not override it."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.TimeoutSeconds, "Timeout", ConnectorConfigFieldType.Number, true, "HTTP timeout in seconds.")
            ]),
        [
            new ConnectorSecretRequirement("apiKey", "API key", true, "Bearer token for the provider API.")
        ],
        new ConnectorHealthCheckDescriptor("GET /models", "Verifies that the provider accepts the configured API key and responds to model discovery."),
        new ConnectorAgentExposure("workspace.prompt.send", true, true, "Allows agent-triggered prompt execution through the provider profile."),
        null);

    public ConnectorPluginManifest Manifest => PluginManifest;

    public ProviderKind? LegacyProviderKind => ProviderKind.OpenAi;

    public SharedProviderProfilePublicationMetadata DefaultPublicationMetadata { get; } = new(
        AgentFrameworkProviderKind.OpenAi,
        ProviderTransportKind.Responses,
        ProviderProfilePurpose.Chat,
        []);

    public async Task<Result<ProviderModelPricingDiscoveryResult>> DiscoverModelPricingAsync(
        ProviderProfile profile,
        string? secretValue,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(secretValue))
        {
            return Result<ProviderModelPricingDiscoveryResult>.Failure(
                Error.Validation("OpenAI profiles require an API key secret before model pricing can be loaded from the provider API."));
        }

        using var client = CreateClient(profile, secretValue);
        using var response = await client.GetAsync(GetModelsUrl(profile.BaseUrl), cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return Result<ProviderModelPricingDiscoveryResult>.Failure(
                Error.Failure($"OpenAI model pricing discovery failed with HTTP {(int)response.StatusCode}."));
        }

        var managedChat = ManagedSeedProviderFallbacks.IsManagedOpenAiChatCatalog(profile.Name, profile.BaseUrl) &&
            ProviderMetadata.ResolvePurpose(profile, ProviderProfilePurpose.Chat) == ProviderProfilePurpose.Chat;
        return Result<ProviderModelPricingDiscoveryResult>.Success(ReadOpenAiModelPricing(payload, managedChat));
    }

    private HttpClient CreateClient(ProviderProfile profile, string secretValue)
    {
        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(Math.Max(5, profile.TimeoutSeconds));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secretValue);
        return client;
    }

    private static string GetModelsUrl(string baseUrl)
        => NormalizeRoot(baseUrl).TrimEnd('/') + "/models";

    private static string NormalizeRoot(string baseUrl)
    {
        var normalized = baseUrl.Trim().TrimEnd('/');
        return normalized.EndsWith("/models", StringComparison.OrdinalIgnoreCase)
            ? normalized[..^"/models".Length]
            : normalized;
    }

    private static ProviderModelPricingDiscoveryResult ReadOpenAiModelPricing(string payload, bool managedChat)
    {
        using var document = JsonDocument.Parse(payload);
        var inventory = EnumerateOpenAiModelElements(document.RootElement)
            .Select(ReadOpenAiModelPricing)
            .Where(model => DecisionModelPolicy.ValidModel(model.Model)).ToArray();
        var discoveredModels = inventory.Where(model => !managedChat || IsChatCatalogModel(model.Model))
            .OrderBy(model => model.Model, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var explicitPriceCount = discoveredModels.Count(model => model.HasExplicitPrices);
        var message = explicitPriceCount > 0
            ? $"Loaded exact pricing for {explicitPriceCount} model(s) from provider API."
            : $"Loaded {discoveredModels.Count} model name(s); provider API did not return exact price metadata.";

        return new ProviderModelPricingDiscoveryResult(discoveredModels, message) {
            AllModels = inventory.Select(item => item.Model).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
        };
    }

    private static bool IsChatCatalogModel(string name) =>
        !OpenAiModelSuggestions.IsRetiredChatModel(name) &&
        (name.StartsWith("chat-", StringComparison.OrdinalIgnoreCase) ||
         name.StartsWith("ft:", StringComparison.OrdinalIgnoreCase) ||
         name.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase) && name.Length > 4 && char.IsAsciiDigit(name[4]));

    private static IEnumerable<JsonElement> EnumerateOpenAiModelElements(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("data", out var dataElement) &&
            dataElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dataElement.EnumerateArray())
            {
                yield return item;
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                yield return item;
            }
        }
    }

    private static ProviderDiscoveredModelPrice ReadOpenAiModelPricing(JsonElement element)
    {
        var model = ResolveModelName(element);
        if (string.IsNullOrWhiteSpace(model))
        {
            return new ProviderDiscoveredModelPrice(string.Empty, null, null, null);
        }

        return TryReadExplicitPrice(element, model, out var discoveredPrice)
            ? discoveredPrice
            : new ProviderDiscoveredModelPrice(model, null, null, null);
    }

    private static string ResolveModelName(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString()?.Trim() ?? string.Empty;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        foreach (var propertyName in ModelIdPropertyNames)
        {
            if (element.TryGetProperty(propertyName, out var property) &&
                property.ValueKind == JsonValueKind.String)
            {
                return property.GetString()?.Trim() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static bool TryReadExplicitPrice(
        JsonElement element,
        string model,
        out ProviderDiscoveredModelPrice discoveredPrice)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty("pricing", out var pricingElement) &&
            TryReadExplicitPriceCore(pricingElement, model, out discoveredPrice))
        {
            return true;
        }

        return TryReadExplicitPriceCore(element, model, out discoveredPrice);
    }

    private static bool TryReadExplicitPriceCore(
        JsonElement element,
        string model,
        out ProviderDiscoveredModelPrice discoveredPrice)
    {
        discoveredPrice = default!;
        if (element.ValueKind != JsonValueKind.Object ||
            !TryReadNonNegativeDecimal(element, InputPricePropertyNames, out var inputPrice) ||
            !TryReadNonNegativeDecimal(element, CachedInputPricePropertyNames, out var cachedInputPrice) ||
            !TryReadNonNegativeDecimal(element, OutputPricePropertyNames, out var outputPrice))
        {
            return false;
        }

        discoveredPrice = new ProviderDiscoveredModelPrice(
            model,
            inputPrice,
            cachedInputPrice,
            outputPrice);
        return true;
    }

    private static bool TryReadNonNegativeDecimal(
        JsonElement element,
        IReadOnlyList<string> propertyNames,
        out decimal value)
    {
        value = 0m;
        foreach (var propertyName in propertyNames)
        {
            if (!element.TryGetProperty(propertyName, out var property))
            {
                continue;
            }

            if (property.ValueKind == JsonValueKind.Number &&
                property.TryGetDecimal(out var numericValue) &&
                numericValue >= 0m)
            {
                value = numericValue;
                return true;
            }

            if (property.ValueKind == JsonValueKind.String &&
                decimal.TryParse(
                    property.GetString(),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out var stringValue) &&
                stringValue >= 0m)
            {
                value = stringValue;
                return true;
            }
        }

        return false;
    }
}

internal sealed class ScenarioHarnessProviderAdministrationConnector : IProviderAdministrationConnector
{
    public const string PluginKey = ProviderConnectorKeys.ScenarioHarness;
    public const string BaseUrl = ProviderConnectorDefaults.ScenarioHarnessBaseUrl;
    public const string DefaultModel = ProviderConnectorDefaults.ScenarioHarnessModel;

    private static readonly ConnectorPluginManifest PluginManifest = new(
        PluginKey,
        "Scenario harness provider",
        "1.0.0",
        ConnectorManifestCapability.ProviderExecution | ConnectorManifestCapability.AgentExposure,
        new ConnectorConfigurationSchema(
            "1.0",
            [
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.BaseUrl, "Base URL", ConnectorConfigFieldType.Url, true, "Deterministic scenario harness endpoint."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.DefaultModel, "Default model", ConnectorConfigFieldType.Text, true, "Scenario harness model alias."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.TimeoutSeconds, "Timeout", ConnectorConfigFieldType.Number, true, "Execution timeout in seconds.")
            ]),
        [],
        new ConnectorHealthCheckDescriptor("scenario-harness", "Confirms that the deterministic scenario harness route is configured."),
        new ConnectorAgentExposure("workspace.prompt.send", true, true, "Allows deterministic scenario execution without an external secret."),
        null);

    public ConnectorPluginManifest Manifest => PluginManifest;

    public ProviderKind? LegacyProviderKind => null;

    public SharedProviderProfilePublicationMetadata DefaultPublicationMetadata { get; } = new(
        AgentFrameworkProviderKind.OpenAi,
        ProviderTransportKind.Responses,
        ProviderProfilePurpose.Chat,
        []);
}

internal sealed class ProcessMockProviderAdministrationConnector : IProviderAdministrationConnector
{
    public const string PluginKey = ProviderConnectorKeys.ProcessMock;
    public const string BaseUrl = ProviderConnectorDefaults.ProcessMockBaseUrl;
    public const string DefaultModel = ProviderConnectorDefaults.ProcessMockModel;

    private static readonly ConnectorPluginManifest PluginManifest = new(
        PluginKey,
        "Process mock provider",
        "1.0.0",
        ConnectorManifestCapability.ProviderExecution | ConnectorManifestCapability.AgentExposure,
        new ConnectorConfigurationSchema(
            "1.0",
            [
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.BaseUrl, "Base URL", ConnectorConfigFieldType.Url, true, "Deterministic process mock endpoint."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.DefaultModel, "Default model", ConnectorConfigFieldType.Text, true, "Process mock model alias."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.TimeoutSeconds, "Timeout", ConnectorConfigFieldType.Number, true, "Execution timeout in seconds.")
            ]),
        [],
        new ConnectorHealthCheckDescriptor("process-mock", "Confirms that deterministic process mock routing is configured."),
        new ConnectorAgentExposure("workspace.prompt.send", true, true, "Allows deterministic process-flow execution without an external secret."),
        null);

    public ConnectorPluginManifest Manifest => PluginManifest;

    public ProviderKind? LegacyProviderKind => null;

    public SharedProviderProfilePublicationMetadata DefaultPublicationMetadata { get; } = new(
        AgentFrameworkProviderKind.OpenAi,
        ProviderTransportKind.Responses,
        ProviderProfilePurpose.Chat,
        []);
}

internal sealed class VoiceHttpProviderAdministrationConnector : IProviderAdministrationConnector {
    public ProviderKind? LegacyProviderKind => null;

    public ConnectorPluginManifest Manifest { get; } = new(
        ProviderConnectorKeys.VoiceHttp,
        "Voice HTTP",
        "1.0.0",
        ConnectorManifestCapability.ProviderExecution,
        new ConnectorConfigurationSchema("1.0", [
            new(ProviderConnectorFieldKeys.BaseUrl, "API root", ConnectorConfigFieldType.Url, true, "Full private endpoint, including the API prefix."),
            new(VoiceHttpConfiguration.PropertyName, "Voice settings", ConnectorConfigFieldType.Json, true, "Configure authentication, transcription, speech and voices in Providers.")
        ]),
        [new("apiKey", "Bearer token", false, "Required only for Bearer authentication.")],
        new("Voice", "Test transcription and speech independently in Agents → Voice defaults."),
        new("voice", false, false, "Available for voice operations only."),
        null);
}

internal sealed class ComfyUiProviderAdministrationConnector : IProviderAdministrationConnector
{
    public const string PluginKey = ProviderConnectorKeys.ComfyUi;
    public const string DefaultModel = ProviderConnectorDefaults.ComfyUiModel;

    private static readonly ConnectorPluginManifest PluginManifest = new(
        PluginKey,
        "ComfyUI local image provider",
        "1.0.0",
        ConnectorManifestCapability.ProviderExecution | ConnectorManifestCapability.AgentExposure,
        new ConnectorConfigurationSchema(
            "1.0",
            [
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.BaseUrl, "Base URL", ConnectorConfigFieldType.Url, true, "ComfyUI API root, usually http://127.0.0.1:8188."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.DefaultModel, "Workflow alias", ConnectorConfigFieldType.Text, true, "Human-readable workflow/model alias stored on the provider profile."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.TimeoutSeconds, "Timeout", ConnectorConfigFieldType.Number, true, "Maximum image-generation wait time in seconds."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.ComfyUiWorkflowTemplateJson, "Workflow template JSON", ConnectorConfigFieldType.Json, false, "ComfyUI API workflow JSON. Leave empty when using a workflow template path."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.ComfyUiWorkflowTemplatePath, "Workflow template path", ConnectorConfigFieldType.Text, false, "Local path to a ComfyUI API workflow JSON file. Used when inline workflow JSON is empty."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.ComfyUiPositivePromptNodeId, "Positive prompt node", ConnectorConfigFieldType.Text, true, "ComfyUI workflow node id whose inputs.text receives the image prompt."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.ComfyUiNegativePromptNodeId, "Negative prompt node", ConnectorConfigFieldType.Text, false, "Optional ComfyUI workflow node id whose inputs.text receives the configured negative prompt."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.ComfyUiOutputNodeId, "Output node", ConnectorConfigFieldType.Text, false, "Optional node id to restrict image outputs read from history."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.ComfyUiPollIntervalMilliseconds, "Poll interval", ConnectorConfigFieldType.Number, true, "History polling interval in milliseconds.")
            ]),
        [],
        new ConnectorHealthCheckDescriptor("GET /system_stats", "Verifies that the local ComfyUI endpoint is reachable."),
        new ConnectorAgentExposure("image_generation", true, true, "Allows image generation through a configured ComfyUI workflow provider profile."),
        null);

    public ConnectorPluginManifest Manifest => PluginManifest;

    public ProviderKind? LegacyProviderKind => null;

    public SharedProviderProfilePublicationMetadata DefaultPublicationMetadata { get; } = new(
        AgentFrameworkProviderKind.ComfyUi,
        ProviderTransportKind.ChatCompletions,
        ProviderProfilePurpose.ImageGeneration,
        []);
}

internal sealed class OllamaProviderAdministrationConnector(IHttpClientFactory httpClientFactory) : IProviderAdministrationConnector, IProviderModelPricingSource
{
    public const string PluginKey = ProviderConnectorKeys.Ollama;

    private static readonly ConnectorPluginManifest PluginManifest = new(
        PluginKey,
        "Ollama local provider",
        "1.0.0",
        ConnectorManifestCapability.ProviderExecution | ConnectorManifestCapability.AgentExposure,
        new ConnectorConfigurationSchema(
            "1.0",
            [
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.BaseUrl, "Base URL", ConnectorConfigFieldType.Url, true, "Ollama API root."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.DefaultModel, "Default model", ConnectorConfigFieldType.Text, true, "Model used for prompt execution."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.TimeoutSeconds, "Timeout", ConnectorConfigFieldType.Number, true, "HTTP timeout in seconds.")
            ]),
        [],
        new ConnectorHealthCheckDescriptor("GET /api/tags", "Verifies that the Ollama endpoint is reachable and returns model metadata."),
        new ConnectorAgentExposure("workspace.prompt.send", true, true, "Allows agent-triggered prompt execution through the provider profile."),
        null);

    public ConnectorPluginManifest Manifest => PluginManifest;

    public ProviderKind? LegacyProviderKind => ProviderKind.OllamaLocal;

    public SharedProviderProfilePublicationMetadata DefaultPublicationMetadata { get; } = new(
        AgentFrameworkProviderKind.Ollama,
        ProviderTransportKind.ChatCompletions,
        ProviderProfilePurpose.Chat,
        []);

    public async Task<Result<ProviderModelPricingDiscoveryResult>> DiscoverModelPricingAsync(
        ProviderProfile profile,
        string? secretValue,
        CancellationToken cancellationToken = default)
    {
        using var client = CreateClient(profile);
        using var response = await client.GetAsync($"{profile.BaseUrl.TrimEnd('/')}/api/tags", cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return Result<ProviderModelPricingDiscoveryResult>.Failure(
                Error.Failure($"Ollama model discovery failed with HTTP {(int)response.StatusCode}."));
        }

        using var document = JsonDocument.Parse(payload);
        var chat = ProviderMetadata.ResolvePurpose(profile, ProviderProfilePurpose.Chat) == ProviderProfilePurpose.Chat;
        var entries = EnumerateOllamaModelElements(document.RootElement)
            .Where(item => !chat || !IsEmbeddingOnly(item)).ToArray();
        var models = entries.Select(ResolveOllamaModelName)
            .Where(DecisionModelPolicy.ValidModel)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(model => new ProviderDiscoveredModelPrice(model, null, null, null))
            .ToList();
        return Result<ProviderModelPricingDiscoveryResult>.Success(new ProviderModelPricingDiscoveryResult(
            models,
            $"Loaded {models.Count} Ollama model name(s); Ollama does not expose token pricing, so prices remain editable settings.") {
            DecisionModels = entries.Where(item => item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("capabilities", out var capabilities) && capabilities.ValueKind == JsonValueKind.Array &&
                    capabilities.EnumerateArray().Any(entry => entry.ValueKind == JsonValueKind.String && entry.GetString() == "decision"))
                .Select(ResolveOllamaModelName).Where(DecisionModelPolicy.ValidModel).Distinct(StringComparer.Ordinal).ToArray()
        });
    }

    private HttpClient CreateClient(ProviderProfile profile)
    {
        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(Math.Max(5, profile.TimeoutSeconds));
        return client;
    }

    private static bool IsEmbeddingOnly(JsonElement item) =>
        item.ValueKind == JsonValueKind.Object &&
        item.TryGetProperty("capabilities", out var capabilities) && capabilities.ValueKind == JsonValueKind.Array &&
        capabilities.GetArrayLength() > 0 &&
        capabilities.EnumerateArray().All(capability => capability.ValueKind == JsonValueKind.String && capability.GetString() == "embedding");

    private static IEnumerable<JsonElement> EnumerateOllamaModelElements(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("models", out var modelsElement) &&
            modelsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in modelsElement.EnumerateArray())
            {
                yield return item;
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                yield return item;
            }
        }
    }

    private static string ResolveOllamaModelName(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString()?.Trim() ?? string.Empty;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        if (element.TryGetProperty("name", out var nameElement) &&
            nameElement.ValueKind == JsonValueKind.String)
        {
            return nameElement.GetString()?.Trim() ?? string.Empty;
        }

        if (element.TryGetProperty("model", out var modelElement) &&
            modelElement.ValueKind == JsonValueKind.String)
        {
            return modelElement.GetString()?.Trim() ?? string.Empty;
        }

        return string.Empty;
    }
}

internal sealed class OllamaRemoteProviderAdministrationConnector(IHttpClientFactory httpClientFactory) : IProviderAdministrationConnector, IProviderModelPricingSource
{
    public const string PluginKey = ProviderConnectorKeys.OllamaRemote;

    private static readonly ConnectorPluginManifest PluginManifest = new(
        PluginKey,
        "Ollama remote provider",
        "1.0.0",
        ConnectorManifestCapability.ProviderExecution | ConnectorManifestCapability.AgentExposure,
        new ConnectorConfigurationSchema(
            "1.0",
            [
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.BaseUrl, "Base URL", ConnectorConfigFieldType.Url, true, "Remote Ollama API root."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.DefaultModel, "Default model", ConnectorConfigFieldType.Text, true, "Model used for prompt execution."),
                new ConnectorConfigFieldDescriptor(ProviderConnectorFieldKeys.TimeoutSeconds, "Timeout", ConnectorConfigFieldType.Number, true, "HTTP timeout in seconds.")
            ]),
        [],
        new ConnectorHealthCheckDescriptor("GET /api/tags", "Verifies that the remote Ollama endpoint is reachable."),
        new ConnectorAgentExposure("workspace.prompt.send", true, true, "Allows agent-triggered prompt execution through the provider profile."),
        null);

    private readonly OllamaProviderAdministrationConnector _inner = new(httpClientFactory);

    public ConnectorPluginManifest Manifest => PluginManifest;

    public ProviderKind? LegacyProviderKind => ProviderKind.OllamaRemote;

    public SharedProviderProfilePublicationMetadata DefaultPublicationMetadata { get; } = new(
        AgentFrameworkProviderKind.Ollama,
        ProviderTransportKind.ChatCompletions,
        ProviderProfilePurpose.Chat,
        []);

    public Task<Result<ProviderModelPricingDiscoveryResult>> DiscoverModelPricingAsync(
        ProviderProfile profile,
        string? secretValue,
        CancellationToken cancellationToken = default)
        => _inner.DiscoverModelPricingAsync(profile, secretValue, cancellationToken);
}
