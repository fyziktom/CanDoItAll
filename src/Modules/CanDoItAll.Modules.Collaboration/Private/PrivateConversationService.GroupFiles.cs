using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record GroupHistoryFile(Guid MessageId, long Sequence, string Author, string Name, int Bytes);

public sealed record GroupFileRecovery(ConversationMembershipKey Group, Guid[] Audience, GroupHistoryFile[] Files);

public sealed partial class PrivateConversationService {
    public const long MaximumGroupFileBytes = 128L * 1024 * 1024;
    private const string OmittedFile = "Attachment omitted: not shared";

    public Task<GroupHistoryFile[]> ReviewDirectFilesAsync(ConversationMembershipKey source, long through, CancellationToken token = default) =>
        ReadAsync(async (db, actor) => {
            var access = await Accessible(db, actor).SingleOrDefaultAsync(row =>
                row.Member.Id == source.MembershipId && row.Chat.Id == source.ConversationId &&
                row.Chat.Kind == ConversationKind.Direct && row.Member.State == ConversationMembership.Active, token);
            if (access is null || source.State != ConversationMembership.Active) {
                throw new ConversationRejectedException(Unavailable);
            }
            if (through != access.Chat.LastSequence || through - access.Member.JoinedAfter > MaximumCopiedMessages) {
                throw new ConversationRejectedException("Check the latest messages. A group can copy up to 8,000 messages.");
            }
            return await DirectFilesAsync(db, access.Member, through, token);
        }, token);

    private static Task<GroupHistoryFile[]> DirectFilesAsync(PrivateConversationDbContext db, PrivateMembership member,
        long through, CancellationToken token) =>
        (from message in Visible(db, member)
         join file in db.Set<PrivateAttachment>() on message.Id equals file.MessageId
         where message.Sequence <= through
         orderby message.Sequence
         select new GroupHistoryFile(message.Id, message.Sequence, message.AuthorName, file.Name, file.Content.Length))
        .ToArrayAsync(token);

    private static HashSet<Guid> SelectGroupFiles(GroupHistoryFile[] files, Guid[]? requested) {
        var selected = requested?.ToHashSet() ?? files.Select(file => file.MessageId).ToHashSet();
        var matched = files.Where(file => selected.Contains(file.MessageId)).ToArray();
        if (matched.Length != selected.Count || requested is not null && requested.Length != selected.Count) {
            throw new ConversationRejectedException("The files have changed. Check the selection again.");
        }
        if (matched.Sum(file => (long)file.Bytes) > MaximumGroupFileBytes) {
            throw new ConversationRejectedException("Select up to 128 MiB at once. You can share the rest from Group files later.");
        }
        return selected;
    }

    private static async Task<bool> SameGroupFilesAsync(PrivateConversationDbContext db, PrivateMembership member,
        Guid groupId, long through, Guid[]? requested, CancellationToken token) {
        var files = await DirectFilesAsync(db, member, through, token);
        var selected = SelectGroupFiles(files, requested);
        var included = await db.Set<PrivateMessage>().Where(row => row.ConversationId == groupId &&
            row.Sequence <= through - member.JoinedAfter && row.Body != OmittedFile)
            .Select(row => row.Sequence).ToArrayAsync(token);
        var sequences = included.ToHashSet();
        return selected.SetEquals(files.Where(file => sequences.Contains(file.Sequence - member.JoinedAfter)).Select(file => file.MessageId));
    }

