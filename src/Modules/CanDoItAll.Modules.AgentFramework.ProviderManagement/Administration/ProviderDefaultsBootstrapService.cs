using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

public sealed class ProviderDefaultsBootstrapService(DatasetActivationService activation) {
    private static readonly Guid RuntimeBootstrapOpenAiProviderId = Guid.Parse("C1C103DB-707E-3F52-8809-8D804FC171D1");
    private static readonly Guid RuntimeBootstrapOpenAiChatCompletionsProviderId = Guid.Parse("036B360A-E3F4-8350-97CA-F88DE60BA2BB");
    private static readonly Guid RuntimeBootstrapOpenAiImageProviderId = Guid.Parse("8958FA61-4BD6-1451-8123-4E4E4FEA2E26");
    private static readonly Guid RuntimeBootstrapComfyUiProviderId = Guid.Parse("509EAF62-4A4E-1C50-856F-8836328A519E");
    private static readonly Guid RuntimeBootstrapLocalOllamaProviderId = Guid.Parse("BD2BFFBB-23D5-D152-82F6-E1D37908B169");
    private const string RuntimeBootstrapOpenAiProviderName = ManagedSeedProviderFallbacks.OpenAiDefaultProviderName;
    private const string RuntimeBootstrapOpenAiChatCompletionsProviderName = ManagedSeedProviderFallbacks.OpenAiChatCompletionsProviderName;
    private const string RuntimeBootstrapOpenAiImageProviderName = "OpenAI image generation";
    private const string RuntimeBootstrapOpenAiBaseUrl = "https://api.openai.com/v1";
    private const string RuntimeBootstrapOpenAiApiKeyEnvironmentVariable = "OPENAI_API_KEY";
    private const string RuntimeBootstrapOpenAiModel = ManagedSeedProviderFallbacks.OpenAiDefaultModel;
    private const string RuntimeBootstrapOpenAiImageModel = OpenAiModelIds.DefaultImageModel;
    private const string RuntimeBootstrapLocalOllamaProviderName = "Local Ollama";
    private const string RuntimeBootstrapLocalOllamaBaseUrl = "http://127.0.0.1:11434";
    private const string RuntimeBootstrapLocalOllamaModel = "llama3.1";
    private const string RuntimeBootstrapProviderSchemaVersion = "1.0";
    private const int RuntimeBootstrapOpenAiTimeoutSeconds = 600;
    private const int RuntimeBootstrapLocalOllamaTimeoutSeconds = 45;

    public async Task<ProviderDefaultsBootstrapStage> PrepareAsync(
        ResolvedDatabaseProfile profile,
        Guid? openAiSecretId,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(profile);
        var options = new DbContextOptionsBuilder<ProvidersDbContext>();
        AppDbContextOptionsConfigurator.Configure(options, profile);
        var dbContext = new ProvidersDbContext(options.Options);
        IDbContextTransaction? transaction = null;
        try {
            if (dbContext.Database.IsNpgsql()) {
                var binding = await activation.ReadActiveBindingAsync(profile.Profile.Id, cancellationToken);
                transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await dbContext.Database.ExecuteSqlRawAsync("""
                    SELECT set_config('transaction_timeout', '15s', true),
                        set_config('statement_timeout', '5s', true), set_config('lock_timeout', '2s', true)
                    """, cancellationToken);
                await DatasetLifecycleStore.RequireActiveForMutationAsync(dbContext, binding, cancellationToken);
            } else if (!dbContext.Database.IsInMemory()) {
                throw new NotSupportedException("Provider bootstrap requires PostgreSQL or an explicit InMemory fixture.");
            }
            var (providerId, changed) = await PrepareProvidersAsync(dbContext, openAiSecretId, cancellationToken);
            return new ProviderDefaultsBootstrapStage(dbContext, transaction,
                CoordinatedDatabaseTransaction.ForProfile(profile),
                RuntimeBootstrapOpenAiProviderId, providerId, changed);
        } catch (Exception primary) {
            List<Exception> failures = [primary];
            if (transaction is not null) {
                try {
                    await transaction.DisposeAsync();
                } catch (Exception cleanup) {
                    failures.Add(cleanup);
                }
            }
            try {
                await dbContext.DisposeAsync();
            } catch (Exception cleanup) {
                failures.Add(cleanup);
            }
            if (failures.Count > 1) {
                throw new AggregateException("Provider bootstrap preparation failed and cleanup requires review.", failures);
            }
            throw;
        }
    }

