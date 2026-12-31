using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationArchiveMessage(Guid MessageId, long Sequence, string Author, DateTimeOffset CreatedAtUtc,
    string Body, string[] Tags);
public sealed record ConversationArchiveItem(string Title, int Count, ConversationArchiveAction Action);
public sealed record ConversationArchivePreview(Guid ReviewId, IReadOnlyList<ConversationArchiveItem> Items);
public sealed record ConversationArchivePage(string Title, int Count, int Offset, IReadOnlyList<ConversationArchiveMessage> Messages);
public readonly record struct ConversationCopyKey(Guid Id, Guid Revision);
public sealed record ConversationArchiveCopy(ConversationCopyKey Key, string? Title, int? Count, DateTimeOffset StoredAtUtc, bool Removed);
public sealed record ConversationArchiveEvent(Guid OperationId, ConversationArchiveAction Action, int Count, DateTimeOffset CreatedAtUtc);

public sealed partial class ConversationArchiveService(IDbContextFactory<PrivateConversationDbContext> contexts,
    IConversationAccounts accounts, TimeProvider? clock = null) {
    public const int MaximumBytes = 8 * 1024 * 1024;
    public const int PageSize = 20;
    public const int BatchLimit = 10;
    private const int FormatVersion = 1;
    private const int BatchVersion = 2;
    private const string Invalid = "Choose an unchanged export from your current memberships. No copies were imported.";
    private const string Unavailable = "This copy is unavailable or has changed. Refresh the list.";
    private const string TooLarge = "The selection exceeds 8 MiB. Export fewer conversations.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 8 };
    private sealed record Manifest(int Version, Guid ConversationId, Guid MembershipId, string Title, string Content);
    private sealed record Archive(Manifest Manifest, ConversationArchiveMessage[] Messages);
    private sealed record Selection(Guid ConversationId, Guid MembershipId, int? Count = null);
    private sealed record Verification(Archive Data, string Fingerprint, Guid? Revision, ConversationArchiveAction Action);
    private sealed record Review(Guid Id, Guid UserId, Verification[] Items);
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private Review? pending;

    public void Clear() => pending = null;

    public Task<byte[]> ExportAsync(Guid conversationId, Guid membershipId, CancellationToken token = default) =>
        CaptureAsync([new(conversationId, membershipId)], false, null, token);

    public Task<byte[]> ExportBatchAsync(IReadOnlyList<ConversationMembershipKey> selection, CancellationToken token = default) {
        if (selection.Count is < 1 or > BatchLimit || selection.Any(row => row.State != ConversationMembership.Active)) {
            throw new ConversationRejectedException("Choose between one and ten active conversations.");
        }
        return CaptureAsync(selection.Select(row => new Selection(row.ConversationId, row.MembershipId)).ToArray(), true, null, token);
    }

    private async Task<byte[]> CaptureAsync(Selection[] selected, bool batch, Guid? reviewer, CancellationToken token) {
        if (selected.Length is < 1 or > BatchLimit || selected.DistinctBy(item => item.ConversationId).Count() != selected.Length) {
            throw new ConversationRejectedException(Invalid);
        }
        var user = await RequireAccountAsync(reviewer, token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        using var output = new MemoryStream();
        using var writer = new Utf8JsonWriter(output);
        if (batch) {
            writer.WriteStartObject();
            writer.WriteNumber("version", BatchVersion);
            writer.WriteStartArray("conversations");
        }
        var count = 0;
        foreach (var item in selected) {
            count += await WriteAsync(db, user, item, writer, token);
        }
        if (batch) {
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.Flush();
        if (output.Length > MaximumBytes) {
            throw new ConversationRejectedException(TooLarge);
        }
        await RequireMembershipsAsync(user, selected.Select(row => row.MembershipId).ToArray(), token);
        if (reviewer is null) {
            Log(db, user, Guid.NewGuid(), null, ConversationArchiveAction.Export, count);
            await db.SaveChangesAsync(token);
        }
        await snapshot.CommitAsync(token);
        return output.ToArray();
    }

    private async Task<int> WriteAsync(PrivateConversationDbContext db, Guid user, Selection item, Utf8JsonWriter writer,
        CancellationToken token) {
        var members = db.Set<PrivateMembership>().Where(row => row.ConversationId == item.ConversationId &&
            row.EndedAtUtc == null && row.State == ConversationMembership.Active);
        var header = await (from member in members
                            join chat in db.Set<PrivateConversation>() on member.ConversationId equals chat.Id
                            where member.Id == item.MembershipId && member.UserId == user
                            select new {
                                member.JoinedAfter, chat.LastSequence,
                                Title = chat.Kind == ConversationKind.Group ? chat.Title :
                                    members.Where(peer => peer.UserId != user).Select(peer => peer.DisplayName).First()
                            }).SingleOrDefaultAsync(token) ?? throw new ConversationRejectedException(Invalid);
        var position = header.JoinedAfter;
        var tail = item.Count.HasValue ? position + item.Count.Value : header.LastSequence;
        if (tail > header.LastSequence) {
            throw new ConversationRejectedException(Invalid);
        }
        writer.WriteStartObject();
        writer.WritePropertyName("manifest");
        JsonSerializer.Serialize(writer, new Manifest(FormatVersion, item.ConversationId, item.MembershipId, header.Title,
            "Text and tags only. Links, attachments and account identities are omitted."), Json);
        writer.WriteStartArray("messages");
        while (position < tail) {
            await RequireMembershipsAsync(user, [item.MembershipId], token);
            var batch = await db.Set<PrivateMessage>()
                .Where(row => row.ConversationId == item.ConversationId && row.Sequence > position && row.Sequence <= tail)
                .OrderBy(row => row.Sequence).Take(CollaborationMessageWindow.Size)
                .Select(row => new { row.Id, row.Sequence, row.AuthorName, row.CreatedAtUtc, row.Body }).ToArrayAsync(token);
            if (batch.Length == 0) {
                throw new ConversationRejectedException(Invalid);
            }
            var ids = batch.Select(row => row.Id).ToArray();
            var tags = (await db.Set<PrivateMessageTag>().Where(tag => ids.Contains(tag.MessageId))
                .OrderBy(tag => tag.Key).Select(tag => new { tag.MessageId, tag.Label }).ToArrayAsync(token))
                .ToLookup(tag => tag.MessageId, tag => tag.Label);
            foreach (var row in batch) {
                JsonSerializer.Serialize(writer, new ConversationArchiveMessage(row.Id, row.Sequence, row.AuthorName,
                    row.CreatedAtUtc, row.Body, tags[row.Id].ToArray()), Json);
                if (writer.BytesCommitted + writer.BytesPending > MaximumBytes) {
                    throw new ConversationRejectedException(TooLarge);
                }
            }
            position = batch[^1].Sequence;
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        return checked((int)(tail - header.JoinedAfter));
    }

    public async Task<ConversationArchivePreview> ReviewAsync(ReadOnlyMemory<byte> bytes, CancellationToken token = default) {
        Clear();
        if (bytes.Length is <= 0 or > MaximumBytes) {
            throw new ConversationRejectedException(Invalid);
        }
        var (batch, selected) = Inspect(bytes);
        var user = await RequireAccountAsync(null, token);
        // Rebuild all author names, messages and tags from one authorized snapshot before accepting any input.
        var verified = await CaptureAsync(selected, batch, user, token);
        if (!verified.AsSpan().SequenceEqual(bytes.Span)) {
            throw new ConversationRejectedException(Invalid);
        }
        using var document = JsonDocument.Parse(verified);
        var root = document.RootElement;
        var sources = batch ? root.GetProperty("conversations").EnumerateArray().ToArray() : [root];
        await using var db = await contexts.CreateDbContextAsync(token);
        var ids = selected.Select(item => item.MembershipId).ToArray();
        var existing = await db.Set<PrivateArchiveCopy>().AsNoTracking()
            .Where(copy => copy.UserId == user && ids.Contains(copy.MembershipId)).ToDictionaryAsync(copy => copy.MembershipId, token);
        var items = sources.Select(source => {
            var archive = source.Deserialize<Archive>(Json) ?? throw new ConversationRejectedException(Invalid);
            var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(archive, Json)));
            var copy = existing.GetValueOrDefault(archive.Manifest.MembershipId);
            if (copy?.RemovedAtUtc is not null) {
                throw new ConversationRejectedException("Restore the removed copy before importing. No copies were changed.");
            }
            if (copy is not null && copy.MessageCount > archive.Messages.Length) {
                throw new ConversationRejectedException("A saved copy contains newer messages. Export again before importing.");
            }
            var action = copy is null ? ConversationArchiveAction.Import :
                copy.Fingerprint == fingerprint ? ConversationArchiveAction.Unchanged : ConversationArchiveAction.Update;
            return new Verification(archive, fingerprint, copy?.Revision, action);
        }).ToArray();
        await RequireMembershipsAsync(user, ids, token);
        token.ThrowIfCancellationRequested();
        pending = new(Guid.NewGuid(), user, items);
        return new(pending.Id, items.Select(item =>
            new ConversationArchiveItem(item.Data.Manifest.Title, item.Data.Messages.Length, item.Action)).ToArray());
    }

    private static (bool Batch, Selection[] Items) Inspect(ReadOnlyMemory<byte> bytes) {
        static Selection InspectItem(JsonElement element) {
            var manifest = element.GetProperty("manifest");
            if (manifest.GetProperty("version").GetInt32() != FormatVersion) {
                throw new ConversationRejectedException(Invalid);
            }
            return new(manifest.GetProperty("conversationId").GetGuid(), manifest.GetProperty("membershipId").GetGuid(),
                element.GetProperty("messages").GetArrayLength());
        }
        try {
            using var document = JsonDocument.Parse(bytes, new() { MaxDepth = Json.MaxDepth });
            var root = document.RootElement;
            if (!root.TryGetProperty("conversations", out var conversations)) {
                return (false, [InspectItem(root)]);
            }
            if (root.GetProperty("version").GetInt32() != BatchVersion || conversations.GetArrayLength() is < 1 or > BatchLimit) {
                throw new ConversationRejectedException(Invalid);
            }
            return (true, conversations.EnumerateArray().Select(InspectItem).ToArray());
        } catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) {
            throw new ConversationRejectedException(Invalid);
        }
    }
}
