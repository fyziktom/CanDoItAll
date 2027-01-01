using System.Runtime.CompilerServices;
using Bunit;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Collaboration.UI;
using Microsoft.AspNetCore.Components;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Web.Components.Collaboration;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Collaboration;

public sealed class PrivateConversationVoiceTests : BunitContext {
    private readonly VoiceOwner owner = new();
    private ConversationVoiceControls controls = default!;
    private readonly List<string> appended = [];
    private readonly ConversationEntry entry = new(Guid.NewGuid(), 1, new(Guid.NewGuid(), "Member"), "Only this message", DateTimeOffset.UnixEpoch, []);

    public PrivateConversationVoiceTests() {
        Services.AddCanDoItAllBaseLib();
        Services.AddCascadingValue(_ => EventCallback.Factory.Create<ConversationVoiceControls>(this, value => controls = value));
        Services.AddSingleton<IPrivateConversationVoicePolicy>(owner);
        Services.AddSingleton<IAgentVoiceService>(owner);
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./Components/Collaboration/PrivateConversationVoice.razor.js").Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<BrowserVoiceRecording>("CanDoItAll.agentFramework.voice.stopRecordingForOwner", _ => true)
            .SetResult(new() { Base64 = "AQID" });
    }

    [Fact]
    public async Task Only_a_finished_dictation_appends_to_the_original_draft() {
        var cut = Open();
        await cut.InvokeAsync(() => controls.Begin.InvokeAsync(null));
        await cut.InvokeAsync(() => controls.Cancel.InvokeAsync());
        Assert.Empty(appended);
        Assert.Equal(0, owner.Transcriptions);
        await cut.InvokeAsync(() => controls.Begin.InvokeAsync(null));
        await cut.InvokeAsync(() => controls.Finish.InvokeAsync());
        Assert.Equal("Recorded words", Assert.Single(appended));
        Assert.Equal(1, owner.Transcriptions);
    }

    [Fact]
    public async Task Revocation_during_transcription_prevents_append_even_if_a_provider_returns_text() {
        owner.RevokeAfterTranscription = true;
        var cut = Open();
        await cut.InvokeAsync(() => controls.Begin.InvokeAsync(null));
        await cut.InvokeAsync(() => controls.Finish.InvokeAsync());
        Assert.Empty(appended);
        Assert.Equal(1, owner.Transcriptions);
        Assert.Contains("Voice access changed", controls.Status);
        Assert.False(controls.Active);
        Assert.False(controls.Recording);
    }

    [Fact]
    public async Task Speech_requires_an_explicit_message_action_and_revalidates_before_playback() {
        var cut = Open();
        Assert.Empty(owner.Spoken);
        await cut.InvokeAsync(() => controls.Begin.InvokeAsync(entry));
        Assert.Equal(entry.Body, Assert.Single(owner.Spoken).Text);
        Assert.Equal("nova", owner.Spoken[0].VoiceIdOverride);
        owner.Allowed = false;
        await cut.InvokeAsync(() => controls.Begin.InvokeAsync(entry));
        Assert.Single(owner.Spoken);
    }

    [Fact]
    public async Task An_agent_uses_its_own_voice_without_a_human_override() {
        var cut = Open();
        await cut.InvokeAsync(() => controls.Begin.InvokeAsync(entry with { AgentId = owner.AgentId }));
        var speech = Assert.Single(owner.Spoken);
        Assert.Null(speech.VoiceIdOverride);
        Assert.Equal("echo", speech.AgentVoiceAccess?.PreferredVoiceId);
    }