    private async Task<(Guid ProviderId, bool Changed)> PrepareProvidersAsync(
        ProvidersDbContext dbContext, Guid? openAiSecretId, CancellationToken cancellationToken) {
        // An existing row can have local changes even when its ID and model match a previous template.
        var changed = false;
        var openAiProvider = await FindOpenAiProfileAsync(dbContext, RuntimeBootstrapOpenAiProviderId,
            RuntimeBootstrapOpenAiProviderName, cancellationToken);
        if (openAiProvider is null) {
            openAiProvider = new ProviderProfile {
                Id = RuntimeBootstrapOpenAiProviderId,
                Name = RuntimeBootstrapOpenAiProviderName,
                ProviderKind = ProviderKind.OpenAi,
                ConnectorPluginKey = ProviderConnectorKeys.OpenAi,
                ConfigSchemaVersion = RuntimeBootstrapProviderSchemaVersion,
                BaseUrl = RuntimeBootstrapOpenAiBaseUrl,
                ApiKeySecretId = openAiSecretId,
                DefaultModel = RuntimeBootstrapOpenAiModel,
                TimeoutSeconds = RuntimeBootstrapOpenAiTimeoutSeconds,
                IsEnabled = true,
                SupportsStreaming = true,
                SupportsToolCalling = true,
                SupportsStructuredOutput = true,
                SupportsVision = true,
                LastHealthStatus = "OpenAI active",
                LastHealthCheckAtUtc = null,
                ExtraSettingsJson = ProviderSeedOrigin.RecordCreation(
                    OpenAiStarterServices.Configure(BuildRuntimeBootstrapOpenAiProviderConfigurationJson(openAiSecretId),
                        RuntimeBootstrapOpenAiBaseUrl, RuntimeBootstrapOpenAiModel),
                    RuntimeBootstrapOpenAiProviderId, RuntimeBootstrapOpenAiModel)
            };
            dbContext.Set<ProviderProfile>().Add(openAiProvider);
            changed = true;
        }

        var openAiChatCompletionsProvider = await FindOpenAiProfileAsync(dbContext, RuntimeBootstrapOpenAiChatCompletionsProviderId,
            RuntimeBootstrapOpenAiChatCompletionsProviderName, cancellationToken);
        if (openAiChatCompletionsProvider is null) {
            openAiChatCompletionsProvider = new ProviderProfile {
                Id = RuntimeBootstrapOpenAiChatCompletionsProviderId,
                Name = RuntimeBootstrapOpenAiChatCompletionsProviderName,
                ProviderKind = ProviderKind.OpenAi,
                ConnectorPluginKey = ProviderConnectorKeys.OpenAi,
                ConfigSchemaVersion = RuntimeBootstrapProviderSchemaVersion,
                BaseUrl = RuntimeBootstrapOpenAiBaseUrl,
                ApiKeySecretId = openAiSecretId,
                DefaultModel = RuntimeBootstrapOpenAiModel,
                TimeoutSeconds = RuntimeBootstrapOpenAiTimeoutSeconds,
                IsEnabled = true,
                SupportsStreaming = true,
                SupportsToolCalling = true,
                SupportsStructuredOutput = true,
                SupportsVision = false,
                LastHealthStatus = "OpenAI active",
                LastHealthCheckAtUtc = null,
                ExtraSettingsJson = ProviderSeedOrigin.RecordCreation(
                    BuildRuntimeBootstrapOpenAiChatCompletionsProviderConfigurationJson(openAiSecretId),
                    RuntimeBootstrapOpenAiChatCompletionsProviderId, RuntimeBootstrapOpenAiModel)
            };
            dbContext.Set<ProviderProfile>().Add(openAiChatCompletionsProvider);
            changed = true;
        }
        changed |= await EnsureManagedCatalogProviderSeedsAsync(
            dbContext,
            openAiSecretId,
            cancellationToken);

        return (openAiProvider.Id, changed);
    }

