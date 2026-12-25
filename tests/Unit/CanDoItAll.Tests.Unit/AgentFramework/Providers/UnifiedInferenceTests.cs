using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class UnifiedInferenceTests {
    private static readonly ProviderProfileService Profiles = new();

    [Fact]
    public void Explicit_operations_are_isolated_on_one_connection_and_survive_editing() {
        var profile = Create();
        var copy = Profiles.CreateProfile(Profiles.CreateEditor(profile), profile);
        Assert.Equal(profile.Id, copy.Id);
        Assert.Equal("paint", InferenceServices.DefaultModel(copy, Op.GenerateImage));
        var workflow = Assert.Single(WorkflowProviderOption.ImageOptions([copy]));
        Assert.Equal("paint", workflow.DefaultModel);
        Assert.Equal(["paint", "draw"], workflow.ModelOptions);
        Assert.Equal(ProviderProfilePurpose.Chat, copy.Purpose);
        Assert.Equal("talk", InferenceServices.DefaultModel(copy, Op.CompleteChat));
        Assert.Equal(["paint", "draw"], InferenceServices.Models(copy, Op.GenerateImage));
        Assert.Equal(["echo"], InferenceServices.Voices(copy, Op.SynthesizeSpeech, "speak"));
        Assert.Empty(InferenceServices.Models(copy, Op.EditImage));
        Assert.False(InferenceServices.Allows(copy, Op.CompleteChat, "paint"));
        Assert.False(InferenceServices.Allows(copy, Op.GenerateImage, "talk"));
        Assert.False(InferenceServices.Allows(copy, Op.GenerateImage, "Paint"));
        Assert.False(InferenceServices.Allows(copy with { IsEnabled = false }, Op.GenerateImage, "paint"));
        Assert.Throws<ProviderModelSelectionException>(() => new ProviderDispatchQuery(copy,
            AgentProviderCapabilityKind.ImageGeneration, Op.EditImage, "paint"));
        Assert.Throws<ProviderModelSelectionException>(() => new ProviderDispatchQuery(copy,
            AgentProviderCapabilityKind.ChatCompletion, Op.CompleteChat, "speak"));
        Assert.True(ProviderAudioCapabilityPolicy.IsAvailable(copy, Op.SynthesizeSpeech));
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(copy, Op.TranscribeSpeech));
        Assert.True(JsonDocument.Parse(copy.ConfigurationJson).RootElement.GetProperty("unrelated").GetBoolean());
    }

    [Fact]
    public void Old_clients_cannot_remove_service_permissions_by_omission() {
        var provider = Create();
        var stale = Profiles.CreateEditor(provider);
        stale.ConfigurationJson = "{}";
        Assert.Throws<ProviderProfileValidationException>(() => Profiles.CreateProfile(stale, provider));
    }

    [Fact]
    public void An_empty_service_list_is_an_explicit_denial() {
        var provider = Create() with { ConfigurationJson = InferenceServices.Write("{}", new(InferenceServices.Version, [])) };
        Assert.False(DecisionModelPolicy.SupportsChat(provider, provider.DefaultModel));
        Assert.False(InferenceServices.Supports(provider, Op.GenerateImage));
        Assert.False(ProviderAudioCapabilityPolicy.IsAvailable(provider, Op.SynthesizeSpeech));
    }

    [Fact]
    public void Invalid_services_are_rejected_before_persistence() {
        var operation = new InferenceService(Op.GenerateImage, ["paint"], "paint");
        Assert.Throws<JsonException>(() => InferenceServices.Write("{}", new(1, [operation, operation])));
        Assert.Throws<JsonException>(() => InferenceServices.Write("{}", new(1, [operation with { DefaultModel = "other" }])));
        Assert.Throws<JsonException>(() => InferenceServices.Write("{}", new(1, [operation with { Voices = ["echo"] }])));
        Assert.Throws<JsonException>(() => InferenceServices.Write("{}", new(2, [operation])));
        var editor = Profiles.CreateEditor(Create());
        editor.Kind = ProviderKind.Ollama;
        editor.Transport = ProviderTransportKind.ChatCompletions;
        editor.BaseUrl = "http://127.0.0.1:11434";
        Assert.Throws<ProviderProfileValidationException>(() => Profiles.CreateProfile(editor));
    }

    [Theory]
    [InlineData(ProviderKind.OpenAi, false)]
    [InlineData(ProviderKind.Ollama, true)]
    [InlineData(ProviderKind.ComfyUi, true)]
    [InlineData(ProviderKind.AzureOpenAi, false)]
    public void Trust_is_explicit_and_the_driver_provides_only_the_initial_default(ProviderKind kind, bool initial) {
        var editor = new ProviderProfileEditorModel { Kind = kind };
        Assert.Equal(initial, editor.IsPrivateProvider);
        editor.IsPrivateProvider = !initial;
        Assert.Equal(!initial, ProviderPricingDefaults.ResolveIsPrivateProvider(kind, editor.IsPrivateProvider));
        var provider = Create();
        Assert.True(ProviderLifecycleRules.IsPublicOpenAi(provider with { IsPrivateProvider = true }));
    }

    private static ProviderProfile Create() => Profiles.CreateProfile(new() {
        Name = "Multi-service connection", Kind = ProviderKind.OpenAi, BaseUrl = "https://api.openai.com/v1",
        DefaultModel = "talk", SuggestedModels = ["talk"], IsEnabled = true,
        ConfigurationJson = InferenceServices.Write("""{"unrelated":true}""", new(InferenceServices.Version, [
            new(Op.CompleteChat, ["talk"], "talk"), new(Op.GenerateImage, ["paint", "draw"], "paint"),
            new(Op.SynthesizeSpeech, ["speak"], "speak", ["echo"])
        ]))
    });
}
