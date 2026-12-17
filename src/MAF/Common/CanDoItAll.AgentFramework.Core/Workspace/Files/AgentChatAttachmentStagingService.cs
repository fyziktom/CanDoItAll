using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.AgentFramework.Core;

public interface IAgentChatAttachmentStagingService
{
    Task<AgentChatAttachmentStagingResult> StageDocumentAsync(string fileName, long sizeBytes, Stream content, CancellationToken cancellationToken);

    Task<AgentChatAttachmentStagingResult> StageImageAsync(
        string fileName,
        string? contentType,
        long sizeBytes,
        Stream content,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A stored image attachment, returned by <c>POST /api/agents/attachments/images</c>. Attach the image to an agent
/// chat message or execution run by sending <c>relativePath</c>.
/// </summary>
/// <param name="RelativePath">
/// Path of the stored image relative to the managed workspace, with <c>/</c> separators, for example
/// <c>artifacts/chat-attachments/20260919/101500123-3f2504e04f8911d39a0c0305e82c3301-diagram.png</c>. Send it
/// unchanged in <c>attachmentPaths</c> or <c>inputAttachmentPaths</c>; it is not a URL.
/// </param>
/// <param name="ContentType">
/// Image media type derived from the file name extension: <c>image/png</c>, <c>image/jpeg</c>, <c>image/gif</c> or
/// <c>image/webp</c>.
/// </param>
/// <param name="SizeBytes">Number of bytes stored, at most 10485760.</param>
public sealed record AgentChatAttachmentStagingResult(
    string RelativePath,
    string ContentType,
    long SizeBytes);

public sealed class AgentChatAttachmentStagingService(IWorkspacePathResolutionService pathResolutionService)
    : IAgentChatAttachmentStagingService
{
    public const long MaxImageAttachmentBytes =
        AgentRuntimeInputAttachmentPolicy.MaximumImageBytes;

    private static readonly IReadOnlyDictionary<string, string> AllowedImageContentTypesByExtension =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".gif"] = "image/gif",
            [".jpeg"] = "image/jpeg",
            [".jpg"] = "image/jpeg",
            [".png"] = "image/png",
            [".webp"] = "image/webp"
        };

    private const string DocumentDirectory = "chat-attachments/documents";
    internal const string DocumentFolder = $"artifacts/{DocumentDirectory}/";

