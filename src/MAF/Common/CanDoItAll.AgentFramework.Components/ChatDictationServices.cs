using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using Microsoft.JSInterop;

namespace CanDoItAll.AgentFramework.Components;

public sealed record ChatMicrophoneOption(Guid Key, string Label, AgentVoiceRoute Route) {
    public bool Matches(AgentVoiceRoute? route) => route is not null && Route == route with { Language = Route.Language };
}

public sealed record ChatMicrophoneOptions(IReadOnlyList<ChatMicrophoneOption> Choices, bool AutoSendRecording);

public sealed class ChatDictationServices(IJSRuntime js, IAgentVoiceService? voice = null,
    IAgentLiveTranscriptionService? live = null, IProviderRuntimeProfileSource? providers = null, IInferenceCatalog? catalog = null) {
    public bool Available => voice is not null && providers is not null;

    public async Task<ChatMicrophoneOptions> GetOptionsAsync(CancellationToken token) {
        if (voice is null || providers is null) {
            return new([], false);
        }
        var filter = catalog is { Filtering: true } ? await catalog.ReadAsync(token, InferenceAudience.Conversations) : null;
        var settings = await voice.GetSettingsAsync(token);
        var useLive = settings.MicrophoneMode == AgentVoiceMicrophoneMode.Live;
        var workspace = useLive ? settings.LiveSpeechToText : settings.SpeechToText;
        var choices = new List<(ChatMicrophoneOption Option, bool PublicOpenAi, bool DefaultProvider, bool DefaultModel)>();
        foreach (var provider in await providers.ListProvidersAsync(token)) {
            if (!provider.IsEnabled) {
                continue;
            }
            if (live is not null) {
                AddModels(provider, AgentProviderOperationKind.TranscribeRealtimeSpeech);
            }
            AddModels(provider, AgentProviderOperationKind.TranscribeSpeech);
        }
        var ordered = choices.OrderByDescending(item => item.Option.Route.DriverKind == AgentVoiceDriverKind.OpenAiRealtime)
            .ThenByDescending(item => item.PublicOpenAi)
            .ThenByDescending(item => item.DefaultProvider)
            .ThenByDescending(item => item.DefaultModel)
            .ThenBy(item => item.Option.Label, StringComparer.OrdinalIgnoreCase);
        return new([.. ordered.Select(item => item.Option)], settings.AutoSendRecording);

        void AddModels(ProviderProfile provider, AgentProviderOperationKind operation) {
            var realtime = operation == AgentProviderOperationKind.TranscribeRealtimeSpeech;
            var driver = realtime ? AgentVoiceDriverKind.OpenAiRealtime
                : provider.Kind == ProviderKind.VoiceHttp ? AgentVoiceDriverKind.VoiceHttp : AgentVoiceDriverKind.OpenAi;
            var openAi = ProviderLifecycleRules.IsPublicOpenAi(provider);
            var preferred = openAi && provider.Name.Equals(ManagedSeedProviderFallbacks.OpenAiDefaultProviderName, StringComparison.OrdinalIgnoreCase);
            var defaultModel = InferenceServices.DefaultModel(provider, operation);
            foreach (var model in InferenceServices.Models(provider, operation)) {
                if (filter?.Includes(provider.Id, operation, model) == false) {
                    continue;
                }
                var inherited = workspace.IsEnabled && useLive == realtime && workspace.ProviderProfileId == provider.Id && workspace.Model == model;
                var route = new AgentVoiceRoute {
                    IsEnabled = true, ProviderProfileId = provider.Id, DriverKind = driver, Model = model,
                    Language = inherited ? workspace.Language : string.Empty
                };
                var label = $"{(realtime ? "Realtime" : "After stop")} · {provider.Name} · {model} · {(provider.IsPrivateProvider ? "Private" : "External")}";
                choices.Add((new(Guid.NewGuid(), inherited ? $"{label} · Workspace" : label, route), openAi, preferred, model == defaultModel));
            }
        }
    }

    public async Task StartAsync(BrowserVoiceCapture capture, string owner, Func<CancellationToken, ValueTask> verify,
        Guid chatProviderId, ChatMicrophoneOption option, string language, bool? autoSendRecording, bool draftOnly,
        HistoryCaller? caller, Action<string> partial, CancellationToken token) {
        await verify(token);
        if (!(await GetOptionsAsync(token)).Choices.Any(item => item.Matches(option.Route))) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "The microphone selection has changed.");
        }
        var access = new AgentVoiceAccessSettings {
            CanUseVoiceMode = true, Routing = new AgentVoiceRouting {
                Microphone = option.Route with { Language = language }, AutoSendRecording = autoSendRecording
            }
        };
        await capture.StartAsync(js, owner, voice!, live, verify, token, caller, partial: partial, access: access,
            chatProviderId: chatProviderId, draftOnly: draftOnly);
    }

    public async Task<(string Text, bool AutoSendRecording)> StopAsync(BrowserVoiceCapture capture, string owner,
        Func<CancellationToken, ValueTask> verify, HistoryCaller? caller, CancellationToken token) {
        var result = await capture.StopAsync(js, owner, voice!, verify, token, caller);
        return (result.Text, result.AutoSendRecording);
    }

    public ValueTask ReleaseAsync(string owner) => BrowserVoiceCapture.DisposeOwnerAsync(js, owner);
}
