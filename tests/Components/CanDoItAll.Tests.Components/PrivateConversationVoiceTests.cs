using System.Runtime.CompilerServices;
using Bunit;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Web.Components.Collaboration;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Collaboration;

public sealed class PrivateConversationVoiceTests : BunitContext {
    private readonly VoiceOwner owner = new();
    private readonly List<string> appended = [];
    private readonly ConversationEntry entry = new(Guid.NewGuid(), 1, new(Guid.NewGuid(), "Member"), "Only this message", DateTimeOffset.UnixEpoch, []);

    public PrivateConversationVoiceTests() {
        Services.AddCanDoItAllBaseLib();
        Services.AddSingleton<IPrivateConversationVoicePolicy>(owner);
        Services.AddSingleton<IAgentVoiceService>(owner);
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./Components/Collaboration/PrivateConversationVoice.razor.js").Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<BrowserVoiceRecording>("CanDoItAll.agentFramework.voice.stopRecordingForOwner", _ => true)
            .SetResult(new() { Base64 = "AQID" });
    }

    [Fact]
    public async Task Only_a_finished_dictation_appends_to_the_original_draft() {
        var cut = await OpenAsync();
        await ClickAsync(cut, "start");
        await ClickAsync(cut, "cancel");
        Assert.Empty(appended);
        Assert.Equal(0, owner.Transcriptions);
        await ClickAsync(cut, "start");
        await ClickAsync(cut, "finish");
        Assert.Equal("Recorded words", Assert.Single(appended));
        Assert.Equal(1, owner.Transcriptions);
    }

    [Fact]
    public async Task Revocation_during_transcription_prevents_append_even_if_a_provider_returns_text() {
        owner.RevokeAfterTranscription = true;
        var cut = await OpenAsync();
        await ClickAsync(cut, "start");
        await ClickAsync(cut, "finish");
        Assert.Empty(appended);
        Assert.Equal(1, owner.Transcriptions);
        Assert.Contains("Voice stopped", cut.Find("[data-testid=private-voice-status]").TextContent);
    }

    [Fact]
    public async Task Speech_requires_a_preview_and_an_explicit_click_after_authorization() {
        var cut = await OpenAsync();
        Assert.Empty(cut.FindAll("[data-testid=private-voice-read]"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-voice-message]").Change(entry.MessageId.ToString()));
        Assert.Equal(entry.Body, cut.Find("[data-testid=private-voice-preview]").TextContent);
        Assert.Empty(owner.Spoken);
        await ClickAsync(cut, "read");
        Assert.Equal(entry.Body, Assert.Single(owner.Spoken));
        owner.Allowed = false;
        await ClickAsync(cut, "read");
        Assert.Single(owner.Spoken);
    }

    private async Task<IRenderedComponent<PrivateConversationVoice>> OpenAsync() {
        var detail = new ConversationDetail(new(Guid.NewGuid(), ConversationKind.Group, "Release", ConversationMembership.Active,
            false, false, 0, DateTimeOffset.UnixEpoch, Guid.NewGuid()), [], [entry], false, false);
        var cut = Render<PrivateConversationVoice>(parameters => parameters
            .Add(item => item.Detail, detail)
            .Add(item => item.AppendDraft, (string text) => appended.Add(text)));
        Assert.Equal(0, owner.Lists);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-voice]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-voice-agent]").Change(owner.AgentId.ToString()));
        Assert.Equal(0, owner.Transcriptions);
        Assert.Empty(owner.Spoken);
        return cut;
    }

    private static Task ClickAsync(IRenderedComponent<PrivateConversationVoice> cut, string action) =>
        cut.InvokeAsync(() => cut.Find($"[data-testid=private-voice-{action}]").ClickAsync(new MouseEventArgs()));

    private sealed class VoiceOwner : IPrivateConversationVoicePolicy, IAgentVoiceService {
        public Guid AgentId { get; } = Guid.NewGuid();
        public bool Allowed { get; set; } = true;
        public bool RevokeAfterTranscription { get; set; }
        public int Lists { get; private set; }
        public int Transcriptions { get; private set; }
        public List<string> Spoken { get; } = [];

        public Task<IReadOnlyList<PrivateVoiceAgent>> ListAsync(CancellationToken token) {
            ++Lists;
            return Task.FromResult<IReadOnlyList<PrivateVoiceAgent>>([new(AgentId, "Voice profile")]);
        }

        public Task<PrivateVoiceAccess> SelectAsync(Guid agentId, CancellationToken token) =>
            Task.FromResult(new PrivateVoiceAccess(agentId, new() { CanUseVoiceMode = true },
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
            Spoken.Add(request.Text);
            yield return new([1, 2, 3], "audio/wav", "Fixture", "Speaker", "wav");
        }

        public Task<AgentVoiceSettings> SaveSettingsAsync(AgentVoiceSettings settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AgentVoiceSynthesisResult> SynthesizeAsync(AgentVoiceSynthesisRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AgentVoiceSynthesisResult> SynthesizeSampleAsync(string? sampleText = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
