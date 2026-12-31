using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

public sealed record PrivateVoiceAgent(Guid Id, string Name);
public sealed record PrivateVoiceAccess(Guid AgentId, AgentVoiceAccessSettings Settings, HistoryCaller Caller,
    Guid? ChatProviderId, DateTimeOffset AgentRevision, DateTimeOffset? VoiceRevision, string? Microphone, string? Speech);

public interface IPrivateConversationVoicePolicy {
    Task<IReadOnlyList<PrivateVoiceAgent>> ListAsync(CancellationToken token);
    Task<PrivateVoiceAccess> SelectAsync(Guid agentId, CancellationToken token);
    ValueTask VerifyAsync(PrivateVoiceAccess access, ConversationSummary summary, ConversationEntry? message, CancellationToken token);
}

internal delegate Task<(AgentVoiceAccessSettings Settings, HistoryCaller Caller, Guid? ChatProviderId, DateTimeOffset Revision)>
    ReadConversationVoiceAccess(Guid agentId, CancellationToken token);

internal sealed class PrivateConversationVoicePolicy(IConversationAgentRuntime agents, ReadConversationVoiceAccess readAccess, IPrivateConversations conversations,
    IAgentVoiceService voice) : IPrivateConversationVoicePolicy {
    public async Task<IReadOnlyList<PrivateVoiceAgent>> ListAsync(CancellationToken token) {
        return (await agents.AvailableAsync(token))
            .Select(agent => new PrivateVoiceAgent(agent.Id, agent.Name)).ToArray();
    }

    public async Task<PrivateVoiceAccess> SelectAsync(Guid agentId, CancellationToken token) {
        var (access, caller, provider, revision) = await readAccess(agentId, token);
        if (!access.CanUseVoiceMode) {
            throw new UnauthorizedAccessException();
        }
        var settings = await voice.GetSettingsAsync(token);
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
            message is not null && !current.Messages.Any(item => item.MessageId == message.MessageId && item.Body == message.Body)) {
            throw new UnauthorizedAccessException();
        }
        var permission = await SelectAsync(access.AgentId, token);
        token.ThrowIfCancellationRequested();
        if (permission.Caller != access.Caller || permission.ChatProviderId != access.ChatProviderId ||
            permission.AgentRevision != access.AgentRevision || permission.VoiceRevision != access.VoiceRevision ||
            !permission.Settings.Matches(access.Settings) || (message is null ? permission.Microphone : permission.Speech) is null) {
            throw new UnauthorizedAccessException();
        }
    }
}
