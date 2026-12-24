using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Security;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PersistedProvider = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderProfile;
using ProviderEditor = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderProfileEditorModel;

namespace CanDoItAll.Tests.Integration.AgentFramework;

public sealed class ProviderInitializationIntegrationTests {
    [Fact]
    public async Task Reenabling_defaults_restores_priced_managed_providers_and_preserves_manual_profiles() {
        await using var application = await TestApplication.CreateAsync(new TestHarnessOptions {
            ConfigurationOverrides = new Dictionary<string, string?> {
                [$"{ProviderInitializationOptions.SectionName}:{nameof(ProviderInitializationOptions.SeedDefaults)}"] = "false"
            }
        });
        await using var scope = application.Services.CreateAsyncScope();
        var administration = scope.ServiceProvider.GetRequiredService<IProviderAdministrationService>();
        var saved = await administration.SaveProviderAsync(new ProviderEditor {
            Name = "Manual provider retained across bootstrap",
            ConnectorPluginKey = ProviderConnectorKeys.Ollama,
            ConfigSchemaVersion = "1.0",
            IsEnabled = true,
            Configuration = new ConnectorConfigState(new Dictionary<string, string> {
                ["baseUrl"] = "http://manual-provider.test:11434",
                ["defaultModel"] = "manual-model",
                ["timeoutSeconds"] = "91"
            })
        });
        Assert.True(saved.IsSuccess);
        var registry = scope.ServiceProvider.GetRequiredService<IProviderProfileRegistry>();
        var manualBefore = await registry.GetProviderAsync(saved.Value);
        var bootstrapper = scope.ServiceProvider.GetRequiredService<IAppDatabaseBootstrapper>();
        scope.ServiceProvider.GetRequiredService<IOptions<ProviderInitializationOptions>>().Value.SeedDefaults = true;

        await bootstrapper.EnsureCurrentProfileReadyAsync();
        await bootstrapper.EnsureCurrentProfileReadyAsync();

        var providers = await registry.ListProvidersAsync();
        var openAi = Assert.Single(providers, provider => provider.Name == ManagedSeedProviderFallbacks.OpenAiDefaultProviderName);
        var origin = Assert.IsType<ProviderSeedOrigin>(ProviderSeedOrigin.Read(openAi));
        Assert.Equal(openAi.Id, origin.TemplateId);
        Assert.Equal(openAi.DefaultModel, origin.DefaultModel);
        Assert.Null(ProviderSeedOrigin.Read(manualBefore!));
        Assert.All(ManagedSeedProviderFallbacks.OpenAiSuggestedModels, model => {
            Assert.True(ProviderPricingDefaults.TryFindPrice(openAi.ModelPrices, model, out var price), model);
            Assert.True(price.HasConfiguredStandardPrice, model);
        });
        var manualAfter = await registry.GetProviderAsync(saved.Value);
        Assert.NotNull(manualBefore);
        Assert.NotNull(manualAfter);
        Assert.Equal(manualBefore.Name, manualAfter.Name);
        Assert.Equal(manualBefore.BaseUrl, manualAfter.BaseUrl);
        Assert.Equal(manualBefore.DefaultModel, manualAfter.DefaultModel);
        Assert.Equal(manualBefore.ConfigurationJson, manualAfter.ConfigurationJson);
        Assert.Equal(manualBefore.ModelPrices, manualAfter.ModelPrices);
    }