    private static async Task<ProviderProfile?> FindOpenAiProfileAsync(
        ProvidersDbContext dbContext, Guid id, string name, CancellationToken cancellationToken) {
        var matches = await dbContext.Set<ProviderProfile>()
            .Where(item => item.Id == id || item.Name == name)
            .OrderBy(item => item.Id)
            .ToListAsync(cancellationToken);
        var byId = matches.FirstOrDefault(item => item.Id == id);
        if (byId is not null && SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(byId.ConnectorPluginKey)) {
            throw new InvalidOperationException($"Managed provider Id '{id:D}' belongs to a shared import.");
        }
        return byId ?? matches.FirstOrDefault(item => !SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(item.ConnectorPluginKey));
    }

    private async Task<bool> EnsureManagedCatalogProviderSeedsAsync(
        ProvidersDbContext dbContext,
        Guid? openAiSecretId,
        CancellationToken cancellationToken) {
        var seeds = CreateManagedCatalogProviderSeeds(openAiSecretId);
        var seedIds = seeds.Select(seed => seed.Id).ToArray();
        var seedNames = seeds.Select(seed => seed.Name).ToArray();
        var existingProviders = await dbContext
            .Set<ProviderProfile>()
            .Where(provider =>
                seedIds.Contains(provider.Id) ||
                seedNames.Contains(provider.Name))
            .ToListAsync(cancellationToken);
        var changed = false;

        foreach (var seed in seeds) {
            var byId = existingProviders
                .FirstOrDefault(provider => provider.Id == seed.Id);
            var byName = existingProviders
                .FirstOrDefault(provider =>
                    provider.Id != seed.Id &&
                    !SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(provider.ConnectorPluginKey) &&
                    string.Equals(
                        provider.Name,
                        seed.Name,
                        StringComparison.Ordinal));
            if (byId is not null) {
                if (SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(byId.ConnectorPluginKey)) {
                    throw new InvalidOperationException($"Managed provider Id '{seed.Id:D}' belongs to a shared import.");
                }
                continue;
            }

            if (byName is not null) {
                throw new InvalidOperationException(
                    $"Managed provider seed '{seed.Name}' must use Id '{seed.Id:D}', but the canonical provider uses '{byName.Id:D}'.");
            }

            dbContext
                .Set<ProviderProfile>()
                .Add(seed.CreateEntity());
            changed = true;
        }

        return changed;
    }

