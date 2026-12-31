using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class ConversationArchiveService {
    private async Task<Guid> RequireAccountAsync(Guid? expected, CancellationToken token) {
        var user = (await accounts.RequireCurrentAsync(token)).UserId;
        if (user == Guid.Empty || expected.HasValue && expected != user) {
            throw new UnauthorizedAccessException();
        }
        return user;
    }

    private async Task RequireMembershipsAsync(Guid user, Guid[] ids, CancellationToken token) {
        await RequireAccountAsync(user, token);
        await using var current = await contexts.CreateDbContextAsync(token);
        if (await current.Set<PrivateMembership>().CountAsync(member => member.UserId == user && ids.Contains(member.Id) &&
                member.EndedAtUtc == null && member.State == ConversationMembership.Active, token) != ids.Length) {
            throw new ConversationRejectedException(Invalid);
        }
    }

    private static string Lock(Guid user) => $"private-archive:{user:D}";

    private void Log(PrivateConversationDbContext db, Guid user, Guid operation, Guid? copy, ConversationArchiveAction action, int count) =>
        db.Add(new PrivateArchiveEvent {
            UserId = user, OperationId = operation, CopyId = copy, CreatedAtUtc = time.GetUtcNow(), Action = action, Count = count
        });

    public async Task ValidateReviewAsync(Guid reviewId, CancellationToken token = default) {
        if (pending is not { } review || review.Id != reviewId) {
            throw new ConversationRejectedException(Invalid);
        }
        await RequireMembershipsAsync(review.UserId, review.Items.Select(item => item.Data.Manifest.MembershipId).ToArray(), token);
    }

    public async Task<IReadOnlyList<ConversationCopyKey>> ConfirmAsync(Guid reviewId, CancellationToken token = default) {
        var review = pending;
        if (review is null || review.Id != reviewId) {
            throw new ConversationRejectedException(Invalid);
        }
        var user = await RequireAccountAsync(review.UserId, token);
        var locks = review.Items.Select(item => PrivateConversationService.ConversationLock(item.Data.Manifest.ConversationId))
            .Append(Lock(user)).ToArray();
        var memberships = review.Items.Select(item => item.Data.Manifest.MembershipId).ToArray();
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await SerializableMutationScope.BeginAsync(db, locks, token);
        await RequireMembershipsAsync(user, memberships, token);
        var result = new List<ConversationCopyKey>();
        foreach (var item in review.Items) {
            var membership = item.Data.Manifest.MembershipId;
            var copy = await db.Set<PrivateArchiveCopy>().SingleOrDefaultAsync(row =>
                row.UserId == user && row.MembershipId == membership, token);
            if (copy?.Revision != item.Revision || copy?.RemovedAtUtc is not null) {
                throw new ConversationRejectedException(Unavailable);
            }
            if (copy is null) {
                copy = new() { UserId = user, MembershipId = membership };
                db.Add(copy);
            }
            if (item.Action != ConversationArchiveAction.Unchanged) {
                if (item.Action == ConversationArchiveAction.Update) {
                    await db.Set<PrivateArchiveEntry>().Where(row => row.CopyId == copy.Id).ExecuteDeleteAsync(token);
                }
                copy.Fingerprint = item.Fingerprint;
                copy.FormatVersion = item.Data.Manifest.Version;
                copy.MessageCount = item.Data.Messages.Length;
                copy.StoredAtUtc = time.GetUtcNow();
                copy.Revision = Guid.NewGuid();
                await db.SaveChangesAsync(token);
                db.ChangeTracker.Clear();
                foreach (var group in item.Data.Messages.Chunk(CollaborationMessageWindow.Size)) {
                    await RequireMembershipsAsync(user, [membership], token);
                    db.AddRange(group.Select(message => new PrivateArchiveEntry {
                        CopyId = copy.Id, Sequence = message.Sequence, MessageId = message.MessageId,
                        CreatedAtUtc = message.CreatedAtUtc, Author = message.Author, Body = message.Body, Tags = message.Tags
                    }));
                    await db.SaveChangesAsync(token);
                    db.ChangeTracker.Clear();
                }
            }
            result.Add(new(copy.Id, copy.Revision));
            Log(db, user, reviewId, copy.Id, item.Action, copy.MessageCount);
        }
        await db.SaveChangesAsync(token);
        await RequireMembershipsAsync(user, memberships, token);
        if (pending != review) {
            throw new ConversationRejectedException(Invalid);
        }
        await transaction.CommitAsync(token);
        if (pending == review) {
            Clear();
        }
        return result;
    }

    private static IQueryable<PrivateArchiveCopy> Owned(PrivateConversationDbContext db, Guid user, ConversationCopyKey key) =>
        db.Set<PrivateArchiveCopy>().Where(row => row.UserId == user && row.Id == key.Id && row.Revision == key.Revision);

    private static IQueryable<PrivateArchiveCopy> Readable(PrivateConversationDbContext db, Guid user, ConversationCopyKey key) =>
        Owned(db, user, key).Where(row => row.RemovedAtUtc == null && db.Set<PrivateMembership>().Any(member =>
            row.MembershipId == member.Id && member.UserId == user && member.State == ConversationMembership.Active && member.EndedAtUtc == null));

    public async Task<ConversationArchivePage> ReadAsync(ConversationCopyKey key, int offset = 0, CancellationToken token = default) {
        var user = await RequireAccountAsync(null, token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var copy = await Describe(db, Readable(db, user, key), user).SingleOrDefaultAsync(token);
        if (copy?.Title is not { } title || copy.Count is not { } count || offset < 0 || offset > count) {
            throw new ConversationRejectedException(Unavailable);
        }
        var messages = await db.Set<PrivateArchiveEntry>().Where(row => row.CopyId == key.Id)
            .OrderBy(row => row.Sequence).Skip(offset).Take(PageSize)
            .Select(row => new ConversationArchiveMessage(row.MessageId, row.Sequence, row.Author, row.CreatedAtUtc, row.Body, row.Tags))
            .ToArrayAsync(token);
        await RequireAccountAsync(user, token);
        if (!await Readable(db, user, key).AnyAsync(token)) {
            throw new ConversationRejectedException(Unavailable);
        }
        return new(title, count, offset, messages);
    }

    public async Task<IReadOnlyList<ConversationArchiveCopy>> ListAsync(int offset = 0, CancellationToken token = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var user = await RequireAccountAsync(null, token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var page = db.Set<PrivateArchiveCopy>().Where(copy => copy.UserId == user)
            .OrderByDescending(row => row.StoredAtUtc).ThenBy(row => row.Id).Skip(offset).Take(PageSize);
        var result = await Describe(db, page, user).ToArrayAsync(token);
        await RequireAccountAsync(user, token);
        return result;
    }

    private static IQueryable<ConversationArchiveCopy> Describe(PrivateConversationDbContext db, IQueryable<PrivateArchiveCopy> copies,
        Guid user) =>
        from copy in copies
        join member in db.Set<PrivateMembership>() on copy.MembershipId equals member.Id
        join chat in db.Set<PrivateConversation>() on member.ConversationId equals chat.Id
        let visible = member.UserId == user && member.EndedAtUtc == null && member.State == ConversationMembership.Active
        select new ConversationArchiveCopy(new(copy.Id, copy.Revision),
            !visible ? null : chat.Kind == ConversationKind.Group ? chat.Title :
                db.Set<PrivateMembership>().Where(other => other.ConversationId == chat.Id && other.UserId != user &&
                    other.EndedAtUtc == null).Select(other => other.DisplayName).FirstOrDefault(),
            visible ? copy.MessageCount : null, copy.StoredAtUtc, copy.RemovedAtUtc.HasValue);

    public async Task<IReadOnlyList<ConversationArchiveEvent>> ActivityAsync(CancellationToken token = default) {
        var user = await RequireAccountAsync(null, token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var events = await db.Set<PrivateArchiveEvent>().Where(row => row.UserId == user)
            .OrderByDescending(row => row.CreatedAtUtc).ThenBy(row => row.Id).Take(PageSize)
            .Select(row => new ConversationArchiveEvent(row.OperationId, row.Action, row.Count, row.CreatedAtUtc)).ToArrayAsync(token);
        await RequireAccountAsync(user, token);
        return events;
    }

    public async Task ChangeAsync(ConversationCopyKey key, ConversationArchiveAction action, CancellationToken token = default) {
        var user = await RequireAccountAsync(null, token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await SerializableMutationScope.BeginAsync(db, Lock(user), token);
        var copy = await Owned(db, user, key).SingleOrDefaultAsync(token) ?? throw new ConversationRejectedException(Unavailable);
        switch (action) {
            case ConversationArchiveAction.Remove when copy.RemovedAtUtc is null:
                copy.RemovedAtUtc = time.GetUtcNow();
                break;
            case ConversationArchiveAction.Restore when copy.RemovedAtUtc is not null:
                await RequireMembershipsAsync(user, [copy.MembershipId], token);
                copy.RemovedAtUtc = null;
                break;
            case ConversationArchiveAction.Purge when copy.RemovedAtUtc is not null:
                db.Remove(copy);
                break;
            default:
                throw new ConversationRejectedException(Unavailable);
        }
        copy.Revision = Guid.NewGuid();
        Log(db, user, Guid.NewGuid(), copy.Id, action, copy.MessageCount);
        await RequireAccountAsync(user, token);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }
}
