using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class PrivateConversationArchive {
    [Parameter] public ConversationDetail? Detail { get; set; }

    private sealed record Intent(ConversationArchiveCopy Copy, ConversationArchiveAction Action);

    private const string DownloadModule = "./_content/CanDoItAll.AppComponents/js/file-tools-host-actions.js";
    private readonly HashSet<ConversationMembershipKey> selected = [];
    private ConversationArchivePreview? preview;
    private ConversationArchivePage? page;
    private ConversationCopyKey currentCopy;
    private IReadOnlyList<ConversationArchiveCopy>? copies;
    private IReadOnlyList<ConversationArchiveEvent>? activity;
    private IReadOnlyList<ConversationSummary>? choices;
    private Intent? confirmation;
    private CancellationTokenSource? lifetime;
    private Guid? membership;
    private Task refresh = Task.CompletedTask;
    private bool busy;
    private bool open => lifetime is not null;
    private bool archived;
    private int offset;
    private int inputVersion;
    private string? error;
    private string? notice;

    protected override void OnParametersSet() {
        var next = Detail?.Summary.MembershipId;
        if (next != membership) {
            Close();
            membership = next;
        }
    }

    private void Open() {
        if (!open) {
            lifetime = new();
            _ = ObserveAsync(lifetime.Token);
        }
    }

    private void Close() {
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        refresh = Task.CompletedTask;
        busy = false;
        Reset();
    }

    private void Reset() {
        preview = null;
        page = null;
        choices = null;
        copies = null;
        activity = null;
        confirmation = null;
        selected.Clear();
        error = null;
        notice = null;
        inputVersion++;
        Archives.Clear();
    }

    private static string Impact(ConversationArchiveAction action) => action switch {
        ConversationArchiveAction.Restore => "Return this saved copy to your readable list.",
        ConversationArchiveAction.Remove => "Hide the saved messages. You can restore the copy while you still have access.",
        ConversationArchiveAction.Purge => "Permanently erase this personal copy, its message text and tags. This cannot be undone.",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private void Select(ConversationMembershipKey key, bool value) {
        if (!value) {
            selected.Remove(key);
        } else if (selected.Count < ConversationArchiveService.BatchLimit) {
            selected.Add(key);
        }
    }

    private Task ChooseAsync(bool showArchived, int start) => RunAsync(async token => {
        var rows = await Conversations.ListAsync(showArchived, start, token);
        token.ThrowIfCancellationRequested();
        if (choices is null) {
            Reset();
        }
        choices = rows;
        offset = start;
        archived = showArchived;
    });

    private Task DownloadAsync(bool batch) => RunAsync(async token => {
        await using var module = await BrowserInterop.InvokeAsync<IJSObjectReference>(Browser, "import", token, DownloadModule);
        var bytes = batch ? await Archives.ExportBatchAsync(selected.ToArray(), token) :
            await Archives.ExportAsync(Detail!.Summary.ConversationId, Detail.Summary.MembershipId, token);
        token.ThrowIfCancellationRequested();
        using var stream = new DotNetStreamReference(new MemoryStream(bytes, writable: false));
        var name = batch ? "conversations-v2.json" : "conversation-v1.json";
        await BrowserInterop.InvokeVoidAsync(module, "downloadFileFromStream", token, name, stream);
        token.ThrowIfCancellationRequested();
        Reset();
    });

    private Task ReviewAsync(InputFileChangeEventArgs selection) => RunAsync(async token => {
        preview = null;
        if (selection.FileCount != 1 || selection.File.Size is <= 0 or > ConversationArchiveService.MaximumBytes) {
            throw new ConversationRejectedException("Choose one JSON file up to 8 MiB.");
        }
        var file = selection.File;
        await using var source = file.OpenReadStream(ConversationArchiveService.MaximumBytes, token);
        var bytes = new byte[checked((int)file.Size)];
        await source.ReadExactlyAsync(bytes, token);
        var review = await Archives.ReviewAsync(bytes, token);
        token.ThrowIfCancellationRequested();
        preview = review;
    });

    private Task ConfirmAsync(ConversationArchivePreview review) => RunAsync(async token => {
        var keys = await Archives.ConfirmAsync(review.ReviewId, token);
        token.ThrowIfCancellationRequested();
        Reset();
        if (keys.Count == 1) {
            await LoadPageAsync(keys[0], 0, token);
        } else {
            await LoadCopiesAsync(0, token);
        }
        var unchanged = review.Items.Count(item => item.Action == ConversationArchiveAction.Unchanged);
        notice = $"Import complete. Saved {keys.Count - unchanged}, unchanged {unchanged}.";
    });

    private Task ReadAsync(ConversationCopyKey key, int start) => RunAsync(token => LoadPageAsync(key, start, token));

    private async Task LoadPageAsync(ConversationCopyKey key, int start, CancellationToken token) {
        var result = await Archives.ReadAsync(key, start, token);
        token.ThrowIfCancellationRequested();
        page = result;
        currentCopy = key;
    }

    private Task CopiesAsync(int start) => RunAsync(async token => {
        Reset();
        await LoadCopiesAsync(start, token);
    });

    private async Task LoadCopiesAsync(int start, CancellationToken token) {
        var result = await Archives.ListAsync(start, token);
        token.ThrowIfCancellationRequested();
        copies = result;
        offset = start;
    }

    private Task ChangeAsync(Intent intent) => RunAsync(async token => {
        if (confirmation != intent) {
            throw new ConversationRejectedException("The saved copy has changed. Review it again.");
        }
        await Archives.ChangeAsync(intent.Copy.Key, intent.Action, token);
        token.ThrowIfCancellationRequested();
        confirmation = null;
        await LoadCopiesAsync(offset, token);
        notice = intent.Action switch {
            ConversationArchiveAction.Remove => "Personal copy removed.",
            ConversationArchiveAction.Restore => "Personal copy restored.",
            ConversationArchiveAction.Purge => "Personal copy permanently erased.",
            _ => throw new ArgumentOutOfRangeException(nameof(intent))
        };
    });

    private Task ActivityAsync() => RunAsync(async token => {
        Reset();
        var result = await Archives.ActivityAsync(token);
        token.ThrowIfCancellationRequested();
        activity = result;
    });

    private async Task ObserveAsync(CancellationToken token) {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try {
            while (await timer.WaitForNextTickAsync(token)) {
                if (busy || token.IsCancellationRequested) {
                    continue;
                }
                refresh = ExecuteAsync(async current => {
                    if (page is { } visible) {
                        await LoadPageAsync(currentCopy, visible.Offset, current);
                    } else if (copies is not null) {
                        await LoadCopiesAsync(offset, current);
                        if (confirmation is { } intent && !copies.Contains(intent.Copy)) {
                            confirmation = null;
                        }
                    } else if (preview is { } review) {
                        await Archives.ValidateReviewAsync(review.ReviewId, current);
                    }
                });
                await refresh;
                if (!token.IsCancellationRequested) {
                    StateHasChanged();
                }
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task> operation) {
        if (!refresh.IsCompleted) {
            var session = lifetime;
            await refresh;
            if (session != lifetime || error is not null) {
                return;
            }
        }
        await ExecuteAsync(operation);
    }

    private async Task ExecuteAsync(Func<CancellationToken, Task> operation) {
        if (busy || lifetime is not { } source) {
            return;
        }
        busy = true;
        error = null;
        try {
            await operation(source.Token);
        } catch (Exception failure) {
            if (!source.IsCancellationRequested) {
                Reset();
                error = failure switch {
                    ConversationRejectedException rejected => rejected.Message,
                    UnauthorizedAccessException => "Access changed. Reopen the conversation.",
                    _ => "The result could not be confirmed. Check My copies, Activity or browser downloads before retrying."
                };
                Log.LogWarning("Conversation archive operation failed ({FailureType}).", failure.GetType().Name);
            }
        } finally {
            if (lifetime == source) {
                busy = false;
            }
        }
    }

    public void Dispose() => Close();
}
