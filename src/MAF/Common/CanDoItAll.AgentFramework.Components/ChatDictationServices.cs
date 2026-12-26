using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using Microsoft.JSInterop;

namespace CanDoItAll.AgentFramework.Components;

public sealed record ChatMicrophoneOption(Guid? Key, string Label, AgentVoiceRoute Route);

public sealed class ChatDictationServices(IJSRuntime js, IAgentVoiceService? voice = null,
    IAgentLiveTranscriptionService? live = null, IProviderRuntimeProfileSource? providers = null, IInferenceCatalog? catalog = null) {
    public bool Available => voice is not null && providers is not null;

    public async Task<IReadOnlyList<ChatMicrophoneOption>> GetOptionsAsync(CancellationToken token) {
        if (voice is null || providers is null) {
            return [];
        }
        var filter = catalog is { Filtering: true } ? await catalog.ReadAsync(token, InferenceAudience.Conversations) : null;
        var settings = await voice.GetSettingsAsync(token);
        var useLive = settings.MicrophoneMode == AgentVoiceMicrophoneMode.Live;
        var workspace = useLive ? settings.LiveSpeechToText : settings.SpeechToText;
        var choices = new List<ChatMicrophoneOption>();
        foreach (var provider in await providers.ListProvidersAsync(token)) {
            if (!provider.IsEnabled) {
                continue;
            }
            if (live is not null) {
                AddModels(provider, AgentProviderOperationKind.TranscribeRealtimeSpeech);
            }
            AddModels(provider, AgentProviderOperationKind.TranscribeSpeech);
        }
        return choices.OrderBy(item => item.Key.HasValue).ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase).ToArray();

        void AddModels(ProviderProfile provider, AgentProviderOperationKind operation) {
            var realtime = operation == AgentProviderOperationKind.TranscribeRealtimeSpeech;
            var driver = realtime ? AgentVoiceDriverKind.OpenAiRealtime
                : provider.Kind == ProviderKind.VoiceHttp ? AgentVoiceDriverKind.VoiceHttp : AgentVoiceDriverKind.OpenAi;
            foreach (var model in InferenceServices.Models(provider, operation)) {
                if (filter?.Includes(provider.Id, operation, model) == false) {
                    continue;
                }
                var inherited = workspace.IsEnabled && useLive == realtime && workspace.ProviderProfileId == provider.Id && workspace.Model == model;
                var route = new AgentVoiceRoute {
                    IsEnabled = true, ProviderProfileId = provider.Id, DriverKind = driver, Model = model,
                    Language = inherited ? workspace.Language : string.Empty
                };
                var label = $"{(realtime ? "Live" : "After stop")} · {provider.Name} · {model} · {(provider.IsPrivateProvider ? "Private" : "External")}";
                choices.Add(new(inherited ? null : Guid.NewGuid(), inherited ? $"{label} · Workspace" : label, route));
            }
        }
    }

    public async Task StartAsync(BrowserVoiceCapture capture, string owner, Func<CancellationToken, ValueTask> verify,
        Guid chatProviderId, ChatMicrophoneOption option, string language, HistoryCaller? caller, Action<string> partial, CancellationToken token) {
        await verify(token);
        if (!(await GetOptionsAsync(token)).Any(item => item.Route == option.Route && item.Key.HasValue == option.Key.HasValue)) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "The microphone selection has changed.");
        }
        var access = new AgentVoiceAccessSettings {
            CanUseVoiceMode = true, Routing = new AgentVoiceRouting { Microphone = option.Route with { Language = language } }
        };
        await capture.StartAsync(js, owner, voice!, live, verify, token, caller, partial: partial, access: access,
            chatProviderId: chatProviderId, draftOnly: true);
    }

    public async Task<string> StopAsync(BrowserVoiceCapture capture, string owner, Func<CancellationToken, ValueTask> verify,
        HistoryCaller? caller, CancellationToken token) => (await capture.StopAsync(js, owner, voice!, verify, token, caller)).Text;

    public ValueTask ReleaseAsync(string owner) => BrowserVoiceCapture.DisposeOwnerAsync(js, owner);
}
