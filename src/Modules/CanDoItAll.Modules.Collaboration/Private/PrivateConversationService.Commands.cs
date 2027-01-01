using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class PrivateConversationService {
    public async Task<Guid> StartAsync(StartConversation request, CancellationToken token = default) {
        var actor = await ActorAsync(token);
        var direct = request.Kind == ConversationKind.Direct;
        var title = request.Title.Trim();
        var agentIds = request.AgentIds?.Order().ToArray() ?? [];
        var recipients = request.Recipients.Order().ToArray();
        if (request.SubmissionId == Guid.Empty || !Enum.IsDefined(request.Kind) ||
            recipients.Length >= ConversationLimits.Members || (recipients.Length == 0 && agentIds.Length == 0) ||
            (direct && agentIds.Length > 0) ||
            recipients.Contains(Guid.Empty) || recipients.Contains(actor.UserId) ||
            recipients.Distinct().Count() != recipients.Length || (direct && recipients.Length != 1) ||
            (!direct && title.Length is 0 or > ConversationLimits.Title) || title.Contains('\0')) {
            throw new ConversationRejectedException("Choose valid participants and a group title.");
        }
        if (direct) {
            title = string.Empty;
        }

        var agents = await ResolveAgentsAsync(agentIds, token);
        var people = new List<ConversationPerson>();
        foreach (var id in recipients) {
            people.Add(await RecipientAsync(id, token));
        }
        var pair = direct ? new[] { actor.UserId, recipients[0] }.Order().ToArray() : null;
        var submission = SubmissionLock(actor.UserId, request.SubmissionId);
        string[] locks = pair is null ? [submission] : [submission, $"private-pair:{pair[0]:D}:{pair[1]:D}"];
        return await MutateAsync(actor, locks, async db => {
            var chats = db.Set<PrivateConversation>();
            var prior = await (from receipt in db.Set<PrivateStartReceipt>()
                               join chat in chats on receipt.ConversationId equals chat.Id
                               where receipt.UserId == actor.UserId && receipt.SubmissionId == request.SubmissionId
                               select new { Chat = chat, receipt.Recipients, receipt.AgentIds, receipt.SourceMembershipId }).SingleOrDefaultAsync(token);
            if (prior is not null) {
                if (prior.SourceMembershipId.HasValue || prior.Chat.Kind != request.Kind || prior.Chat.Title != title || !prior.Recipients.SequenceEqual(recipients) ||
                    !(prior.AgentIds ?? []).SequenceEqual(agentIds)) {
                    throw new ConversationRejectedException(ReplayConflict, ConversationFailure.SubmissionConflict);
                }
                return prior.Chat.Id;
            }

            var existing = pair is null ? null : await chats.SingleOrDefaultAsync(
                chat => chat.DirectFirst == pair[0] && chat.DirectSecond == pair[1], token);
            var now = clock.GetUtcNow();
            var conversation = existing ?? new PrivateConversation {
                OwnerId = actor.UserId, Kind = request.Kind, Title = title, UpdatedAtUtc = now,
                DirectFirst = pair?[0], DirectSecond = pair?[1]
            };
            if (existing is null) {
                db.Add(conversation);
                var sponsor = NewMember(actor, conversation.Id, now, active: true);
                db.Add(sponsor);
                foreach (var agent in agents) {
                    db.Add(new PrivateChatAgent { MembershipId = sponsor.Id, AgentId = agent.Id, Name = agent.Name });
                }
                foreach (var recipient in people) {
                    db.Add(NewMember(recipient, conversation.Id, now, active: direct));
                }
            }
            db.Add(new PrivateStartReceipt {
                UserId = actor.UserId, SubmissionId = request.SubmissionId, ConversationId = conversation.Id, Recipients = recipients,
                AgentIds = agentIds
            });
            return conversation.Id;
        }, token);
    }

    private static PrivateMembership NewMember(ConversationPerson person, Guid conversationId, DateTimeOffset now, bool active) => new() {
        ConversationId = conversationId, UserId = person.UserId, DisplayName = person.DisplayName, InvitedAtUtc = now,
        State = active ? ConversationMembership.Active : ConversationMembership.Invited, AcceptedAtUtc = active ? now : null
    };

    public Task InviteWithHistoryAsync(ConversationMembershipKey expected, Guid recipientId, CancellationToken token = default) =>
        ChangeMembershipAsync(expected, ConversationMembershipChange.InviteWithHistory, recipientId, token: token);

    public Task ChangeMembershipAsync(ConversationMembershipKey expected, ConversationMembershipChange change, Guid? userId = null,
        Guid? targetMembershipId = null, CancellationToken token = default) =>
        ChangeAsync(expected.ConversationId, token, async (db, chat, member, actor) => {
            if (chat.Kind != ConversationKind.Group) {
                throw new ConversationRejectedException("Membership changes are available only in a group.");
            }
            var now = clock.GetUtcNow();
            var owner = actor.UserId == chat.OwnerId;
            var self = !userId.HasValue || userId == actor.UserId;
            var current = CurrentMembers(db).Where(item => item.ConversationId == expected.ConversationId);
            switch (change) {
                case ConversationMembershipChange.Invite or ConversationMembershipChange.InviteWithHistory
                    when owner && !self && userId is { } invitee && invitee != Guid.Empty:
                    if (await current.CountAsync(token) >= ConversationLimits.Members ||
                        await current.AnyAsync(item => item.UserId == invitee, token)) {
                        throw new ConversationRejectedException("The group is full or this account already has a membership.");
                    }
                    var invitation = NewMember(await RecipientAsync(invitee, token), expected.ConversationId, now, active: false);
                    if (change == ConversationMembershipChange.InviteWithHistory) {
                        invitation.IncludeHistory = true;
                        invitation.JoinedAfter = member.JoinedAfter;
                        invitation.LastRead = member.JoinedAfter;
                    }
                    db.Add(invitation);
                    break;
                case ConversationMembershipChange.Accept when self && member.State == ConversationMembership.Invited:
                    await db.Set<PrivateThreadShare>().Where(share =>
                            share.RecipientId == actor.UserId && share.RevokedAtUtc == null && share.ExpiresAtUtc > now &&
                            current.Any(sponsor => sponsor.Id == share.MembershipId))
                        .ExecuteUpdateAsync(update => update.SetProperty(share => share.RevokedAtUtc, now), token);
                    member.State = ConversationMembership.Active;
                    member.DisplayName = actor.DisplayName;
                    member.AcceptedAtUtc = now;
                    if (!member.IncludeHistory) {
                        member.JoinedAfter = chat.LastSequence;
                        member.LastRead = chat.LastSequence;
                    }
                    break;
                case ConversationMembershipChange.Leave when !owner && self:
                    member.EndedAtUtc = now;
                    break;
                case ConversationMembershipChange.Remove when owner && !self && targetMembershipId is { } target:
                    var removed = await current.SingleOrDefaultAsync(item => item.UserId == userId && item.Id == target, token)
                        ?? throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
                    removed.EndedAtUtc = now;
                    break;
                default:
                    throw new ConversationRejectedException("That membership action is unavailable.");
            }
            chat.UpdatedAtUtc = now;
        }, allowInvitation: change is ConversationMembershipChange.Accept or ConversationMembershipChange.Leave, expected: expected);

    public Task MarkReadAsync(ConversationMembershipKey expected, Guid messageId, CancellationToken token = default) =>
        ChangeAsync(expected.ConversationId, token, async (db, _, member, _) => {
            var sequence = await Visible(db, member).Where(message => message.Id == messageId)
                .Select(message => (long?)message.Sequence).SingleOrDefaultAsync(token)
                ?? throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            member.LastRead = Math.Max(member.LastRead, sequence);
        }, expected: expected);

    public Task ArchiveAsync(ConversationMembershipKey expected, bool archived, CancellationToken token = default) =>
        ChangeAsync(expected.ConversationId, token, (_, _, member, _) => {
            member.Archived = archived;
            return Task.CompletedTask;
        }, expected: expected);

    public Task<Guid> SendAsync(SendConversationMessage request, CancellationToken token = default) =>
        SendCoreAsync(request, null, token);

    public Task<Guid> SendAgentQuestionAsync(ConversationMembershipKey membership, Guid submissionId, string question,
        Guid? expectedLastMessageId, ConversationRoundAudience audience, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(audience);
        return SendCoreAsync(new(membership.ConversationId, submissionId, question, MembershipId: membership.MembershipId),
            null, token, audience: audience, expectedLastMessageId: expectedLastMessageId);
    }

    public Task<Guid> PublishAgentReplyAsync(ConversationMembershipKey membership, Guid operation, Guid agentId, string text,
        ConversationRoundAudience audience, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(audience);
        return SendCoreAsync(new(membership.ConversationId, operation, text, MembershipId: membership.MembershipId),
            agentId, token, audience: audience);
    }

    private async Task<Guid> SendCoreAsync(SendConversationMessage request, Guid? agentId, CancellationToken token,
        ConversationFile? file = null, byte[]? thumbnail = null, ConversationRoundAudience? audience = null, Guid? expectedLastMessageId = null) {
        var actor = await ActorAsync(token);
        var body = request.Body.Trim();
        var reference = request.Reference;
        if (request.SubmissionId == Guid.Empty || body.Length > ConversationLimits.Body || body.Contains('\0') ||
            (body.Length == 0 && reference is null)) {
            throw new ConversationRejectedException("Provide a message or a reference within the message limit.");
        }
        return await MutateAsync(actor, [ConversationLock(request.ConversationId), SubmissionLock(actor.UserId, request.SubmissionId)],
            async db => {
                var member = await Active(db, actor.UserId).SingleOrDefaultAsync(row => row.ConversationId == request.ConversationId, token);
                if (member is null || (request.MembershipId.HasValue && request.MembershipId != member.Id)) {
                    throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
                }
                if (audience is not null) {
                    await RequireRoundAudienceAsync(db, member, audience, !agentId.HasValue, expectedLastMessageId, token);
                }
                if (reference is { Kind: ConversationTargetKind.AgentTranscript } &&
                    (agentLedger is null || !await agentLedger.CanNotifyAsync(request.ConversationId, request.MembershipId, reference.Id, token))) {
                    throw new ConversationRejectedException("That transcript cannot be shared here.");
                }
                if (reference is not null && await ResolveReferenceAsync(reference, token) is null) {
                    throw new ConversationRejectedException("That reference is unavailable.");
                }
                var author = actor.DisplayName;
                if (agentId.HasValue) {
                    var reply = await (from assignment in db.Set<PrivateChatAgent>()
                                    join activity in db.Set<PrivateAgentActivity>() on assignment.MembershipId equals activity.MembershipId
                                    where assignment.MembershipId == member.Id && assignment.AgentId == agentId &&
                                        activity.AgentId == agentId && activity.Id == request.SubmissionId &&
                                        activity.Stage == ConversationAgentStage.Completed && activity.Answer == request.Body
                                    select new { assignment.Name, activity.MessageIds }).SingleOrDefaultAsync(token)
                        ?? throw new ConversationRejectedException("This answer is unavailable or the agent has left the conversation.");
                    if (audience is null || !reply.MessageIds.SequenceEqual(audience.SourceIds)) {
                        throw new ConversationRejectedException(RoundChanged, ConversationFailure.StateConflict);
                    }
                    author = reply.Name;
                }
                var messages = db.Set<PrivateMessage>();
                var replay = await messages.SingleOrDefaultAsync(
                    item => item.AuthorId == actor.UserId && item.SubmissionId == request.SubmissionId, token);
                if (replay is not null) {
                    if (replay.MembershipId != member.Id || replay.AgentId != agentId || replay.Body != body || ReferenceOf(replay) != reference ||
                        !await IsSameAttachmentAsync(db, replay.Id, file, token)) {
                        throw new ConversationRejectedException(ReplayConflict, ConversationFailure.SubmissionConflict);
                    }
                    return replay.Id;
                }
                var chat = await db.Set<PrivateConversation>().SingleAsync(item => item.Id == request.ConversationId, token);
                chat.LastSequence = checked(chat.LastSequence + 1);
                chat.UpdatedAtUtc = clock.GetUtcNow();
                var message = new PrivateMessage {
                    ConversationId = chat.Id, Sequence = chat.LastSequence, AuthorId = actor.UserId, AuthorName = author, AgentId = agentId,
                    MembershipId = member.Id, Body = body, CreatedAtUtc = chat.UpdatedAtUtc, SubmissionId = request.SubmissionId,
                    TargetKind = reference?.Kind, TargetId = reference?.Id, TargetProjectId = reference?.ProjectId,
                    TargetLifetimeId = reference?.LifetimeId
                };
                db.Add(message);
                if (file is not null) {
                    db.Add(new PrivateAttachment { MessageId = message.Id, Name = file.Name, Content = file.Content, Thumbnail = thumbnail });
                }
                var archived = await CurrentMembers(db).Where(row => row.ConversationId == chat.Id && row.Archived).ToListAsync(token);
                foreach (var account in archived) {
                    account.Archived = false;
                }
                return message.Id;
            }, token);
    }

    private static ConversationReference? ReferenceOf(PrivateMessage message) => message.TargetKind is { } kind &&
        message.TargetId is { } id ? new(kind, id, message.TargetProjectId, message.TargetLifetimeId) : null;

    private async Task<ConversationLink?> ResolveReferenceAsync(ConversationReference target, CancellationToken token) {
        if (target.Id == Guid.Empty || target.ProjectId == Guid.Empty || target.LifetimeId == Guid.Empty ||
            !Enum.IsDefined(target.Kind)) {
            return null;
        }
        var valid = target.Kind switch {
            ConversationTargetKind.AgentTranscript or ConversationTargetKind.Contact or ConversationTargetKind.ProcessDefinition or
                ConversationTargetKind.WorkflowExecution or ConversationTargetKind.ProcessExecution or
                ConversationTargetKind.CrmAccount or ConversationTargetKind.CrmOpportunity or ConversationTargetKind.CrmInteraction =>
                target.ProjectId is null && target.LifetimeId is null,
            ConversationTargetKind.Project or ConversationTargetKind.ProcessRun or ConversationTargetKind.ProcessRecommendation or
                ConversationTargetKind.WorkflowDefinition =>
                target.ProjectId is null && target.LifetimeId.HasValue,
            ConversationTargetKind.Node or ConversationTargetKind.Task or ConversationTargetKind.File or ConversationTargetKind.GanttTask or
                ConversationTargetKind.Workflow or ConversationTargetKind.Process =>
                target.ProjectId.HasValue && target.LifetimeId.HasValue,
            _ => false
        };
        var link = valid ? await links.ResolveAsync(target, token) : null;
        return link?.Reference == target ? link : null;
    }
}
