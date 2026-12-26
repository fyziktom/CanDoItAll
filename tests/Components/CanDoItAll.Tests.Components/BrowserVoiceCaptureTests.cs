using Bunit;
using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Interruption = CanDoItAll.AgentFramework.Components.BrowserVoiceCapture.Interruption;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class BrowserVoiceCaptureTests : IDisposable {
    private const string Owner = "test-microphone";
    private const string Start = "CanDoItAll.agentFramework.voice.startLiveForOwner";
    private const string Stop = "CanDoItAll.agentFramework.voice.stopLiveForOwner";
    private const int FrameBytes = 4800;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly BunitContext browser = new();
    private readonly BrowserVoiceCapture capture = new();
    private readonly PausedTranscriber voice = new();
    private IJSRuntime Js => browser.Services.GetRequiredService<IJSRuntime>();

    [Fact]
    public async Task Live_audio_delivers_the_first_frame_immediately_then_drains_a_burst_in_order_without_padding() {
        var source = await StartPausedAsync();
        browser.JSInterop.SetupVoid(Stop, Owner).SetVoidResult();
        var expected = new List<byte>(new byte[FrameBytes]);
        for (var index = 1; index <= 13; index++) {
            var frame = Enumerable.Repeat((byte)index, index == 13 ? 6 : FrameBytes).ToArray();
            Assert.True(source.Append(index, frame));
            expected.AddRange(frame);
        }

        voice.Resume.SetResult();
        var result = await StopAsync();
        Assert.Equal("complete", result.Text);
        Assert.Equal(new[] { FrameBytes, 5 * FrameBytes, 5 * FrameBytes, 2 * FrameBytes + 6 },
            voice.Packets.Select(packet => packet.Length));
        Assert.Equal(expected, voice.Packets.SelectMany(packet => packet));
        Assert.False(capture.IsActive);
    }

    [Theory]
    [InlineData(Interruption.Backlog)]
    [InlineData(Interruption.Connection)]
    [InlineData(Interruption.Device)]
    public async Task An_interrupted_stream_rejects_the_remaining_audio_and_never_returns_a_partial_message(Interruption reason) {
        var source = await StartPausedAsync();
        switch (reason) {
            case Interruption.Backlog:
                for (var index = 1; index <= 30; index++) {
                    Assert.True(source.Append(index, new byte[FrameBytes]));
                }
                Assert.False(source.Append(31, new byte[FrameBytes]));
                break;
            case Interruption.Connection:
                Assert.False(source.Append(2, [1, 2]));
                break;
            case Interruption.Device:
                Assert.True(source.Append(1, [1, 2]));
                source.Abort(reason);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(reason));
        }

        source.Abort(Interruption.Duration);
        voice.Resume.SetResult();
        var failure = await Assert.ThrowsAsync<BrowserVoiceCapture.InterruptedException>(
            () => capture.LiveCompletion!.WaitAsync(Timeout));
        Assert.Equal(reason, failure.Reason);
        browser.JSInterop.SetupVoid(Stop, Owner).SetException(new JSException("Live capture stopped."));
        var stopped = await Assert.ThrowsAsync<BrowserVoiceCapture.InterruptedException>(StopAsync);
        Assert.Equal(reason, stopped.Reason);
        Assert.Single(voice.Packets);
        Assert.False(capture.IsActive);
    }

    private async Task<BrowserVoiceCapture.LiveAudioSource> StartPausedAsync() {
        browser.JSInterop.Setup<bool>("confirm", _ => true).SetResult(true);
        browser.JSInterop.SetupVoid(Start, _ => true).SetVoidResult();
        Assert.True(await capture.StartAsync(Js, Owner, voice, voice, VerifyAsync, CancellationToken.None).WaitAsync(Timeout));
        var invocation = Assert.Single(browser.JSInterop.Invocations[Start]);
        var source = Assert.IsType<DotNetObjectReference<BrowserVoiceCapture.LiveAudioSource>>(invocation.Arguments[1]).Value;
        var first = new byte[FrameBytes];
        Assert.True(source.Append(0, first));
        await voice.Paused.Task.WaitAsync(Timeout);
        Assert.Equal(first, Assert.Single(voice.Packets));
        return source;
    }

    private Task<AgentVoiceTranscriptionResult> StopAsync() =>
        capture.StopAsync(Js, Owner, voice, VerifyAsync, CancellationToken.None).WaitAsync(Timeout);

    private static ValueTask VerifyAsync(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }

    public void Dispose() {
        capture.Dispose();
        browser.Dispose();
    }

    private sealed class PausedTranscriber : IAgentVoiceService, IAgentLiveTranscriptionService {
        private readonly BrowserMicrophoneFixture microphone = new();
        public TaskCompletionSource Paused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<byte[]> Packets { get; } = [];

        public Task<AgentVoiceSettings> GetSettingsAsync(CancellationToken cancellationToken) {
            microphone.Settings.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
            microphone.Settings.LiveSpeechToText.IsEnabled = true;
            return Task.FromResult(microphone.Settings);
        }

        public async Task<AgentVoiceTranscriptionResult> TranscribeAsync(IAsyncEnumerable<byte[]> frames,
            Func<CancellationToken, ValueTask> verify, HistoryCaller? caller, AgentVoiceSettings? previewSettings,
            CancellationToken token, ProviderRuntimeKey? previewKey = null, Action<string>? partial = null) {
            await foreach (var packet in frames.WithCancellation(token)) {
                Packets.Add(packet);
                Paused.TrySetResult();
                await Resume.Task.WaitAsync(token);
            }
            return new("complete", microphone.Settings.LiveSpeechToText.Model);
        }

        public Task<AgentVoiceSettings> SaveSettingsAsync(AgentVoiceSettings settings, CancellationToken token) => throw new NotSupportedException();
        public Task<AgentVoiceTranscriptionResult> TranscribeAsync(AgentVoiceTranscriptionRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<AgentVoiceSynthesisResult> SynthesizeAsync(AgentVoiceSynthesisRequest request, CancellationToken token) => throw new NotSupportedException();
        public IAsyncEnumerable<AgentVoiceSynthesisResult> SynthesizeChunksAsync(AgentVoiceSynthesisRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<AgentVoiceSynthesisResult> SynthesizeSampleAsync(string? sampleText, CancellationToken token) => throw new NotSupportedException();
    }
}
