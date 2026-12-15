using CanDoItAll.FileTools.FileInteraction;
using CanDoItAll.FileTools.FileInteraction.Components;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Projects;

namespace CanDoItAll.Modules.Workbench;

public sealed class ProjectAttachmentSource : IFileContentSource {
    private readonly SharedProjectFileAccess files;
    private readonly Guid project;
    private readonly Guid lifetime;

    private readonly Func<string, byte[], CancellationToken, Task>? save;
    private readonly CancellationToken lifetimeToken;
    private FileContentRevision revision;
    private long size;

    public bool CanEdit => save is not null;
    public FileInteractionRequest Request { get; private set; }
    public SharedAttachment Attachment { get; }

    private ProjectAttachmentSource(SharedProjectFileAccess files, Guid project, Guid lifetime, SharedAttachmentContent content, CancellationToken token) {
        this.files = files;
        this.project = project;
        this.lifetime = lifetime;
        Attachment = content.File;
        var media = ProjectStructureFileInteractionPolicy.NormalizeMediaType(Attachment.Name, null);
        lifetimeToken = token;
        save = content.SaveText;
        revision = new(StorageContentRevision.ForContent(content.Content).Value);
        size = content.Content.Length;
        var reference = new FileReference(project.ToString("D"), Attachment.NodeId.ToString("D"), revision.Value);
        Request = new(reference, Attachment.Name, FileInteractionMode.View, media, size, revision);
    }

    public static async Task<ProjectAttachmentSource> OpenAsync(SharedProjectFileAccess files, Guid project, Guid lifetime,
        Guid node, string? expectedBinding, CancellationToken token) {
        var content = await files.DownloadAsync(project, lifetime, node, token);
        if (expectedBinding is not null && content.File.BindingHash != expectedBinding) {
            throw new UnauthorizedAccessException();
        }
        return new(files, project, lifetime, content, token);
    }

    public FileInteractionRequest ChangeMode(FileInteractionMode mode) {
        if (mode != FileInteractionMode.View && !(mode == FileInteractionMode.Edit && CanEdit)) {
            throw new UnauthorizedAccessException();
        }
        return Request = new(Request.File, Request.FileName, mode, Request.MediaType, size, revision);
    }

    public async Task SaveAsync(FileInteractionSaveRequestedEventArgs args) {
        var request = args.Request;
        if (save is null || request.File != Request.File || request.ExpectedRevision is not { } expected || expected != revision) {
            throw new FileAccessDeniedException(FileAccessFailureCode.InvalidHandle, "Reopen the project file before editing.");
        }
        var bytes = await FileSaveContentReader.ReadAllBoundedAsync(request.Content, SharedProjectAttachments.MaximumContentBytes, lifetimeToken);
        try {
            await save(expected.Value, bytes, lifetimeToken);
        } catch (StorageContentConflictException conflict) {
            throw new FileSaveConflictException(request.File, request.ExpectedRevision,
                conflict.ActualRevision is { } current ? new FileContentRevision(current.Value) : null);
        } catch (UnauthorizedAccessException) {
            throw new FileAccessDeniedException(FileAccessFailureCode.InvalidHandle, "Project file access changed. Reopen the file.");
        }
        size = bytes.Length;
        revision = new(StorageContentRevision.ForContent(bytes).Value);
        args.SetPersistedRevision(revision);
    }

    public async ValueTask<FileContentLease> OpenReadAsync(FileContentReadRequest request, CancellationToken cancellationToken = default) {
        if (request.File != Request.File) {
            throw new UnauthorizedAccessException();
        }
        var content = await files.DownloadAsync(project, lifetime, Attachment.NodeId, cancellationToken);
        if (content.File != Attachment || StorageContentRevision.ForContent(content.Content).Value != revision.Value) {
            throw new UnauthorizedAccessException();
        }
        var start = checked((int)Math.Min(content.Content.Length, request.Offset));
        var count = checked((int)Math.Min(content.Content.Length - start, request.Length ?? content.Content.Length));
        return new(new MemoryStream(content.Content, start, count, writable: false), Request.MediaType, count, revision);
    }
}
