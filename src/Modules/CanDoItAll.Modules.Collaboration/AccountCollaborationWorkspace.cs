using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Collaboration;

public sealed record CollaborationAccount(Guid? UserId, bool IsAdministrator, string DisplayName) {
    internal string Key => (UserId, IsAdministrator) switch {
        (null, true) => "configured-administrator",
        ({ } id, false) when id != Guid.Empty => $"account:{id:D}",
        _ => throw new UnauthorizedAccessException("A current collaboration account is required.")
    };
}

public delegate Task<CollaborationAccount> RequireCollaborationAccount(CancellationToken token);

internal sealed class AccountCollaborationWorkspace(CollaborationService service, RequireCollaborationAccount requireAccount)
    : ICollaborationWorkspaceOwner {
    public Task<CollaborationWorkspaceModel> GetWorkspaceAsync(Guid? selectedThreadId = null,
        CancellationToken cancellationToken = default, CollaborationListWindow window = default) =>
        ReadAsync(() => service.GetWorkspaceAsync(selectedThreadId, cancellationToken, window), cancellationToken);

    public Task<CollaborationMessagePage?> ReadMessagesAsync(Guid threadId, CollaborationMessageWindow window,
        CancellationToken cancellationToken = default) =>
        ReadAsync(() => service.ReadMessagesAsync(threadId, window, cancellationToken), cancellationToken);

    private async Task<T> ReadAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken) {
        var account = await requireAccount(cancellationToken);
        var result = await read();
        if ((await requireAccount(cancellationToken)).Key != account.Key) {
            throw new UnauthorizedAccessException("The collaboration account changed while loading the workspace.");
        }
        return result;
    }

    public async Task<Result<Guid>> CreateThreadAsync(CollaborationThreadCreateRequest request, CancellationToken cancellationToken = default) {
        var account = await requireAccount(cancellationToken);
        return await service.CreateThreadAsync(request with {
            ParticipantKey = account.Key,
            ParticipantName = account.DisplayName,
            ParticipantKind = CollaborationParticipantKind.User
        }, cancellationToken);
    }

    public async Task<Result> AppendMessageAsync(CollaborationMessageWriteRequest request, CancellationToken cancellationToken = default) {
        var account = await requireAccount(cancellationToken);
        return await service.AppendMessageAsync(request with {
            AuthorKey = account.Key,
            AuthorName = account.DisplayName,
            AuthorKind = CollaborationMessageAuthorKind.User
        }, cancellationToken);
    }

    public async Task<Result> MarkThreadAsReadAsync(CollaborationReadObservation expected, CancellationToken cancellationToken = default) {
        await requireAccount(cancellationToken);
        return await service.MarkThreadAsReadAsync(expected, cancellationToken);
    }
}
