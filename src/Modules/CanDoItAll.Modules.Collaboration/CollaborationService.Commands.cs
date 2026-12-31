using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class CollaborationService {
    public async Task<Result<Guid>> CreateThreadAsync(
        CollaborationThreadCreateRequest request,
        CancellationToken cancellationToken = default) {
        var errors = CollaborationWriteValidation.Validate(request);
        if (errors.Count > 0) {
            return Result<Guid>.Failure(errors);
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var id = request.SubmissionId ?? Guid.NewGuid();
        await using var mutation = await EnterThreadMutationAsync(dbContext, id, cancellationToken);
        var now = clock.GetUtcNow();
        var thread = new CollaborationThreadRecord {
            Id = id,
            Subject = request.Subject.Trim(),
            ContextKind = request.ContextKind,
            ContextId = request.ContextId,
            ProjectId = request.ProjectId,
            ContextLabel = NormalizeContextLabel(request.ContextKind, request.ContextLabel),
            ContextRoute = NormalizeOptionalValue(request.ContextRoute),
            PrimaryItemKind = request.MessageKind == CollaborationMessageKind.Escalation
                ? CollaborationInboxItemKind.Escalation : request.ItemKind,
            State = CollaborationThreadState.Open,
            LastSequence = 1,
            CreatedAtUtc = now,
            LastActivityAtUtc = now
        };
        var participant = new CollaborationParticipantRecord {
            ThreadId = thread.Id,
            ParticipantKind = request.ParticipantKind,
            ParticipantKey = request.ParticipantKey.Trim(),
            DisplayName = request.ParticipantName.Trim(),
            RoleLabel = string.Empty,
            AddedAtUtc = now
        };
        var message = new CollaborationMessageRecord {
            Id = id,
            ThreadId = thread.Id,
            Sequence = thread.LastSequence,
            Kind = request.MessageKind,
            AuthorKind = ResolveAuthorKind(request.ParticipantKind),
            AuthorKey = participant.ParticipantKey,
            AuthorName = participant.DisplayName,
            Body = request.MessageBody.Trim(),
            RaisesEscalation = thread.PrimaryItemKind == CollaborationInboxItemKind.Escalation,
            CreatedAtUtc = now
        };
        if (request.SubmissionId.HasValue &&
            await CollaborationSubmissions.CheckCreateAsync(dbContext, thread, message, cancellationToken) is { } replay) {
            return replay;
        }

        var inboxItem = new CollaborationInboxItemRecord {
            ThreadId = thread.Id,
            ItemKind = thread.PrimaryItemKind,
            Title = thread.Subject,
            PreviewText = BuildPreviewText(message.Body),
            Route = BuildThreadRoute(thread.Id),
            IsUnread = request.MarkAsUnread,
            UnreadCount = request.MarkAsUnread ? 1 : 0,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        dbContext.AddRange(thread, participant, message, inboxItem);
        if (await SaveMutationAsync(dbContext, mutation, cancellationToken) is { } conflict) {
            return Result<Guid>.Failure(conflict);
        }

        await RecordActivitySafeAsync(new ActivityWriteRequest(
            "Collaboration",
            "ThreadCreated",
            thread.Subject,
            $"{thread.PrimaryItemKind} thread created for {thread.ContextKind}.",
            thread.ProjectId,
            ArtifactKind: "CollaborationThread",
            ArtifactId: thread.Id,
            Route: inboxItem.Route,
            Actor: participant.DisplayName,
            IdempotencyKey: $"collaboration-thread-created:{thread.Id}"), mutation is not null, cancellationToken);
        NotifyChanged();
        return Result<Guid>.Success(thread.Id);
    }

    public async Task<Result> AppendMessageAsync(
        CollaborationMessageWriteRequest request,
        CancellationToken cancellationToken = default) {
        var errors = CollaborationWriteValidation.Validate(request);
        if (errors.Count > 0) {
            return Result.Failure(errors);
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var mutation = await EnterThreadMutationAsync(dbContext, request.ThreadId, cancellationToken, request.SubmissionId);
        var message = new CollaborationMessageRecord {
            Id = request.SubmissionId ?? Guid.NewGuid(),
            ThreadId = request.ThreadId,
            Kind = request.MessageKind,
            AuthorKind = request.AuthorKind,
            AuthorKey = request.AuthorKey.Trim(),
            AuthorName = request.AuthorName.Trim(),
            Body = request.MessageBody.Trim(),
            RaisesEscalation = request.MessageKind == CollaborationMessageKind.Escalation,
            CreatedAtUtc = clock.GetUtcNow()
        };
        if (request.SubmissionId.HasValue &&
            await CollaborationSubmissions.CheckReplyAsync(dbContext, message, cancellationToken) is { } replay) {
            return replay;
        }

        var thread = await dbContext.Set<CollaborationThreadRecord>()
            .SingleOrDefaultAsync(item => item.Id == request.ThreadId, cancellationToken);
        if (thread is null) {
            return Result.Failure(Error.Failure("The collaboration thread does not exist.", "collaboration.thread-not-found"));
        }
        if (thread.State != CollaborationThreadState.Open) {
            return Result.Failure(Error.Failure("The collaboration thread is closed.", "collaboration.thread-closed"));
        }

        var inboxItem = await dbContext.Set<CollaborationInboxItemRecord>()
            .SingleOrDefaultAsync(item => item.ThreadId == request.ThreadId, cancellationToken);
        if (inboxItem is null) {
            return Result.Failure(MissingInboxItem());
        }
        var participantKind = ResolveParticipantKind(request.AuthorKind);
        var previousKind = await dbContext.Set<CollaborationParticipantRecord>()
            .Where(item => item.ThreadId == request.ThreadId && item.ParticipantKey == message.AuthorKey)
            .Select(item => (CollaborationParticipantKind?)item.ParticipantKind)
            .SingleOrDefaultAsync(cancellationToken);
        if (previousKind.HasValue && previousKind != participantKind) {
            return Result.Failure(Error.Failure("This participant key belongs to another kind of author.", "collaboration.participant-conflict"));
        }
        if (!previousKind.HasValue) {
            dbContext.Add(new CollaborationParticipantRecord {
                ThreadId = request.ThreadId,
                ParticipantKind = participantKind,
                ParticipantKey = message.AuthorKey,
                DisplayName = message.AuthorName,
                AddedAtUtc = message.CreatedAtUtc
            });
        }

        var markObservedAsRead = !request.MarkAsUnread && request.ReadObservation is { } expected &&
            expected.ThreadId == request.ThreadId && expected.LastSequence == thread.LastSequence;
        thread.LastSequence = checked(thread.LastSequence + 1);
        message.Sequence = thread.LastSequence;
        dbContext.Add(message);
        thread.LastActivityAtUtc = message.CreatedAtUtc;
        if (message.RaisesEscalation) {
            thread.PrimaryItemKind = CollaborationInboxItemKind.Escalation;
            inboxItem.ItemKind = CollaborationInboxItemKind.Escalation;
        }
        inboxItem.PreviewText = BuildPreviewText(message.Body);
        inboxItem.UpdatedAtUtc = message.CreatedAtUtc;
        if (request.MarkAsUnread) {
            inboxItem.IsUnread = true;
            inboxItem.UnreadCount = Math.Max(1, inboxItem.UnreadCount + 1);
        } else if (markObservedAsRead) {
            inboxItem.IsUnread = false;
            inboxItem.UnreadCount = 0;
        }

        if (await SaveMutationAsync(dbContext, mutation, cancellationToken) is { } conflict) {
            return Result.Failure(conflict);
        }

        await RecordActivitySafeAsync(new ActivityWriteRequest(
            "Collaboration",
            "MessageAdded",
            thread.Subject,
            $"{request.MessageKind} message appended by {message.AuthorName}.",
            thread.ProjectId,
            ArtifactKind: "CollaborationThread",
            ArtifactId: thread.Id,
            Route: inboxItem.Route,
            Actor: message.AuthorName,
            IdempotencyKey: $"collaboration-message:{message.Id:D}"), mutation is not null, cancellationToken);
        NotifyChanged();
        return Result.Success();
    }

    public async Task<Result> MarkThreadAsReadAsync(CollaborationReadObservation expected, CancellationToken cancellationToken = default) {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var mutation = await EnterThreadMutationAsync(dbContext, expected.ThreadId, cancellationToken);
        var inboxItem = await dbContext.Set<CollaborationInboxItemRecord>()
            .SingleOrDefaultAsync(item => item.ThreadId == expected.ThreadId, cancellationToken);
        if (inboxItem is null) {
            return Result.Failure(MissingInboxItem());
        }

        if (!inboxItem.IsUnread && inboxItem.UnreadCount == 0) {
            return Result.Success();
        }

        if (!await dbContext.Set<CollaborationThreadRecord>().AnyAsync(
                thread => thread.Id == expected.ThreadId && thread.LastSequence == expected.LastSequence, cancellationToken)) {
            return Result.Failure(Error.Failure("The thread has newer messages. Review them before marking it as read.",
                CollaborationWriteConflict.ReadObservationChanged));
        }

        inboxItem.IsUnread = false;
        inboxItem.UnreadCount = 0;
        inboxItem.UpdatedAtUtc = clock.GetUtcNow();
        if (await SaveMutationAsync(dbContext, mutation, cancellationToken) is { } conflict) {
            return Result.Failure(conflict);
        }

        NotifyChanged();
        return Result.Success();
    }

    private static async Task<SerializableMutationScope?> EnterThreadMutationAsync(CollaborationDbContext database, Guid threadId,
        CancellationToken token, Guid? submissionId = null) {
        static string Key(Guid keyId) => $"collaboration-thread:{keyId:D}";
        string[] keys = submissionId is { } id && id != threadId ? [Key(threadId), Key(id)] : [Key(threadId)];
        if (database.Database.CurrentTransaction is null) {
            return await SerializableMutationScope.BeginAsync(database, keys, token);
        }
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(database, keys, token);
        return null;
    }

    private static readonly HashSet<string> SubmissionConstraints = new(StringComparer.Ordinal) {
        "PK_Collaboration_Threads", "PK_Collaboration_Messages", "IX_Collaboration_Participants_ThreadId_ParticipantKey",
        "IX_Collaboration_Messages_ThreadId_Sequence"
    };

    private static async Task<Error?> SaveMutationAsync(CollaborationDbContext database, SerializableMutationScope? mutation, CancellationToken token) {
        try {
            await database.SaveChangesAsync(token);
            if (mutation is not null) {
                await mutation.CommitAsync(token);
                await mutation.DisposeAsync();
            }
            return null;
        } catch (Exception exception) when (mutation is not null && (SerializableMutationScope.IsConflict(exception) ||
            SerializableMutationScope.IsUniqueConstraintConflict(exception, SubmissionConstraints))) {
            return Error.Failure("Another submission changed the thread. Refresh before retrying.", "collaboration.concurrent-write");
        }
    }

    private static Error MissingInboxItem() =>
        Error.Failure("The collaboration thread inbox item does not exist.", "collaboration.inbox-item-not-found");

    public Task<Result<Guid>> RecordAutomationSignalAsync(
        CollaborationAutomationSignalRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SourceKey)) {
            return Task.FromResult(Result<Guid>.Failure(Error.Validation("An automation source key is required.", "collaboration.source-required")));
        }

        return CreateThreadAsync(
            new CollaborationThreadCreateRequest(
                request.Subject,
                request.ContextKind,
                request.ContextId,
                request.ProjectId,
                request.ContextLabel ?? request.SourceLabel,
                request.ContextRoute,
                request.ItemKind,
                $"automation:{request.SourceKey.Trim()}",
                request.SourceLabel,
                CollaborationParticipantKind.System,
                request.MessageBody,
                request.ItemKind == CollaborationInboxItemKind.Escalation
                    ? CollaborationMessageKind.Escalation
                    : CollaborationMessageKind.System,
                MarkAsUnread: true),
            cancellationToken);
    }
}
