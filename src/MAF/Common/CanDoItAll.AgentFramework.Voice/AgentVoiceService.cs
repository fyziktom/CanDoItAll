using System.Runtime.CompilerServices;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.AgentFramework.Voice;

public sealed partial class AgentVoiceService(
    IWorkflowSettingsService workflowSettingsService,
    IProviderRuntimeProfileSource providerSource,
    IAgentVoiceDriverFactory driverFactory,
    IAgentVoiceSpeechTextPreprocessor speechTextPreprocessor,
    IPromptFirewall? firewall = null,
    IInferenceAvailability? availability = null) : IAgentVoiceService
{
    public async Task<AgentVoiceSettings> GetSettingsAsync(CancellationToken cancellationToken = default) {
        var workflowSettings = await workflowSettingsService.GetSettingsAsync(cancellationToken);
        return workflowSettings.NormalizedVoiceSettings;
    }

    public async Task<AgentVoiceSettings> SaveSettingsAsync(
        AgentVoiceSettings settings,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = AgentVoiceSettingsNormalizer.Normalize(settings);
        var workflowSettings = await workflowSettingsService.GetSettingsAsync(cancellationToken);
        if (settings.UpdatedAtUtc != workflowSettings.UpdatedAtUtc) {
            throw new WorkflowSettingsConcurrencyException();
        }
        normalized.UpdatedAtUtc = null;
        try {
            var accepted = await workflowSettingsService.SaveSettingsAsync(workflowSettings with { VoiceSettings = normalized }, cancellationToken);
            normalized.UpdatedAtUtc = accepted.UpdatedAtUtc;
            return normalized;
        } catch (SettingsCommittedException<WorkflowSettings> committed) {
            normalized.UpdatedAtUtc = committed.Accepted.UpdatedAtUtc;
            throw new SettingsCommittedException<AgentVoiceSettings>(normalized, committed);
        }
    }

    public async Task<AgentVoiceTranscriptionResult> TranscribeAsync(
        AgentVoiceTranscriptionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var route = GetRoute(request.AgentVoiceAccess, request.AgentVoiceAccess?.Routing?.Files);
        var settings = route is null
            ? (await ResolveSettingsAsync(request.PreviewSettings, request.PreviewProviderKey,
                request.RevalidateAsync, cancellationToken)).SpeechToText
            : await TranscriptionSettingsAsync(route, cancellationToken);
        if (!settings.IsEnabled)
        {
            throw new AgentVoiceException(AgentVoiceFailureKind.Disabled, "Speech-to-text is disabled in AgentFramework voice settings.");
        }

        var provider = await ResolveProviderAsync(
            settings.ProviderProfileId,
            AgentProviderOperationKind.TranscribeSpeech,
            cancellationToken);
        if (request.AuthorizeProviderAsync is not null) {
            await request.AuthorizeProviderAsync(provider, cancellationToken);
        }
        EnsureTarget(provider, settings.DriverKind, request.PreviewProviderKey);
        RequireModel(provider, AgentProviderOperationKind.TranscribeSpeech, settings.Model);
        if (settings.DriverKind == AgentVoiceDriverKind.OpenAi && ProviderAudioCapabilityPolicy.IsRealtimeModel(settings.Model)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Choose an HTTP model for recorded audio.");
        }
        if (settings.DriverKind == AgentVoiceDriverKind.VoiceHttp &&
            VoiceHttpConfiguration.Read(provider).TranscriptionModel != settings.Model) {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Select the configured transcription model.");
        }
        var driver = driverFactory.CreateSpeechToTextDriver(settings.DriverKind);
        if (request.AudioChunks.Count > AgentVoiceInputCapacity.MaximumChunks ||
            request.AudioChunks.Count > 0 && request.AudioBytes.Length > 0 ||
            request.ReadAudioAsync is not null && (request.AudioBytes.Length != 0 || request.AudioChunks.Count != 0)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Supply one recording or at most 12 audio chunks.");
        }
        var audioChunks = request.ReadAudioAsync is null
            ? ResolveTranscriptionChunks(request)
            : await request.ReadAudioAsync(cancellationToken);
        if (audioChunks.Count is < 1 or > AgentVoiceInputCapacity.MaximumChunks ||
            audioChunks.Sum(chunk => (long)chunk.AudioBytes.Length) > AgentVoiceInputCapacity.MaximumAudioBytes) {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Invalid audio length or chunk count.");
        }
        for (var index = 0; index < audioChunks.Count; index++) {
            if (audioChunks[index].AudioBytes.Length == 0) {
                throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, $"Speech-to-text input audio chunk {index + 1} is empty.");
            }
        }

        async ValueTask RevalidateAsync(CancellationToken token) {
            var current = request.PreviewSettings is null && route is null ? (await GetSettingsAsync(token)).SpeechToText : settings;
            if (!current.IsEnabled || current.ProviderProfileId != settings.ProviderProfileId ||
                current.Model != settings.Model || current.DriverKind != settings.DriverKind ||
                current.Prompt != settings.Prompt || current.Language != settings.Language) {
                throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Transcription settings have changed.");
            }
            await VerifyProviderAsync(provider, AgentProviderOperationKind.TranscribeSpeech, request.RevalidateAsync, token);
        }

        var transcriptSegments = new List<string>();
        for (var index = 0; index < audioChunks.Count; index++)
        {
            await RevalidateAsync(cancellationToken);
            var chunk = audioChunks[index];
            var result = await driver.TranscribeAsync(
                new SpeechToTextDriverRequest(
                    provider,
                    settings,
                    chunk.AudioBytes,
                    NormalizeFileName(chunk.FileName),
                    NormalizeContentType(chunk.ContentType),
                    RevalidateAsync, request.Caller),
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(result.Text) || result.Model != settings.Model)
            {
                throw new AgentVoiceException(AgentVoiceFailureKind.ProviderUnavailable, $"Speech-to-text returned empty text or an unexpected model for audio chunk {index + 1}.");
            }

            transcriptSegments.Add(result.Text.Trim());
        }

        await RevalidateAsync(cancellationToken);
        availability?.ObserveSuccess(provider, AgentProviderOperationKind.TranscribeSpeech, settings.Model);
        return new AgentVoiceTranscriptionResult(string.Join(Environment.NewLine, transcriptSegments), settings.Model);
    }

    public async Task<AgentVoiceSynthesisResult> SynthesizeAsync(
        AgentVoiceSynthesisRequest request,
        CancellationToken cancellationToken = default)
    {
        var context = await CreateSynthesisContextAsync(request, cancellationToken);

        var result = await SynthesizePartAsync(context, context.PreparedText.SpokenText, cancellationToken);

        return result with
        {
            SpokenText = context.PreparedText.SpokenText,
            IdentifiersOmitted = context.PreparedText.IdentifiersOmitted,
            IdentifierOmissionNoticeIncluded = context.PreparedText.IdentifierOmissionNoticeIncluded,
            ChunkIndex = 0,
            ChunkCount = 1
        };
    }

    public async IAsyncEnumerable<AgentVoiceSynthesisResult> SynthesizeChunksAsync(
        AgentVoiceSynthesisRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var context = await CreateSynthesisContextAsync(request, cancellationToken);
        var chunks = AgentVoiceSpeechTextChunker.Split(context.PreparedText.SpokenText);
        if (chunks.Count == 0)
        {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Text-to-speech input text is required.");
        }

        for (var index = 0; index < chunks.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = chunks[index];
            var result = await SynthesizePartAsync(context, chunk, cancellationToken);

            yield return result with
            {
                SpokenText = chunk,
                IdentifiersOmitted = context.PreparedText.IdentifiersOmitted,
                IdentifierOmissionNoticeIncluded = context.PreparedText.IdentifierOmissionNoticeIncluded && index == 0,
                ChunkIndex = index,
                ChunkCount = chunks.Count
            };
        }
    }

    public async Task<AgentVoiceSynthesisResult> SynthesizeSampleAsync(
        string? sampleText = null,
        CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        var text = string.IsNullOrWhiteSpace(sampleText)
            ? settings.SampleText
            : sampleText.Trim();
        return await SynthesizeAsync(
            new AgentVoiceSynthesisRequest(text),
            cancellationToken);
    }

    private async Task<AgentVoiceSettings> ResolveSettingsAsync(AgentVoiceSettings? preview, ProviderRuntimeKey? key,
        Func<CancellationToken, ValueTask>? verifyAccess, CancellationToken token) {
        if (preview is null && key is null) {
            return await GetSettingsAsync(token);
        }
        if (preview is null || key is null || verifyAccess is null) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice preview requires an authorized provider selection.");
        }
        var snapshot = AgentVoiceSettingsNormalizer.Normalize(preview);
        await verifyAccess(token);
        return snapshot;
    }

    private static void EnsureTarget(ProviderProfile provider, AgentVoiceDriverKind driver, ProviderRuntimeKey? previewKey) {
        if (previewKey is not null && ProviderRuntimeDescriptor.FromProfile(provider).Key != previewKey) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "The selected preview provider has changed.");
        }
        var compatible = driver switch {
            AgentVoiceDriverKind.OpenAi => provider.Kind == ProviderKind.OpenAi,
            AgentVoiceDriverKind.VoiceHttp => provider.Kind == ProviderKind.VoiceHttp,
            AgentVoiceDriverKind.OpenAiRealtime => ProviderAudioCapabilityPolicy.IsAvailable(
                provider, AgentProviderOperationKind.SynthesizeRealtimeSpeech),
            _ => false
        };
        if (!compatible) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "The selected voice driver does not match the provider.");
        }
    }

    private static void ValidateSpeech(ProviderProfile provider, AgentTextToSpeechSettings settings, string voiceId) {
        var valid = settings.DriverKind switch {
            AgentVoiceDriverKind.VoiceHttp => VoiceHttpConfiguration.Read(provider) is var configuration &&
                configuration.SpeechModel == settings.Model && configuration.AllowsVoice(voiceId) &&
                settings.ResponseFormat == AgentVoiceDefaults.WaveFormat && settings.Instructions.Length == 0,
            AgentVoiceDriverKind.OpenAiRealtime when provider.IsSourceManaged =>
                settings.ResponseFormat == AgentVoiceDefaults.WaveFormat && settings.Instructions.Length == 0 &&
                InferenceServices.Voices(provider, AgentProviderOperationKind.SynthesizeRealtimeSpeech, settings.Model)
                    .Contains(voiceId, StringComparer.Ordinal),
            AgentVoiceDriverKind.OpenAiRealtime => settings.Model == AgentVoiceDefaults.OpenAiRealtimeSpeechModel &&
                AgentVoiceDefaults.OpenAiRealtimeVoiceIds.Contains(voiceId, StringComparer.Ordinal) &&
                settings.ResponseFormat == AgentVoiceDefaults.WaveFormat && settings.Instructions.Length == 0,
            AgentVoiceDriverKind.OpenAi when provider.IsSourceManaged => settings.ResponseFormat == AgentVoiceDefaults.WaveFormat &&
                InferenceServices.Voices(provider, AgentProviderOperationKind.SynthesizeSpeech, settings.Model).Contains(voiceId, StringComparer.Ordinal),
            AgentVoiceDriverKind.OpenAi => !ProviderAudioCapabilityPolicy.IsRealtimeModel(settings.Model) &&
                AgentVoiceDefaults.OpenAiSpeechVoices(settings.Model).Contains(voiceId, StringComparer.Ordinal),
            _ => false
        };
        if (!valid) {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "The model, voice, audio format or instructions are unsupported by this provider.");
        }
    }

    private async Task<ProviderProfile> ResolveProviderAsync(
        Guid? providerProfileId,
        AgentProviderOperationKind operation,
        CancellationToken cancellationToken)
    {
        if (!providerProfileId.HasValue)
        {
            throw new AgentVoiceException(AgentVoiceFailureKind.ProviderUnavailable, "A provider profile must be selected for voice.");
        }

        var provider = await providerSource.GetProviderAsync(providerProfileId.Value, cancellationToken)
            ?? throw new AgentVoiceException(AgentVoiceFailureKind.ProviderUnavailable, "The configured voice provider was not found.");
        if (!provider.IsEnabled)
        {
            throw new AgentVoiceException(AgentVoiceFailureKind.ProviderUnavailable, "The configured voice provider is disabled.");
        }

        if (provider.IsSourceManaged && (!InferenceServices.IsVoice(operation) || !InferenceServices.Supports(provider, operation))) {
            throw new ProviderAudioCapabilityException(provider.Id, operation);
        }
        if (!ProviderAudioCapabilityPolicy.IsAvailable(provider, operation)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable,
                "The selected profile does not support this voice operation.");
        }

        return provider;
    }

    private async Task<AgentVoiceSynthesisContext> CreateSynthesisContextAsync(
        AgentVoiceSynthesisRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Text-to-speech input text is required.");
        }

        var route = GetRoute(request.AgentVoiceAccess, request.AgentVoiceAccess?.Routing?.Speech);
        var settings = route is null
            ? (await ResolveSettingsAsync(request.PreviewSettings, request.PreviewProviderKey,
                request.RevalidateAsync, cancellationToken)).TextToSpeech
            : await SynthesisSettingsAsync(route, cancellationToken);
        if (!settings.IsEnabled)
        {
            throw new AgentVoiceException(AgentVoiceFailureKind.Disabled, "Text-to-speech is disabled in AgentFramework voice settings.");
        }

        var operation = settings.DriverKind == AgentVoiceDriverKind.OpenAiRealtime
            ? AgentProviderOperationKind.SynthesizeRealtimeSpeech
            : AgentProviderOperationKind.SynthesizeSpeech;
        var provider = await ResolveProviderAsync(
            settings.ProviderProfileId,
            operation,
            cancellationToken);
        if (request.AuthorizeProviderAsync is not null) {
            await request.AuthorizeProviderAsync(provider, cancellationToken);
        }
        EnsureTarget(provider, settings.DriverKind, request.PreviewProviderKey);
        RequireModel(provider, operation, settings.Model);
        var driver = driverFactory.CreateTextToSpeechDriver(settings.DriverKind);
        var voiceId = request.VoiceIdOverride is null
            ? AgentVoiceSettingsNormalizer.ResolveEffectiveVoiceId(settings, request.AgentVoiceAccess)
            : request.VoiceIdOverride.Trim();
        var allowedVoices = InferenceServices.Voices(provider, operation, settings.Model);
        if (route is not null && voiceId != route.VoiceId || allowedVoices.Count != 0 && !allowedVoices.Contains(voiceId, StringComparer.Ordinal)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "This voice is not permitted by the agent or provider.");
        }
        ValidateSpeech(provider, settings, voiceId);
        var preparedText = speechTextPreprocessor.Prepare(
            request.Text,
            request.SuppressIdentifierOmissionNotice);

        if (string.IsNullOrWhiteSpace(preparedText.SpokenText))
        {
            throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Text-to-speech prepared speech text is empty.");
        }

        var permission = await AuthorizeSpeechAsync(request, preparedText.SpokenText, cancellationToken);
        async ValueTask RevalidateAsync(CancellationToken token) {
            var current = request.PreviewSettings is null && route is null ? (await GetSettingsAsync(token)).TextToSpeech : settings;
            if (!current.IsEnabled || current.ProviderProfileId != settings.ProviderProfileId ||
                current.Model != settings.Model || current.DriverKind != settings.DriverKind ||
                current.VoiceId != settings.VoiceId || current.Instructions != settings.Instructions ||
                current.ResponseFormat != settings.ResponseFormat) {
                throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Speech settings have changed.");
            }
            await VerifyProviderAsync(provider, operation, request.RevalidateAsync, token);
            try {
                await permission.RequireCurrentAsync(token);
            } catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException) {
                throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Speech authorization expired.");
            }
        }
        return new AgentVoiceSynthesisContext(provider, settings, driver, voiceId, preparedText, RevalidateAsync, request.Caller);
    }

    private async ValueTask<PromptAuthorization> AuthorizeSpeechAsync(AgentVoiceSynthesisRequest request, string spokenText,
        CancellationToken token) {
        if (firewall is null) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Speech policy verification is unavailable.");
        }
        const PromptChannel channel = PromptChannel.SpeechSynthesis;
        var permission = await firewall.AuthorizeAsync(channel, () => new(channel, spokenText) {
            Credential = request.Caller.ToPromptCredential(), RevalidateAsync = request.RevalidateAsync
        }, token);
        if (!permission.Inspection.Allowed) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Speech could not be authorized.");
        }
        if (permission.OutputMode == PromptOutputMode.None) {
            return permission;
        }
        if (request.RevalidateAsync is not null) {
            await request.RevalidateAsync(token);
        }
        var output = await firewall.AuthorizeOutputAsync(new(channel, spokenText) {
            OperationId = Guid.CreateVersion7(), ParentInspectionId = permission.InspectionId,
            Credential = request.Caller.ToPromptCredential(), RevalidateAsync = request.RevalidateAsync
        }, PromptOutputKind.SpeechText, permission.Revision, token);
        return output.Inspection.Allowed
            ? output
            : throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Speech was withheld by policy.");
    }

    private async ValueTask VerifyProviderAsync(ProviderProfile expected, AgentProviderOperationKind operation,
        Func<CancellationToken, ValueTask>? verifyAccess, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var current = await ResolveProviderAsync(expected.Id, operation, token);
        if (ProviderRuntimeDescriptor.FromProfile(expected).Key != ProviderRuntimeDescriptor.FromProfile(current).Key) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "The voice provider has changed.");
        }
        if (verifyAccess is not null) {
            await verifyAccess(token);
        }
        token.ThrowIfCancellationRequested();
    }

    private async Task<AgentVoiceSynthesisResult> SynthesizePartAsync(AgentVoiceSynthesisContext context,
        string text, CancellationToken token) {
        await context.RevalidateAsync(token);
        var result = await context.Driver.SynthesizeAsync(new(context.Provider, context.Settings, text,
            context.VoiceId, context.RevalidateAsync, context.Caller), token);
        await context.RevalidateAsync(token);
        if (result.AudioBytes.Length == 0 || result.Model != context.Settings.Model || result.VoiceId != context.VoiceId ||
            result.ResponseFormat != context.Settings.ResponseFormat) {
            throw new AgentVoiceException(AgentVoiceFailureKind.ProviderUnavailable, "Invalid speech response.");
        }
        var operation = context.Settings.DriverKind == AgentVoiceDriverKind.OpenAiRealtime
            ? AgentProviderOperationKind.SynthesizeRealtimeSpeech
            : AgentProviderOperationKind.SynthesizeSpeech;
        availability?.ObserveSuccess(context.Provider, operation, result.Model, result.VoiceId);
        return result;
    }

    private static IReadOnlyList<AgentVoiceAudioChunk> ResolveTranscriptionChunks(
        AgentVoiceTranscriptionRequest request)
    {
        if (request.AudioChunks.Count > 0)
        {
            return request.AudioChunks
                .Select((chunk, index) => new AgentVoiceAudioChunk(
                    chunk.AudioBytes,
                    NormalizeFileName(string.IsNullOrWhiteSpace(chunk.FileName)
                        ? BuildChunkFileName(request.FileName, index)
                        : chunk.FileName),
                    NormalizeContentType(string.IsNullOrWhiteSpace(chunk.ContentType)
                        ? request.ContentType
                        : chunk.ContentType)))
                .ToList();
        }

        return request.AudioBytes.Length == 0
            ? []
            : [new AgentVoiceAudioChunk(
                request.AudioBytes,
                NormalizeFileName(request.FileName),
                NormalizeContentType(request.ContentType))];
    }

    private static string NormalizeFileName(string fileName)
    {
        var normalized = string.IsNullOrWhiteSpace(fileName)
            ? "voice-input.webm"
            : Path.GetFileName(fileName.Trim());

        return string.IsNullOrWhiteSpace(normalized) ? "voice-input.webm" : normalized;
    }

    private static string NormalizeContentType(string contentType)
    {
        return string.IsNullOrWhiteSpace(contentType)
            ? "audio/webm"
            : contentType.Trim();
    }

    private static string BuildChunkFileName(string fileName, int index)
    {
        var normalized = NormalizeFileName(fileName);
        var extension = Path.GetExtension(normalized);
        var name = Path.GetFileNameWithoutExtension(normalized);
        return string.IsNullOrWhiteSpace(extension)
            ? $"{name}-{index + 1}"
            : $"{name}-{index + 1}{extension}";
    }

    private sealed record AgentVoiceSynthesisContext(
        ProviderProfile Provider,
        AgentTextToSpeechSettings Settings,
        ITextToSpeechVoiceDriver Driver,
        string VoiceId,
        AgentVoiceSpeechTextPreparationResult PreparedText,
        Func<CancellationToken, ValueTask> RevalidateAsync,
        ProviderHistory.HistoryCaller? Caller);
}
