using Bunit;
using CanDoItAll.AgentFramework.Llm.SimpleChats.UI;
using CanDoItAll.AgentFramework.UiSandbox;
using CanDoItAll.Components.BaseLib;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.LlmChats;

public sealed class DefinitionEditorSurfaceTests {
    [Fact]
    public async Task Voice_requires_opt_in_and_preserves_the_explicit_service_and_delivery_mode() {
        using var context = CreateContext();
        var realtime = new DefinitionMicrophoneOption(Guid.NewGuid(), "Realtime", new(Guid.NewGuid(), DefinitionMicrophoneKind.OpenAiRealtime, "live"), "");
        var local = new DefinitionMicrophoneOption(Guid.NewGuid(), "Local", new(Guid.NewGuid(), DefinitionMicrophoneKind.VoiceHttp, "other"), "");
        var presentation = DefinitionEditorSandboxFixture.Create(DefinitionEditorScenario.Existing) with {
            Microphones = [realtime, local], WorkspaceAutoSend = true
        };
        var intents = new List<DefinitionEditorIntent>();
        var cut = context.Render<LlmChatDefinitionEditorSurface>(p => p.Add(x => x.Presentation, presentation)
            .Add(x => x.Intent, value => intents.Add(value)));
        await cut.Find("[data-testid='llm-chat-definition-tab-voice']").ClickAsync();
        var enable = cut.Find("[data-testid='llm-chat-definition-voice-enabled']");
        Assert.False(enable.HasAttribute("checked"));
        Assert.Empty(intents);
        await enable.ChangeAsync(true);
        Assert.Equal(realtime.Service, intents.Last().Submission!.Voice.Service);
        await cut.Find("[data-testid='llm-chat-definition-voice-service']").ChangeAsync(local.Key.ToString());
        await cut.Find("[data-testid='llm-chat-definition-voice-language']").ChangeAsync("cs");
        await cut.Find("[data-testid='llm-chat-definition-voice-auto-send']").ChangeAsync("false");
        await cut.Find("[data-testid='llm-chat-definition-editor-save']").ClickAsync();
        var saved = Assert.Single(intents, item => item.Action == DefinitionEditorAction.Save).Submission!;
        Assert.Equal(new DefinitionVoiceChoice(true, local.Service, "cs", false), saved.Voice);
        var original = presentation.Source!;
        Assert.False(DefinitionEditorComparison.Same(original, saved));
        var comparison = new DefinitionEditorComparison(original, saved, original with { Voice = new(true, realtime.Service) });
        Assert.False(comparison.IsResolved);
        comparison.Voice.UseLocal();
        Assert.Equal(saved.Voice, comparison.Apply().Voice);
    }

    [Theory]
    [InlineData(DefinitionEditorScenario.Loading)]
    [InlineData(DefinitionEditorScenario.Denied)]
    [InlineData(DefinitionEditorScenario.New)]
    [InlineData(DefinitionEditorScenario.Existing)]
    [InlineData(DefinitionEditorScenario.ProviderPartial)]
    [InlineData(DefinitionEditorScenario.Validation)]
    [InlineData(DefinitionEditorScenario.Conflict)]
    [InlineData(DefinitionEditorScenario.Adversarial)]
    public void Surface_renders_all_scenarios_without_feature_services(DefinitionEditorScenario scenario) {
        using var context = CreateContext();
        var presentation = DefinitionEditorSandboxFixture.Create(scenario);
        var cut = context.Render<LlmChatDefinitionEditorSurface>(p => p.Add(x => x.Presentation, presentation));
        Assert.NotNull(cut.Find("[data-testid='llm-chat-definition-editor-dialog']"));
        Assert.Empty(cut.FindAll("#editor-injected"));
        if (presentation.Source is not null) {
            Assert.Equal(presentation.Source.Name, cut.Find("[data-testid='llm-chat-definition-name']").GetAttribute("value"));
            cut.Find("[data-testid='llm-chat-definition-tab-runtime']").Click();
            Assert.Equal(presentation.Source.SystemPrompt, cut.Find("[data-testid='llm-chat-definition-system-prompt']").GetAttribute("value"));
            if (scenario == DefinitionEditorScenario.ProviderPartial) {
                Assert.Contains(presentation.ProviderError, cut.Markup, StringComparison.Ordinal);
            }
        } else {
            Assert.Empty(cut.FindAll("[data-testid='llm-chat-definition-editor-save']"));
        }
    }