    private static IReadOnlyList<ManagedCatalogProviderSeed>
        CreateManagedCatalogProviderSeeds(Guid? openAiSecretId) {
        return
        [
            new ManagedCatalogProviderSeed(
                RuntimeBootstrapOpenAiImageProviderId,
                RuntimeBootstrapOpenAiImageProviderName,
                ProviderKind.OpenAi,
                ProviderConnectorKeys.OpenAi,
                RuntimeBootstrapOpenAiBaseUrl,
                openAiSecretId,
                RuntimeBootstrapOpenAiImageModel,
                RuntimeBootstrapOpenAiTimeoutSeconds,
                SupportsStreaming: false,
                SupportsToolCalling: false,
                SupportsStructuredOutput: false,
                BuildManagedProviderConfigurationJson(
                    "{}",
                    ProviderConnectorKeys.OpenAi,
                    openAiSecretId,
                    RuntimeBootstrapOpenAiTimeoutSeconds,
                    CanDoItAll.AgentFramework.Models.ProviderKind.OpenAi,
                    ProviderTransportKind.Responses,
                    ProviderProfilePurpose.ImageGeneration,
                    RuntimeBootstrapOpenAiImageModel,
                    ["cloud", "image", "image-generation", "openai"],
                    isPrivateProvider: false,
                    ProviderPricingDefaults.CreateOpenAiImagePrices())),
            new ManagedCatalogProviderSeed(
                RuntimeBootstrapComfyUiProviderId,
                ComfyUiFluxProviderDefaults.ProviderName,
                ProviderKind: null,
                ProviderConnectorKeys.ComfyUi,
                ComfyUiFluxProviderDefaults.DefaultBaseUrl,
                ApiKeySecretId: null,
                ComfyUiFluxProviderDefaults.DefaultModel,
                ComfyUiFluxProviderDefaults.TimeoutSeconds,
                SupportsStreaming: false,
                SupportsToolCalling: false,
                SupportsStructuredOutput: false,
                BuildManagedProviderConfigurationJson(
                    ComfyUiFluxProviderDefaults.CreateConfigurationJson(),
                    ProviderConnectorKeys.ComfyUi,
                    secretRecordId: null,
                    ComfyUiFluxProviderDefaults.TimeoutSeconds,
                    CanDoItAll.AgentFramework.Models.ProviderKind.ComfyUi,
                    ProviderTransportKind.ChatCompletions,
                    ProviderProfilePurpose.ImageGeneration,
                    ComfyUiFluxProviderDefaults.DefaultModel,
                    ["comfyui", "flux", "image", "image-generation", "local"],
                    isPrivateProvider: true,
                    ProviderPricingDefaults.CreateDefaultPrices(
                        CanDoItAll.AgentFramework.Models.ProviderKind.ComfyUi,
                        ComfyUiFluxProviderDefaults.DefaultModel))),
            new ManagedCatalogProviderSeed(
                RuntimeBootstrapLocalOllamaProviderId,
                RuntimeBootstrapLocalOllamaProviderName,
                ProviderKind.OllamaLocal,
                ProviderConnectorKeys.Ollama,
                RuntimeBootstrapLocalOllamaBaseUrl,
                ApiKeySecretId: null,
                RuntimeBootstrapLocalOllamaModel,
                RuntimeBootstrapLocalOllamaTimeoutSeconds,
                SupportsStreaming: true,
                SupportsToolCalling: true,
                SupportsStructuredOutput: true,
                BuildManagedProviderConfigurationJson(
                    JsonSerializer.Serialize(new {
                        history = "framework-managed",
                        local = true,
                        modelParameters = new {
                            numPredict =
                                AgentProviderModelParameterPolicy
                                    .DefaultOllamaMaxOutputTokens
                        }
                    }),
                    ProviderConnectorKeys.Ollama,
                    secretRecordId: null,
                    RuntimeBootstrapLocalOllamaTimeoutSeconds,
                    CanDoItAll.AgentFramework.Models.ProviderKind.Ollama,
                    ProviderTransportKind.ChatCompletions,
                    ProviderProfilePurpose.Chat,
                    RuntimeBootstrapLocalOllamaModel,
                    ["chat", "local", "ollama"],
                    isPrivateProvider: true,
                    ProviderPricingDefaults.CreateDefaultPrices(
                        CanDoItAll.AgentFramework.Models.ProviderKind.Ollama,
                        RuntimeBootstrapLocalOllamaModel)))
        ];
    }

    private static string BuildManagedProviderConfigurationJson(
        string configurationJson,
        string connectorPluginKey,
        Guid? secretRecordId,
        int timeoutSeconds,
        CanDoItAll.AgentFramework.Models.ProviderKind providerKind,
        ProviderTransportKind transport,
        ProviderProfilePurpose purpose,
        string defaultModel,
        IEnumerable<string> tags,
        bool isPrivateProvider,
        IReadOnlyList<ProviderModelTokenPrice> modelPrices) {
        var configuration = JsonNode.Parse(configurationJson)?.AsObject()
            ?? new JsonObject();
        configuration["connectorPluginKey"] = connectorPluginKey;
        configuration["configSchemaVersion"] =
            RuntimeBootstrapProviderSchemaVersion;
        configuration["timeoutSeconds"] = timeoutSeconds;
        if (secretRecordId.HasValue) {
            configuration["secretRecordId"] =
                secretRecordId.Value.ToString("D");
            configuration["apiKeyEnvironmentVariable"] =
                RuntimeBootstrapOpenAiApiKeyEnvironmentVariable;
        }

        var tagArray = new JsonArray();
        foreach (var tag in tags
                     .Where(tag => !string.IsNullOrWhiteSpace(tag))
                     .Select(tag => tag.Trim().TrimStart('#').ToLowerInvariant())
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)) {
            tagArray.Add(tag);
        }

