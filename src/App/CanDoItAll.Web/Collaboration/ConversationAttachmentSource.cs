using CanDoItAll.FileTools.FileInteraction;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workbench;
using SkiaSharp;

namespace CanDoItAll.Web.Collaboration;

internal static class ConversationFileServices {
    public static void AddConversationFileInspection(this IServiceCollection services) {
        services.AddSingleton<ISharedTransferScanner, SharedTransferScanner>();
        services.AddScoped<InspectConversationFile>(scope => {
            var scanner = scope.GetRequiredService<ISharedTransferScanner>();
            return (file, token) => ConversationAttachmentSource.InspectAsync(scanner, file, token);
        });
    }
}

internal sealed class ConversationAttachmentSource : IFileContentSource {
    private readonly ConversationMembershipKey membership;
    private readonly PrivateConversationService owner;
    private readonly Guid message;
    private readonly FileContentRevision revision;

    public FileInteractionRequest Request { get; }

    public ConversationAttachmentSource(PrivateConversationService owner, ConversationMembershipKey membership,
        Guid message, ConversationFile file) {
        this.owner = owner;
        this.membership = membership;
        this.message = message;
        revision = new(StorageContentRevision.ForContent(file.Content).Value);
        var handle = new FileReference(membership.ConversationId.ToString("D"), message.ToString("D"), revision.Value);
        Request = new(handle, file.Name, FileInteractionMode.View, SharedProjectUploads.ContentType(file.Name), file.Content.Length, revision);
    }

    public async ValueTask<FileContentLease> OpenReadAsync(FileContentReadRequest request, CancellationToken cancellationToken = default) {
        if (request.File != Request.File) {
            throw new UnauthorizedAccessException();
        }
        var file = await owner.ReadFileAsync(membership, message, cancellationToken);
        if (file is null || file.Name != Request.FileName || StorageContentRevision.ForContent(file.Content).Value != revision.Value) {
            throw new UnauthorizedAccessException();
        }
        var start = checked((int)Math.Min(file.Content.Length, request.Offset));
        var count = checked((int)Math.Min(file.Content.Length - start, request.Length ?? file.Content.Length));
        return new(new MemoryStream(file.Content, start, count, writable: false), Request.MediaType, count, revision);
    }

    public static async Task<byte[]?> InspectAsync(ISharedTransferScanner scanner, ConversationFile file, CancellationToken token) {
        var type = SharedProjectUploads.ContentType(file.Name);
        await SharedProjectUploads.ScanAsync(scanner, file.Content, token);
        if (!type.StartsWith("image/", StringComparison.Ordinal)) {
            return null;
        }
        using var data = SKData.CreateCopy(file.Content);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 ||
            (long)codec.Info.Width * codec.Info.Height > 24_000_000 ||
            (codec.EncodedFormat, type) is not ((SKEncodedImageFormat.Png, "image/png") or
                (SKEncodedImageFormat.Jpeg, "image/jpeg") or (SKEncodedImageFormat.Webp, "image/webp"))) {
            throw new ConversationRejectedException("Choose a valid PNG, JPEG or WebP image up to 24 megapixels.");
        }
        var scale = Math.Min(1d, Math.Min(216d / codec.Info.Width, 144d / codec.Info.Height));
        using var bitmap = SKBitmap.Decode(codec) ?? throw new ConversationRejectedException("This image could not be read.");
        using var preview = bitmap.Resize(new SKImageInfo(Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale))),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var encoded = preview?.Encode(SKEncodedImageFormat.Jpeg, 78);
        return encoded?.ToArray() ?? throw new ConversationRejectedException("This image could not be previewed.");
    }
}