    public static string? StagedFileName(string? relativePath) {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains('\\') || relativePath.Any(char.IsControl)) {
            return null;
        }
        var parts = relativePath.Split('/');
        if (parts is not (["artifacts", "chat-attachments", _, _] or ["artifacts", "scopes", _, _, "chat-attachments", _, _]) ||
            parts.Any(part => part is "" or "." or "..")) {
            return null;
        }
        var leaf = parts[^1].AsSpan();
        if (parts[^2] != "documents") {
            if (parts[^2].Length != 8 || !parts[^2].All(char.IsAsciiDigit) ||
                leaf.Length < 10 || leaf[9] != '-' || leaf[..9].ContainsAnyExceptInRange('0', '9')) {
                return null;
            }
            leaf = leaf[10..];
        }
        return leaf.Length > 33 && leaf[32] == '-' && Guid.TryParseExact(leaf[..32], "N", out _) &&
            leaf[33..] is not ("." or "..") ? leaf[33..].ToString() : null;
    }

    internal static bool IsStagedDocument(string requestedPath, WorkspaceResolvedPath file, WorkspaceScopeDescriptor scope) {
        if (!file.IsWorkspacePath || !requestedPath.StartsWith(DocumentFolder, StringComparison.Ordinal)) {
            return false;
        }
        var leaf = requestedPath[DocumentFolder.Length..];
        return leaf.Length > 33 && leaf[32] == '-' && Guid.TryParseExact(leaf.AsSpan(0, 32), "N", out _) &&
            leaf.IndexOfAny(['/', '\\']) < 0 && file.RelativePath == scope.CombineArtifactPath(DocumentDirectory, leaf);
    }

    public async Task<AgentChatAttachmentStagingResult> StageDocumentAsync(string fileName, long sizeBytes, Stream content, CancellationToken cancellationToken) {
        if (sizeBytes is <= 0 or > AgentPromptFile.MaximumBytes) {
            throw new InvalidOperationException(AgentPromptFile.Guidance);
        }
        var bytes = new byte[(int)sizeBytes];
        await content.ReadExactlyAsync(bytes, cancellationToken);
        if (await content.ReadAsync(new byte[1], cancellationToken) != 0) {
            throw new InvalidDataException("Attachment length changed during upload.");
        }
        var type = AgentPromptFile.Detect(fileName, bytes) ?? throw new InvalidOperationException(AgentPromptFile.Guidance);
        var safeName = PortablePhysicalFileNamePolicy.Encode(fileName, maximumUtf8Bytes: 120).PhysicalName;
        var extension = Path.GetExtension(fileName);
        var suffix = type == AgentPromptFile.Text && extension.ToLowerInvariant() is not (".md" or ".csv" or ".log" or ".json")
            ? ".txt" : extension;
        if (!safeName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) {
            safeName += suffix;
        }
        var relative = $"{DocumentFolder}{Guid.NewGuid():N}-{safeName}";
        using var source = new MemoryStream(bytes, writable: false);
        return await StoreAsync(relative, safeName, type, sizeBytes, source, cancellationToken);
    }

    public async Task<AgentChatAttachmentStagingResult> StageImageAsync(
        string fileName,
        string? contentType,
        long sizeBytes,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(content);

        if (sizeBytes <= 0)
        {
            throw new InvalidOperationException("Attachment image is empty.");
        }

        if (sizeBytes > MaxImageAttachmentBytes)
        {
            throw new InvalidOperationException(
                $"Attachment image exceeds the {MaxImageAttachmentBytes / 1024 / 1024} MB limit.");
        }

        var safeFileName = NormalizeFileName(fileName);
        var extension = Path.GetExtension(safeFileName);
        if (!AllowedImageContentTypesByExtension.TryGetValue(extension, out var expectedContentType))
        {
            throw new InvalidOperationException("Only PNG, JPEG, GIF, and WebP image attachments are supported.");
        }

        var normalizedContentType = string.IsNullOrWhiteSpace(contentType)
            ? expectedContentType
            : contentType.Trim().ToLowerInvariant();
        if (!string.Equals(normalizedContentType, expectedContentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Attachment content type '{normalizedContentType}' does not match supported image type '{expectedContentType}'.");
        }

        return await StoreAsync(BuildAttachmentRelativePath(safeFileName), safeFileName, expectedContentType, sizeBytes, content, cancellationToken);
    }

    private async Task<AgentChatAttachmentStagingResult> StoreAsync(string relativePath, string safeFileName, string expectedContentType,
        long sizeBytes, Stream content, CancellationToken cancellationToken) {
        var resolved = pathResolutionService.ResolveFilePath(relativePath, allowMissing: true);
        if (!resolved.IsWorkspacePath)
        {
            throw new InvalidOperationException("Attachment upload destination must resolve inside the managed workspace.");
        }

        var directory = Path.GetDirectoryName(resolved.FullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        long copiedBytes;
        try
        {
            await using var output = new FileStream(
                resolved.FullPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                FileOptions.Asynchronous);
            copiedBytes =
                await AgentRuntimeInputAttachmentPolicy.CopyBoundedAsync(
                    content,
                    output,
                    safeFileName,
                    MaxImageAttachmentBytes,
                    cancellationToken);
            await output.FlushAsync(cancellationToken);
        }
        catch
        {
            DeleteFailedStagingFile(resolved.FullPath);
            throw;
        }

        if (copiedBytes != sizeBytes)
        {
            DeleteFailedStagingFile(resolved.FullPath);
            throw new InvalidOperationException(
                $"Attachment image declared {sizeBytes:N0} bytes but supplied {copiedBytes:N0} bytes.");
        }

        return new AgentChatAttachmentStagingResult(
            relativePath,
            expectedContentType,
            copiedBytes);
    }

    private static string BuildAttachmentRelativePath(string fileName)
    {
        var stamp = DateTime.UtcNow;
        return string.Join(
            '/',
            "artifacts",
            "chat-attachments",
            stamp.ToString("yyyyMMdd"),
            $"{stamp:HHmmssfff}-{Guid.NewGuid():N}-{fileName}");
    }

    private static string NormalizeFileName(string fileName)
    {
        string[] segments = fileName.Trim().Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        string name = segments.LastOrDefault() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "image.png";
        }

        var extension = Path.GetExtension(name);
        var baseName = Path.GetFileNameWithoutExtension(name);
        string safeBaseName = PortablePhysicalFileNamePolicy.Encode(
            string.IsNullOrWhiteSpace(baseName) ? "image" : baseName,
            maximumUtf8Bytes: 96).PhysicalName;
        return $"{safeBaseName}{extension.ToLowerInvariant()}";
    }

    private static void DeleteFailedStagingFile(string fullPath)
    {
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
    }
}
