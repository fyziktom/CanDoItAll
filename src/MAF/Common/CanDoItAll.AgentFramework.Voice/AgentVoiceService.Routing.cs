using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Voice;

public sealed partial class AgentVoiceService {
    public async Task<AgentMicrophoneTarget> PrepareMicrophoneAsync(AgentVoiceAccessSettings? access,
        Guid? chatProviderId, CancellationToken token) {
        var route = GetRoute(access, access?.Routing?.Microphone);
        var settings = AgentVoiceSettingsNormalizer.Normalize(await GetSettingsAsync(token));
        if (route is not null) {
            var input = await TranscriptionSettingsAsync(route, token);
            if (route.DriverKind == AgentVoiceDriverKind.OpenAiRealtime) {
                settings.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
                settings.LiveSpeechToText = input;
            } else {
                settings.MicrophoneMode = AgentVoiceMicrophoneMode.AfterStop;
                settings.SpeechToText = input;
            }
        }
        var live = settings.MicrophoneMode == AgentVoiceMicrophoneMode.Live;
        var selected = live ? settings.LiveSpeechToText : settings.SpeechToText;
        if (!selected.IsEnabled) {
            throw new AgentVoiceException(AgentVoiceFailureKind.Disabled, "Microphone transcription is disabled.");
        }
        var operation = live ? AgentProviderOperationKind.TranscribeRealtimeSpeech : AgentProviderOperationKind.TranscribeSpeech;
        var profile = await ResolveProviderAsync(selected.ProviderProfileId, operation, token);
        RequireModel(profile, operation, selected.Model);
        var review = profile.IsPrivateProvider && (chatProviderId is not { } chatId ||
            await providerSource.GetProviderAsync(chatId, token) is not { IsEnabled: true, IsPrivateProvider: true });
        return new(settings, ProviderRuntimeDescriptor.FromProfile(profile).Key, profile.Name, review);
    }

    private static AgentVoiceRoute? GetRoute(AgentVoiceAccessSettings? access, AgentVoiceRoute? route) {
        if (access is { CanUseVoiceMode: false }) {
            throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "This agent does not allow voice mode.");
        }
        if (route is { IsEnabled: false }) {
            throw new AgentVoiceException(AgentVoiceFailureKind.Disabled, "This voice operation is disabled for the agent.");
        }
        return route;
    }

    private static void RequireModel(ProviderProfile profile, AgentProviderOperationKind operation, string model) {
        if (!InferenceServices.Allows(profile, operation, model)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "This voice model is unavailable on the selected service.");
        }
    }

    private async Task<string> ResolveModelAsync(AgentVoiceRoute route, bool speech, CancellationToken token) {
        var operation = route.Operation(speech);
        var profile = await ResolveProviderAsync(route.ProviderProfileId, operation, token);
        try {
            return route.ResolveModel(profile, operation);
        } catch (InvalidOperationException error) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, error.Message);
        }
    }

    private async Task<AgentSpeechToTextSettings> TranscriptionSettingsAsync(AgentVoiceRoute route, CancellationToken token) =>
        new() {
            IsEnabled = true,
            DriverKind = route.DriverKind,
            ProviderProfileId = route.ProviderProfileId,
            Model = await ResolveModelAsync(route, false, token),
            Language = route.Language
        };

    private async Task<AgentTextToSpeechSettings> SynthesisSettingsAsync(AgentVoiceRoute route, CancellationToken token) =>
        new() {
            IsEnabled = true,
            DriverKind = route.DriverKind,
            ProviderProfileId = route.ProviderProfileId,
            Model = await ResolveModelAsync(route, true, token),
            VoiceId = route.VoiceId,
            ResponseFormat = AgentVoiceDefaults.WaveFormat
        };
}
