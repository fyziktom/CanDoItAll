using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

internal static class CollaborationSubmissions {
    public static async Task<Result<Guid>?> CheckCreateAsync(CollaborationDbContext database, CollaborationThreadRecord thread,
        CollaborationMessageRecord opening, CancellationToken token) {
        // Creation reserves the same id for both records. Only the opening message retains the original escalation flag.
        var matches = await database.Set<CollaborationThreadRecord>()
            .Where(item => item.Id == thread.Id)
            .Select(item => item.Subject == thread.Subject && item.ContextKind == thread.ContextKind &&
                item.ContextId == thread.ContextId && item.ProjectId == thread.ProjectId &&
                item.ContextLabel == thread.ContextLabel && item.ContextRoute == thread.ContextRoute)
            .Concat(MessageMatches(database, opening))
            .ToArrayAsync(token);
        return matches switch {
            [] => null,
            [true, true] => Result<Guid>.Success(thread.Id),
            _ => Result<Guid>.Failure(Conflict())
        };
    }

    public static async Task<Result?> CheckReplyAsync(CollaborationDbContext database, CollaborationMessageRecord reply,
        CancellationToken token) {
        var matches = await database.Set<CollaborationThreadRecord>()
            .Where(item => item.Id == reply.Id)
            .Select(_ => false)
            .Concat(MessageMatches(database, reply))
            .ToArrayAsync(token);
        return matches switch {
            [] => null,
            [true] => Result.Success(),
            _ => Result.Failure(Conflict())
        };
    }

    private static IQueryable<bool> MessageMatches(CollaborationDbContext database, CollaborationMessageRecord message) =>
        database.Set<CollaborationMessageRecord>()
            .Where(item => item.Id == message.Id)
            .Select(item => item.ThreadId == message.ThreadId && item.AuthorKey == message.AuthorKey &&
                item.AuthorKind == message.AuthorKind && item.Body == message.Body && item.Kind == message.Kind &&
                item.RaisesEscalation == message.RaisesEscalation);

    private static Error Conflict() =>
        Error.Failure("This submission identifier is already associated with a different message or thread.", "collaboration.submission-conflict");
}