    [Fact]
    public void Local_draft_survives_provider_state_change_and_save_emits_one_immutable_snapshot() {
        using var context = CreateContext();
        var presentation = DefinitionEditorSandboxFixture.Create(DefinitionEditorScenario.Existing);
        var intents = new List<DefinitionEditorIntent>();
        var cut = context.Render<LlmChatDefinitionEditorSurface>(p => p.Add(x => x.Presentation, presentation).Add(x => x.Intent, value => intents.Add(value)));
        cut.Find("[data-testid='llm-chat-definition-name']").Change("Edited name");
        cut.Render(p => p.Add(x => x.Presentation, presentation with { ProvidersUnavailable = true }));
        cut.Find("[data-testid='llm-chat-definition-editor-save']").Click();
        Assert.Equal([DefinitionEditorAction.DraftChanged, DefinitionEditorAction.Save], intents.Select(intent => intent.Action));
        var saved = intents[1];
        Assert.Equal("Edited name", saved.Submission!.Name);
        cut.Find("[data-testid='llm-chat-definition-name']").Change("Later name");
        Assert.Equal("Edited name", saved.Submission.Name);
        Assert.NotEqual("Edited name", presentation.Source!.Name);
    }

    [Fact]
    public void Status_reload_and_cancel_emit_typed_actions_without_mutations() {
        using var context = CreateContext();
        var presentation = DefinitionEditorSandboxFixture.Create(DefinitionEditorScenario.Conflict);
        var intents = new List<DefinitionEditorIntent>();
        var cut = context.Render<LlmChatDefinitionEditorSurface>(p => p.Add(x => x.Presentation, presentation).Add(x => x.Intent, value => intents.Add(value)));
        cut.Find("[data-testid='llm-chat-definition-status-active']").Click();
        cut.Find("[data-testid='llm-chat-definition-editor-reload']").Click();
        cut.Find("[data-testid='llm-chat-definition-editor-cancel']").Click();
        Assert.Equal([DefinitionEditorAction.ChangeStatus, DefinitionEditorAction.Reload, DefinitionEditorAction.Cancel], intents.Select(intent => intent.Action));
        Assert.Equal(LlmChatDefinitionStatusFilter.Active, intents[0].Status);
        Assert.All(intents, intent => Assert.Equal(presentation.Generation, intent.Generation));
    }

    [Fact]
    public void Decision_form_requires_approved_routes_and_keeps_an_independent_threshold_in_the_draft() {
        using var context = CreateContext();
        var original = DefinitionEditorSandboxFixture.Create(DefinitionEditorScenario.Existing);
        var provider = original.Providers.Single() with { Decisions = [new("review", DefinitionDecisionProtocol.Ollama)] };
        var presentation = original with { Providers = [provider] };
        var intents = new List<DefinitionEditorIntent>();
        var cut = context.Render<LlmChatDefinitionEditorSurface>(p => p.Add(x => x.Presentation, presentation)
            .Add(x => x.Intent, value => intents.Add(value)));
        cut.Find("[data-testid='llm-chat-definition-tab-runtime']").Click();
        cut.Find("[data-testid='llm-chat-definition-mode']").Change("Decision");
        Assert.Empty(cut.FindAll("[data-testid='llm-chat-definition-thinking-effort']"));
        Assert.Empty(cut.FindAll("[data-testid='llm-chat-definition-temperature']"));
        Assert.NotNull(cut.Find("[data-testid='llm-chat-definition-question']"));
        cut.Find("[data-testid='llm-chat-definition-threshold']").Input("0.83");
        cut.Find("[data-testid='llm-chat-definition-tab-output']").Click();
        Assert.Empty(cut.FindAll("[data-testid='llm-chat-definition-response-format']"));
        cut.Find("[data-testid='llm-chat-definition-editor-save']").Click();
        var saved = Assert.Single(intents, item => item.Action == DefinitionEditorAction.Save).Submission!;
        Assert.Equal(DefinitionEditorMode.Decision, saved.Mode);
        Assert.Equal(DefinitionDecisionProtocol.Ollama, saved.Protocol);
        Assert.Equal("review", saved.Model);
        Assert.Equal("0.83", saved.Threshold);
        Assert.False(DefinitionEditorComparison.Same(saved, saved with { Threshold = "0.5" }));
        Assert.True(DefinitionEditorComparison.Same(saved,
            new DefinitionEditorComparison(original.Source!, saved, original.Source!).Apply()));
    }

    private static BunitContext CreateContext() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        return context;
    }
}
