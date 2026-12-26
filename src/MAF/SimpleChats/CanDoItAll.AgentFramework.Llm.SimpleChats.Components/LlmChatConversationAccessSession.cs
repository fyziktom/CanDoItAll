using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Components;

internal sealed class LlmChatConversationAccessSession(ILlmChatConversationEditorAccess access, Func<Task> changed, Func<Task> retired,
    ILlmChatUiConversationScope? scope = null, ILlmChatExecutionAuthority? authority = null)
    : IAsyncDisposable {
    private readonly Guid editorId = Guid.NewGuid();
    private readonly HashSet<LlmChatEditorOpening> openings = [];
    private LlmChatEditorOpening? catalog;
    private LlmChatEditorOpening? selection;
    private LlmChatEditorOpening? microphone;
    private Task disposals = Task.CompletedTask;
    private long generation;
    private bool disposed;
    public bool IsCurrent => !disposed && catalog is { IsCurrent: true } && (selection is null || selection.IsCurrent);

    public async Task OpenCatalogAsync() {
        catalog = await OpenAsync(null, LlmChatConversationAccessKind.Read, changed);
    }

    public async Task OpenSelectionAsync(Guid id) {
        if (selection?.Target == id) {
            await AuthorizeReadAsync(CancellationToken.None);
            return;
        }
        var owner = ++generation;
        Retire(microphone);
        Retire(selection);
        selection = null;
        var opened = await OpenAsync(id, LlmChatConversationAccessKind.Execute, changed);
        if (disposed || owner != generation) {
            Retire(opened);
            throw new UnauthorizedAccessException("The original conversation selection was retired.");
        }
        selection = opened;
    }

    public async Task<LlmChatEditorOpening> OpenMicrophoneAsync(Guid conversationId, CancellationToken token) {
        var owner = selection;
        if (!IsCurrent || conversationId == Guid.Empty || owner?.Target != conversationId || microphone is not null) {
            throw new UnauthorizedAccessException("Select an active conversation before using the microphone.");
        }
        var opening = await OpenAsync(conversationId, LlmChatConversationAccessKind.Microphone, changed, token);
        try {
            if (selection != owner || microphone is not null) {
                throw new UnauthorizedAccessException("The conversation changed while opening the microphone.");
            }
            microphone = opening;
            await AuthorizeMicrophoneAsync(opening, conversationId, token);
            return opening;
        } catch {
            Retire(opening);
            throw;
        }
    }

    public async ValueTask AuthorizeMicrophoneAsync(LlmChatEditorOpening opening, Guid conversationId, CancellationToken token) {
        RequireMicrophone(opening, conversationId, token);
        if (scope is not null && (authority is null || !await scope.CanAccessAsync(conversationId, null, token))) {
            throw new UnauthorizedAccessException("The current account cannot transcribe in this conversation.");
        }
        await opening.AuthorizeAsync(true, token);
        RequireMicrophone(opening, conversationId, token);
    }

    public async Task<HistoryCaller?> ResolveMicrophoneCallerAsync(Guid conversationId, CancellationToken token) {
        var opening = microphone ?? throw new UnauthorizedAccessException("Open microphone access before transcribing.");
        await AuthorizeMicrophoneAsync(opening, conversationId, token);
        if (scope is null) {
            return null;
        }
        var owner = await scope.CurrentOwnerAsync(token);
        var caller = await authority!.ResolveOwnerAsync(new(conversationId), owner, token);
        RequireMicrophone(opening, conversationId, token);
        return caller;
    }

    private void RequireMicrophone(LlmChatEditorOpening opening, Guid conversationId, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (!IsCurrent || microphone != opening || !opening.IsCurrent || opening.Target != conversationId || selection?.Target != conversationId) {
            throw new UnauthorizedAccessException("The microphone no longer belongs to the selected conversation.");
        }
    }

    public async Task<LlmChatEditorOpening> OpenAsync(Guid? id, LlmChatConversationAccessKind kind, Func<Task> receive,
        CancellationToken token = default) {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (catalog is not null) {
            await AuthorizeReadAsync(token);
        }
        var opened = await access.OpenAsync(id, kind, editorId, receive, retired, token);
        if (disposed) {
            opened.Stop();
            await opened.DisposeAsync();
            throw new UnauthorizedAccessException("The conversation workspace was retired while opening access.");
        }
        openings.Add(opened);
        try {
            await opened.AuthorizeAsync(false, token);
            if (catalog is not null) {
                await AuthorizeReadAsync(token);
            }
            return opened;
        } catch {
            Retire(opened);
            throw;
        }
    }

    public async ValueTask AuthorizeReadAsync(CancellationToken token) {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (catalog is null) {
            throw new UnauthorizedAccessException("Open original conversation access before continuing.");
        }
        await catalog.AuthorizeAsync(false, token);
        if (selection is { } current) {
            await current.AuthorizeAsync(false, token);
        }
        await catalog.AuthorizeAsync(false, token);
    }

    public async Task<bool> RunOperationAsync(Func<Task<bool>> action, bool manage) {
        await AuthorizeReadAsync(CancellationToken.None);
        var opening = manage ? await OpenAsync(selection?.Target, LlmChatConversationAccessKind.Recovery, () => Task.CompletedTask)
            : selection ?? throw new UnauthorizedAccessException("Select a conversation before executing a command.");
        try {
            await opening.AuthorizeAsync(true, CancellationToken.None);
            using var admission = opening.EnterWrite(AuthorizeReadAsync);
            return await action();
        } finally {
            if (manage) {
                Retire(opening);
            }
        }
    }

    public void Retire(LlmChatEditorOpening? opening) {
        if (opening is null || !openings.Remove(opening)) {
            return;
        }
        if (opening == microphone) {
            microphone = null;
        }
        opening.Stop();
        disposals = Task.WhenAll(disposals, opening.DisposeAsync().AsTask());
    }

    public void Stop() {
        if (disposed) {
            return;
        }
        disposed = true;
        generation++;
        foreach (var opening in openings.ToArray()) {
            Retire(opening);
        }
    }

    public async ValueTask DisposeAsync() {
        Stop();
        await disposals;
    }
}