    [Fact]
    public async Task Voice_settings_offer_only_active_people_and_do_not_start_recording() {
        var cut = Open();
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-voice]").ClickAsync(new MouseEventArgs()));
        var choice = Assert.Single(cut.FindAll("[data-testid=private-voice-person]"));
        await cut.InvokeAsync(() => choice.Change("nova"));
        Assert.Equal(entry.Author.UserId, owner.SavedSpeaker);
        Assert.Equal("nova", owner.SavedVoice);
        Assert.Equal(0, owner.Transcriptions);
        Assert.Empty(owner.Spoken);
    }

    private IRenderedComponent<PrivateConversationVoice> Open() {
        var detail = new ConversationDetail(new(Guid.NewGuid(), ConversationKind.Group, "Release", ConversationMembership.Active,
            false, false, 0, DateTimeOffset.UnixEpoch, Guid.NewGuid()), [
                new(new(owner.Listener, "Me"), ConversationMembership.Active, false),
                new(entry.Author, ConversationMembership.Active, true),
                new(new(Guid.NewGuid(), "Invited"), ConversationMembership.Invited, false)
            ], [entry], false, false);
        var cut = Render<PrivateConversationVoice>(parameters => parameters
            .Add(item => item.Detail, detail)
            .Add(item => item.AppendDraft, (string text) => appended.Add(text)));
        Assert.NotNull(controls);
        Assert.Equal(0, owner.Transcriptions);
        Assert.Empty(owner.Spoken);
        return cut;
    }

    private sealed class VoiceOwner : IPrivateConversationVoicePolicy, IAgentVoiceService {
        public Guid AgentId { get; } = Guid.NewGuid();
        public bool Allowed { get; set; } = true;
        public bool RevokeAfterTranscription { get; set; }
        public Guid Listener { get; } = Guid.NewGuid();
        public Guid? SavedSpeaker { get; private set; }
        public string? SavedVoice { get; private set; }
        public int Transcriptions { get; private set; }
        public List<AgentVoiceSynthesisRequest> Spoken { get; } = [];

        public Task<ConversationVoices> OptionsAsync(ConversationSummary summary, CancellationToken token) =>
            Task.FromResult(new ConversationVoices(Listener, "echo", ["echo", "nova"], new Dictionary<Guid, string>(), "Microphone", "Speech"));

        public Task<ConversationVoiceDirectory> DirectoryAsync(CancellationToken token, string query = "", int offset = 0) =>
            throw new NotSupportedException();

        public Task SaveAsync(ConversationSummary summary, Guid speaker, string? voiceId, CancellationToken token) =>
            SaveAsync(speaker, voiceId, token);

        public Task SaveAsync(Guid speaker, string? voiceId, CancellationToken token) {
            SavedSpeaker = speaker;
            SavedVoice = voiceId;
            return Task.CompletedTask;
        }

        public Task<PrivateVoiceAccess> ResolveAsync(ConversationSummary summary, ConversationEntry? message, CancellationToken token) =>
            message?.AgentId is { } id ? SelectAsync(id, token) : Task.FromResult(new PrivateVoiceAccess(null, new() { CanUseVoiceMode = true },
                new(HistoryAuthenticationKind.ManagedCredential), null, null, null, "Microphone", "Speech", message is null ? null : "nova"));

        public Task<PrivateVoiceAccess> SelectAsync(Guid agentId, CancellationToken token) =>
            Task.FromResult(new PrivateVoiceAccess(agentId, new() { CanUseVoiceMode = true, PreferredVoiceId = "echo" },
                new(HistoryAuthenticationKind.ManagedCredential), null, DateTimeOffset.UnixEpoch, null, "Microphone", "Speech"));

        public ValueTask VerifyAsync(PrivateVoiceAccess access, ConversationSummary summary, ConversationEntry? message, CancellationToken token) =>
            Allowed ? ValueTask.CompletedTask : throw new UnauthorizedAccessException();

        public Task<AgentVoiceSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AgentVoiceSettings { AutoSendRecording = true });

        public Task<AgentVoiceTranscriptionResult> TranscribeAsync(AgentVoiceTranscriptionRequest request, CancellationToken cancellationToken = default) {
            ++Transcriptions;
            Allowed = !RevokeAfterTranscription;
            return Task.FromResult(new AgentVoiceTranscriptionResult("Recorded words", "Fixture"));
        }

        public async IAsyncEnumerable<AgentVoiceSynthesisResult> SynthesizeChunksAsync(AgentVoiceSynthesisRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default) {
            await request.RevalidateAsync!(cancellationToken);
            Spoken.Add(request);
            yield return new([1, 2, 3], "audio/wav", "Fixture", "Speaker", "wav");
        }

        public Task<AgentVoiceSettings> SaveSettingsAsync(AgentVoiceSettings settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AgentVoiceSynthesisResult> SynthesizeAsync(AgentVoiceSynthesisRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AgentVoiceSynthesisResult> SynthesizeSampleAsync(string? sampleText = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
