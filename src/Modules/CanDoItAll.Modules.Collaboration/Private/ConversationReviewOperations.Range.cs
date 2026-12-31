using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationReviewRange(ConversationReviewSource Whole, ConversationReviewSource[] Parts);

public sealed partial class ConversationReviewOperations {
    private const int MaximumMessages = 8000;
    private const int MaximumCharacters = 2_000_000;
    private const int PartSize = 12_000;

    public async Task<ConversationReviewRange> SelectAsync(ConversationMembershipKey expected, long first, long last, CancellationToken token) {
        if (expected.State != ConversationMembership.Active || first <= 0 || last < first || last - first >= MaximumMessages) {
            throw new ConversationRejectedException("Select up to 8,000 consecutive messages in ascending order.");
        }
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var query = from member in db.Set<PrivateMembership>()
                    join message in db.Set<PrivateMessage>() on member.ConversationId equals message.ConversationId
                    where member.UserId == actor.UserId && member.Id == expected.MembershipId &&
                        member.ConversationId == expected.ConversationId && member.EndedAtUtc == null &&
                        member.State == ConversationMembership.Active && message.Sequence > member.JoinedAfter &&
                        message.Sequence >= first && message.Sequence <= last
                    orderby message.Sequence
                    select new { message.Id, message.Sequence, message.Body };
        var parts = new List<ConversationReviewSource>();
        var ids = new List<Guid>();
        var bodies = new List<string>();
        var size = 0;
        var total = 0;
        var next = first;
        await foreach (var entry in query.AsAsyncEnumerable().WithCancellation(token)) {
            if (entry.Sequence != next++) {
                throw new UnauthorizedAccessException();
            }
            if (entry.Body.Length > PartSize) {
                throw new ConversationRejectedException($"Message #{entry.Sequence} is too long for review. Narrow the selection.");
            }
            if (ids.Count == CollaborationMessageWindow.Size || ids.Count > 0 && size + entry.Body.Length + 2 > PartSize) {
                CompletePart();
            }
            total += entry.Body.Length + 2;
            if (total > MaximumCharacters) {
                throw new ConversationRejectedException("The selection exceeds two million characters. Choose fewer messages.");
            }
            ids.Add(entry.Id);
            bodies.Add(entry.Body);
            size += entry.Body.Length + 2;
        }
        if (next - 1 != last) {
            throw new UnauthorizedAccessException();
        }
        CompletePart();
        var whole = parts.Count == 1 ? parts[0] : new ConversationReviewSource(expected.ConversationId, expected.MembershipId,
            parts.SelectMany(part => part.Messages).ToArray(), string.Join("\n\n", parts.Select(part => part.Text)));
        await RequireAsync(whole, token);
        return new(whole, parts.ToArray());

        void CompletePart() {
            parts.Add(new(expected.ConversationId, expected.MembershipId, ids.ToArray(), string.Join("\n\n", bodies)));
            ids.Clear();
            bodies.Clear();
            size = 0;
        }
    }
}
