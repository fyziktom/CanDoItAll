using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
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
    private bool voiceEnabled;
    private bool recording;
    private bool transcribing;
    private bool speaking;
    private bool voiceStarted;
    private string Owner => activation.ToString("N");
    private string VoiceStatus => !canUseVoice ? "Voice disabled for this agent" : recording ? "Recording" : transcribing ? "Transcribing" :
        speaking ? "Speaking" : voiceEnabled ? "Audio mode on" : string.Empty;

    [Inject] private IJSRuntime Js { get; set; } = default!;
    [Inject] private IAgentVoiceService Voice { get; set; } = default!;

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

    private async Task<AgentVoiceAccessSettings?> CheckVoiceAsync() {
        var access = await Assistant.VoiceAccessAsync(Agent.Id, lifetime.Token);
        if (!access.CanUseVoiceMode) {
            canUseVoice = false;
            await StopVoiceAsync();
            error = "Voice access for this agent has changed.";
            return null;
        }
        return access;
    }

    private Task SetVoiceModeAsync(bool enabled) => ActAsync(async () => {
        if (!enabled) {
            await StopVoiceAsync();
        } else if (await CheckVoiceAsync() is not null) {
            voiceEnabled = true;
        }
    });

    private async Task ToggleRecordingAsync() {
        var send = false;
        await ActAsync(async () => {
            if (await CheckVoiceAsync() is null) {
                return;
            }
            try {
                if (!recording) {
                    voiceStarted = true;
                    await Js.InvokeVoidAsync(VoiceJs + "startRecordingForOwner", lifetime.Token, Owner);
                    recording = true;
                    voiceEnabled = true;
                    return;
                }
                recording = false;
                transcribing = true;
                var captured = await Js.InvokeAsync<BrowserVoiceRecording>(VoiceJs + "stopRecordingForOwner", lifetime.Token, Owner);
                if (await CheckVoiceAsync() is null) {
                    return;
                }
                var result = await Voice.TranscribeAsync(captured.ToTranscriptionRequest(), lifetime.Token);
                if (string.IsNullOrWhiteSpace(result.Text)) {
                    error = "No speech was detected.";
                    return;
                }
                var empty = string.IsNullOrWhiteSpace(draft);
                draft = empty ? result.Text : $"{draft.TrimEnd()} {result.Text}";
                composerKey++;
                send = empty && attachments.Count == 0;
            } catch (Exception failure) when (failure is not UnauthorizedAccessException && !lifetime.IsCancellationRequested) {
                Log.LogWarning("Agent {AgentId} recording failed ({Failure}).", Agent.Id, failure.GetType().Name);
                error = transcribing ? "Transcription failed. Check the voice provider." : "Recording failed. Check microphone access.";
                await StopVoiceAsync();
            } finally {
                transcribing = false;
            }
        });
        if (send) {
            await SendAsync();
        }
    }

    private Task SpeakAsync() => ActAsync(async () => {
        if (recording || thread.Turns.LastOrDefault() is not { } turn) {
            error = recording ? "Stop recording before playback." : "There is no answer to play yet.";
            return;
        }
        if (await CheckVoiceAsync() is not { } access) {
            return;
        }
        if (!await History.IsFileCurrentAsync(thread, lifetime.Token)) {
            throw new UnauthorizedAccessException();
        }
        speaking = true;
        voiceStarted = true;
        try {
            await Js.InvokeVoidAsync(VoiceJs + "clearAudioQueueForOwner", lifetime.Token, Owner);
            await foreach (var part in Voice.SynthesizeChunksAsync(new(turn.Answer, access), lifetime.Token)) {
                if (!speaking || await CheckVoiceAsync() is null || !await History.IsFileCurrentAsync(thread, lifetime.Token)) {
                    await StopVoiceAsync();
                    return;
                }
                await Js.InvokeVoidAsync(VoiceJs + "enqueueAudioForOwner", lifetime.Token, Owner,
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
        voiceEnabled = false;
        recording = false;
        speaking = false;
        if (!voiceStarted) {
            return;
        }
        voiceStarted = false;
        try {
            await Js.InvokeVoidAsync(VoiceJs + "disposeOwner", Owner);
        } catch (Exception failure) when (failure is JSException or JSDisconnectedException or OperationCanceledException or ObjectDisposedException) {
            Log.LogDebug("Voice cleanup for {AgentId} interrupted ({Failure}).", Agent.Id, failure.GetType().Name);
        }
    }
}
