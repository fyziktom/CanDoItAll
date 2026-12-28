using Bunit;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.AgentFramework.Providers.UiSandbox;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.ProviderProfilesUi;

public sealed class ProviderRendererTests {
    [Fact]
    public async Task One_profile_per_branch_and_card_filters_survive_a_round_trip_to_the_editor() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        await view.BrowseAsync();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));

        Assert.Equal(3, cut.FindAll("[data-testid='providers-tree-provider']").Count);
        Assert.Equal(3, cut.FindAll("[data-testid='providers-card']").Count);
        Assert.Equal(["providers-tree-category-local", "providers-tree-category-private", "providers-tree-category-online"],
            cut.FindAll("[data-testid^='providers-tree-category-'][role=treeitem]").Select(element => element.GetAttribute("data-testid")));
        var filter = cut.FindComponents<TagEditor>().Single(tag => tag.Instance.TestId == "providers-filter-tags");
        await cut.InvokeAsync(() => filter.Instance.ValueChanged.InvokeAsync(["CHAT", "Cloud"]));
        Assert.Contains("Provider 02", Assert.Single(cut.FindAll("[data-testid='providers-card']")).TextContent);
        await cut.Find("[data-testid='providers-card-open']").ClickAsync();
        Assert.Equal("Provider 02", view.Editor.Model.Name);
        var before = view.Editor.Model;
        var tags = before.Tags.ToArray();
        await cut.Find("[data-testid='providers-category']").ChangeAsync(new() { Value = nameof(ProviderCatalogCategory.Private) });
        Assert.Equal(ProviderCatalogCategory.Private, ProviderCatalogGrouping.Read(before.ConfigurationJson));
        Assert.Equal(tags, before.Tags);
        await cut.Find("[data-testid='providers-save']").ClickAsync();
        await cut.Find("[data-testid='providers-browse']").ClickAsync();
        Assert.Single(cut.FindAll("[data-testid='providers-tree-category-children-private'] [data-testid='providers-tree-provider']"));
        Assert.Single(cut.FindAll("[data-testid='providers-card']"));
        await cut.Find("[data-testid='providers-search-reset']").ClickAsync();
        Assert.Equal(3, cut.FindAll("[data-testid='providers-card']").Count);
        await cut.Find("[data-testid='providers-tree-category-local']").ClickAsync();
        Assert.Equal(2, cut.FindAll("[data-testid='providers-card']").Count);
        await cut.Find("[data-testid='providers-tree-category-online']").ClickAsync();
        Assert.Empty(cut.FindAll("[data-testid='providers-card']"));
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public void Discovery_prepares_only_a_blank_public_OpenAI_profile_once() {
        var model = new ProviderProfileEditorModel {
            Kind = ProviderKind.OpenAi, BaseUrl = ManagedSeedProviderFallbacks.OpenAiBaseUrl,
            Transport = ProviderTransportKind.Responses, ConfigurationJson = "{}"
        };
        var editor = ProviderEditorDraft.For(new EditContext(model));
        editor.DiscoveredModels = [OpenAiModelIds.Gpt6Luna, AgentVoiceDefaults.OpenAiRealtimeSpeechModel];
        Assert.True(editor.TryPrepareOpenAiStarter());
        Assert.Equal(OpenAiModelIds.Gpt6Luna, model.DefaultModel);
        Assert.Contains(InferenceServices.Read(model.ConfigurationJson)!.Services, service =>
            service.Operation == AgentProviderOperationKind.SynthesizeRealtimeSpeech);
        var original = model.ConfigurationJson;
        editor.DiscoveredModels = [OpenAiModelIds.Gpt6Luna];
        Assert.False(editor.TryPrepareOpenAiStarter());
        Assert.Equal(original, model.ConfigurationJson);
        model.DefaultModel = "";
        model.SuggestedModels.Clear();
        model.ConfigurationJson = "{}";
        model.Id = Guid.NewGuid();
        Assert.False(editor.TryPrepareOpenAiStarter());
    }

    [Fact]
    public async Task Legacy_voice_profile_keeps_both_operations_until_the_user_clears_speech_and_voice_ids() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var editor = view.Editor;
        editor.ChangeKind(ProviderKind.VoiceHttp);
        editor.Model.BaseUrl = "http://127.0.0.1:8080";
        const string legacy = """{"voiceHttp":{"authentication":"None","transcriptionModel":"local","speechModel":"speech","voices":["one"]}}""";
        editor.Model.ConfigurationJson = legacy;
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));

        var picker = cut.FindComponent<SelectInput<VoiceHttpProtocol>>().Instance;
        Assert.Equal(VoiceHttpProtocol.OpenAiAudio, picker.Value);
        Assert.NotNull(cut.Find($"[data-testid='providers-voice-protocol'] option[value='{VoiceHttpProtocol.Piper}'][disabled]"));
        Assert.NotNull(cut.Find($"[data-testid='providers-voice-protocol'] option[value='{VoiceHttpProtocol.WhisperCpp}'][disabled]"));
        await cut.InvokeAsync(() => picker.ValueChanged.InvokeAsync(VoiceHttpProtocol.WhisperCpp));
        Assert.Equal(legacy, editor.Model.ConfigurationJson);

        cut.Find("[data-testid='providers-voice-speech']").Input("");
        Assert.NotNull(cut.Find($"[data-testid='providers-voice-protocol'] option[value='{VoiceHttpProtocol.WhisperCpp}'][disabled]"));
        cut.Find("[data-testid='providers-voice-ids']").Input("");
        await cut.Find("[data-testid='providers-voice-protocol']").ChangeAsync(new() { Value = nameof(VoiceHttpProtocol.WhisperCpp) });
        var audio = editor.VoiceHttp!;
        Assert.Equal(VoiceHttpProtocol.WhisperCpp, audio.Protocol);
        Assert.Equal("local", audio.TranscriptionModel);
        Assert.Equal("http://127.0.0.1:8080", editor.Model.BaseUrl);
        Assert.Contains(VoiceHttpProtocols.Get(VoiceHttpProtocol.WhisperCpp).Description, cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-testid='providers-voice-speech'], [data-testid='providers-voice-ids']"));
        Assert.Equal(0, view.SaveCount);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Choosing_a_new_voice_http_model_enables_all_listed_speakers_but_reopening_preserves_limits() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var editor = view.Editor;
        editor.ChangeKind(ProviderKind.VoiceHttp);
        editor.SpeechModels = [new("multi", ["A", "B"]), new("server-default", [])];
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));

        await cut.Find("[data-testid='providers-voice-speech']").ChangeAsync(new() { Value = "multi" });
        Assert.Equal(["A", "B"], editor.VoiceHttp!.Voices);
        await cut.Find("[data-testid='providers-speaker-B']").ClickAsync();
        await Tab(cut, ProviderEditorSection.Runtime);
        Assert.Empty(cut.FindAll("[data-testid='provider-runtime-tab-services'], [data-testid='provider-runtime-tab-decisions']"));
        await Tab(cut, ProviderEditorSection.Connection);
        Assert.Equal(["A"], editor.VoiceHttp!.Voices);
        await cut.Find("[data-testid='providers-voice-speech']").ChangeAsync(new() { Value = "server-default" });
        Assert.Empty(editor.VoiceHttp!.Voices);
        Assert.Equal(0, view.SaveCount);
        await context.DisposeRenderedComponentsAsync();
    }

    [Theory]
    [InlineData(AgentProviderOperationKind.SynthesizeSpeech, "tts-1")]
    [InlineData(AgentProviderOperationKind.SynthesizeRealtimeSpeech, AgentVoiceDefaults.OpenAiRealtimeSpeechModel)]
    public async Task New_services_offer_all_compatible_voices_and_allow_explicit_limits_across_tabs(AgentProviderOperationKind operation, string model) {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var editor = view.Editor;
        editor.ChangeKind(ProviderKind.OpenAi);
        editor.Model.BaseUrl = "https://api.openai.com/v1";
        editor.Model.DefaultModel = "chat";
        editor.Model.Purpose = ProviderProfilePurpose.Chat;
        editor.Model.ConfigurationJson = "{}";
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        var prefix = $"provider-voices-{operation}";
        var speakers = InferenceServices.OpenAiVoices(operation, model, null);
        InferenceService Service() => InferenceServices.Read(editor.Model.ConfigurationJson)!.Services.Single(item => item.Operation == operation);
        await Tab(cut, ProviderEditorSection.Runtime);
        Assert.Equal("true", cut.Find("[data-testid='provider-runtime-tab-services']").GetAttribute("aria-selected"));
        await cut.Find("[data-testid='provider-services-start']").ClickAsync();
        await cut.Find("[data-testid='provider-service-operation']").ChangeAsync(new() { Value = operation.ToString() });
        cut.Find("[data-testid='provider-service-model-id']").Input(model);
        await cut.Find("[data-testid='provider-runtime-tab-decisions']").ClickAsync();
        await cut.Find("[data-testid='provider-runtime-tab-services']").ClickAsync();
        Assert.Equal(model, cut.Find("[data-testid='provider-service-model-id']").GetAttribute("value"));
        await cut.Find("[data-testid='provider-service-add']").ClickAsync();

        Assert.Null(Service().Voices);
        Assert.Contains($"All {speakers.Count} voices enabled", cut.Find($"[data-testid='{prefix}-summary']").TextContent, StringComparison.Ordinal);
        await cut.Find($"[data-testid='{prefix}-toggle']").ClickAsync();
        Assert.Equal(speakers.Count, cut.FindAll($"[data-testid^='{prefix}-'][aria-pressed='true']").Count);
        await cut.Find($"[data-testid='{prefix}-echo']").ClickAsync();
        Assert.DoesNotContain("echo", Service().Voices!);
        await cut.Find("[data-testid='provider-runtime-tab-advanced']").ClickAsync();
        await Tab(cut, ProviderEditorSection.Connection);
        await cut.Find("[data-testid='providers-go-models']").ClickAsync();
        Assert.Equal("true", cut.Find("[data-testid='provider-runtime-tab-services']").GetAttribute("aria-selected"));
        Assert.Equal("false", cut.Find($"[data-testid='{prefix}-echo']").GetAttribute("aria-pressed"));
        await cut.Find($"[data-testid='{prefix}-echo']").ClickAsync();
        Assert.Null(Service().Voices);
        await cut.Find($"[data-testid='{prefix}-echo']").ClickAsync();
        await cut.Find($"[data-testid='{prefix}-all']").ClickAsync();
        Assert.Null(Service().Voices);
        Assert.Equal(0, view.SaveCount);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Source_managed_profiles_keep_runtime_navigation_enabled_and_configuration_read_only() {
        using var context = Context();
        var view = new ProviderScenarioSession(ProviderScenario.ReadOnly);
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await Tab(cut, ProviderEditorSection.Runtime);
        Assert.Equal("true", cut.Find("[data-testid='provider-runtime-tab-runtime']").GetAttribute("aria-selected"));
        Assert.Empty(cut.FindAll("[data-testid='provider-runtime-tab-services'], [data-testid='provider-runtime-tab-decisions']"));
        Assert.Empty(cut.FindAll("fieldset[disabled] [data-testid='provider-runtime-tabs']"));
        await cut.Find("[data-testid='provider-runtime-tab-advanced']").ClickAsync();
        Assert.Equal("true", cut.Find("[data-testid='provider-runtime-tab-advanced']").GetAttribute("aria-selected"));
        Assert.NotNull(cut.Find("fieldset[disabled] [data-testid='providers-config-json']"));
        Assert.Empty(cut.FindAll("[data-testid='providers-save']"));
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Piper_uses_the_voice_name_as_model_and_retains_optional_speakers_when_switching_protocols() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await cut.Find("[data-testid='providers-kind-select']").ChangeAsync(new() { Value = nameof(ProviderKind.VoiceHttp) });
        await cut.Find("[data-testid='providers-voice-protocol']").ChangeAsync(new() { Value = nameof(VoiceHttpProtocol.Piper) });
        Assert.Empty(cut.FindAll("[data-testid='providers-voice-transcription']"));
        Assert.Contains(VoiceHttpProtocols.Get(VoiceHttpProtocol.Piper).Description, cut.Markup, StringComparison.Ordinal);
        cut.Find("[data-testid='providers-voice-speech']").Input("en_US-local");
        Assert.Equal("en_US-local", view.Editor.Model.DefaultModel);
        Assert.Empty(view.Editor.VoiceHttp!.Voices);
        cut.Find("[data-testid='providers-voice-ids']").Input("Alex, Sam");
        await cut.Find("[data-testid='providers-voice-protocol']").ChangeAsync(new() { Value = nameof(VoiceHttpProtocol.OpenAiAudio) });
        var audio = view.Editor.VoiceHttp!;
        Assert.Equal(VoiceHttpProtocol.OpenAiAudio, audio.Protocol);
        Assert.Equal("en_US-local", audio.SpeechModel);
        Assert.Equal(new[] { "Alex", "Sam" }, audio.Voices);
        Assert.Equal(0, view.SaveCount);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Comparing_a_configured_model_preserves_the_saved_default_and_only_apply_changes_the_draft() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var editor = view.Editor;
        var saved = view.SelectedProvider!.DefaultModel;
        editor.Model.SuggestedModels = ["configured"];
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));

        Assert.Contains(saved, cut.Find("[data-testid='providers-stored-default']").TextContent, StringComparison.Ordinal);
        await Tab(cut, ProviderEditorSection.Runtime);
        await cut.Find("[data-testid='providers-default-model-select']").ChangeAsync(new() { Value = "configured" });
        var preview = cut.Find("[data-testid='providers-default-preview']").TextContent;
        Assert.Contains(saved, preview, StringComparison.Ordinal);
        Assert.Contains("configured", preview, StringComparison.Ordinal);
        Assert.Equal(saved, editor.Model.DefaultModel);
        Assert.False(editor.Context.IsModified());
        await cut.Find("[data-testid='providers-default-apply']").ClickAsync();

        Assert.True(editor.Context.IsModified(new FieldIdentifier(editor.Model, nameof(editor.Model.DefaultModel))));
        Assert.Equal("configured", editor.Model.DefaultModel);
        Assert.Equal(saved, view.SelectedProvider!.DefaultModel);
        Assert.Equal(0, view.SaveCount);
        Assert.Empty(cut.FindAll("[data-testid='providers-default-preview']"));
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Public_replacement_is_scoped_to_the_catalog_and_endpoint_and_never_applies_a_retiring_choice() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var model = view.Editor.Model;
        model.Kind = ProviderKind.OpenAi;
        model.Purpose = ProviderProfilePurpose.Chat;
        model.IsPrivateProvider = false;
        model.BaseUrl = "https://api.openai.com/v1";
        model.DefaultModel = "current";
        model.SuggestedModels = ["retiring", "candidate"];
        var catalog = new ProviderLifecycleSnapshot("test", (_, _, _) => null) {
            FindPublic = (operation, id) => operation == AgentProviderOperationKind.CompleteChat && id is "current" or "retiring"
                ? new ModelRetirement(new(2027, 1, 6), "candidate", "Catalog notice") : null
        };
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view).Add(c => c.Lifecycle, catalog));

        Assert.Contains("Catalog notice", cut.Find("[data-testid='providers-model-retirement']").TextContent, StringComparison.Ordinal);
        await cut.Find("[data-testid='providers-default-model-select']").ChangeAsync(new() { Value = "retiring" });
        Assert.Empty(cut.FindAll("[data-testid='providers-default-apply']"));
        await cut.Find("[data-testid='providers-default-model-select']").ChangeAsync(new() { Value = "candidate" });
        Assert.NotNull(cut.Find("[data-testid='providers-default-apply']"));

        cut.Find("[data-testid='providers-base-url-input']").Input("https://local.example/v1");
        Assert.Empty(cut.FindAll("[data-testid='providers-model-retirement']"));
        await Tab(cut, ProviderEditorSection.Runtime);
        Assert.Empty(cut.FindAll("[data-testid='providers-default-preview']"));
        Assert.Equal("current", model.DefaultModel);
        Assert.Equal(0, view.SaveCount);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Discovered_openai_native_route_is_selectable_without_replacing_the_default_chat_model() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var editor = view.Editor;
        editor.Model.Kind = ProviderKind.OpenAi;
        editor.Model.Purpose = ProviderProfilePurpose.Chat;
        editor.Model.BaseUrl = "https://api.openai.com/v1";
        editor.Model.DefaultModel = "chat";
        editor.Model.SuggestedModels = ["chat", OpenAiModelIds.Gpt6Luna];
        editor.Model.ConfigurationJson = "{}";
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await Tab(cut, ProviderEditorSection.Runtime);
        Assert.NotNull(cut.Find("[data-testid='providers-load-models']"));
        await cut.Find("[data-testid='provider-runtime-tab-decisions']").ClickAsync();
        await cut.Find("[data-testid='providers-decision-suggestion']").ClickAsync();
        Assert.Empty(DecisionModelPolicy.Read(editor.Model.ConfigurationJson));
        await cut.Find("[data-testid='providers-decision-enable']").ClickAsync();
        var binding = Assert.Single(DecisionModelPolicy.Read(editor.Model.ConfigurationJson));
        Assert.Equal(DecisionProtocol.OpenAI, binding.Protocol);
        Assert.Equal(OpenAiModelIds.Gpt6Luna, binding.Model);
        Assert.Equal("chat", editor.Model.DefaultModel);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Runtime_controls_require_explicit_decision_approval_and_preserve_other_provider_settings() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var editor = view.Editor;
        editor.Model.Kind = ProviderKind.Ollama;
        editor.Model.Purpose = ProviderProfilePurpose.Chat;
        editor.Model.BaseUrl = "http://127.0.0.1:11434";
        editor.Model.DefaultModel = "native";
        editor.Model.SuggestedModels = ["native", "other"];
        editor.DetectedDecisionModels = ["native"];
        editor.Model.ConfigurationJson = """{"otherSetting":42}""";
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await Tab(cut, ProviderEditorSection.Runtime);
        await cut.Find("[data-testid='provider-runtime-tab-decisions']").ClickAsync();
        Assert.Contains("native (detected)", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(DecisionModelPolicy.Read(editor.Model.ConfigurationJson));
        await cut.Find("[data-testid='providers-decision-enable']").ClickAsync();
        var binding = Assert.Single(DecisionModelPolicy.Read(editor.Model.ConfigurationJson));
        Assert.Equal(new DecisionModelBinding("native", DecisionProtocol.Ollama, editor.Model.BaseUrl), binding);
        await cut.Find("[data-testid='providers-decision-local']").ClickAsync();
        await cut.Find("[data-testid='providers-decision-images']").ClickAsync();
        Assert.Equal(binding with { LocalOnly = true, SupportsImages = true }, Assert.Single(DecisionModelPolicy.Read(editor.Model.ConfigurationJson)));
        await Tab(cut, ProviderEditorSection.Connection);
        await Tab(cut, ProviderEditorSection.Runtime);
        Assert.Equal("true", cut.Find("[data-testid='provider-runtime-tab-decisions']").GetAttribute("aria-selected"));
        await cut.Find("[data-testid='providers-decision-remove']").ClickAsync();
        Assert.Equal("""{"otherSetting":42}""", editor.Model.ConfigurationJson);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Recovery_review_labels_its_current_basis_without_disclosing_private_settings_or_raw_secret_values() {
        using var context = Context();
        var current = new ProviderProfileEditorModel {
            Id = Guid.NewGuid(), ExpectedConcurrencyToken = Guid.NewGuid(), Name = "Saved peer",
            ApiKeyEnvironmentVariable = "private-secret-value", ConfigurationJson = "{\"ownedExtension\":\"private-saved-value\"}"
        };
        var local = ProviderEditorDraft.Copy(current);
        local.Name = "Retained local";
        local.ConfigurationJson = "{\"ownedExtension\":\"private-local-value\"}";
        var review = new ProviderRecoveryReview(local, current);
        var cut = context.Render<ProviderRecoveryReviewSurface>(parameters => parameters.Add(component => component.Review, review));
        Assert.Contains("Saved peer", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Retained local", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("private-secret-value", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("private-saved-value", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("private-local-value", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Additional settings changed: ownedExtension", cut.Markup, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("label"), label => label.TextContent.Contains("Keep my complete draft against this reviewed version", StringComparison.Ordinal));
        Assert.False(review.CanApply);
        await cut.Find("input[type='checkbox']").ChangeAsync(new() { Value = true });
        Assert.True(review.CanApply);
        await context.DisposeRenderedComponentsAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Settings_review_distinguishes_changed_private_configuration_without_projecting_its_values(bool incomplete) {
        using var context = Context();
        var original = new ProviderProfileEditorModel { Id = Guid.NewGuid(), ConfigurationJson = "{\"ownedExtension\":\"private-original\"}", ApiKeyEnvironmentVariable = "private-original-secret-value" };
        var local = ProviderEditorDraft.Copy(original);
        local.ConfigurationJson = incomplete ? "{unfinished" : original.ConfigurationJson;
        var current = ProviderEditorDraft.Copy(original);
        current.ExpectedConcurrencyToken = Guid.NewGuid();
        current.ConfigurationJson = "{\"ownedExtension\":\"private-current\"}";
        current.ApiKeyEnvironmentVariable = "private-current-secret-value";
        var review = new ProviderEditorComparison(original, local, current, incomplete);
        var cut = context.Render<ProviderComparisonSurface>(p => p.Add(c => c.Review, review));
        Assert.Contains("Additional settings changed: ownedExtension", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("private-original", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("private-current", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("invalid reference retained privately", cut.Markup, StringComparison.Ordinal);
        Assert.False(review.CanApply);
        if (incomplete) {
            Assert.Single(cut.FindAll("label"), label => label.TextContent.Contains("Keep my unfinished provider settings locally", StringComparison.Ordinal));
        }
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Pending_tag_survives_section_changes_without_becoming_a_saved_tag() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        cut.Find("[data-testid='providers-tags-input']").Input("unfinished 東京");
        await Tab(cut, ProviderEditorSection.Runtime);
        await Tab(cut, ProviderEditorSection.Connection);
        Assert.Equal("unfinished 東京", cut.Find("[data-testid='providers-tags-input']").GetAttribute("value"));
        Assert.Equal("unfinished 東京", view.Editor.PendingTag);
        Assert.DoesNotContain("unfinished 東京", view.Editor.Model.Tags);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Six_tabs_and_actual_children_share_one_context_and_immediate_draft() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        var editor = view.Editor;
        Assert.Equal(6, cut.FindAll("[role='tab'][data-testid^='provider-editor-tab-']").Count);
        cut.Find("[data-testid='providers-name-input']").Input("Žluťoučký 東京 🧭");
        cut.Find("[data-testid='providers-model-input']").Input("raw-model");
        await Tab(cut, ProviderEditorSection.Runtime);
        await cut.Find("[data-testid='provider-runtime-tab-advanced']").ClickAsync();
        cut.Find("[data-testid='providers-config-json']").Input("{\"extension\": [1,2]}");
        cut.Find("[data-testid='providers-notes']").Input("Unblurred notes");
        await cut.Find("[data-testid='provider-runtime-tab-runtime']").ClickAsync();
        cut.Find("[data-testid='providers-suggested-models']").Input("one\ntwo,");
        foreach (var section in ProviderEditorSections.All) {
            await Tab(cut, section.Section);
            Assert.All(cut.FindComponents<EditForm>(), form => Assert.Same(editor.Context, form.Instance.EditContext));
            Assert.Same(editor, view.Editor);
        }
        Assert.Equal("Žluťoučký 東京 🧭", editor.Model.Name);
        Assert.Equal("raw-model", editor.Model.DefaultModel);
        Assert.Equal("Unblurred notes", editor.Model.Notes);
        Assert.Equal(["one", "two"], editor.Model.SuggestedModels);
        Assert.Equal("one\ntwo,", editor.SuggestedModelsText);
        Assert.Single(cut.FindComponents<ProviderModelPricingEditor>());
        Assert.Single(cut.FindComponents<ProviderThinkingSurface>());
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Invalid_json_and_numeric_text_survive_tabs_and_block_save() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await Tab(cut, ProviderEditorSection.Prices);
        cut.Find("[data-testid='provider-pricing-input-0']").Input("1e-");
        Assert.Equal(1.25m, view.Editor.Model.ModelPrices[0].InputPerMillionTokensUsd);
        await Tab(cut, ProviderEditorSection.Runtime);
        await cut.Find("[data-testid='provider-runtime-tab-advanced']").ClickAsync();
        cut.Find("[data-testid='providers-config-json']").Input("{unclosed");
        await Tab(cut, ProviderEditorSection.Thinking);
        await Tab(cut, ProviderEditorSection.Prices);
        Assert.Equal("1e-", cut.Find("[data-testid='provider-pricing-input-0']").GetAttribute("value"));
        await cut.InvokeAsync(async () => Assert.False(await view.Editor.ValidateAsync()));
        await cut.InvokeAsync(() => view.ExecuteAsync(new(Target(view), ProviderEditorAction.Save)));
        Assert.Equal(0, view.SaveCount);
        Assert.Equal("{unclosed", view.Editor.Model.ConfigurationJson);
        cut.Find("[data-testid='provider-pricing-input-0']").Input("0");
        await Tab(cut, ProviderEditorSection.Runtime);
        await cut.Find("[data-testid='provider-runtime-tab-advanced']").ClickAsync();
        cut.Find("[data-testid='providers-config-json']").Input("{}");
        await cut.InvokeAsync(async () => Assert.True(await view.Editor.ValidateAsync()));
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Price_raw_state_follows_row_identity_through_removal_and_rename() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        view.Editor.Model.ModelPrices.Add(new() { Model = "second", InputPerMillionTokensUsd = 8m });
        var second = view.Editor.Model.ModelPrices[1];
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await Tab(cut, ProviderEditorSection.Prices);
        cut.Find("[data-testid='provider-pricing-input-1']").Input("invalid");
        await cut.Find("[data-testid='provider-pricing-row-0'] button").ClickAsync();
        await cut.Find("[data-testid='destructive-action-confirm']").ClickAsync();
        Assert.Same(second, Assert.Single(view.Editor.Model.ModelPrices));
        Assert.Equal("invalid", cut.Find("[data-testid='provider-pricing-input-0']").GetAttribute("value"));
        cut.Find("[data-testid='provider-pricing-model-0']").Input("renamed-second");
        Assert.Equal("renamed-second", second.Model);
        Assert.Equal(8m, second.InputPerMillionTokensUsd);
        await cut.Find("[data-testid='provider-pricing-row-0'] button").ClickAsync();
        await cut.Find("[data-testid='destructive-action-confirm']").ClickAsync();
        Assert.Empty(view.Editor.Context.GetValidationMessages());
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Every_rate_and_missing_value_remains_editable_before_blur() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await Tab(cut, ProviderEditorSection.Prices);
        var price = view.Editor.Model.ModelPrices[0];
        (string Field, Func<decimal?> Value)[] rates = [
            ("input", () => price.InputPerMillionTokensUsd), ("cached", () => price.CachedInputPerMillionTokensUsd),
            ("cache-write", () => price.CacheWritePerMillionTokensUsd), ("output", () => price.OutputPerMillionTokensUsd),
            ("image-input", () => price.ImageInputPerMillionTokensUsd), ("cached-image-input", () => price.CachedImageInputPerMillionTokensUsd),
            ("long-input", () => price.LongContextInputPerMillionTokensUsd), ("long-cached", () => price.LongContextCachedInputPerMillionTokensUsd),
            ("long-cache-write", () => price.LongContextCacheWritePerMillionTokensUsd), ("long-output", () => price.LongContextOutputPerMillionTokensUsd)
        ];
        foreach (var (field, value) in rates) {
            cut.Find($"[data-testid='provider-pricing-{field}-0']").Input("12.345");
            Assert.Equal(12.345m, value());
            cut.Find($"[data-testid='provider-pricing-{field}-0']").Input(string.Empty);
            if (field is "input" or "cached" or "output") {
                await cut.InvokeAsync(async () => Assert.False(await view.Editor.ValidateAsync()));
                Assert.Equal(12.345m, value());
                cut.Find($"[data-testid='provider-pricing-{field}-0']").Input("0");
            } else {
                Assert.Null(value());
            }
        }
        cut.Find("[data-testid='provider-pricing-long-threshold-0']").Input("123456");
        Assert.Equal(123456, price.LongContextThresholdTokens);
        Assert.Contains("unpriced-model", cut.Find("[data-testid='provider-pricing-table']").TextContent);
        await context.DisposeRenderedComponentsAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Thinking_cancel_or_origin_change_cannot_mutate_configuration(bool changeOrigin) {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await Tab(cut, ProviderEditorSection.Thinking);
        cut.Find("[data-testid='provider-thinking-search']").Input("qwen3:8b");
        await cut.Find("button[aria-label='Edit thinking for qwen3:8b']").ClickAsync();
        var original = view.Editor.Model.ConfigurationJson;
        cut.Find("[data-testid='thinking-automatic']").Change(false);
        if (changeOrigin) {
            await cut.InvokeAsync(() => {
                view.Editor.Model.ConfigurationJson = "{}";
                view.Editor.Notify(nameof(view.Editor.Model.ConfigurationJson));
                view.Editor.Model.ConfigurationJson = original;
                view.Editor.Notify(nameof(view.Editor.Model.ConfigurationJson));
            });
            await cut.Find("[data-testid='thinking-apply']").ClickAsync();
            Assert.Contains("changed", cut.Find("[data-testid='thinking-edit-error']").TextContent);
        } else {
            await cut.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").ClickAsync();
        }
        Assert.Equal(original, view.Editor.Model.ConfigurationJson);
        Assert.Equal(original, view.ReadSaved(view.State.ProviderId!.Value).ConfigurationJson);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Thinking_apply_is_draft_only_and_preserves_unknown_extensions() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var original = view.ReadSaved(view.State.ProviderId!.Value).ConfigurationJson;
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        await Tab(cut, ProviderEditorSection.Thinking);
        cut.Find("[data-testid='provider-thinking-search']").Input("qwen3:8b");
        await cut.Find("button[aria-label='Edit thinking for qwen3:8b']").ClickAsync();
        cut.Find("[data-testid='thinking-automatic']").Change(false);
        cut.Find("[data-testid='thinking-supported']").Change(false);
        await cut.Find("[data-testid='thinking-apply']").ClickAsync();
        Assert.Equal(AgentThinkingEffortSupportStatus.Unsupported, Assert.Single(ProviderModelThinkingConfiguration.Read(view.Editor.Model.ConfigurationJson)).Status);
        Assert.Contains("customExtension", view.Editor.Model.ConfigurationJson);
        Assert.Equal(original, view.ReadSaved(view.State.ProviderId!.Value).ConfigurationJson);
        Assert.Equal(0, view.SaveCount);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Retired_input_and_action_cannot_modify_reacquired_target_or_second_editor() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var other = new ProviderScenarioSession();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        var second = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, other));
        var staleName = cut.FindComponents<TextInput>().Single(box => box.FindAll("[data-testid='providers-name-input']").Count == 1).Instance.ValueChanged;
        var target = Target(view);
        var id = view.State.ProviderId!.Value;
        await view.SelectAsync(view.Providers[1].Id);
        await view.SelectAsync(id);
        cut.Render();
        var expected = view.Editor.Model.Name;
        await cut.InvokeAsync(() => staleName.InvokeAsync("Late input"));
        await cut.InvokeAsync(() => view.ExecuteAsync(new(target, ProviderEditorAction.Save)));
        Assert.Equal(expected, view.Editor.Model.Name);
        Assert.Equal(expected, other.Editor.Model.Name);
        Assert.Equal(0, view.SaveCount);
        Assert.NotSame(view.Editor.Context, other.Editor.Context);
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Disposed_renderer_rejects_retained_input_and_thinking_callbacks() {
        using var context = Context();
        var view = new ProviderScenarioSession();
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        var name = view.Editor.Model.Name;
        var configuration = view.Editor.Model.ConfigurationJson;
        var input = cut.FindComponents<TextInput>().Single(box => box.FindAll("[data-testid='providers-name-input']").Count == 1).Instance.ValueChanged;
        await Tab(cut, ProviderEditorSection.Thinking);
        cut.Find("[data-testid='provider-thinking-search']").Input("qwen3:8b");
        await cut.Find("button[aria-label='Edit thinking for qwen3:8b']").ClickAsync();
        cut.Find("[data-testid='thinking-automatic']").Change(false);
        cut.Find("[data-testid='thinking-supported']").Change(false);
        var apply = cut.FindComponents<Button>().Single(button => button.FindAll("[data-testid='thinking-apply']").Count == 1).Instance.Click;
        await context.DisposeRenderedComponentsAsync();
        await cut.InvokeAsync(() => input.InvokeAsync("Disposed input"));
        await cut.InvokeAsync(() => apply.InvokeAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        Assert.Equal(name, view.Editor.Model.Name);
        Assert.Equal(configuration, view.Editor.Model.ConfigurationJson);
        Assert.Equal(0, view.SaveCount);
    }

    [Theory]
    [InlineData(ProviderScenario.Loading)]
    [InlineData(ProviderScenario.Empty)]
    [InlineData(ProviderScenario.Large)]
    [InlineData(ProviderScenario.Missing)]
    [InlineData(ProviderScenario.PartialSecrets)]
    [InlineData(ProviderScenario.ReadOnly)]
    [InlineData(ProviderScenario.Warning)]
    [InlineData(ProviderScenario.Unknown)]
    public async Task Fixture_states_render_real_surface_with_explicit_restrictions(ProviderScenario scenario) {
        using var context = Context();
        var view = new ProviderScenarioSession(scenario);
        var cut = context.Render<ProviderProfilesSurface>(p => p.Add(c => c.View, view));
        Assert.Single(cut.FindAll("[data-testid='agents-provider-profiles-panel']"));
        if (scenario == ProviderScenario.ReadOnly) {
            Assert.Empty(cut.FindAll("[data-testid='providers-save']"));
            Assert.Empty(cut.FindAll("button[aria-label^='Edit thinking for ' ]"));
            Assert.Contains("Shared qwen3:8b", cut.Markup);
        }
        if (scenario == ProviderScenario.PartialSecrets) {
            Assert.Single(cut.FindAll("[data-testid='providers-secret-warning']"));
            Assert.True(view.CanEdit);
        }
        if (scenario is ProviderScenario.Missing or ProviderScenario.Loading) {
            await cut.InvokeAsync(view.RefreshAsync);
            cut.Render();
            Assert.True(view.CanEdit);
        }
        if (scenario is ProviderScenario.Unknown or ProviderScenario.Warning) {
            Assert.True(view.WritesBlocked);
        }
        await context.DisposeRenderedComponentsAsync();
    }

    [Fact]
    public async Task Held_save_captures_all_fields_without_overwriting_later_typing() {
        var view = new ProviderScenarioSession(ProviderScenario.Held);
        var target = Target(view);
        view.Editor.Model.Name = "Captured";
        var save = view.ExecuteAsync(new(target, ProviderEditorAction.Save));
        Assert.True(view.IsBusy);
        view.Editor.Model.Name = "Later typing";
        view.Release();
        await save;
        Assert.Equal("Captured", view.ReadSaved(target.ProviderId!.Value).Name);
        Assert.Equal("Later typing", view.Editor.Model.Name);
        Assert.False(view.IsBusy);
    }

    private static ProviderEditorTarget Target(ProviderScenarioSession view) => new(view.State.ProviderId, view.Activation, view.Editor.Context);
    private static Task Tab(IRenderedComponent<ProviderProfilesSurface> cut, ProviderEditorSection section) =>
        cut.Find($"[data-testid='provider-editor-tab-{ProviderEditorSections.Token(section)}']").ClickAsync();
    private static BunitContext Context() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        return context;
    }
}
