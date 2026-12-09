using CanDoItAll.Modules.Workbench;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedTransferUploadCapacity : IDisposable {
    private readonly SemaphoreSlim slots = new(2);

    internal async Task SubmitAsync(Guid ticketId, long length, Func<Stream> openStream, SharedTransferTickets tickets, CancellationToken token) {
        if (!await slots.WaitAsync(0, token)) {
            throw new InvalidOperationException("Upload slots are busy. Try again shortly.");
        }
        try {
            await tickets.UploadAsync(ticketId, length, openStream, token);
        } finally {
            slots.Release();
        }
    }

    public void Dispose() => slots.Dispose();
}
