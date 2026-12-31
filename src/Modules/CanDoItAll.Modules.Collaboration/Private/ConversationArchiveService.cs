using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationArchiveMessage(Guid MessageId, long Sequence, string Author, DateTimeOffset CreatedAtUtc,
    string Body, string[] Tags);

public sealed record ConversationArchivePreview(Guid ReviewId, string Title, int Count);
public sealed record ConversationArchivePage(string Title, int Count, int Offset, IReadOnlyList<ConversationArchiveMessage> Messages);

public sealed class ConversationArchiveService(IDbContextFactory<PrivateConversationDbContext> contexts, IConversationAccounts accounts) {
    public const int MaximumBytes = 8 * 1024 * 1024;
    public const int PageSize = 20;
    private const int FormatVersion = 1;
    private const string Invalid = "Select an unchanged archive from your current membership in this conversation.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 8 };
    private sealed record Manifest(int Version, Guid ConversationId, Guid MembershipId, string Title, string Content);
    private sealed record Archive(Manifest Manifest, ConversationArchiveMessage[] Messages);
    private sealed record Review(Guid Id, Archive Data);
    private Review? pending;
    private Archive? imported;

    public Task<byte[]> ExportAsync(Guid conversationId, Guid membershipId, CancellationToken token = default) =>
        CaptureAsync(conversationId, membershipId, null, token);

    private async Task<byte[]> CaptureAsync(Guid conversationId, Guid membershipId, int? requested, CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var members = db.Set<PrivateMembership>().AsNoTracking().Where(row => row.ConversationId == conversationId &&
            row.EndedAtUtc == null && row.State == ConversationMembership.Active);
        var header = await (from member in members
                            join chat in db.Set<PrivateConversation>() on member.ConversationId equals chat.Id
                            where member.Id == membershipId && member.UserId == actor.UserId
                            select new {
                                member.JoinedAfter, chat.LastSequence,
                                Title = chat.Kind == ConversationKind.Group ? chat.Title :
                                    members.Where(peer => peer.UserId != actor.UserId).Select(peer => peer.DisplayName).First()
                            }).SingleOrDefaultAsync(token) ?? throw new ConversationRejectedException(Invalid);
        var position = header.JoinedAfter;
        var tail = requested.HasValue ? position + requested.Value : header.LastSequence;
        if (tail > header.LastSequence) {
            throw new ConversationRejectedException(Invalid);
        }
        using var output = new MemoryStream();
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WritePropertyName("manifest");
        JsonSerializer.Serialize(writer, new Manifest(FormatVersion, conversationId, membershipId, header.Title,
            "Text and tags only. Links, attachments and account identities are omitted."), Json);
        writer.WriteStartArray("messages");
        while (position < tail) {
            await RequireMembershipAsync(conversationId, membershipId, token);
            var batch = await db.Set<PrivateMessage>().AsNoTracking()
                .Where(row => row.ConversationId == conversationId && row.Sequence > position && row.Sequence <= tail)
                .OrderBy(row => row.Sequence).Take(CollaborationMessageWindow.Size)
                .Select(row => new { row.Id, row.Sequence, row.AuthorName, row.CreatedAtUtc, row.Body }).ToArrayAsync(token);
            if (batch.Length == 0) {
                throw new ConversationRejectedException(Invalid);
            }
            var ids = batch.Select(row => row.Id).ToArray();
            var tags = (await db.Set<PrivateMessageTag>().AsNoTracking().Where(tag => ids.Contains(tag.MessageId))
                .OrderBy(tag => tag.Key).Select(tag => new { tag.MessageId, tag.Label }).ToArrayAsync(token))
                .ToLookup(tag => tag.MessageId, tag => tag.Label);
            foreach (var row in batch) {
                JsonSerializer.Serialize(writer, new ConversationArchiveMessage(row.Id, row.Sequence, row.AuthorName,
                    row.CreatedAtUtc, row.Body, tags[row.Id].ToArray()), Json);
                if (writer.BytesCommitted + writer.BytesPending + 2 > MaximumBytes) {
                    throw new ConversationRejectedException("This conversation exceeds the 8 MiB archive limit.");
                }
            }
            position = batch[^1].Sequence;
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        await snapshot.CommitAsync(token);
        await RequireMembershipAsync(conversationId, membershipId, token);
        return output.ToArray();
    }

    public async Task<ConversationArchivePreview> ReviewAsync(Guid conversationId, Guid membershipId,
        ReadOnlyMemory<byte> bytes, CancellationToken token = default) {
        pending = null;
        if (bytes.Length is <= 0 or > MaximumBytes) {
            throw new ConversationRejectedException(Invalid);
        }
        int count;
        try {
            using var document = JsonDocument.Parse(bytes, new() { MaxDepth = Json.MaxDepth });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("messages", out var messages) ||
                messages.ValueKind != JsonValueKind.Array) {
                throw new ConversationRejectedException(Invalid);
            }
            count = messages.GetArrayLength();
        } catch (JsonException) {
            throw new ConversationRejectedException(Invalid);
        }

        // Accept only a verified prefix of this membership's own transcript, never author data supplied by a file.
        var verified = await CaptureAsync(conversationId, membershipId, count, token);
        if (!verified.AsSpan().SequenceEqual(bytes.Span)) {
            throw new ConversationRejectedException(Invalid);
        }
        var archive = JsonSerializer.Deserialize<Archive>(verified, Json) ?? throw new ConversationRejectedException(Invalid);
        pending = new(Guid.NewGuid(), archive);
        return new(pending.Id, archive.Manifest.Title, count);
    }

    public async Task<ConversationArchivePage> ConfirmAsync(Guid reviewId, CancellationToken token = default) {
        var review = pending;
        if (review is null || review.Id != reviewId) {
            throw new ConversationRejectedException(Invalid);
        }
        var manifest = review.Data.Manifest;
        await RequireMembershipAsync(manifest.ConversationId, manifest.MembershipId, token);
        if (pending != review) {
            throw new ConversationRejectedException(Invalid);
        }
        imported = review.Data;
        pending = null;
        return Page(review.Data, 0);
    }

    public async Task<ConversationArchivePage> ReadAsync(Guid membershipId, int offset, CancellationToken token = default) {
        var archive = imported;
        if (archive is null || archive.Manifest.MembershipId != membershipId || offset < 0 || offset > archive.Messages.Length) {
            throw new ConversationRejectedException(Invalid);
        }
        await RequireMembershipAsync(archive.Manifest.ConversationId, membershipId, token);
        if (imported != archive) {
            throw new ConversationRejectedException(Invalid);
        }
        return Page(archive, offset);
    }

    public void Clear() {
        pending = null;
        imported = null;
    }

    private static ConversationArchivePage Page(Archive archive, int offset) =>
        new(archive.Manifest.Title, archive.Messages.Length, offset, archive.Messages.Skip(offset).Take(PageSize).ToArray());

    private async Task RequireMembershipAsync(Guid conversationId, Guid membershipId, CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        if (!await db.Set<PrivateMembership>().AnyAsync(row => row.UserId == actor.UserId && row.Id == membershipId &&
                row.ConversationId == conversationId && row.EndedAtUtc == null && row.State == ConversationMembership.Active, token)) {
            Clear();
            throw new ConversationRejectedException(Invalid);
        }
    }
}
