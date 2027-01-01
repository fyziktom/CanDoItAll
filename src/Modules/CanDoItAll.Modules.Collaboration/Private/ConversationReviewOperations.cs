using System.Security.Cryptography;
using System.Text;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Collaboration;

public enum ConversationReviewKind { Summary, Tags, TaskTitle, PublishBlock }

public sealed record ConversationReviewSource(Guid ConversationId, Guid MembershipId, Guid[] Messages, string Text) {
    internal const string UploadPlaceholder = "[Chat upload]";

    public static ConversationReviewSource Capture(ConversationDetail detail, Guid first, Guid last) {
        var rows = detail.Messages.SkipWhile(message => message.MessageId != first)
            .TakeWhile(message => message.MessageId != last).ToList();
        var end = detail.Messages.SingleOrDefault(message => message.MessageId == last);
        if (end is null || first != last && rows.Count == 0 || rows.Count >= CollaborationMessageWindow.Size ||
            rows.Count > 0 && rows[^1].Sequence + 1 != end.Sequence) {
            throw new ConversationRejectedException("Select an ordered range of up to 50 visible messages.");
        }
        rows.Add(end);
        if (rows[0].MessageId != first || rows.Count != end.Sequence - rows[0].Sequence + 1) {
            throw new ConversationRejectedException("A selected message is missing. Review the source again.");
        }
        var text = string.Join("\n\n", rows.Select(row => row.Attachment is null ? row.Body : UploadPlaceholder));
        if (string.IsNullOrWhiteSpace(text) || text.Length > ConversationLimits.Body) {
            throw new ConversationRejectedException("Choose a shorter selection with message text.");
        }
        return new(detail.Summary.ConversationId, detail.Summary.MembershipId, rows.Select(message => message.MessageId).ToArray(), text);
    }
}

internal sealed class PrivateReviewReceipt {
    public Guid Id { get; init; }
    public Guid MembershipId { get; init; }
    public ConversationReviewKind Kind { get; init; }
    public Guid[] Messages { get; init; } = [];
    public Guid Destination { get; init; }
    public Guid? Lifetime { get; init; }
    public required string RequestDigest { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public Guid? ResultId { get; set; }
}

internal sealed class PrivateReviewReceiptConfiguration : IEntityTypeConfiguration<PrivateReviewReceipt> {
    public void Configure(EntityTypeBuilder<PrivateReviewReceipt> builder) {
        builder.ToTable("Collaboration_ReviewReceipts");
        builder.HasKey(row => row.Id);
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.MembershipId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(row => row.RequestDigest).HasMaxLength(64);
        builder.Property(row => row.Kind).HasConversion<string>().HasMaxLength(32);
        builder.HasIndex(row => new { row.MembershipId, row.CreatedAtUtc });
    }
}

public sealed record ConversationReviewCommand(Guid Id, ConversationReviewSource Source, ConversationReviewKind Kind,
    Guid Destination, Guid? Lifetime, string Payload);

public sealed partial class ConversationReviewOperations(IDbContextFactory<PrivateConversationDbContext> contexts,
    IConversationAccounts accounts, TimeProvider clock) {
    public async ValueTask<ConversationPerson> RequireAsync(ConversationReviewSource source, CancellationToken token) {
        if (source.Messages.Length is 0 or > MaximumMessages || source.Text.Length > MaximumCharacters) {
            throw new ConversationRejectedException("Invalid selection.");
        }
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var rows = await (from member in db.Set<PrivateMembership>()
                          join entry in db.MemberText() on member.ConversationId equals entry.ConversationId
                          where member.UserId == actor.UserId && member.Id == source.MembershipId &&
                              member.ConversationId == source.ConversationId && member.EndedAtUtc == null &&
                              member.State == ConversationMembership.Active && entry.Sequence > member.JoinedAfter &&
                              source.Messages.Contains(entry.Id)
                          orderby entry.Sequence
                          select new { entry.Id, entry.Sequence, Body = entry.UploadName == null ? entry.Body : ConversationReviewSource.UploadPlaceholder }).ToArrayAsync(token);
        if (!rows.Select(row => row.Id).SequenceEqual(source.Messages) ||
            rows[^1].Sequence - rows[0].Sequence + 1 != rows.Length ||
            string.Join("\n\n", rows.Select(row => row.Body)) != source.Text ||
            (await accounts.RequireCurrentAsync(token)).UserId != actor.UserId) {
            throw new UnauthorizedAccessException();
        }
        return actor;
    }

    public async Task<Guid> RunOnceAsync(ConversationReviewCommand command,
        Func<ConversationPerson, CancellationToken, Task<Guid>> execute, CancellationToken token) {
        if (command.Kind != ConversationReviewKind.PublishBlock && command.Source.Messages.Length > CollaborationMessageWindow.Size ||
            command.Id == Guid.Empty || command.Destination == Guid.Empty || !Enum.IsDefined(command.Kind) ||
            string.IsNullOrWhiteSpace(command.Payload) || command.Payload.Length > ConversationLimits.Body + 1000) {
            throw new ConversationRejectedException("Check the destination and content.");
        }
        var source = command.Source;
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command.Payload)));
        await RequireAsync(source, token);
        await using var db = await contexts.CreateDbContextAsync(token);
        PrivateReviewReceipt receipt;
        await using (var scope = await SerializableMutationScope.BeginAsync(db, $"conversation-review:{command.Id:D}", token)) {
            if (await db.Set<PrivateReviewReceipt>().SingleOrDefaultAsync(row => row.Id == command.Id, token) is { } existing) {
                if (existing.MembershipId != source.MembershipId || existing.Kind != command.Kind || existing.Destination != command.Destination ||
                    existing.Lifetime != command.Lifetime || existing.RequestDigest != digest || !existing.Messages.SequenceEqual(source.Messages)) {
                    throw new ConversationRejectedException("This request has changed. Review it again.");
                }
                return existing.ResultId ?? throw new ConversationRejectedException("The previous outcome is unconfirmed. Check the destination before starting again.");
            }
            receipt = new PrivateReviewReceipt {
                Id = command.Id, MembershipId = source.MembershipId, Messages = source.Messages.ToArray(),
                Kind = command.Kind, Destination = command.Destination, Lifetime = command.Lifetime,
                RequestDigest = digest, CreatedAtUtc = clock.GetUtcNow()
            };
            db.Add(receipt);
            await db.SaveChangesAsync(token);
            await scope.CommitAsync(token);
        }
        var actor = await RequireAsync(source, token);
        var result = await execute(actor, token);
        if (result == Guid.Empty) {
            throw new InvalidOperationException("No destination was confirmed.");
        }
        receipt.ResultId = result;
        await db.SaveChangesAsync(CancellationToken.None);
        await RequireAsync(source, token);
        return result;
    }
}
