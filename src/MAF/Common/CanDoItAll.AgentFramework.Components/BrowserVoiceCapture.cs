using System.Text.Json.Serialization;
using System.Threading.Channels;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using Microsoft.JSInterop;

namespace CanDoItAll.AgentFramework.Components;

public sealed class BrowserVoiceCapture : IDisposable {
    private const string VoiceJs = "CanDoItAll.agentFramework.voice.";
    private Capture? active;
    public bool IsActive => active is not null;
    public bool RequiresReview => active?.Target?.RequiresReview == true;
    public bool AutoSendRecording => active is { IsPreview: false, DraftOnly: false, Target: { RequiresReview: false } target } capture &&
        (capture.Access?.Routing?.AutoSendRecording ?? target.Settings.AutoSendRecording);
    public Task? LiveCompletion => active?.Transcription;
    public string? LiveMonitorId => active?.Transcription is not null ? $"live-mic-{active.Owner}" : null;

    public string RecordingStatus(bool send) {
        var mode = LiveCompletion is null ? "Recording" : "Listening live";
        return $"{mode} · Speak now · {(send && AutoSendRecording ? "Stop to send" : "Stop to add to draft")}";
    }

    public async Task ObserveLiveFailureAsync(Func<Exception, Task> onFailure) {
        if (LiveCompletion is not { } completion) {
            return;
        }
        try {
            await completion;
        } catch (Exception error) {
            if (LiveCompletion == completion) {
                await onFailure(error);
            }
        }
    }

    public static string ErrorMessage(Exception error, bool starting = false) => error switch {
        InterruptedException { Reason: Interruption.Device } =>
            "Mic disconnected · Check the input device and try again",
        InterruptedException { Reason: Interruption.Backlog } =>
            "Mic off · Audio stream fell behind. Nothing sent to chat. Try a shorter recording.",
        InterruptedException { Reason: Interruption.Duration } =>
            "Mic off · Recording limit reached. Try a shorter message.",
        AgentVoiceException { Kind: AgentVoiceFailureKind.AccessDenied } =>
            "Mic off · Voice access changed. Reopen this chat.",
        AgentVoiceException { Kind: AgentVoiceFailureKind.CapabilityUnavailable or AgentVoiceFailureKind.Disabled } =>
            "Mic off · Check the microphone service in Voice settings.",
        JSException when starting => "Mic off · Check microphone permission and your input device.",
        _ when starting => "Mic off · Could not connect. Check the voice provider and try again.",
        _ => "Mic off · Transcription interrupted. Nothing sent to chat. Check the connection and try again."
    };

