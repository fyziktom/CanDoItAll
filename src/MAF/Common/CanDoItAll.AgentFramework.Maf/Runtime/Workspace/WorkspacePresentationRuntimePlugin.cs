using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Tools.Documents;

namespace CanDoItAll.AgentFramework.Maf;

internal sealed class WorkspacePresentationRuntimePlugin(
    string workspaceRoot,
    IPhysicalFileSystemPathPolicyFactory physicalPathPolicyFactory,
    WorkspaceScopeDescriptor workspaceScope,
    AgentWorkspaceToolAccessSettings accessSettings,
    IExternalTargetPathRegistry externalTargetPathRegistry) {
    private const string PresentationType = "application/vnd.openxmlformats-officedocument.presentationml.presentation";
    private readonly WorkspacePathResolutionService paths = new(workspaceRoot, physicalPathPolicyFactory, workspaceScope, externalTargetPathRegistry);
    private readonly WorkspaceRuntimeFileAccessGuard access = new(workspaceRoot, physicalPathPolicyFactory, workspaceScope, accessSettings);
    private readonly WorkspaceDocumentReceiptWriter receipts = new(workspaceRoot, workspaceScope);

    public WorkspacePresentationInspection Inspect(string presentationPath) {
        var started = DateTimeOffset.UtcNow;
        var path = ResolvePresentation(presentationPath, write: false);
        var bytes = Read(path, PresentationDocumentService.MaxFileBytes);
        IReadOnlyList<PresentationSlideSummary> slides;
        try {
            slides = PresentationDocumentService.Inspect(bytes);
        } catch (InvalidDataException) {
            throw AgentToolInputValidationException.Create("Choose a valid, unencrypted PPTX of at most 100 slides and 120000 text characters.");
        }

        var receipt = receipts.Persist(ToolContractCatalog.WorkspaceInspectPresentation, false,
            $"Inspected {slides.Count} slides.", path.RelativePath, [path.RelativePath], [], started);
        return new(path.RelativePath, slides, receipt);
    }

    public WorkspacePresentationWriteResult Write(string presentationPath, PresentationSlide[] slides, bool overwrite = false) {
        var started = DateTimeOffset.UtcNow;
        var path = ResolvePresentation(presentationPath, write: true);
        if (slides is not { Length: > 0 and <= PresentationDocumentService.MaxSlides }) {
            throw AgentToolInputValidationException.Create($"Supply 1 to {PresentationDocumentService.MaxSlides} slides.");
        }

        if (!overwrite && File.Exists(path.FullPath)) {
            throw OutputAlreadyExists();
        }

        var images = ReadImages(slides);
        byte[] bytes;
        try {
            bytes = PresentationDocumentService.Create(slides, images);
        } catch (ArgumentException) {
            throw AgentToolInputValidationException.Create("Use a title (max 120 characters), body (max 2000), optional notes (max 2000) and at most 120000 characters total. Tables need a header and 1-5 rows of 2-4 cells (max 40 characters each). Charts require 2-5 lines with short labels, a pipe and a plain decimal. Keep images separate from charts and tables.");
        } catch (InvalidDataException) {
            throw AgentToolInputValidationException.Create("Choose valid PNG or simple static SVG images with numeric dimensions and no external links. Keep the entire deck within 32 MiB.");
        }

        WriteAtomically(path.FullPath, bytes, overwrite);
        var message = $"Wrote {slides.Length} slides to '{path.RelativePath}'.";
        var artifact = new WorkspaceArtifactReference("workspace-file", path.RelativePath, Path.GetFileName(path.RelativePath), PresentationType, message);
        var receipt = receipts.Persist(ToolContractCatalog.WorkspaceWritePresentation, true, message,
            $"{path.RelativePath}, slides={slides.Length}, images={images.Count}", [path.RelativePath], [artifact], started);
        return new(true, path.RelativePath, slides.Length, receipt);
    }

    private Dictionary<string, byte[]> ReadImages(PresentationSlide[] slides) {
        var images = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var remaining = PresentationDocumentService.MaxFileBytes;
        foreach (var slide in slides) {
            if (slide?.ImagePath is not { } path) {
                continue;
            }

            if (Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".svg")) {
                throw AgentToolInputValidationException.Create("Use a .png or .svg workspace file for imagePath, or omit the imagePath.");
            }

            if (!images.TryGetValue(path, out var bytes)) {
                var resolved = Resolve(path, write: false);
                bytes = Read(resolved, Math.Min(remaining, PresentationDocumentService.MaxImageBytes));
                images.Add(path, bytes);
            }

            remaining -= bytes.Length;
            if (remaining < 0) {
                throw AgentToolInputValidationException.Create("Limit the combined images to 32 MiB.");
            }
        }

        return images;
    }

    private WorkspaceResolvedPath ResolvePresentation(string path, bool write) {
        if (string.IsNullOrWhiteSpace(path) || !path.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase)) {
            throw AgentToolInputValidationException.Create("Supply a workspace .pptx file for presentationPath.");
        }

        return Resolve(path, write);
    }

    private WorkspaceResolvedPath Resolve(string path, bool write) {
        try {
            var prepared = write ? access.PrepareFileWritePath(path) : access.PrepareFileReadPath(path);
            return paths.ResolveFilePath(prepared ?? path, allowMissing: write);
        } catch (WorkspacePathResolutionException) {
            throw AgentToolInputValidationException.Create(write
                ? "Choose a valid output file in an allowed workspace."
                : "Choose an existing file in an allowed workspace.");
        }
    }

    private static byte[] Read(WorkspaceResolvedPath path, int maxBytes) {
        using var input = File.OpenRead(path.FullPath);
        if (input.Length == 0 || input.Length > maxBytes) {
            throw AgentToolInputValidationException.Create($"Use a nonempty file no larger than {maxBytes} bytes.");
        }

        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    private static void WriteAtomically(string path, byte[] bytes, bool overwrite) {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Path.GetRandomFileName());
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try {
            using (output) {
                output.Write(bytes);
            }
            File.Move(temp, path, overwrite);
        } catch (IOException) when (!overwrite && File.Exists(path)) {
            throw OutputAlreadyExists();
        } finally {
            File.Delete(temp);
        }
    }

    private static AgentToolConflictException OutputAlreadyExists()
        => AgentToolConflictException.Create("The presentation already exists. Choose another presentationPath or set overwrite=true to replace the entire deck.");
}

internal sealed record WorkspacePresentationInspection(string PresentationPath, IReadOnlyList<PresentationSlideSummary> Slides, WorkspaceToolReceipt Receipt);

internal sealed record WorkspacePresentationWriteResult(bool Succeeded, string PresentationPath, int SlideCount, WorkspaceToolReceipt Receipt);
