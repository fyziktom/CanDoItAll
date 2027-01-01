using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record ContinueDirectChat(ConversationMembershipKey Source, Guid RequestId, long Through, string Title,
    Guid? Person = null, Guid? Agent = null, Guid[]? FileMessageIds = null);

public sealed partial class PrivateConversationService {
    private const int MaximumCopiedMessages = 8000;
    private const int MaximumCopiedCharacters = 2_000_000;

    public async Task<Guid> ContinueInGroupAsync(ContinueDirectChat request, CancellationToken token = default) {
        var requestedFiles = request.FileMessageIds?.ToArray();
        var actor = await ActorAsync(token);
        var source = request.Source;
        var title = request.Title.Trim();
        if (accounts.IsPersonal || source.State != ConversationMembership.Active || request.RequestId == Guid.Empty ||
            request.Person.HasValue == request.Agent.HasValue || request.Person == actor.UserId || request.Person == Guid.Empty ||
            request.Through < 0 || title.Length is 0 or > ConversationLimits.Title || title.Contains('\0')) {
            throw new ConversationRejectedException("Choose a new participant and name the group.");
        }
        var agents = request.Agent is { } agent ? await ResolveAgentsAsync([agent], token) : [];
        return await MutateAsync(actor, [ConversationLock(source.ConversationId), SubmissionLock(actor.UserId, request.RequestId)], async db => {
            var membership = await Active(db, actor.UserId).SingleOrDefaultAsync(row => row.Id == source.MembershipId &&
                row.ConversationId == source.ConversationId, token) ?? throw new ConversationRejectedException(Unavailable);
            var chat = await db.Set<PrivateConversation>().SingleAsync(row => row.Id == source.ConversationId, token);
            if (chat.Kind != ConversationKind.Direct) {
                throw new ConversationRejectedException("This command requires a direct conversation.");
            }
            var other = await ActivePeerAsync(db, source.ConversationId, actor.UserId, token);
            if (request.Person == other.UserId) {
                throw new ConversationRejectedException("Choose a person outside this conversation.");
            }
            var people = new List<ConversationPerson> { other };
            if (request.Person is { } recipient) {
                people.Add(await RecipientAsync(recipient, token));
            }
            var recipients = people.Select(person => person.UserId).Order().ToArray();
            var agentIds = agents.Select(item => item.Id).ToArray();
            var receipts = db.Set<PrivateStartReceipt>();
            var prior = await receipts.SingleOrDefaultAsync(row => row.UserId == actor.UserId && row.SubmissionId == request.RequestId, token);
            if (prior is not null) {
                if (prior.SourceMembershipId != source.MembershipId || prior.SourceThrough != request.Through ||
                    !prior.Recipients.SequenceEqual(recipients) || !(prior.AgentIds ?? []).SequenceEqual(agentIds) ||
                    !await db.Set<PrivateConversation>().AnyAsync(row => row.Id == prior.ConversationId && row.Title == title, token) ||
                    !await SameGroupFilesAsync(db, membership, prior.ConversationId, request.Through, requestedFiles, token)) {
                    throw new ConversationRejectedException(ReplayConflict, ConversationFailure.SubmissionConflict);
                }
                return prior.ConversationId;
            }
            if (request.Through != chat.LastSequence) {
                throw new ConversationRejectedException("New messages arrived. Check the latest message before starting a group.");
            }
            if (chat.LastSequence - membership.JoinedAfter > MaximumCopiedMessages) {
                throw new ConversationRejectedException("This history exceeds 8,000 messages. Use a read-only link instead.");
            }
            var files = await DirectFilesAsync(db, membership, request.Through, token);
            var selected = SelectGroupFiles(files, requestedFiles);
            var omitted = files.Select(file => file.MessageId).Except(selected).ToHashSet();
            var destinations = new Dictionary<Guid, Guid>();
            var now = clock.GetUtcNow();
            var group = new PrivateConversation { OwnerId = actor.UserId, Title = title, Kind = ConversationKind.Group, UpdatedAtUtc = now };
            db.Add(group);
            var owner = NewMember(actor, group.Id, now, active: true);
            db.Add(owner);
            foreach (var entry in agents) {
                db.Add(new PrivateChatAgent { MembershipId = owner.Id, AgentId = entry.Id, Name = entry.Name });
            }
            var memberships = new Dictionary<Guid, Guid> { [owner.UserId] = owner.Id };
            foreach (var person in people) {
                var invitation = NewMember(person, group.Id, now, active: false);
                invitation.IncludeHistory = true;
                db.Add(invitation);
                memberships.Add(person.UserId, invitation.Id);
            }
            var size = 0;
            var messages = Visible(db, membership).AsNoTracking().OrderBy(row => row.Sequence)
                .Select(row => new { row.Id, row.AuthorId, row.AuthorName, row.AgentId, row.Body, row.CreatedAtUtc });
            await foreach (var row in messages.AsAsyncEnumerable().WithCancellation(token)) {
                size += row.Body.Length;
                if (size > MaximumCopiedCharacters) {
                    throw new ConversationRejectedException("This conversation exceeds two million characters. Use a read-only link instead.");
                }
                group.LastSequence++;
                var copy = new PrivateMessage {
                    AuthorId = row.AuthorId, AuthorName = row.AuthorName, AgentId = row.AgentId, CreatedAtUtc = row.CreatedAtUtc,
                    Body = omitted.Contains(row.Id) ? OmittedFile : row.Body.Length == 0 ? OmittedReference : row.Body,
                    SubmissionId = Guid.NewGuid(), MembershipId = memberships[row.AuthorId], ConversationId = group.Id,
                    Sequence = group.LastSequence
                };
                db.Add(copy);
                if (selected.Contains(row.Id)) {
                    destinations.Add(row.Id, copy.Id);
                }
            }
            owner.LastRead = group.LastSequence;
            receipts.Add(new PrivateStartReceipt {
                UserId = actor.UserId, SubmissionId = request.RequestId, ConversationId = group.Id, Recipients = recipients,
                AgentIds = agentIds, SourceMembershipId = source.MembershipId, SourceThrough = request.Through
            });
            if (selected.Count > 0) {
                await db.SaveChangesAsync(token);
                await CopyGroupFilesAsync(db, destinations, token);
            }
            return group.Id;
        }, token);
    }

    private async Task<ConversationPerson> ActivePeerAsync(PrivateConversationDbContext db, Guid conversationId, Guid actor,
        CancellationToken token) {
        var id = await CurrentMembers(db).Where(row => row.ConversationId == conversationId && row.UserId != actor &&
            row.State == ConversationMembership.Active).Select(row => row.UserId).SingleAsync(token);
        return await RecipientAsync(id, token);
    }
}
