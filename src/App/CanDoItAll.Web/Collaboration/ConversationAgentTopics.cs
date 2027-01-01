using System.Text.RegularExpressions;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

public sealed record AgentTopicMatch(ConversationAgent Agent, string Reason);
public sealed record AgentTopicBatch(Guid LastMessageId, IReadOnlyList<ConversationEntry> Messages);

public sealed class ConversationAgentTopics {
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Maximum = TimeSpan.FromSeconds(10);
    private const int Capacity = 20;
    private readonly List<ConversationEntry> pending = [];
    private Guid? membership;
    private long tail;
    private DateTimeOffset started;
    public DateTimeOffset? Due { get; private set; }

    public void Observe(ConversationDetail detail, DateTimeOffset now) {
        if (membership != detail.Summary.MembershipId || detail.HasNewer || detail.Summary.Membership != ConversationMembership.Active) {
            pending.Clear();
            Due = null;
            tail = 0;
            membership = detail.Summary.MembershipId;
        }
        if (detail.HasNewer || detail.Summary.Membership != ConversationMembership.Active) {
            return;
        }
        var visible = detail.Messages.Where(row => row.Sequence > tail).TakeLast(Capacity).ToArray();
        if (visible.Length == 0) {
            return;
        }
        if (pending.Count == 0) {
            started = now;
        }
        tail = visible[^1].Sequence;
        pending.AddRange(visible);
        if (pending.Count >= Capacity) {
            pending.RemoveRange(0, pending.Count - Capacity);
            Due = now;
            return;
        }
        Due = now + Quiet < started + Maximum ? now + Quiet : started + Maximum;
    }

    public AgentTopicBatch? Take(DateTimeOffset now) {
        if (Due is not { } due || now < due) {
            return null;
        }
        var batch = new AgentTopicBatch(pending[^1].MessageId, pending.ToArray());
        pending.Clear();
        Due = null;
        return batch;
    }

    public static IReadOnlyList<AgentTopicMatch> Rank(AgentTopicBatch batch, IEnumerable<ConversationAgent> eligible) {
        static IEnumerable<string> Terms(string text) => Regex.Matches(text, @"[\p{L}\p{N}]{4,}")
            .Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase);
        var words = Terms(string.Join(' ', batch.Messages.Select(message => message.Body))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return eligible.Select(agent => (Agent: agent, Matches: Terms($"{agent.Name} {agent.Profile}").Where(words.Contains).Take(3).ToArray()))
            .Where(hit => hit.Matches.Length > 0).OrderByDescending(hit => hit.Matches.Length).ThenBy(hit => hit.Agent.Id)
            .Take(3).Select(hit => new AgentTopicMatch(hit.Agent, string.Join(", ", hit.Matches))).ToArray();
    }
}
