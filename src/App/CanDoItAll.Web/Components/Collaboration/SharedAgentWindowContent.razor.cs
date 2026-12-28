using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Conversations.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class SharedAgentWindowContent {
    private const int MaxAttachmentBytes = 10 * 1024 * 1024;
    private const int MaxAttachments = 4;
    private const string VoiceJs = "CanDoItAll.agentFramework.voice.";
    private readonly List<LlmAttachment> attachments = [];
    private bool canUseVoice;
    private bool canUseMicrophone;
    private bool canUseSpeech;
    private bool voiceEnabled;
    private bool recording;
    private bool starting;
    private string liveTranscript = string.Empty;
    private string voiceNotice = string.Empty;
    private readonly BrowserVoiceCapture microphone = new();
    private HistoryCaller? voiceCaller;
    private DateTimeOffset? voiceRevision;
    private Guid? voiceChatProviderId;
    private AgentVoiceAccessSettings? voiceSelection;
    private VoiceDraft voiceDraft;
    private long draftRevision;
    private bool transcribing;
    private bool speaking;
    private bool voiceStarted;
    private bool wasHidden;
    private string voiceOwner = Guid.NewGuid().ToString("N");
    private string VoiceStatus => !canUseVoice ? "Voice disabled for this agent"
        : starting ? "Starting microphone · Wait before speaking"
        : recording ? microphone.RecordingStatus(voiceDraft.CanSend(draft, attachments.Count, draftRevision))
        : transcribing ? "Mic off · Finishing transcript"
        : speaking ? "Mic off · Playing reply"
        : voiceNotice.Length > 0 ? voiceNotice
        : voiceEnabled ? "Read replies aloud · Mic off" : string.Empty;

    [Inject] private IJSRuntime Js { get; set; } = default!;
    [Inject] private IAgentVoiceService Voice { get; set; } = default!;
    [Inject] private IEnumerable<IAgentLiveTranscriptionService> LiveTranscription { get; set; } = [];
    [CascadingParameter] private ConversationWindowVisibility WindowVisibility { get; set; }

    protected override async Task OnParametersSetAsync() {
        if (wasHidden == WindowVisibility.IsHidden) {
            return;
        }
        wasHidden = WindowVisibility.IsHidden;
        if (wasHidden) {
            var hadRecording = recording;
            await StopVoiceAsync();
            if (hadRecording) {
                NotifyWindow();
            }
        }
    }

    private bool VoiceCurrent(string owner) => !WindowVisibility.IsHidden && owner == voiceOwner && !lifetime.IsCancellationRequested;

    private void RemoveAttachment(LlmAttachment item) {
        if (!busy && attachments.Remove(item)) {
            NotifyWindow();
        }
    }

    private Task SelectImagesAsync(InputFileChangeEventArgs selection) => StageAsync(selection, document: false);
    private Task SelectDocumentsAsync(InputFileChangeEventArgs selection) => StageAsync(selection, document: true);

    private Task StageAsync(InputFileChangeEventArgs selection, bool document) => ActAsync(async () => {
        if (document && !CanSendDocument) {
            error = "Check the project's file and model permissions before attaching documents.";
            return;
        }
        if (selection.FileCount + attachments.Count > MaxAttachments) {
            error = $"Attach at most {MaxAttachments} attachments per message.";
            return;
        }
        var staged = new List<LlmAttachment>();
        var remaining = MaxAttachmentBytes - attachments.Sum(image => image.Bytes.Length);
        foreach (var file in selection.GetMultipleFiles(MaxAttachments)) {
            var name = file.Name;
            if (file.Size <= 0 || file.Size > remaining || string.IsNullOrWhiteSpace(name) ||
                name.Length > LlmAttachment.MaximumNameLength || name.Any(char.IsControl) || name.Contains('/') || name.Contains('\\')) {
                error = "Choose named, non-empty files totalling at most 10 MiB.";
                return;
            }
            var bytes = new byte[(int)file.Size];
            await using var stream = file.OpenReadStream(remaining, lifetime.Token);
            await stream.ReadExactlyAsync(bytes, lifetime.Token);
            var type = AgentImageFormat.DetectContentType(bytes);
            if (document && type is null) {
                type = AgentPromptFile.Detect(name, bytes);
                if (type is null) {
                    error = AgentPromptFile.Guidance;
                    return;
                }
                staged.Add(new(name, type, bytes));
                remaining -= bytes.Length;
                continue;
            }
            if (type is null || !string.Equals(type, file.ContentType, StringComparison.OrdinalIgnoreCase)) {
                error = "Choose a PNG, JPEG, GIF or WebP image with a matching media type.";
                return;
            }
            staged.Add(new(name, type, bytes));
            remaining -= bytes.Length;
        }
        attachments.AddRange(staged);
    });

    private async Task<AgentVoiceAccessSettings?> CheckVoiceAsync(string owner) {
        if (!VoiceCurrent(owner)) {
            return null;
        }
        var (access, caller, chatProviderId, revision) = await Assistant.VoiceAccessAsync(Agent.Id, lifetime.Token);
        if (!VoiceCurrent(owner)) {
            return null;
        }
        if (!access.CanUseVoiceMode || voiceCaller is not null && (voiceCaller != caller ||
            voiceRevision != revision || !access.Matches(voiceSelection) || voiceChatProviderId != chatProviderId)) {
            canUseVoice = false;
            error = "Voice access for this agent has changed.";
            await StopVoiceAsync();
            if (!lifetime.IsCancellationRequested) {
                await InvokeAsync(() => {
                    NotifyWindow();
                    StateHasChanged();
                });
            }
            return null;
        }
        voiceCaller = caller;
        voiceRevision = revision;
        voiceChatProviderId = chatProviderId;
        voiceSelection = access;
        return access;
    }

    private Task SetVoiceModeAsync(bool enabled) => ActAsync(async () => {
        voiceNotice = string.Empty;
        if (!enabled) {
            await StopVoiceAsync();
        } else if (await CheckVoiceAsync(voiceOwner) is not null) {
            voiceEnabled = true;
        }
    });

    private async Task CancelRecordingAsync() {
        if (!starting && !recording) {
            return;
        }
        await StopVoiceAsync();
        voiceNotice = "Cancelled · Mic off · No message sent";
        NotifyWindow();
    }

    private async Task ToggleRecordingAsync() {
        var send = false;
        var owner = voiceOwner;
        await ActAsync(async () => {
            starting = !recording;
            voiceNotice = string.Empty;
            try {
                async ValueTask VerifyAsync(CancellationToken token) {
                    token.ThrowIfCancellationRequested();
                    if (await CheckVoiceAsync(owner) is null) {
                        throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice access changed.");
                    }
                }
                if (!recording) {
                    if (await CheckVoiceAsync(owner) is not { } selectedVoice) {
                        return;
                    }
                    voiceDraft = VoiceDraft.Capture(draft, attachments.Count, draftRevision);
                    voiceStarted = true;
                    var live = await microphone.StartAsync(Js, owner, Voice, LiveTranscription.SingleOrDefault(),
                        VerifyAsync, lifetime.Token, voiceCaller ?? throw new UnauthorizedAccessException(),
                        partial: text => _ = InvokeAsync(() => {
                            if (VoiceCurrent(owner) && recording) {
                                liveTranscript = text;
                                StateHasChanged();
                            }
                        }),
                        access: selectedVoice, chatProviderId: voiceChatProviderId, draftOnly: !voiceDraft.WasEmpty);
                    if (!VoiceCurrent(owner)) {
                        return;
                    }
                    recording = true;
                    voiceEnabled = canUseSpeech;
                    if (live) {
                        _ = microphone.ObserveLiveFailureAsync(failure => InvokeAsync(async () => {
                            if (VoiceCurrent(owner) && recording) {
                                await RecordingFailedAsync(failure);
                                NotifyWindow();
                                StateHasChanged();
                            }
                        }));
                    }
                    return;
                }
                recording = false;
                liveTranscript = string.Empty;
                transcribing = true;
                StateHasChanged();
                var result = await microphone.StopAsync(Js, owner, Voice, VerifyAsync,
                    lifetime.Token, voiceCaller ?? throw new UnauthorizedAccessException());
                if (!VoiceCurrent(owner)) {
                    return;
                }
                if (string.IsNullOrWhiteSpace(result.Text)) {
                    error = "No speech was detected.";
                    return;
                }
                var merged = voiceDraft.Append(draft, attachments.Count, draftRevision, result.Text);
                draft = merged.Text;
                draftRevision++;
                composerKey++;
                send = merged.Send && result.AutoSendRecording;
                if (!send) {
                    voiceNotice = result.RequiresReview ? "Private transcription · Review the chat destination before sending" : "Added to draft";
                }
            } catch (Exception) when (!VoiceCurrent(owner)) {
                return;
            } catch (OperationCanceledException) when (!transcribing && !lifetime.IsCancellationRequested) {
                voiceNotice = "Recording cancelled";
            } catch (UnauthorizedAccessException) {
                await StopVoiceAsync();
                throw;
            } catch (Exception failure) {
                await RecordingFailedAsync(failure);
            } finally {
                starting = false;
                transcribing = false;
            }
        });
        if (send && VoiceCurrent(owner)) {
            await SendAsync();
        }
    }

    private async Task RecordingFailedAsync(Exception failure) {
        Log.LogWarning("Agent {AgentId} recording failed ({Failure}).", Agent.Id, failure.GetType().Name);
        error = BrowserVoiceCapture.ErrorMessage(failure, starting);
        await StopVoiceAsync();
    }

    private Task SpeakAsync() => ActAsync(async () => {
        if (recording || thread.Turns.LastOrDefault() is not { } turn) {
            error = recording ? "Stop recording before playback." : "There is no answer to play yet.";
            return;
        }
        var owner = voiceOwner;
        if (await CheckVoiceAsync(owner) is not { } access) {
            return;
        }
        if (!await History.IsFileCurrentAsync(thread, lifetime.Token)) {
            throw new UnauthorizedAccessException();
        }
        if (!VoiceCurrent(owner)) {
            return;
        }
        speaking = true;
        voiceNotice = string.Empty;
        voiceStarted = true;
        try {
            await Js.InvokeVoidAsync(VoiceJs + "clearAudioQueueForOwner", lifetime.Token, owner);
            var request = new AgentVoiceSynthesisRequest(turn.Answer, access) {
                Caller = voiceCaller ?? throw new UnauthorizedAccessException(),
                RevalidateAsync = async token => {
                    if (!speaking || await CheckVoiceAsync(owner) is null || !await History.IsFileCurrentAsync(thread, token) || !VoiceCurrent(owner)) {
                        throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice access changed.");
                    }
                }
            };
            await foreach (var part in Voice.SynthesizeChunksAsync(request, lifetime.Token)) {
                if (!speaking || await CheckVoiceAsync(owner) is null || !await History.IsFileCurrentAsync(thread, lifetime.Token) || !VoiceCurrent(owner)) {
                    await StopVoiceAsync();
                    return;
                }
                await Js.InvokeVoidAsync(VoiceJs + "enqueueAudioForOwner", lifetime.Token, owner,
                    Convert.ToBase64String(part.AudioBytes), part.ContentType);
            }
        } catch (Exception failure) when (failure is not UnauthorizedAccessException && !lifetime.IsCancellationRequested) {
            Log.LogWarning("Agent {AgentId} speech failed ({Failure}).", Agent.Id, failure.GetType().Name);
            error = "Speech failed. Check audio playback and the voice provider.";
            await StopVoiceAsync();
        } finally {
            speaking = false;
        }
    });

    private Task OnHidingAsync(AgentChatHandleId handle) => handle != Handle ? Task.CompletedTask : InvokeAsync(async () => {
        await StopVoiceAsync();
        NotifyWindow();
        StateHasChanged();
    });

    private async Task StopVoiceAsync() {
        var owner = voiceOwner;
        voiceOwner = Guid.NewGuid().ToString("N");
        microphone.Release(owner);
        liveTranscript = string.Empty;
        voiceNotice = string.Empty;
        starting = false;
        voiceCaller = null;
        voiceSelection = null;
        voiceChatProviderId = null;
        voiceRevision = null;
        voiceEnabled = false;
        recording = false;
        speaking = false;
        if (!voiceStarted) {
            return;
        }
        voiceStarted = false;
        try {
            await Js.InvokeVoidAsync(VoiceJs + "disposeOwner", owner);
        } catch (Exception failure) when (failure is JSException or JSDisconnectedException or OperationCanceledException or ObjectDisposedException) {
            Log.LogDebug("Voice cleanup for {AgentId} interrupted ({Failure}).", Agent.Id, failure.GetType().Name);
        }
    }
}
