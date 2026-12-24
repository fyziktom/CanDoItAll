using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Voice;

public interface IAgentLiveTranscriptionService {
    Task<AgentVoiceTranscriptionResult> TranscribeAsync(IAsyncEnumerable<byte[]> frames,
        Func<CancellationToken, ValueTask> verify, HistoryCaller? caller,
        AgentVoiceSettings? previewSettings, CancellationToken token, ProviderRuntimeKey? previewKey = null,
        Action<string>? partial = null);
}

internal sealed class AgentLiveTranscriptionService(IAgentVoiceService voice, IProviderRuntimeProfileSource profiles,
    IProviderRuntimeDescriptorStore descriptors, IProviderRuntimePool pool, AgentVoiceInputCapacity capacity)
    : IAgentLiveTranscriptionService {
    public async Task<AgentVoiceTranscriptionResult> TranscribeAsync(IAsyncEnumerable<byte[]> frames,
        Func<CancellationToken, ValueTask> verify, HistoryCaller? caller,
        AgentVoiceSettings? previewSettings, CancellationToken token, ProviderRuntimeKey? previewKey = null,
        Action<string>? partial = null) {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(verify);
        await verify(token);
        var saved = await voice.GetSettingsAsync(token);
        var selected = AgentVoiceSettingsNormalizer.Normalize(previewSettings ?? saved);
        var input = selected.LiveSpeechToText;
        if (!input.IsEnabled || selected.MicrophoneMode != AgentVoiceMicrophoneMode.Live ||
            input.DriverKind != AgentVoiceDriverKind.OpenAiRealtime || input.ProviderProfileId is not { } id ||
            input.Model != AgentVoiceDefaults.OpenAiLiveTranscriptionModel || input.Prompt.Length != 0) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "Select an enabled Realtime transcription route.");
        }

        const AgentProviderOperationKind operation = AgentProviderOperationKind.TranscribeRealtimeSpeech;
        var provider = await profiles.GetProviderAsync(id, token);
        if (provider is not { IsEnabled: true, Purpose: ProviderProfilePurpose.Chat } ||
            !ProviderLifecycleRules.IsPublicOpenAi(provider)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.ProviderUnavailable, "Realtime requires an active public OpenAI profile.");
        }
        ProviderAudioCapabilityPolicy.EnsureAvailable(provider, operation);
        var expected = ProviderRuntimeDescriptor.FromProfile(provider).Key;
        if (previewSettings is null ? previewKey is not null : previewKey != expected) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "The selected live preview provider has changed.");
        }

        using var access = new SemaphoreSlim(1, 1);
        async ValueTask RevalidateAsync(CancellationToken ct) {
            await access.WaitAsync(ct);
            try {
                await VerifyRouteAsync(ct);
            } finally {
                access.Release();
            }
        }

        async ValueTask VerifyRouteAsync(CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            var current = await voice.GetSettingsAsync(ct);
            var active = await profiles.GetProviderAsync(id, ct);
            if (saved.UpdatedAtUtc != current.UpdatedAtUtc ||
                active is not { IsEnabled: true } || !ProviderLifecycleRules.IsPublicOpenAi(active) ||
                active.RuntimeGeneration != provider.RuntimeGeneration ||
                ProviderRuntimeDescriptor.FromProfile(active).Key != expected) {
                throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice configuration changed. Restart dictation.");
            }
            await verify(ct);
            ct.ThrowIfCancellationRequested();
        }

        using var reservation = capacity.Reserve(caller?.CredentialId?.ToString() ?? caller?.Subject ?? "live", 65536, 131072);
        var query = new ProviderDispatchQuery(provider, AgentProviderCapabilityKind.SpeechToText, operation, input.Model);
        var payload = new ProviderSpeechToTextRequest(provider, input.Model, [], input.Language, input.Prompt) {
            LivePcmFrames = frames,
            PartialTranscript = partial,
            RevalidateAsync = RevalidateAsync,
            History = HistoryInvocationContext.Create(caller: caller)
        };
        var handle = await pool.AcquireAsync(descriptors, provider, token);
        var result = await handle.DispatchAsync(new ProviderRuntimeDispatchRequest<ProviderSpeechToTextRequest>(query, payload),
            (context, ct) => handle.ProviderFactory.Resolve<IProviderSpeechToTextDriver>(context.Query.Provider.Kind)
                .TranscribeSpeechAsync(context.Payload, ct), token);
        await RevalidateAsync(token);
        if (result.Model != input.Model || string.IsNullOrWhiteSpace(result.Text)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.ProviderUnavailable, "Invalid live transcript.");
        }
        return new(result.Text, result.Model);
    }
}
