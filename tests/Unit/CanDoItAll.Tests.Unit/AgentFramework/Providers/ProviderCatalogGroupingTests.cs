using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using Microsoft.AspNetCore.Components.Forms;
using Category = CanDoItAll.AgentFramework.Models.ProviderCatalogCategory;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class ProviderCatalogGroupingTests {
    private static readonly ProviderProfileService Profiles = new();

    [Theory]
    [InlineData("http://localhost:11434", false, Category.Local)]
    [InlineData("http://[::1]:11434", true, Category.Local)]
    [InlineData("http://192.168.1.20:11434", false, Category.Private)]
    [InlineData("https://models.example.invalid", true, Category.Private)]
    [InlineData("https://models.example.invalid/localhost", false, Category.Online)]
    [InlineData("https://ollama.com", true, Category.Online)]
    public void Automatic_grouping_uses_the_endpoint_and_trust_independently_of_tags(string endpoint, bool trusted, Category expected) {
        var profile = Create() with { BaseUrl = endpoint, IsPrivateProvider = trusted, Tags = ["local", "private", "online"] };
        Assert.Equal(expected, ProviderCatalogGrouping.Resolve(profile));
    }

    [Fact]
    public void Host_placement_requires_the_same_endpoint_and_never_applies_to_a_cloud_model_or_import() {
        var profile = Create() with { BaseUrl = "https://models.example.invalid", IsPrivateProvider = false };
        profile = profile with {
            ConfigurationJson = InferenceDeployment.Write("{}", new(InferenceLocation.Host, [], profile.BaseUrl))
        };
        Assert.Equal(Category.Local, ProviderCatalogGrouping.Resolve(profile));
        Assert.Equal(Category.Online, ProviderCatalogGrouping.Resolve(profile with { BaseUrl = "https://elsewhere.example.invalid" }));
        Assert.Equal(Category.Online, ProviderCatalogGrouping.Resolve(profile with { DefaultModel = "model:cloud" }));
        var imported = profile with {
            BaseUrl = "http://127.0.0.1",
            CredentialBinding = new(Guid.NewGuid(), ProviderCredentialPurpose.SourceAccessToken, ProviderCredentialConsumerKind.Source, Guid.NewGuid())
        };
        Assert.Equal(Category.Online, ProviderCatalogGrouping.Resolve(imported));
        Assert.Equal(Category.Private, ProviderCatalogGrouping.Resolve(imported with { IsPrivateProvider = true }));
    }

    [Fact]
    public void Changing_the_category_preserves_effective_trust_and_offline_verification() {
        var original = Create();
        var now = DateTimeOffset.UtcNow;
        var verified = InferenceDeployment.Write(original.ConfigurationJson, new(InferenceLocation.Host,
            [new(AgentProviderOperationKind.CompleteChat, original.DefaultModel, now)], original.BaseUrl));
        var profile = original with { ConfigurationJson = verified };
        var editor = Profiles.CreateEditor(profile);
        editor.ConfigurationJson = ProviderCatalogGrouping.Write(editor.ConfigurationJson, Category.Online);
        var moved = Profiles.CreateProfile(editor, profile);
        Assert.Equal(Category.Online, ProviderCatalogGrouping.Resolve(moved));
        var readiness = InferencePlacement.Describe(profile, AgentProviderOperationKind.CompleteChat, profile.DefaultModel, null, now);
        Assert.True(readiness.IsPrivateProvider);
        Assert.Equal(InferenceInternet.VerifiedOffline, readiness.InternetRequirement);
        Assert.Equal(readiness, InferencePlacement.Describe(moved, AgentProviderOperationKind.CompleteChat, moved.DefaultModel, null, now));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"providerCatalogCategory":1}""")]
    [InlineData("""{"providerCatalogCategory":"other"}""")]
    [InlineData("""{"providerCatalogCategory":"Local","providerCatalogCategory":"Online"}""")]
    public async Task Malformed_settings_stay_reachable_but_cannot_be_overwritten_or_saved(string configuration) {
        var profile = Create() with { ConfigurationJson = configuration };
        Assert.Equal(Category.Local, ProviderCatalogGrouping.Resolve(profile));
        Assert.False(ProviderCatalogGrouping.TryRead(configuration, out _));
        Assert.Throws<InvalidOperationException>(() => ProviderCatalogGrouping.Write(configuration, Category.Online));
        var model = Profiles.CreateEditor(profile);
        var draft = ProviderEditorDraft.For(new EditContext(model));
        draft.ChangeKind(ProviderKind.OpenAi);
        Assert.Equal(ProviderKind.Ollama, model.Kind);
        Assert.Equal(configuration, model.ConfigurationJson);
        Assert.False(await draft.ValidateAsync());
        Assert.Throws<ProviderProfileValidationException>(() => Profiles.CreateProfile(model));
    }

    [Fact]
    public void The_catalog_choice_survives_connector_changes_and_does_not_block_new_OpenAI_services() {
        var model = new ProviderProfileEditorModel { ConfigurationJson = ProviderCatalogGrouping.Write("{}", Category.Private) };
        var draft = ProviderEditorDraft.For(new EditContext(model));
        draft.ChangeKind(ProviderKind.VoiceHttp);
        Assert.NotNull(draft.VoiceHttp);
        Assert.Equal(Category.Private, ProviderCatalogGrouping.Read(model.ConfigurationJson));
        draft.ChangeKind(ProviderKind.OpenAi);
        model.BaseUrl = ManagedSeedProviderFallbacks.OpenAiBaseUrl;
        draft.DiscoveredModels = [OpenAiModelIds.Gpt62Sol, AgentVoiceDefaults.OpenAiLiveTranscriptionModel];
        var categoryOnly = model.ConfigurationJson;
        model.ConfigurationJson = InferenceServices.Write(categoryOnly, new(InferenceServices.Version, []));
        Assert.False(draft.TryPrepareOpenAiStarter());
        Assert.Empty(InferenceServices.Read(model.ConfigurationJson)!.Services);
        model.ConfigurationJson = categoryOnly;
        Assert.True(draft.TryPrepareOpenAiStarter());
        Assert.Equal(Category.Private, ProviderCatalogGrouping.Read(model.ConfigurationJson));
        Assert.False(model.IsPrivateProvider);
        Assert.Contains(InferenceServices.Read(model.ConfigurationJson)!.Services,
            service => service.Operation == AgentProviderOperationKind.TranscribeRealtimeSpeech);
    }

    private static ProviderProfile Create() => Profiles.CreateProfile(new() {
        Name = "Catalog grouping", Kind = ProviderKind.Ollama, Transport = ProviderTransportKind.ChatCompletions,
        BaseUrl = "http://127.0.0.1:11434", DefaultModel = "model", SuggestedModels = ["model"], IsEnabled = true
    });
}
