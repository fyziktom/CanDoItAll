namespace CanDoItAll.Editing.UI;

public sealed class DraftLeaveDecision {
    private TaskCompletionSource<bool>? pending;
    private CancellationToken navigation;

    public bool IsPending => pending is not null && !navigation.IsCancellationRequested;

    public async Task<bool> RequestAsync(Func<Task> render, CancellationToken token = default) {
        if (IsPending || token.IsCancellationRequested) {
            return false;
        }

        var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending = request;
        navigation = token;
        try {
            await render();
            return await request.Task.WaitAsync(token) && !token.IsCancellationRequested;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            // A newer navigation may already own the dialog.
            if (pending == request) {
                pending = null;
                await render();
            }
            return false;
        }
    }

    public void Complete(bool leave) {
        var request = pending;
        pending = null;
        request?.TrySetResult(leave);
    }
}
