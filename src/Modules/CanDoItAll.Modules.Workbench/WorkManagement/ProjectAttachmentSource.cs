using CanDoItAll.FileTools.FileInteraction;
using CanDoItAll.Modules.Projects;

namespace CanDoItAll.Modules.Workbench;

public sealed class ProjectAttachmentSource : IFileContentSource {
    private readonly SharedProjectFileAccess files;
    private readonly Guid project;
    private readonly Guid lifetime;

    public FileInteractionRequest Request { get; }
    public SharedAttachment Attachment { get; }

    private ProjectAttachmentSource(SharedProjectFileAccess files, Guid project, Guid lifetime, SharedAttachmentContent content) {
        this.files = files;
        this.project = project;
        this.lifetime = lifetime;
        Attachment = content.File;
        var media = ProjectStructureFileInteractionPolicy.NormalizeMediaType(Attachment.Name, null);
        var revision = content.ContentHash;
        var reference = new FileReference(project.ToString("D"), Attachment.NodeId.ToString("D"), revision);
        Request = new(reference, Attachment.Name, FileInteractionMode.View, media, content.Content.Length, new(revision));
    }

    public static async Task<ProjectAttachmentSource> OpenAsync(SharedProjectFileAccess files, Guid project, Guid lifetime,
        Guid node, string? expectedBinding, CancellationToken token) {
        var content = await files.DownloadAsync(project, lifetime, node, token);
        if (expectedBinding is not null && content.File.BindingHash != expectedBinding) {
            throw new UnauthorizedAccessException();
        }
        return new(files, project, lifetime, content);
    }

    public async ValueTask<FileContentLease> OpenReadAsync(FileContentReadRequest request, CancellationToken cancellationToken = default) {
        if (request.File != Request.File) {
            throw new UnauthorizedAccessException();
        }
        var content = await files.DownloadAsync(project, lifetime, Attachment.NodeId, cancellationToken);
        if (content.File != Attachment || content.ContentHash != Request.File.Revision) {
            throw new UnauthorizedAccessException();
        }
        var start = checked((int)Math.Min(content.Content.Length, request.Offset));
        var count = checked((int)Math.Min(content.Content.Length - start, request.Length ?? content.Content.Length));
        return new(new MemoryStream(content.Content, start, count, writable: false), Request.MediaType, count, Request.ContentRevision);
    }
}
