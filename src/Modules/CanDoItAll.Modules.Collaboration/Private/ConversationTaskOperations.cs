using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationTaskRequest(Guid OperationId, Guid ConversationId, Guid MembershipId,
    Guid ProjectId, Guid LifetimeId, string Title, DateTimeOffset StartUtc, TimeSpan Duration) {
    public string? DetailsHash { get; init; }
}

public sealed record ConversationTaskResult(Guid TaskId, bool Linked);

public interface IConversationTaskDestination {
    ValueTask AuthorizeAsync(Guid userId, CancellationToken token);
    Task<string> CreateAsync(ConversationPerson actor, Func<CancellationToken, ValueTask> authorizeCommit, CancellationToken token);
    Task AttachAsync(string node, Guid taskId, Func<CancellationToken, ValueTask> authorize, CancellationToken token);
    Task<Guid?> ResolveAsync(string taskNodeId, CancellationToken token);
}

public sealed class ConversationTaskOperations(
    IDbContextFactory<PrivateConversationDbContext> contexts,
    IConversationAccounts accounts,
    IPrivateConversations conversations,
    ILogger<ConversationTaskOperations> logger) {
    private const string Unknown = "Task creation started but its result is unconfirmed. Check the project before creating another task.";

    public async Task<ConversationTaskResult> CreateAsync(ConversationTaskRequest request,
        IConversationTaskDestination destination, CancellationToken token = default) {
        if (request.OperationId == Guid.Empty || request.ConversationId == Guid.Empty || request.MembershipId == Guid.Empty ||
            request.ProjectId == Guid.Empty || request.LifetimeId == Guid.Empty || string.IsNullOrWhiteSpace(request.Title) ||
            request.DetailsHash is { Length: not 64 } || request.Title.Length > 200 || request.Title.Any(char.IsControl) || request.StartUtc == default ||
            request.Duration <= TimeSpan.Zero || request.Duration.TotalSeconds > int.MaxValue ||
            request.Duration > DateTimeOffset.MaxValue - request.StartUtc) {
            throw new ConversationRejectedException("Select a destination, enter a task title and confirm the planned interval.");
        }
        var actor = await accounts.RequireCurrentAsync(token);
        async ValueTask AuthorizeAsync(CancellationToken cancellation) {
            await destination.AuthorizeAsync(actor.UserId, cancellation);
            await using var access = await contexts.CreateDbContextAsync(cancellation);
            if (!await access.Set<PrivateMembership>().AnyAsync(item =>
                item.Id == request.MembershipId && item.UserId == actor.UserId && item.ConversationId == request.ConversationId &&
                item.EndedAtUtc == null && item.State == ConversationMembership.Active, cancellation)) {
                throw new ConversationRejectedException("The original conversation is unavailable.");
            }
            if ((await accounts.RequireCurrentAsync(cancellation)).UserId != actor.UserId) {
                throw new UnauthorizedAccessException();
            }
        }

        await AuthorizeAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var (receipt, reserved) = await ReserveAsync(db, actor.UserId, request, token);
        if (reserved) {
            try {
                var node = await destination.CreateAsync(actor, AuthorizeAsync, token);
                ArgumentException.ThrowIfNullOrWhiteSpace(node);
                receipt.TaskNodeId = node;
                await db.SaveChangesAsync(CancellationToken.None);
            } catch (Exception error) {
                LogFailure(request.OperationId, "create", error);
                throw new ConversationRejectedException(Unknown);
            }
        }
        if (receipt.TaskNodeId is not { } task) {
            throw new ConversationRejectedException(Unknown);
        }
        await AuthorizeAsync(token);
        var taskId = await destination.ResolveAsync(task, token);
        if (!taskId.HasValue || taskId == Guid.Empty) {
            throw new ConversationRejectedException("The task was created but is unavailable. Retry the link after checking the project.");
        }
        await AuthorizeAsync(token);
        if (receipt.LinkMessageId is null) {
            try {
                await destination.AttachAsync(task, taskId.Value, AuthorizeAsync, token);
            } catch (Exception error) when (error is not UnauthorizedAccessException and not OperationCanceledException) {
                LogFailure(request.OperationId, "files", error);
                throw new ConversationRejectedException("Task saved. Check file access and retry to finish the attachments and link.");
            }
            await AuthorizeAsync(token);
            try {
                var target = new ConversationReference(ConversationTargetKind.Task, taskId.Value, request.ProjectId, request.LifetimeId);
                receipt.LinkMessageId = await conversations.SendAsync(new(request.ConversationId, receipt.LinkSubmissionId,
                    string.Empty, target, request.MembershipId), token);
                await db.SaveChangesAsync(CancellationToken.None);
            } catch (Exception error) when (error is not UnauthorizedAccessException and not OperationCanceledException) {
                LogFailure(request.OperationId, "link", error);
                return new(taskId.Value, false);
            }
        }
        return new(taskId.Value, true);
    }

    private static async Task<(PrivateTaskReceipt Receipt, bool Reserved)> ReserveAsync(PrivateConversationDbContext db,
        Guid user, ConversationTaskRequest request, CancellationToken token) {
        // Commit the reservation before calling Workbench. An uncertain outcome must never trigger another create.
        await using var transaction = await SerializableMutationScope.BeginAsync(db,
            $"conversation-task:{user:D}:{request.OperationId:D}", token);
        var receipt = await db.Set<PrivateTaskReceipt>().SingleOrDefaultAsync(row =>
            row.UserId == user && row.OperationId == request.OperationId, token);
        var reserved = receipt is null;
        if (receipt is null) {
            receipt = new() {
                UserId = user, OperationId = request.OperationId, MembershipId = request.MembershipId,
                ConversationId = request.ConversationId, ProjectId = request.ProjectId, LifetimeId = request.LifetimeId,
                Title = request.Title.Trim(), StartUtcTicks = request.StartUtc.UtcTicks, DurationTicks = request.Duration.Ticks,
                DetailsHash = request.DetailsHash
            };
            db.Add(receipt);
            await db.SaveChangesAsync(token);
        } else if (receipt.ConversationId != request.ConversationId || receipt.MembershipId != request.MembershipId ||
                   receipt.ProjectId != request.ProjectId || receipt.LifetimeId != request.LifetimeId ||
                   receipt.DetailsHash != request.DetailsHash || receipt.Title != request.Title.Trim() || receipt.StartUtcTicks != request.StartUtc.UtcTicks ||
                   receipt.DurationTicks != request.Duration.Ticks) {
            throw new ConversationRejectedException("This task operation was already used with different details.");
        }
        await transaction.CommitAsync(token);
        return (receipt, reserved);
    }

    private void LogFailure(Guid operation, string stage, Exception error) =>
        logger.LogWarning("Conversation task operation {Operation} failed during {Stage} ({FailureType}).",
            operation, stage, error.GetType().Name);
}
