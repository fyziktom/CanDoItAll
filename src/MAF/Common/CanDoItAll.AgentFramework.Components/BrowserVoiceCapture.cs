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
        Action<string>? partial = null, AgentVoiceAccessSettings? access = null, Guid? chatProviderId = null) {
        if (active is not null) {
            throw new InvalidOperationException("The microphone is already active.");
        }
        var capture = new Capture(owner, lifetime, access, chatProviderId);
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
            if (preview is null && !await js.InvokeAsync<bool>("confirm", token,
                $"Stream microphone audio now to OpenAI (api.openai.com) for live transcription via {target.ProviderName} · {settings.LiveSpeechToText.Model}? The final transcript may be sent to the selected agent. Provider charges may apply.")) {
                throw new OperationCanceledException("Live microphone declined.");
            }
            await verify(token);
            var source = new LiveAudioSource();
            capture.Source = DotNetObjectReference.Create(source);
            var transcription = live.TranscribeAsync(source.ReadAsync(token), verify, caller,
                target.Key is null ? preview : target.Settings, token, target.Key, partial);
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
                    return result with { RequiresReview = review };
                }
                if (capture.Transcription is { } live) {
                    await js.InvokeVoidAsync(VoiceJs + "stopLiveForOwner", token, owner);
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

    public sealed class LiveAudioSource {
        private const int MaximumFrameBytes = 4800;
        private const int MaximumFrames = 3000;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Channel<byte[]> queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(10) { SingleReader = true });
        private int expected;
        private volatile bool interrupted;

        internal Task Ready => ready.Task;

        [JSInvokable]
        public bool Append(int index, byte[] frame) {
            if (frame is not { Length: > 0 and <= MaximumFrameBytes } || (frame.Length & 1) != 0 ||
                index >= MaximumFrames || index != Interlocked.Increment(ref expected) - 1 || !queue.Writer.TryWrite(frame)) {
                Abort();
                return false;
            }
            return true;
        }

        [JSInvokable]
        public void Abort() {
            interrupted = true;
            queue.Writer.TryComplete(new InvalidOperationException("Live microphone interrupted."));
        }

        internal void Complete() => queue.Writer.TryComplete();

        internal async IAsyncEnumerable<byte[]> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token) {
            ready.TrySetResult();
            try {
                await foreach (var frame in queue.Reader.ReadAllAsync(token)) {
                    token.ThrowIfCancellationRequested();
                    if (interrupted) {
                        throw new InvalidOperationException("Live microphone interrupted.");
                    }
                    yield return frame;
                }
            } finally {
                queue.Writer.TryComplete();
            }
        }
    }
}