    private static async Task CopyGroupFilesAsync(PrivateConversationDbContext db, Dictionary<Guid, Guid> destinations, CancellationToken token) {
        var sources = destinations.Keys.ToArray();
        var targets = sources.Select(id => destinations[id]).ToArray();
        var copied = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Collaboration_Attachments" ("MessageId", "Name", "Thumbnail", "Content")
            SELECT pair.destination, source."Name", source."Thumbnail", source."Content"
            FROM unnest({sources}, {targets}) AS pair(original, destination)
            JOIN "Collaboration_Attachments" AS source ON source."MessageId" = pair.original
            """, token);
        if (copied != destinations.Count) {
            throw new ConversationRejectedException("Some files are no longer available. Refresh before sharing.");
        }
    }

    public Task<GroupFileRecovery?> MissingGroupFilesAsync(ConversationMembershipKey target, CancellationToken token = default) =>
        ReadAsync<GroupFileRecovery?>(async (db, actor) => {
            var missing = await MissingFilesAsync(db, actor, target, token);
            return missing.Length == 0 ? null : new(target, await AudienceAsync(db, target, token), missing.Select(row => row.File).ToArray());
        }, token, async (db, actor, result) => result is not null &&
            await Active(db, actor).AnyAsync(member => member.Id == target.MembershipId, token) ? result : null);

    public Task RestoreGroupFilesAsync(GroupFileRecovery review, Guid[] fileMessageIds, CancellationToken token = default) {
        var selection = fileMessageIds.ToArray();
        var audience = review.Audience.ToArray();
        var target = review.Group;
        return ChangeAsync(target.ConversationId, token, async (db, chat, _, actor) => {
            if (chat.Kind != ConversationKind.Group || chat.OwnerId != actor.UserId || selection.Length == 0) {
                throw new ConversationRejectedException(Unavailable);
            }
            var current = await AudienceAsync(db, target, token);
            if (!audience.SequenceEqual(current)) {
                throw new ConversationRejectedException("Participants changed. Reopen Share and review who will receive the files.");
            }
            var missing = await MissingFilesAsync(db, actor.UserId, target, token);
            var selected = SelectGroupFiles(missing.Select(row => row.File).ToArray(), selection);
            await CopyGroupFilesAsync(db, missing.Where(row => selected.Contains(row.File.MessageId))
                .ToDictionary(row => row.File.MessageId, row => row.Destination), token);
            chat.UpdatedAtUtc = clock.GetUtcNow();
        }, expected: target);
    }

    private static Task<Guid[]> AudienceAsync(PrivateConversationDbContext db, ConversationMembershipKey target, CancellationToken token) =>
        CurrentMembers(db).Where(member => member.ConversationId == target.ConversationId)
            .OrderBy(member => member.Id).Select(member => member.Id).ToArrayAsync(token);

    private sealed record MissingGroupFile(GroupHistoryFile File, Guid Destination);

    private static async Task<MissingGroupFile[]> MissingFilesAsync(PrivateConversationDbContext db, Guid actor,
        ConversationMembershipKey target, CancellationToken token) {
        if (target.State != ConversationMembership.Active) {
            return [];
        }
        var source = await (from owner in Accessible(db, actor)
                            join receipt in db.Set<PrivateStartReceipt>() on owner.Chat.Id equals receipt.ConversationId
                            join direct in Accessible(db, actor) on receipt.SourceMembershipId equals direct.Member.Id
                            where owner.Member.Id == target.MembershipId && owner.Chat.Id == target.ConversationId &&
                                owner.Member.State == ConversationMembership.Active && owner.Chat.OwnerId == actor &&
                                owner.Chat.Kind == ConversationKind.Group && receipt.UserId == actor && receipt.SourceThrough != null &&
                                direct.Chat.Kind == ConversationKind.Direct && direct.Member.State == ConversationMembership.Active
                            select new { direct.Member, Through = receipt.SourceThrough!.Value }).SingleOrDefaultAsync(token);
        if (source is null) {
            return [];
        }
        return await (from original in Visible(db, source.Member)
                      join file in db.Set<PrivateAttachment>() on original.Id equals file.MessageId
                      join copy in db.Set<PrivateMessage>() on original.Sequence - source.Member.JoinedAfter equals copy.Sequence
                      where original.Sequence <= source.Through && copy.ConversationId == target.ConversationId &&
                          copy.AuthorId == original.AuthorId && copy.CreatedAtUtc == original.CreatedAtUtc &&
                          (copy.Body == original.Body || copy.Body == OmittedFile) &&
                          !db.Set<PrivateAttachment>().Any(row => row.MessageId == copy.Id)
                      orderby original.Sequence
                      select new MissingGroupFile(new GroupHistoryFile(original.Id, original.Sequence, original.AuthorName,
                          file.Name, file.Content.Length), copy.Id)).ToArrayAsync(token);
    }
}
