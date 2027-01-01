using System.Data;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class PrivateConversationService(
    IDbContextFactory<PrivateConversationDbContext> dbContextFactory,
    IConversationAccounts accounts,
    IConversationLinks links,
    TimeProvider clock, ConversationAgentLedger? agentLedger = null,
    IConversationAgentDirectory? directory = null, InspectConversationFile? inspectFile = null) : IPrivateConversations {
    private const int PageSize = CollaborationMessageWindow.Size;
    private const string Unavailable = "That conversation or message is unavailable.";
    private const string ReplayConflict = "This submission was already used. Refresh before trying again.";

    private static IQueryable<PrivateMembership> CurrentMembers(PrivateConversationDbContext db) =>
        db.Set<PrivateMembership>().Where(row => row.EndedAtUtc == null);

    private static IQueryable<PrivateMembership> Active(PrivateConversationDbContext db, Guid userId) =>
        CurrentMembers(db).Where(row => row.UserId == userId && row.State == ConversationMembership.Active);

    private static IQueryable<PrivateMessage> Visible(PrivateConversationDbContext db, PrivateMembership member) =>
        db.Set<PrivateMessage>().Where(message => message.ConversationId == member.ConversationId && message.Sequence > member.JoinedAfter);

    internal static string ConversationLock(Guid id) => $"private-conversation:{id:D}";
    private static string SubmissionLock(Guid actor, Guid id) => $"private-submission:{actor:D}:{id:D}";

    private async Task<ConversationPerson> ActorAsync(CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        if (actor.UserId == Guid.Empty || string.IsNullOrWhiteSpace(actor.DisplayName) ||
            actor.DisplayName.Length > CollaborationTextLimits.DisplayName) {
            throw new UnauthorizedAccessException("A current account is required.");
        }
        return actor;
    }

    private async Task VerifyAsync(ConversationPerson actor, CancellationToken token) {
        if ((await ActorAsync(token)).UserId != actor.UserId) {
            throw new UnauthorizedAccessException("The conversation account changed. Reopen the workspace.");
        }
    }

    private async Task<ConversationPerson> RecipientAsync(Guid id, CancellationToken token) {
        var recipient = await accounts.FindAsync(id, token);
        if (recipient is null || recipient.UserId != id || string.IsNullOrWhiteSpace(recipient.DisplayName) ||
            recipient.DisplayName.Length > CollaborationTextLimits.DisplayName) {
            throw new ConversationRejectedException("The selected account is unavailable.", ConversationFailure.Unavailable);
        }
        return recipient;
    }

    private async Task<T> ReadAsync<T>(Func<PrivateConversationDbContext, Guid, Task<T>> read, CancellationToken token,
        Func<PrivateConversationDbContext, Guid, T, Task<T>>? revalidate = null) {
        var actor = await ActorAsync(token);
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var result = await read(db, actor.UserId);
        await snapshot.CommitAsync(token);
        if (revalidate is not null) {
            result = await revalidate(db, actor.UserId, result);
        }
        await VerifyAsync(actor, token);
        return result;
    }

    private async Task<Guid> MutateAsync(ConversationPerson actor, string[] locks,
        Func<PrivateConversationDbContext, Task<Guid>> mutate, CancellationToken token) {
        try {
            await using var db = await dbContextFactory.CreateDbContextAsync(token);
            await using var transaction = await SerializableMutationScope.BeginAsync(db, locks, token);
            var result = await mutate(db);
            await VerifyAsync(actor, token);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return result;
        } catch (Exception error) when (SerializableMutationScope.IsConflict(error)) {
            throw new ConversationRejectedException("The conversation changed. Refresh and retry.", ConversationFailure.StateConflict);
        }
    }

    private async Task ChangeAsync(Guid conversationId, CancellationToken token,
        Func<PrivateConversationDbContext, PrivateConversation, PrivateMembership, ConversationPerson, Task> change,
        bool allowInvitation = false, ConversationMembershipKey? expected = null) {
        var actor = await ActorAsync(token);
        await MutateAsync(actor, [ConversationLock(conversationId)], async db => {
            var row = await (from member in CurrentMembers(db)
                             join chat in db.Set<PrivateConversation>() on member.ConversationId equals chat.Id
                             where member.ConversationId == conversationId && member.UserId == actor.UserId &&
                                 (allowInvitation || member.State == ConversationMembership.Active)
                             select new { Member = member, Chat = chat }).SingleOrDefaultAsync(token)
                ?? throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            if (expected is { } key && (key.MembershipId != row.Member.Id || key.State != row.Member.State)) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
            await change(db, row.Chat, row.Member, actor);
            return conversationId;
        }, token);
    }
}