    public static async ValueTask RequireAgentAsync(IAgentFrameworkWorkspaceService workspace, AgentDefinition? selected,
        Func<bool> owns, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (selected is null || !owns()) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "The voice target is no longer current.");
        }
        var expected = AgentVoiceAccessMetadata.Read(selected.ConfigurationJson);
        var current = (await workspace.ListAgentsAsync(includeTemplates: false, token))
            .FirstOrDefault(agent => agent.Id == selected.Id && !agent.IsTemplate);
        token.ThrowIfCancellationRequested();
        if (!owns() || !expected.CanUseVoiceMode || current is null || current.UpdatedAtUtc != selected.UpdatedAtUtc ||
            AgentVoiceAccessMetadata.Read(current.ConfigurationJson) is not { CanUseVoiceMode: true } access ||
            !access.Matches(expected)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice access changed.");
        }
    }

    public async Task<bool> StartAsync(IJSRuntime js, string owner, IAgentVoiceService voice,
        IAgentLiveTranscriptionService? live, Func<CancellationToken, ValueTask> verify,
        CancellationToken lifetime, HistoryCaller? caller = null, AgentVoiceSettings? preview = null, ProviderRuntimeKey? previewKey = null,
        Action<string>? partial = null, AgentVoiceAccessSettings? access = null, Guid? chatProviderId = null,
        bool draftOnly = false) {
        if (active is not null) {
            throw new InvalidOperationException("The microphone is already active.");
        }
        var capture = new Capture(owner, lifetime, access, chatProviderId) { DraftOnly = draftOnly };
        active = capture;
        try {
            var token = capture.Token;
            await verify(token);
            var target = preview is null
                ? await voice.PrepareMicrophoneAsync(access, chatProviderId, token)
                : new AgentMicrophoneTarget(preview, previewKey, string.Empty);
            var settings = target.Settings;
            capture.Target = target;
            capture.IsPreview = preview is not null;
            await verify(token);
            token.ThrowIfCancellationRequested();
            capture.Revision = settings.UpdatedAtUtc;
            if (settings.MicrophoneMode != AgentVoiceMicrophoneMode.Live) {
                await js.InvokeVoidAsync(VoiceJs + "startRecordingForOwner", token, owner);
                return false;
            }
            if (live is null || !settings.LiveSpeechToText.IsEnabled) {
                throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "Live transcription is unavailable.");
            }
            var outcome = !AutoSendRecording ? "Stop adds text to your draft. Choose Send to submit it." :
                "Stop sends the transcript automatically unless review is required.";
            if (preview is null && !await js.InvokeAsync<bool>("confirm", token,
                $"Stream microphone audio to OpenAI (api.openai.com) via {target.ProviderName} · {settings.LiveSpeechToText.Model}? Wait for Listening before speaking. {outcome} Provider charges may apply.")) {
                throw new OperationCanceledException("Live microphone declined.");
            }
            await verify(token);
            var source = new LiveAudioSource();
            capture.Source = DotNetObjectReference.Create(source);
            void Publish(string text) {
                if (ReferenceEquals(active, capture) && !token.IsCancellationRequested) {
                    partial?.Invoke(text);
                }
            }
            var transcription = live.TranscribeAsync(source.ReadAsync(token), verify, caller,
                target.Key is null ? preview : target.Settings, token, target.Key, partial is null ? null : Publish);
            capture.Transcription = transcription;
            var started = await Task.WhenAny(source.Ready, transcription).WaitAsync(token);
            if (started == transcription) {
                await transcription;
                throw new InvalidOperationException("Live transcription ended before recording started.");
            }
            await js.InvokeVoidAsync(VoiceJs + "startLiveForOwner", token, owner, capture.Source);
            return true;
        } catch {
            if (ReferenceEquals(active, capture)) {
                Dispose();
            }
            throw;
        }
    }

    public async Task<AgentVoiceTranscriptionResult> StopAsync(IJSRuntime js, string owner, IAgentVoiceService voice,
        Func<CancellationToken, ValueTask> verify, CancellationToken token, HistoryCaller? caller = null,
        AgentVoiceSettings? preview = null, ProviderRuntimeKey? previewKey = null) {
        if (active is not { } capture || owner != capture.Owner) {
            throw new InvalidOperationException("The recording owner changed.");
        }
        var autoSend = AutoSendRecording;
        active = null;
        try {
            using (capture) {
                var target = capture.Target ?? throw new InvalidOperationException("No microphone target was selected.");
                if (capture.IsPreview != (preview is not null) || capture.IsPreview && previewKey != target.Key) {
                    throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "The selected voice preview changed.");
                }
                async Task<AgentVoiceTranscriptionResult> ReviewAsync(AgentVoiceTranscriptionResult result) {
                    var review = target.RequiresReview || result.RequiresReview;
                    token.ThrowIfCancellationRequested();
                    if (!capture.IsPreview) {
                        var current = await voice.PrepareMicrophoneAsync(capture.Access, capture.ChatProviderId, token);
                        if (current.Key != target.Key || current.Settings.UpdatedAtUtc != capture.Revision) {
                            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice configuration changed during recording.");
                        }
                        review |= current.RequiresReview;
                    }
                    await verify(token);
                    return result with { RequiresReview = review, AutoSendRecording = autoSend && !review };
                }
                if (capture.Transcription is { } live) {
                    try {
                        await js.InvokeVoidAsync(VoiceJs + "stopLiveForOwner", token, owner);
                    } catch (JSException) when (live.IsFaulted) {
                        await live;
                        throw;
                    }
                    capture.Source!.Value.Complete();
                    var final = await live.WaitAsync(token);
                    return await ReviewAsync(final);
                }
                var recording = await js.InvokeAsync<BrowserVoiceRecording>(VoiceJs + "stopRecordingForOwner", token, owner);
                await verify(token);
                if (preview is null && capture.Revision != (await voice.GetSettingsAsync(token)).UpdatedAtUtc) {
                    throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice configuration changed during recording.");
                }
                async ValueTask VerifyRecordingAsync(CancellationToken ct) {
                    await verify(ct);
                    if (!capture.IsPreview && capture.Revision != (await voice.GetSettingsAsync(ct)).UpdatedAtUtc) {
                        throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice configuration changed during recording.");
                    }
                }
                var result = await recording.TranscribeAsync(voice, VerifyRecordingAsync, token, caller,
                    target.Key is null ? preview : target.Settings, target.Key);
                return await ReviewAsync(result);
            }
        } catch (JSDisconnectedException error) {
            throw new OperationCanceledException("The microphone disconnected.", error, token);
        }
    }

    public static async ValueTask DisposeOwnerAsync(IJSRuntime js, string owner) {
        try {
            await js.InvokeVoidAsync(VoiceJs + "disposeOwner", owner);
        } catch (JSDisconnectedException) {
            // The browser releases its media tracks on page teardown.
        }
    }

    public void Release(string owner) {
        if (active?.Owner == owner) {
            Dispose();
        }
    }

    public void Dispose() {
        var capture = active;
        active = null;
        capture?.Dispose();
    }

    private sealed class Capture(string owner, CancellationToken lifetime, AgentVoiceAccessSettings? access, Guid? chatProviderId) : IDisposable {
        public AgentVoiceAccessSettings? Access { get; } = access;
        public Guid? ChatProviderId { get; } = chatProviderId;
        private readonly CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        public string Owner { get; } = owner;
        public DateTimeOffset? Revision { get; set; }
        public AgentMicrophoneTarget? Target { get; set; }
        public bool IsPreview { get; set; }
        public bool DraftOnly { get; init; }
        public CancellationToken Token => cancellation.Token;
        public DotNetObjectReference<LiveAudioSource>? Source { get; set; }
        public Task<AgentVoiceTranscriptionResult>? Transcription { get; set; }

        public void Dispose() {
            Source?.Value.Abort();
            Source?.Dispose();
            cancellation.Cancel();
            if (Transcription is null || Transcription.IsCompletedSuccessfully) {
                cancellation.Dispose();
            } else {
                _ = ObserveTerminationAsync(Transcription);
            }
        }

        private async Task ObserveTerminationAsync(Task operation) {
            try {
                await operation;
            } catch (Exception exception) when (exception is not OutOfMemoryException) {
                // A retired microphone cannot publish a late result.
            } finally {
                cancellation.Dispose();
            }
        }
    }

    [JsonConverter(typeof(JsonStringEnumConverter<Interruption>))]
    public enum Interruption { Connection, Device, Backlog, Duration }

    public sealed class InterruptedException(Interruption reason) : InvalidOperationException("Live microphone interrupted.") {
        public Interruption Reason { get; } = reason;
    }

    public sealed class LiveAudioSource {
        private const int MaximumFrameBytes = 4800;
        private const int MaximumFrames = 3000;
        private const int BufferedFrames = 30;
        private const int MaximumPacketBytes = 5 * MaximumFrameBytes;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Channel<byte[]> queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(BufferedFrames) { SingleReader = true });
        private int expected;
        private InterruptedException? interruption;

        internal Task Ready => ready.Task;

        [JSInvokable]
        public bool Append(int index, byte[] frame) {
            if (frame is not { Length: > 0 and <= MaximumFrameBytes } || (frame.Length & 1) != 0 ||
                index >= MaximumFrames || index != Interlocked.Increment(ref expected) - 1) {
                Abort();
                return false;
            }
            if (queue.Writer.TryWrite(frame)) {
                return true;
            }
            Abort(Interruption.Backlog);
            return false;
        }

        [JSInvokable]
        public void Abort(Interruption reason = Interruption.Connection) {
            var failure = new InterruptedException(reason);
            if (Interlocked.CompareExchange(ref interruption, failure, null) is null) {
                queue.Writer.TryComplete(failure);
            }
        }

        internal void Complete() => queue.Writer.TryComplete();

        internal async IAsyncEnumerable<byte[]> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token) {
            ready.TrySetResult();
            try {
                await foreach (var frame in queue.Reader.ReadAllAsync(token)) {
                    token.ThrowIfCancellationRequested();
                    if (Volatile.Read(ref interruption) is { } error) {
                        throw error;
                    }
                    yield return DrainAvailable(frame);
                }
            } finally {
                queue.Writer.TryComplete();
            }
        }

        private byte[] DrainAvailable(byte[] first) {
            if (!queue.Reader.TryRead(out var next)) {
                return first;
            }
            // Only combine buffered audio. Each outgoing packet still passes the live authorization check.
            var packet = new byte[MaximumPacketBytes];
            first.CopyTo(packet, 0);
            var length = first.Length;
            do {
                next.CopyTo(packet, length);
                length += next.Length;
            } while (length <= MaximumPacketBytes - MaximumFrameBytes && queue.Reader.TryRead(out next));
            return packet[..length];
        }
    }
}
