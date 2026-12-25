using System.ComponentModel;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Api;

[Description("One-use live transcription session, restricted to the same authenticated caller and route. Contains no provider credentials.")]
internal sealed record VoiceRealtimeTicket(
    [property: Description("Opaque session ID for the audio request on this host.")] Guid SessionId,
    [property: Description("UTC deadline for starting audio upload.")] DateTimeOffset ExpiresAtUtc);

internal sealed class VoiceRealtimeSessions(IClock clock) {
    internal sealed record Selection(HistoryCaller Caller, Guid? AgentId, DateTimeOffset? AgentRevision,
        ProviderRuntimeKey Provider, string Model, DateTimeOffset? WorkspaceRevision,
        string? PublishedModel = null, string? PublicationRevision = null);

    private readonly Lock gate = new();
    private readonly Dictionary<Guid, (DateTimeOffset Deadline, Selection Selection)> pending = [];

    public VoiceRealtimeTicket Issue(Selection selection) {
        lock (gate) {
            var now = clock.GetUtcNow();
            foreach (var expired in pending.Where(item => item.Value.Deadline <= now).Select(item => item.Key).ToArray()) {
                pending.Remove(expired);
            }
            if (pending.Count >= 64 || pending.Values.Count(item => item.Selection.Caller == selection.Caller) >= 4) {
                throw new AgentVoiceException(AgentVoiceFailureKind.Capacity, "Too many pending microphone sessions.");
            }
            var ticket = new VoiceRealtimeTicket(Guid.NewGuid(), now.AddSeconds(30));
            pending.Add(ticket.SessionId, (ticket.ExpiresAtUtc, selection));
            return ticket;
        }
    }

    public Selection Consume(Guid sessionId, HistoryCaller caller, Guid? agentId, Guid? providerId) {
        lock (gate) {
            if (!pending.TryGetValue(sessionId, out var item) || item.Selection.Caller != caller ||
                item.Selection.AgentId != agentId || providerId.HasValue && item.Selection.Provider.ProviderProfileId != providerId ||
                !pending.Remove(sessionId) || item.Deadline <= clock.GetUtcNow()) {
                throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Invalid or expired microphone session.");
            }
            return item.Selection;
        }
    }
}
