using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

public sealed record ConversationVoices(Guid Listener, string? DefaultVoice, IReadOnlyList<string> Choices,
    IReadOnlyDictionary<Guid, string> Preferences, string? Microphone, string? Speech);
public sealed record PrivateVoiceAccess(Guid? AgentId, AgentVoiceAccessSettings Settings, HistoryCaller Caller,
    Guid? ChatProviderId, DateTimeOffset? AgentRevision, DateTimeOffset? VoiceRevision, string? Microphone, string? Speech, string? VoiceId = null);

public interface IPrivateConversationVoicePolicy {
    Task<ConversationVoices> OptionsAsync(ConversationSummary summary, CancellationToken token);
    Task SaveAsync(ConversationSummary summary, Guid speaker, string? voiceId, CancellationToken token);
    Task<PrivateVoiceAccess> ResolveAsync(ConversationSummary summary, ConversationEntry? message, CancellationToken token);
    Task<PrivateVoiceAccess> SelectAsync(Guid agentId, CancellationToken token);
    ValueTask VerifyAsync(PrivateVoiceAccess access, ConversationSummary summary, ConversationEntry? message, CancellationToken token);
}

internal delegate Task<(AgentVoiceAccessSettings Settings, HistoryCaller Caller, Guid? ChatProviderId, DateTimeOffset Revision)>
    ReadConversationVoiceAccess(Guid agentId, CancellationToken token);

internal delegate Task<(Guid Listener, HistoryCaller Caller)> ReadConversationVoiceCaller(CancellationToken token);

internal sealed class PrivateConversationVoicePolicy(ReadConversationVoiceAccess readAccess, ReadConversationVoiceCaller readCaller,
    PrivateConversationService conversations, IAgentVoiceService voice, IProviderRuntimeProfileSource providers) : IPrivateConversationVoicePolicy {
    public async Task<ConversationVoices> OptionsAsync(ConversationSummary summary, CancellationToken token) {
        var (listener, caller) = await readCaller(token);
        var settings = await voice.GetSettingsAsync(token);
        var profile = Profile(settings, new() { CanUseVoiceMode = true }, caller);
        var speech = settings.TextToSpeech;
        var operation = speech.DriverKind == AgentVoiceDriverKind.OpenAiRealtime
            ? AgentProviderOperationKind.SynthesizeRealtimeSpeech : AgentProviderOperationKind.SynthesizeSpeech;
        IReadOnlyList<string> choices = [];
        if (speech.IsEnabled && speech.ProviderProfileId is { } id &&
            await providers.GetProviderAsync(id, token) is { IsEnabled: true } provider) {
            choices = InferenceServices.Voices(provider, operation, speech.Model);
        }
        var preferences = await conversations.VoicePreferencesAsync(summary.MembershipKey, token);
        return new(listener, speech.IsEnabled ? speech.VoiceId : null, choices, preferences, profile.Microphone, profile.Speech);
    }

    public async Task SaveAsync(ConversationSummary summary, Guid speaker, string? voiceId, CancellationToken token) {
        var options = await OptionsAsync(summary, token);
        if (voiceId is not null && !options.Choices.Contains(voiceId, StringComparer.Ordinal)) {
            throw new ConversationRejectedException("This voice is no longer available. Reopen voice settings.");
        }
        await conversations.SetVoicePreferenceAsync(summary.MembershipKey, speaker, voiceId, token);
    }

    public async Task<PrivateVoiceAccess> ResolveAsync(ConversationSummary summary, ConversationEntry? message, CancellationToken token) {
        if (message?.AgentId is { } agent) {
            return await SelectAsync(agent, token);
        }
        var (listener, caller) = await readCaller(token);
        var settings = await voice.GetSettingsAsync(token);
        var profile = Profile(settings, new() { CanUseVoiceMode = true }, caller);
        if (message is null || message.Author.UserId == listener) {
            return profile;
        }
        var preferences = await conversations.VoicePreferencesAsync(summary.MembershipKey, token);
        return profile with { VoiceId = preferences.GetValueOrDefault(message.Author.UserId) };
    }

    public async Task<PrivateVoiceAccess> SelectAsync(Guid agentId, CancellationToken token) {
        var (access, caller, provider, revision) = await readAccess(agentId, token);
        if (!access.CanUseVoiceMode) {
            throw new UnauthorizedAccessException();
        }
        return Profile(await voice.GetSettingsAsync(token), access, caller, agentId, provider, revision);
    }

    private static PrivateVoiceAccess Profile(AgentVoiceSettings settings, AgentVoiceAccessSettings access, HistoryCaller caller,
        Guid? agentId = null, Guid? provider = null, DateTimeOffset? revision = null) {
        var mic = settings.MicrophoneMode == AgentVoiceMicrophoneMode.Live ? settings.LiveSpeechToText : settings.SpeechToText;
        var input = access.Routing?.Microphone;
        var output = access.Routing?.Speech;
        var language = input?.Language ?? mic.Language;
        var microphone = (input?.IsEnabled ?? mic.IsEnabled)
            ? $"{input?.DriverKind ?? mic.DriverKind} · {input?.Model ?? mic.Model} · {(language.Length == 0 ? "Auto language" : language)}" : null;
        var speech = (output?.IsEnabled ?? settings.TextToSpeech.IsEnabled)
            ? $"{output?.DriverKind ?? settings.TextToSpeech.DriverKind} · {output?.Model ?? settings.TextToSpeech.Model}" : null;
        return new(agentId, access, caller, provider, revision, settings.UpdatedAtUtc, microphone, speech);
    }

    public async ValueTask VerifyAsync(PrivateVoiceAccess access, ConversationSummary summary, ConversationEntry? message, CancellationToken token) {
        var window = message is null ? CollaborationMessageWindow.Latest : CollaborationMessageWindow.Around(message.MessageId);
        var current = await conversations.OpenAsync(summary.ConversationId, window, token);
        if (current?.Summary.MembershipId != summary.MembershipId ||
            message is not null && !current.Messages.Any(item => item.MessageId == message.MessageId && item.Body == message.Body &&
                item.Author.UserId == message.Author.UserId && item.AgentId == message.AgentId)) {
            throw new UnauthorizedAccessException();
        }
        var permission = await ResolveAsync(summary, message, token);
        token.ThrowIfCancellationRequested();
        if (permission.AgentId != access.AgentId || permission.VoiceId != access.VoiceId ||
            permission.Caller != access.Caller || permission.ChatProviderId != access.ChatProviderId ||
            permission.AgentRevision != access.AgentRevision || permission.VoiceRevision != access.VoiceRevision ||
            !permission.Settings.Matches(access.Settings) || (message is null ? permission.Microphone : permission.Speech) is null) {
            throw new UnauthorizedAccessException();
        }
    }
}
