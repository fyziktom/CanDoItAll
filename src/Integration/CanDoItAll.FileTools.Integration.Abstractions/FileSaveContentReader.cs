using System.Buffers;
using CanDoItAll.FileTools.FileInteraction;

namespace CanDoItAll.FileTools.Integration;

public static class FileSaveContentReader {
    public static async Task<byte[]> ReadAllBoundedAsync(IFileSaveContent content, long maximumBytes, CancellationToken cancellationToken) {
        if (content.Length > maximumBytes) {
            throw TooLarge();
        }
        await using var source = await content.OpenReadAsync(cancellationToken);
        using var destination = content.Length is > 0 and <= int.MaxValue ? new MemoryStream((int)content.Length.Value) : new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(80 * 1024);
        try {
            while (true) {
                var read = await source.ReadAsync(buffer, cancellationToken);
                if (read == 0) {
                    return destination.ToArray();
                }
                if (destination.Length + read > maximumBytes) {
                    throw TooLarge();
                }
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        } finally {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private static FileAccessDeniedException TooLarge() =>
        new(FileAccessFailureCode.ContentTooLarge, "The file exceeds the configured interaction content limit.");
}
