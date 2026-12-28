using Bunit;
using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.UI;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using static CanDoItAll.Tests.Components.LlmChats.LlmChatConversationWorkspaceTests;

namespace CanDoItAll.Tests.Components.LlmChats;

public sealed class LlmChatConversationVoiceTests : IDisposable {
    private const string Record = "[data-testid='llm-chat-voice-record']";
    private const string Cancel = "[data-testid='llm-chat-voice-cancel-button']";
    private const string Transcript = "[data-testid='llm-chat-voice-transcript']";
    private const string Prompt = "[data-testid='llm-chat-prompt']";
    private const string Picker = "[data-testid='llm-chat-microphone-service']";
    private const string Start = "CanDoItAll.agentFramework.voice.startLiveForOwner";
    private const string Release = "CanDoItAll.agentFramework.voice.disposeOwner";
    private readonly LlmChatConversationListItem first = CreateConversation();
    private readonly LlmChatConversationListItem second = CreateConversation(Guid.NewGuid(), "Another conversation");
    private readonly StubOperationGateway operations = new();
    private readonly StubConversationGateway conversations = new();
    private readonly Microphone microphone = new();
    private readonly BunitContext context;

    public LlmChatConversationVoiceTests() {
        conversations.Voice = new(true, new() {
            IsEnabled = true, ProviderProfileId = microphone.WorkspaceProfile,
            DriverKind = AgentVoiceDriverKind.OpenAiRealtime, Model = AgentVoiceDefaults.OpenAiLiveTranscriptionModel
        });
        conversations.ListPages.Enqueue(new([first, second], null));
        conversations.TranscriptPages.Enqueue(CreateView(first, []));
        conversations.TranscriptPages.Enqueue(CreateView(second, []));
        context = CreateContext(conversations, operations);
        context.Services.AddSingleton<IProviderRuntimeProfileSource>(microphone);
        context.Services.AddSingleton<IAgentVoiceService>(microphone);
        context.Services.AddSingleton<IAgentLiveTranscriptionService>(microphone);
        context.Services.AddScoped<ChatDictationServices>();
        context.Services.AddSimpleChatsComponents();
        context.Services.AddSingleton<ILlmChatDefinitionEditorAccess>(new LlmChatDefinitionUiTests.StubDefinitionEditorAccess(new StubAuthorization()));
        context.SetRendererInfo(new RendererInfo("Server", true));
        context.JSInterop.Setup<bool>("confirm", _ => true).SetResult(true);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "Before")]
    public async Task Live_preview_never_sends_and_stop_appends_only_the_final_words(bool focused, string draft) {
        var cut = Render(focused);
        var picker = cut.WaitForElement(Picker);
        Assert.DoesNotContain("Disabled microphone", picker.TextContent, StringComparison.Ordinal);
        Assert.Empty(picker.QuerySelectorAll("option[value='']"));
        var option = Assert.Single(picker.QuerySelectorAll("option"),
            item => item.TextContent.Contains(microphone.Profile.Name, StringComparison.Ordinal));
        Assert.Contains(microphone.Profile.Name, option.TextContent, StringComparison.Ordinal);
        await picker.ChangeAsync(option.GetAttribute("value")!);
        await cut.Find("[data-testid='llm-chat-language-toggle']").ClickAsync();
        await cut.Find("[data-testid='llm-chat-microphone-language']").ChangeAsync("cs");
        if (draft.Length != 0) {
            await cut.Find(Prompt).InputAsync(draft);
        }
        await StartRecordingAsync(cut);
        Assert.Equal(first.ProviderModel.ProviderId, microphone.ChatProvider);
        Assert.Equal(microphone.Profile.Id, microphone.Selected?.ProviderProfileId);
        Assert.Equal("cs", microphone.Selected?.Language);
        Assert.Equal(AgentVoiceDriverKind.OpenAiRealtime, microphone.Selected?.DriverKind);
        Assert.Equal(AgentVoiceDefaults.OpenAiLiveTranscriptionModel, microphone.Selected?.Model);
        Assert.Equal(draft, Draft(cut));
        Assert.True(cut.Find("[data-testid='llm-chat-send']").HasAttribute("disabled"));

        await cut.Find(Record).ClickAsync();

        await cut.WaitForAssertionAsync(() => Assert.Equal($"{draft} final words".TrimStart(), Draft(cut)));
        Assert.Empty(cut.FindAll(Transcript));
        Assert.Empty(operations.Sends);
    }

    [Fact]
    public async Task Switching_to_definitions_releases_the_hidden_microphone_but_keeps_the_draft() {
        var workspace = context.Render<SimpleChatsWorkspace>(parameters => parameters
            .Add(item => item.View, SimpleChatWorkspaceView.Conversations)
            .Add(item => item.ConversationId, first.ConversationId));
        var chat = workspace.FindComponent<LlmChatConversationWorkspace>();
        await chat.WaitForElement(Prompt).InputAsync("Unsent");
        await StartRecordingAsync(chat);

        workspace.Render(parameters => parameters.Add(item => item.View, SimpleChatWorkspaceView.Definitions));
        await chat.InvokeAsync(() => microphone.Partial!("late words"));
        AssertReleased(chat);

        workspace.Render(parameters => parameters.Add(item => item.View, SimpleChatWorkspaceView.Conversations));
        Assert.Same(chat.Instance, workspace.FindComponent<LlmChatConversationWorkspace>().Instance);
        Assert.Equal("Unsent", Draft(chat));
        Assert.False(chat.Find(Record).HasAttribute("disabled"));
    }

    [Fact]
    public async Task Cancelling_in_a_floating_chat_releases_the_capture_without_touching_the_draft() {
        var cut = Render(true);
        await cut.WaitForElement(Prompt).InputAsync("Existing draft");
        await StartRecordingAsync(cut);
        await cut.Find(Cancel).ClickAsync();
        await cut.InvokeAsync(() => microphone.Partial!("late words"));

        AssertReleased(cut);
        Assert.Equal("Existing draft", Draft(cut));
    }

    [Fact]
    public async Task A_new_conversation_never_inherits_audio_or_captions_from_the_previous_selection() {
        var cut = Render(false);
        await StartRecordingAsync(cut);
        cut.Render(parameters => parameters.Add(item => item.InitialConversationId, second.ConversationId));
        await cut.WaitForAssertionAsync(() => Assert.Equal(second.Title, cut.Find("[data-testid='llm-chat-selected-title']").TextContent));
        await cut.InvokeAsync(() => microphone.Partial!("late words"));

        AssertReleased(cut);
        Assert.Empty(Draft(cut));
    }

    [Fact]
    public async Task Revoked_execution_permission_prevents_browser_and_live_provider_access() {
        var cut = Render(true);
        var button = cut.WaitForElement(Record);
        var access = Assert.IsType<StubConversationEditorAccess>(context.Services.GetRequiredService<ILlmChatConversationEditorAccess>());
        Assert.False(button.HasAttribute("disabled"));
        access.CanExecute = false;
        await button.ClickAsync();

        Assert.Empty(context.JSInterop.Invocations["confirm"]);
        Assert.Empty(context.JSInterop.Invocations[Start]);
        Assert.Null(microphone.ChatProvider);
        Assert.Null(microphone.Partial);
        Assert.Empty(operations.Sends);
    }

    [Fact]
    public async Task Revocation_during_capture_drops_the_preview_and_keeps_the_draft() {
        var cut = Render(true);
        await cut.WaitForElement(Prompt).InputAsync("Before");
        await StartRecordingAsync(cut);
        var access = Assert.IsType<StubConversationEditorAccess>(context.Services.GetRequiredService<ILlmChatConversationEditorAccess>());
        access.CanExecute = false;
        var start = Assert.Single(context.JSInterop.Invocations[Start]);
        var source = Assert.IsType<DotNetObjectReference<BrowserVoiceCapture.LiveAudioSource>>(start.Arguments[1]).Value;
        Assert.True(source.Append(1, [1, 2]));
        await cut.WaitForAssertionAsync(() => AssertReleased(cut));
        Assert.Equal("Before", Draft(cut));
        Assert.Contains("Access changed", cut.Find("[data-testid='llm-chat-voice-status']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Voice_requires_explicit_definition_opt_in_even_with_an_enabled_workspace_route() {
        conversations.Voice = new(false);
        var cut = Render(true);
        await cut.WaitForAssertionAsync(() => Assert.NotNull(cut.Find(Prompt)));
        Assert.Empty(cut.FindAll(Picker));
        Assert.Empty(cut.FindAll(Record));
        Assert.Empty(context.JSInterop.Invocations["confirm"]);
    }

    [Fact]
    public async Task Unavailable_saved_service_requires_an_explicit_choice() {
        conversations.Voice = conversations.Voice with { Microphone = conversations.Voice.Microphone! with { ProviderProfileId = Guid.NewGuid() } };
        var cut = Render(true);
        Assert.True(cut.WaitForElement(Record).HasAttribute("disabled"));
        var picker = cut.Find(Picker);
        var explicitChoice = Assert.Single(picker.QuerySelectorAll("option"), option => option.TextContent.Contains(microphone.Profile.Name));
        await picker.ChangeAsync(explicitChoice.GetAttribute("value")!);
        Assert.False(cut.Find(Record).HasAttribute("disabled"));
        Assert.Empty(context.JSInterop.Invocations["confirm"]);
        Assert.Empty(context.JSInterop.Invocations[Start]);
    }

    [Theory]
    [InlineData(false, null, true, false, "", true)]
    [InlineData(true, true, false, false, "", true)]
    [InlineData(false, false, true, false, "", false)]
    [InlineData(true, true, true, false, "Before", false)]
    [InlineData(false, true, false, true, "", false)]
    public async Task Stop_respects_delivery_override_and_mandatory_review(bool focused, bool? preference, bool workspace,
        bool review, string draft, bool send) {
        conversations.Voice = conversations.Voice with { AutoSendRecording = preference };
        microphone.AutoSend = workspace;
        microphone.Review = review;
        operations.SendResults.Enqueue(LlmChatUiResult<LlmChatOperationView>.Success(CreateOperationView()));
        var cut = Render(focused);
        if (draft.Length != 0) {
            await cut.WaitForElement(Prompt).InputAsync(draft);
        }
        await StartRecordingAsync(cut);
        Assert.Empty(operations.Sends);
        Assert.Contains(send ? "Stop to send" : "Stop to add to draft", cut.Markup, StringComparison.Ordinal);
        await cut.Find(Record).ClickAsync();
        if (send) {
            var sent = Assert.Single(operations.Sends);
            Assert.Equal(first.ConversationId, sent.ConversationId);
            Assert.Equal("final words", sent.Message);
            Assert.Empty(Draft(cut));
        } else {
            Assert.Empty(operations.Sends);
            Assert.Equal($"{draft} final words".TrimStart(), Draft(cut));
        }
    }

    [Fact]
    public async Task Disabling_the_definition_during_recording_prevents_submission() {
        microphone.AutoSend = true;
        var cut = Render(true);
        await StartRecordingAsync(cut);
        conversations.Voice = new(false);
        await cut.Find(Record).ClickAsync();
        AssertReleased(cut);
        Assert.Empty(Draft(cut));
    }

    [Fact]
    public async Task An_edit_after_starting_forces_review_even_when_the_draft_is_cleared_again() {
        microphone.AutoSend = true;
        var cut = Render(false);
        await StartRecordingAsync(cut);
        await cut.Find(Prompt).InputAsync("Wait");
        await cut.Find(Prompt).InputAsync("");
        await cut.Find(Record).ClickAsync();
        Assert.Empty(operations.Sends);
        Assert.Equal("final words", Draft(cut));
    }

    [Fact]
    public async Task OpenAi_default_realtime_is_first_even_with_another_workspace_route() {
        var services = context.Services.GetRequiredService<ChatDictationServices>();
        var choices = await services.GetOptionsAsync(CancellationToken.None);
        var firstChoice = choices.Choices.First();
        Assert.Equal(microphone.Profile.Id, firstChoice.Route.ProviderProfileId);
        Assert.Equal(AgentVoiceDriverKind.OpenAiRealtime, firstChoice.Route.DriverKind);
    }

    private IRenderedComponent<LlmChatConversationWorkspace> Render(bool focused) =>
        context.Render<LlmChatConversationWorkspace>(parameters => parameters
            .Add(item => item.InitialConversationId, first.ConversationId)
            .Add(item => item.Focused, focused));

    private static string Draft(IRenderedComponent<LlmChatConversationWorkspace> cut) =>
        cut.FindComponent<LlmChatConversationSurface>().Instance.Presentation.DraftPrompt;

    private async Task StartRecordingAsync(IRenderedComponent<LlmChatConversationWorkspace> cut) {
        await cut.WaitForElement(Record).ClickAsync();
        var start = Assert.Single(context.JSInterop.Invocations[Start]);
        var source = Assert.IsType<DotNetObjectReference<BrowserVoiceCapture.LiveAudioSource>>(start.Arguments[1]).Value;
        Assert.True(source.Append(0, [1, 2]));
        await cut.WaitForAssertionAsync(() => Assert.Contains("interim words", cut.Find(Transcript).TextContent, StringComparison.Ordinal));
    }

    private void AssertReleased(IRenderedComponent<LlmChatConversationWorkspace> cut) {
        Assert.True(microphone.Lifetime.IsCancellationRequested);
        var owner = Assert.Single(context.JSInterop.Invocations[Start]).Arguments[0];
        Assert.Contains(context.JSInterop.Invocations[Release], invocation => Equals(owner, invocation.Arguments[0]));
        Assert.Empty(cut.FindAll(Transcript));
        Assert.DoesNotContain("late words", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(operations.Sends);
    }

    public void Dispose() => context.Dispose();

    private sealed class Microphone : IProviderRuntimeProfileSource, IAgentVoiceService, IAgentLiveTranscriptionService {
        private const string Model = AgentVoiceDefaults.OpenAiLiveTranscriptionModel;
        public ProviderProfile Profile { get; } = new(Guid.NewGuid(), ManagedSeedProviderFallbacks.OpenAiDefaultProviderName, ProviderKind.OpenAi, "https://api.openai.com/v1",
            string.Empty, "test-chat", ProviderTransportKind.Responses, true, true, false, false, false,
            InferenceServices.Write("{}", new(InferenceServices.Version, [new(AgentProviderOperationKind.TranscribeRealtimeSpeech, [Model], Model)])),
            string.Empty, string.Empty, null, []);
        public Guid WorkspaceProfile { get; } = Guid.NewGuid();
        public bool AutoSend { get; set; }
        public bool Review { get; set; }
        public Guid? ChatProvider { get; private set; }
        public AgentVoiceRoute? Selected { get; private set; }
        public Action<string>? Partial { get; private set; }
        public CancellationToken Lifetime { get; private set; }

        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ProviderProfile>>([Profile,
                Profile with { Id = WorkspaceProfile, Name = "Alternate live microphone" },
                Profile with { Id = Guid.NewGuid(), Name = "Disabled microphone", IsEnabled = false }]);

        public Task<ProviderProfile?> GetProviderAsync(Guid id, CancellationToken token) =>
            Task.FromResult(id == Profile.Id ? Profile : null);

        public Task<AgentVoiceSettings> GetSettingsAsync(CancellationToken token) {
            var settings = AgentVoiceSettings.Default;
            settings.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
            settings.AutoSendRecording = AutoSend;
            settings.LiveSpeechToText.ProviderProfileId = WorkspaceProfile;
            settings.LiveSpeechToText.Model = Model;
            settings.LiveSpeechToText.IsEnabled = true;
            return Task.FromResult(settings);
        }

        public async Task<AgentMicrophoneTarget> PrepareMicrophoneAsync(AgentVoiceAccessSettings? access, Guid? chatProviderId, CancellationToken token) {
            Selected = access?.Routing?.Microphone;
            ChatProvider = chatProviderId;
            return new(await GetSettingsAsync(token), ProviderRuntimeDescriptor.FromProfile(Profile).Key, Profile.Name, Review);
        }

        public async Task<AgentVoiceTranscriptionResult> TranscribeAsync(IAsyncEnumerable<byte[]> frames,
            Func<CancellationToken, ValueTask> verify, HistoryCaller? caller, AgentVoiceSettings? previewSettings,
            CancellationToken token, ProviderRuntimeKey? previewKey = null, Action<string>? partial = null) {
            Lifetime = token;
            Partial = partial;
            await foreach (var _ in frames.WithCancellation(token)) {
                await verify(token);
                partial?.Invoke("interim words");
            }
            return new("final words", Model);
        }

        public Task<AgentVoiceSettings> SaveSettingsAsync(AgentVoiceSettings settings, CancellationToken token) => throw new NotSupportedException();
        public Task<AgentVoiceTranscriptionResult> TranscribeAsync(AgentVoiceTranscriptionRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<AgentVoiceSynthesisResult> SynthesizeAsync(AgentVoiceSynthesisRequest request, CancellationToken token) => throw new NotSupportedException();
        public IAsyncEnumerable<AgentVoiceSynthesisResult> SynthesizeChunksAsync(AgentVoiceSynthesisRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<AgentVoiceSynthesisResult> SynthesizeSampleAsync(string? sampleText, CancellationToken token) => throw new NotSupportedException();
    }
}
