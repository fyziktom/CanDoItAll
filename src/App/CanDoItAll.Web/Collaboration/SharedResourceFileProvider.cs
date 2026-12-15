using System.Globalization;
using CanDoItAll.FileTools.FileBrowser;
using CanDoItAll.Modules.Projects;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedResourceFileProvider(SharedProjectSummary project, SharedProjectPortfolio projects, SharedProjectFileAccess files) : IFileBrowserProvider {
    internal static FileBrowserSession OpenSession(IReadOnlyList<SharedResourceFileProvider> sources) =>
        new(new FileBrowserSourceSet(Guid.NewGuid().ToString("N"), sources),
            options: new(pageSize: SharedAttachmentPage.Size, retentionMode: FileBrowserStateRetentionMode.Disabled));

    public FileBrowserSourceDescriptor Descriptor { get; } = new(new(project.Id.ToString("D")), project.Name,
        supportedSearchScopes: [FileBrowserSearchScope.Progressive]);
    internal Guid ProjectId => project.Id;
    internal Guid LifetimeId => project.LifetimeId;
    private FileBrowserItem Root => new(new(Descriptor.Id, "root", project.LifetimeId.ToString("D")), null, project.Name,
        FileBrowserItemKind.Container, FileBrowserItemCategory.Folder, childState: FileBrowserChildState.Unknown,
        capabilities: FileBrowserItemCapabilities.Select | FileBrowserItemCapabilities.Navigate);

    public async ValueTask<FileBrowserItem> GetRootAsync(FileBrowserMetadataRequest metadata, CancellationToken cancellationToken = default) {
        var current = await projects.RequireProjectAsync(project.Id, cancellationToken);
        return current.LifetimeId == project.LifetimeId && current.EffectiveFeatures.HasFlag(ProjectWorkspaceFeatures.Files) ? Root : throw Unavailable();
    }

    public async ValueTask<IReadOnlyList<FileBrowserItem>> GetPathAsync(FileBrowserItemKey itemKey,
        FileBrowserMetadataRequest metadata, CancellationToken cancellationToken = default) {
        var root = await GetRootAsync(metadata, cancellationToken);
        if (itemKey == root.Key) {
            return [root];
        }
        if (itemKey.SourceId != Descriptor.Id || !Guid.TryParseExact(itemKey.Value, "D", out var id) ||
                await files.FindAsync(project.Id, project.LifetimeId, id, cancellationToken) is not { } file || file.BindingHash != itemKey.Revision) {
            throw Unavailable();
        }
        return [root, Item(file)];
    }

    public async ValueTask<FileBrowserPage> BrowseAsync(FileBrowserBrowseRequest request, CancellationToken cancellationToken = default) {
        var offset = 0;
        if (request.ParentKey != Root.Key || request.ContinuationToken is { } cursor &&
                (!int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out offset) || offset < 0)) {
            throw Unavailable();
        }
        var result = await files.ListAsync(project.Id, project.LifetimeId, offset, cancellationToken, Math.Min(request.PageSize, SharedAttachmentPage.Size));
        return new(result.Items.Select(Item), result.NextOffset?.ToString(CultureInfo.InvariantCulture));
    }

    private FileBrowserItem Item(SharedAttachment file) => new(new(Descriptor.Id, file.NodeId.ToString("D"), file.BindingHash), Root.Key,
        file.Name, FileBrowserItemKind.File, FileBrowserItemCategory.Document, childState: FileBrowserChildState.Empty,
        capabilities: FileBrowserItemCapabilities.Select | FileBrowserItemCapabilities.Preview);

    private static FileBrowserProviderException Unavailable() => new(new(FileBrowserErrorCode.NotFound, "The selected project file is unavailable."));
}
