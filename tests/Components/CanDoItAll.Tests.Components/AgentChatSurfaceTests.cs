using Bunit;
using CanDoItAll.AgentFramework.UI.Chat;
using CanDoItAll.AgentFramework.UiSandbox;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Conversations.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class AgentChatSurfaceTests {
    [Fact]
    public async Task Focused_details_preserve_the_composer_and_close_when_the_thread_changes() {
        using var context = Context();
        var fixture = new AgentChatSandboxFixture();
        fixture.SetScenario(AgentChatScenario.Focused);
        var intents = new List<ChatWorkspaceIntent>();
        var presentation = fixture.Presentation with { DraftPrompt = "Unsent work", ComposerKey = 42 };
        var cut = context.Render<AgentChatSurface>(p => p.Add(x => x.Presentation, presentation)
            .Add(x => x.Navigation, fixture.Navigation).Add(x => x.Intent, value => intents.Add(value)));
        var composer = cut.FindComponent<ConversationPromptTextArea>().Instance;
        Assert.Empty(cut.FindAll("[data-testid='chat-conversation-details-dialog']"));
        await cut.Find("[data-testid='chat-conversation-details']").ClickAsync();
        Assert.Single(cut.FindAll("[data-testid='chat-conversation-details-dialog']"));
        Assert.Same(composer, cut.FindComponent<ConversationPromptTextArea>().Instance);
        Assert.Equal("Unsent work", composer.Value);
        Assert.Empty(intents);
        await cut.InvokeAsync(() => cut.FindComponent<Dialog>().Instance.OnClose.InvokeAsync());
        Assert.Same(composer, cut.FindComponent<ConversationPromptTextArea>().Instance);
        await cut.Find("[data-testid='chat-conversation-details']").ClickAsync();
        cut.Render(p => p.Add(x => x.Presentation, presentation with { Session = new(Guid.NewGuid(), "Other thread") }));
        Assert.Empty(cut.FindAll("[data-testid='chat-conversation-details-dialog']"));
    }

    [Fact]
    public void Compact_chat_keeps_pending_approval_actions_in_the_primary_surface() {
        using var context = Context();
        var fixture = new AgentChatSandboxFixture();
        fixture.SetScenario(AgentChatScenario.Approvals);
        var cut = context.Render<ChatWorkspaceSurface>(p => p.Add(x => x.Presentation, fixture.Presentation).Add(x => x.Compact, true));
        Assert.NotEmpty(cut.FindAll("[data-testid='chat-approval-approve-fixture-read']"));
        Assert.NotEmpty(cut.FindAll("[data-testid='chat-reject-button']"));
        Assert.Empty(cut.FindAll("[data-testid='chat-conversation-details-dialog']"));
    }

    [Theory]
    [InlineData(AgentChatScenario.Loading)]
    [InlineData(AgentChatScenario.NoAgents)]
    [InlineData(AgentChatScenario.MissingAgent)]
    [InlineData(AgentChatScenario.Threads)]
    [InlineData(AgentChatScenario.Transcript)]
    [InlineData(AgentChatScenario.Executing)]
    [InlineData(AgentChatScenario.Approvals)]
    [InlineData(AgentChatScenario.Attachments)]
    [InlineData(AgentChatScenario.Voice)]
    [InlineData(AgentChatScenario.Focused)]
    [InlineData(AgentChatScenario.Failed)]
    [InlineData(AgentChatScenario.Adversarial)]
    public void Every_scenario_renders_without_feature_services_and_keeps_product_content(AgentChatScenario scenario) {
        using var context = Context();
        var fixture = new AgentChatSandboxFixture();
        fixture.SetScenario(scenario);
        var cut = context.Render<AgentChatSurface>(p => p.Add(x => x.Presentation, fixture.Presentation).Add(x => x.Navigation, fixture.Navigation));
        Assert.Single(cut.FindAll("[data-testid='agents-chat-panel']"));
        if (scenario == AgentChatScenario.MissingAgent) {
            Assert.Contains(fixture.Navigation.ErrorMessage, cut.Markup, StringComparison.Ordinal);
            Assert.Empty(cut.FindComponents<ChatWorkspaceSurface>());
            return;
        }
        Assert.Single(cut.FindComponents<ChatWorkspaceSurface>());
        if (scenario == AgentChatScenario.Focused) {
            Assert.Empty(cut.FindAll(".agents-chat-left-rail"));
        }
        if (scenario == AgentChatScenario.Adversarial) {
            Assert.Empty(cut.FindAll("script"));
            Assert.Contains(fixture.Presentation.Messages[^1].Content, cut.Find("[data-testid='agents-chat-panel']").TextContent, StringComparison.Ordinal);
        }
        if (scenario == AgentChatScenario.Attachments) {
            Assert.All(fixture.Presentation.Attachments, path => Assert.Contains(path, cut.Markup, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Approval_choices_are_typed_complete_and_reset_on_target_replacement() {
        using var context = Context();
        var fixture = new AgentChatSandboxFixture();
        fixture.SetScenario(AgentChatScenario.Approvals);
        var intents = new List<ChatWorkspaceIntent>();
        var cut = context.Render<ChatWorkspaceSurface>(p => p.Add(x => x.Presentation, fixture.Presentation).Add(x => x.Intent, value => intents.Add(value)));
        cut.Find("[data-testid='chat-approval-approve-fixture-read']").Click();
        Assert.Empty(intents);
        cut.Find("[data-testid='chat-approval-reject-fixture-write']").Click();
        cut.Find("[data-testid='chat-submit-approval-decisions-button']").Click();
        var intent = Assert.Single(intents);
        Assert.Equal(ChatWorkspaceAction.Approvals, intent.Action);
        Assert.Collection(intent.Decisions,
            item => Assert.Equal(new("fixture-read", true), item),
            item => Assert.Equal(new("fixture-write", false), item));
        cut.Render(p => p.Add(x => x.Presentation, fixture.Presentation with { Revision = fixture.Presentation.Revision + 1 }));
        Assert.True(cut.Find("[data-testid='chat-submit-approval-decisions-button']").HasAttribute("disabled"));
    }

    [Fact]
    public void Voice_attachment_and_execution_buttons_emit_one_typed_intent_each() {
        using var context = Context();
        var fixture = new AgentChatSandboxFixture();
        var intents = new List<ChatWorkspaceIntent>();
        var cut = context.Render<ChatWorkspaceSurface>(p => p.Add(x => x.Presentation, fixture.Presentation).Add(x => x.Intent, value => intents.Add(value)));
        foreach (var (testId, action) in new[] {
            ("chat-attachment-button", ChatWorkspaceAction.AttachArtifacts),
            ("chat-voice-mode-button", ChatWorkspaceAction.VoiceModeChanged),
            ("chat-voice-record-button", ChatWorkspaceAction.ToggleRecording),
            ("chat-voice-speak-button", ChatWorkspaceAction.SpeakLatest)
        }) {
            intents.Clear();
            cut.Find($"[data-testid='{testId}']").Click();
            Assert.Equal(action, Assert.Single(intents).Action);
        }
        fixture.SetScenario(AgentChatScenario.Executing);
        cut.Render(p => p.Add(x => x.Presentation, fixture.Presentation));
        intents.Clear();
        cut.Find("[data-testid='chat-execution-entry']").Click();
        Assert.Equal(fixture.Presentation.ExecutionSteps[0].Id, Assert.Single(intents).EntryId);
        intents.Clear();
        cut.Find("[data-testid='chat-execution-history']").Click();
        Assert.Equal(ChatWorkspaceAction.ExecutionHistory, Assert.Single(intents).Action);
    }

    [Fact]
    public void Live_capture_keeps_the_draft_separate_from_transcription_and_exposes_stop_and_cancel() {
        using var context = Context();
        var intents = new List<ChatWorkspaceIntent>();
        var state = new AgentChatSandboxFixture().Presentation with {
            DraftPrompt = "Existing draft",
            IsVoiceRecording = true,
            IsVoiceModeEnabled = true,
            CanCancelRecording = true,
            VoiceStatusText = "Listening",
            LiveTranscript = "Hello <script>bad()</script>",
            LiveMonitorId = "live-meter"
        };
        var cut = context.Render<ChatWorkspaceSurface>(p => p.Add(x => x.Presentation, state).Add(x => x.Intent, value => intents.Add(value)));
        var composer = cut.FindComponent<ConversationPromptTextArea>().Instance;
        Assert.Equal("Listening", cut.Find("[data-testid='chat-voice-status'][role='status']").TextContent);
        Assert.Single(cut.FindAll("#live-meter meter[aria-label='Microphone level']"));
        Assert.Equal("0:00", cut.Find("#live-meter time").TextContent);
        Assert.Contains(state.LiveTranscript, cut.Find("[data-testid='chat-voice-transcript']").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("script"));
        Assert.False(cut.Find("[data-testid='chat-voice-record-button'][aria-label='Stop voice recording']").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid='chat-voice-mode-button'][aria-pressed='true']").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid='chat-voice-speak-button']").HasAttribute("disabled"));
        cut.Find("[data-testid='chat-voice-cancel-button']").Click();
        Assert.Equal(ChatWorkspaceAction.CancelRecording, Assert.Single(intents).Action);

        cut.Render(p => p.Add(x => x.Presentation, state with {
            IsVoiceRecording = false, CanCancelRecording = false, LiveMonitorId = null, VoiceStatusText = "Recording cancelled"
        }));
        Assert.Empty(cut.FindAll("[data-testid='chat-voice-transcript'], [data-testid='chat-voice-cancel-button'], #live-meter"));
        Assert.Equal("Recording cancelled", cut.Find("[data-testid='chat-voice-status']").TextContent);
        Assert.Same(composer, cut.FindComponent<ConversationPromptTextArea>().Instance);
        Assert.Equal(state.DraftPrompt, composer.Value);
    }

    [Fact]
    public void Connecting_allows_cancel_without_starting_a_second_recording_or_playback() {
        using var context = Context();
        var state = new AgentChatSandboxFixture().Presentation with {
            VoiceStatusText = "Connecting",
            IsVoiceTranscribing = true,
            CanCancelRecording = true
        };
        var cut = context.Render<ChatWorkspaceSurface>(p => p.Add(x => x.Presentation, state));
        Assert.False(cut.Find("[data-testid='chat-voice-cancel-button']").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid='chat-voice-record-button']").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid='chat-voice-speak-button']").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid='chat-voice-mode-button']").HasAttribute("disabled"));
        cut.Render(p => p.Add(x => x.Presentation, state with { VoiceStatusText = "Transcribing", CanCancelRecording = false }));
        Assert.Empty(cut.FindAll("[data-testid='chat-voice-cancel-button']"));
        Assert.True(cut.Find("[data-testid='chat-voice-record-button']").HasAttribute("disabled"));
    }

    [Fact]
    public void Full_and_focused_navigation_share_the_same_workspace_renderer() {
        using var context = Context();
        var fixture = new AgentChatSandboxFixture();
        var intents = new List<AgentChatNavigationIntent>();
        var cut = context.Render<AgentChatSurface>(p => p.Add(x => x.Presentation, fixture.Presentation)
            .Add(x => x.CatalogFilter, builder => builder.AddContent(0, "Catalog filter"))
            .Add(x => x.Navigation, fixture.Navigation).Add(x => x.NavigationIntent, value => intents.Add(value)));
        Assert.Contains("Catalog filter", cut.Find(".agents-chat-left-rail").TextContent);
        cut.Find("[data-testid='agent-switch-button']").Click();
        Assert.Equal(AgentChatNavigationAction.SwitchAgent, Assert.Single(intents).Action);
        Assert.Single(cut.FindComponents<ChatWorkspaceSurface>());
        cut.Render(p => p.Add(x => x.Navigation, fixture.Navigation with { Focused = true }));
        Assert.Single(cut.FindComponents<ChatWorkspaceSurface>());
        Assert.Empty(cut.FindAll(".agents-chat-left-rail"));
        Assert.DoesNotContain("Catalog filter", cut.Markup);
    }

    internal static BunitContext Context() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        return context;
    }
}