    [Fact]
    public async Task VoiceHttp_round_trips_through_the_registry_without_a_chat_model_secret_or_discovery() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<IProviderProfileRegistry>();
        var transcription = new VoiceHttpConfiguration {
            Authentication = VoiceHttpAuthentication.None,
            TranscriptionModel = "Systran/faster-whisper-small"
        };
        var id = await registry.SaveProviderAsync(new() {
            Name = "Voice HTTP round trip",
            Kind = CanDoItAll.AgentFramework.Models.ProviderKind.VoiceHttp,
            Purpose = ProviderProfilePurpose.Voice,
            Transport = ProviderTransportKind.Audio,
            BaseUrl = "http://127.0.0.1:8000/inference/v1",
            ConfigurationJson = transcription.Write("{}")
        });
        await services.GetRequiredService<IAppDatabaseBootstrapper>().EnsureCurrentProfileReadyAsync();
        var provider = await registry.GetProviderAsync(id);
        Assert.NotNull(provider);
        Assert.Equal(ProviderConnectorKeys.VoiceHttp, provider.ConnectorPluginKey);
        Assert.Equal(transcription.TranscriptionModel, VoiceHttpConfiguration.Read(provider).TranscriptionModel);
        Assert.Empty(provider.ApiKeyEnvironmentVariable);
        Assert.True(ProviderAudioCapabilityPolicy.IsAvailable(provider, AgentProviderOperationKind.TranscribeSpeech));
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(provider, AgentProviderOperationKind.SynthesizeSpeech));
        Assert.False(DecisionModelPolicy.SupportsChat(provider, provider.DefaultModel));
        Assert.Null(ProviderSeedOrigin.Read(provider));
        var editor = await registry.GetProviderEditorAsync(id);
        editor.ConfigurationJson = (transcription with { Authentication = VoiceHttpAuthentication.Bearer }).Write(editor.ConfigurationJson);
        await Assert.ThrowsAsync<ProviderProfileValidationException>(() => registry.SaveProviderAsync(editor));
        Assert.Equal(provider.ConfigurationJson, (await registry.GetProviderAsync(id))!.ConfigurationJson);
    }

    [Fact]
    public async Task Default_initialization_keeps_existing_seed_and_runtime_fallback_behavior() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var registry = scope.ServiceProvider.GetRequiredService<IProviderProfileRegistry>();
        var providers = await registry.ListProvidersAsync();
        Assert.Contains(providers, provider => provider.Name == "OpenAI default");
        Assert.Single(providers, provider => provider.Id == ProviderProfileWellKnownIds.RuntimeFallbackOllama);
        Assert.NotNull(await registry.GetProviderAsync(ProviderProfileWellKnownIds.RuntimeFallbackOllama));
        await AssertWorkspaceProviderCountsAsync(scope.ServiceProvider, providers.Count);
    }

    [Fact]
    public async Task Disabled_defaults_stay_empty_and_preserve_manual_provider_after_reinitialization() {
        await using var application = await TestApplication.CreateAsync(new TestHarnessOptions {
            ConfigurationOverrides = new Dictionary<string, string?> {
                [$"{ProviderInitializationOptions.SectionName}:{nameof(ProviderInitializationOptions.SeedDefaults)}"] = "false"
            }
        });
        await using var scope = application.Services.CreateAsyncScope();
        var bootstrapper = scope.ServiceProvider.GetRequiredService<IAppDatabaseBootstrapper>();
        var registry = scope.ServiceProvider.GetRequiredService<IProviderProfileRegistry>();
        var loader = scope.ServiceProvider.GetRequiredService<IProviderRuntimeProfileSnapshotLoader>();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await bootstrapper.EnsureCurrentProfileReadyAsync();
        await using (var db = await dbFactory.CreateDbContextAsync()) {
            Assert.Empty(await db.Set<PersistedProvider>().ToListAsync());
        }
        Assert.Empty(await registry.ListProvidersAsync());
        Assert.Empty(await loader.LoadAllAsync());
        Assert.Null(await registry.GetProviderAsync(ProviderProfileWellKnownIds.RuntimeFallbackOllama));
        Assert.Null(await loader.LoadAsync(ProviderProfileWellKnownIds.RuntimeFallbackOllama));
        await AssertWorkspaceProviderCountsAsync(scope.ServiceProvider, 0);

        var administration = scope.ServiceProvider.GetRequiredService<IProviderAdministrationService>();
        var saved = await administration.SaveProviderAsync(new ProviderEditor {
            Name = "Manually configured Ollama",
            ConnectorPluginKey = ProviderConnectorKeys.Ollama,
            ConfigSchemaVersion = "1.0",
            IsEnabled = true,
            Configuration = new ConnectorConfigState(new Dictionary<string, string> {
                ["baseUrl"] = "http://127.0.0.1:11434",
                ["defaultModel"] = "gemma3:4b",
                ["timeoutSeconds"] = "45"
            })
        });
        Assert.True(saved.IsSuccess);
        await bootstrapper.EnsureCurrentProfileReadyAsync();
        var provider = Assert.Single(await registry.ListProvidersAsync());
        Assert.Equal(saved.Value, provider.Id);
        Assert.Equal("Manually configured Ollama", provider.Name);
        Assert.Equal("gemma3:4b", provider.DefaultModel);
        Assert.Equal("http://127.0.0.1:11434", provider.BaseUrl);
        Assert.Equal(saved.Value, Assert.Single(await loader.LoadAllAsync()).Profile.Id);
        await AssertWorkspaceProviderCountsAsync(scope.ServiceProvider, 1);
    }

    private static async Task AssertWorkspaceProviderCountsAsync(IServiceProvider services, int expectedCount) {
        var workspace = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        Assert.Equal(expectedCount, (await workspace.GetDashboardAsync()).ProviderCount);
        Assert.Equal(expectedCount, (await workspace.GetAgentOverviewAsync()).Totals.ProviderCount);
        Assert.Equal(expectedCount, (await workspace.GetAgentUsageDetailsAsync()).Totals.ProviderCount);
        Assert.Equal(expectedCount, (await workspace.GetProviderUsageDetailsAsync()).Totals.ProviderCount);
        Assert.Equal(expectedCount, (await workspace.GetModelUsageDetailsAsync()).Totals.ProviderCount);
    }
}