        configuration["tags"] = tagArray;
        return SharedProviderProfilePublicationMetadataWriter.Write(
            ProviderPricingMetadata.Write(
                configuration.ToJsonString(),
                isPrivateProvider,
                modelPrices),
            providerKind,
            transport,
            purpose,
            defaultModel,
            providerKind == CanDoItAll.AgentFramework.Models.ProviderKind.OpenAi && purpose == ProviderProfilePurpose.ImageGeneration
                ? OpenAiModelIds.ImageModels.Where(model => model != OpenAiModelIds.GptImage1Mini)
                : []);
    }

    private sealed record ManagedCatalogProviderSeed(
        Guid Id,
        string Name,
        ProviderKind? ProviderKind,
        string ConnectorPluginKey,
        string BaseUrl,
        Guid? ApiKeySecretId,
        string DefaultModel,
        int TimeoutSeconds,
        bool SupportsStreaming,
        bool SupportsToolCalling,
        bool SupportsStructuredOutput,
        string ExtraSettingsJson) {
        public ProviderProfile CreateEntity() {
            return new ProviderProfile {
                Id = Id,
                Name = Name,
                ProviderKind = ProviderKind,
                ConnectorPluginKey = ConnectorPluginKey,
                ConfigSchemaVersion =
                    RuntimeBootstrapProviderSchemaVersion,
                BaseUrl = BaseUrl,
                ApiKeySecretId = ApiKeySecretId,
                DefaultModel = DefaultModel,
                TimeoutSeconds = TimeoutSeconds,
                IsEnabled = true,
                SupportsStreaming = SupportsStreaming,
                SupportsToolCalling = SupportsToolCalling,
                SupportsStructuredOutput = SupportsStructuredOutput,
                SupportsVision = false,
                LastHealthStatus = "Not checked",
                ExtraSettingsJson = ProviderSeedOrigin.RecordCreation(ExtraSettingsJson, Id, DefaultModel)
            };
        }
    }

    private static string BuildRuntimeBootstrapOpenAiProviderConfigurationJson(
        Guid? secretRecordId)
        => SharedProviderProfilePublicationMetadataWriter.Write(
            ProviderPricingMetadata.Write(
                JsonSerializer.Serialize(new {
                    history = "service-managed",
                    modelParameters = new {
                        reasoningEffort =
                            ManagedSeedProviderFallbacks.DefaultReasoningEffort
                    },
                    apiKeyEnvironmentVariable =
                        RuntimeBootstrapOpenAiApiKeyEnvironmentVariable,
                    connectorPluginKey = ProviderConnectorKeys.OpenAi,
                    configSchemaVersion = RuntimeBootstrapProviderSchemaVersion,
                    secretRecordId = secretRecordId?.ToString("D"),
                    timeoutSeconds = RuntimeBootstrapOpenAiTimeoutSeconds
                }),
                isPrivateProvider: false,
                ProviderPricingDefaults.CreateDefaultPrices(
                    CanDoItAll.AgentFramework.Models.ProviderKind.OpenAi,
                    RuntimeBootstrapOpenAiModel)),
            CanDoItAll.AgentFramework.Models.ProviderKind.OpenAi,
            ProviderTransportKind.Responses,
            ProviderProfilePurpose.Chat,
            RuntimeBootstrapOpenAiModel,
            ManagedSeedProviderFallbacks.OpenAiSuggestedModels);
    private static string BuildRuntimeBootstrapOpenAiChatCompletionsProviderConfigurationJson(Guid? secretRecordId)
        => SharedProviderProfilePublicationMetadataWriter.Write(
            ProviderPricingMetadata.Write(
                JsonSerializer.Serialize(new {
                    history = "framework-managed",
                    apiKeyEnvironmentVariable =
                        RuntimeBootstrapOpenAiApiKeyEnvironmentVariable,
                    connectorPluginKey = ProviderConnectorKeys.OpenAi,
                    configSchemaVersion = RuntimeBootstrapProviderSchemaVersion,
                    secretRecordId = secretRecordId?.ToString("D"),
                    timeoutSeconds = RuntimeBootstrapOpenAiTimeoutSeconds
                }),
                isPrivateProvider: false,
                ProviderPricingDefaults.CreateDefaultPrices(
                    CanDoItAll.AgentFramework.Models.ProviderKind.OpenAi,
                    RuntimeBootstrapOpenAiModel)),
            CanDoItAll.AgentFramework.Models.ProviderKind.OpenAi,
            ProviderTransportKind.ChatCompletions,
            ProviderProfilePurpose.Chat,
            RuntimeBootstrapOpenAiModel,
            ManagedSeedProviderFallbacks.OpenAiSuggestedModels);
}
