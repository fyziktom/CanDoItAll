using CanDoItAll.Modules.Workbench;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedTransferUploadCapacity : IDisposable {
    private readonly SemaphoreSlim slots = new(2);

    internal async Task<SharedTransferSummary> SubmitAsync(Stream stream, int length, ISharedTransferSession session, SharedTransferInbox inbox,
        CancellationToken token) {
        var actor = await session.CurrentAsync(token);
        if (!actor.MaySubmit || actor.AccountId is null || actor.Administrator) {
            throw new UnauthorizedAccessException();
        }
        if (length is <= 0 or > SharedSubmissionArchive.MaximumBytes || !await slots.WaitAsync(0, token)) {
            throw new InvalidOperationException("The archive exceeds the intake limit or the upload slots are busy.");
        }
        try {
            var bytes = new byte[length];
            await stream.ReadExactlyAsync(bytes, token);
            if (await stream.ReadAsync(new byte[1], token) != 0) {
                throw new InvalidDataException("The declared archive length does not match the upload.");
            }
            return await inbox.SubmitAsync(bytes, token);
        } finally {
            slots.Release();
        }
    }

    public void Dispose() => slots.Dispose();
}
