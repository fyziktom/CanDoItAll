using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Collaboration;

internal sealed class PrivateAttachment {
    public Guid MessageId { get; init; }
    public required string Name { get; init; }
    public byte[]? Thumbnail { get; init; }
    public required byte[] Content { get; init; }
}

internal sealed class PrivateAttachmentConfiguration : IEntityTypeConfiguration<PrivateAttachment> {
    public void Configure(EntityTypeBuilder<PrivateAttachment> builder) {
        builder.ToTable("Collaboration_Attachments", table =>
            table.HasCheckConstraint("CK_Attachments_Length", $"octet_length(\"Content\") BETWEEN 1 AND {ConversationFile.MaximumBytes}"));
        builder.HasKey(row => row.MessageId);
        builder.Property(row => row.Name).HasMaxLength(200);
        builder.HasOne<PrivateMessage>().WithOne().HasForeignKey<PrivateAttachment>(row => row.MessageId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed partial class PrivateConversationService {
    public async Task<Guid> SendFileAsync(ConversationMembershipKey source, Guid submission, ConversationFile upload, CancellationToken token) {
        if (source.State != ConversationMembership.Active || source.MembershipId == Guid.Empty ||
            upload.Content.Length is 0 or > ConversationFile.MaximumBytes || upload.Name.Length is 0 or > 200 ||
            upload.Name != upload.Name.Trim() || upload.Name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))) {
            throw new ConversationRejectedException("Choose a document or image up to 8 MiB with a valid name.");
        }
        if (inspectFile is null) {
            throw new ConversationRejectedException("File scanning is unavailable.");
        }
        var actor = await ActorAsync(token);
        await using (var db = await dbContextFactory.CreateDbContextAsync(token)) {
            if (!await Active(db, actor.UserId).AnyAsync(row => row.Id == source.MembershipId && row.ConversationId == source.ConversationId, token)) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
        }
        var file = new ConversationFile(upload.Name, upload.Content.ToArray());
        var thumbnail = await inspectFile(file, token);
        await VerifyAsync(actor, token);
        return await SendCoreAsync(new(source.ConversationId, submission, file.Name, MembershipId: source.MembershipId),
            null, token, file, thumbnail);
    }

    public Task<ConversationFile?> ReadFileAsync(ConversationMembershipKey source, Guid messageId, CancellationToken token) =>
        ReadAsync<ConversationFile?>(async (db, user) => {
            if (source.State != ConversationMembership.Active) {
                return null;
            }
            return await (from member in Active(db, user)
                          join message in db.Set<PrivateMessage>() on member.ConversationId equals message.ConversationId
                          join file in db.Set<PrivateAttachment>() on message.Id equals file.MessageId
                          where member.Id == source.MembershipId && member.ConversationId == source.ConversationId &&
                              message.Id == messageId && message.Sequence > member.JoinedAfter
                          select new ConversationFile(file.Name, file.Content)).SingleOrDefaultAsync(token);
        }, token, async (db, user, file) => file is not null &&
            await Active(db, user).AnyAsync(row => row.Id == source.MembershipId, token) ? file : null);

    private static async Task<bool> IsSameAttachmentAsync(PrivateConversationDbContext db, Guid messageId, ConversationFile? file,
        CancellationToken token) {
        var prior = await db.Set<PrivateAttachment>().SingleOrDefaultAsync(row => row.MessageId == messageId, token);
        return file is null ? prior is null : prior?.Name == file.Name && prior.Content.AsSpan().SequenceEqual(file.Content);
    }
}
