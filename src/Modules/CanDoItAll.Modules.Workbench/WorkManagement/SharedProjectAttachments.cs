using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.Modules.Projects;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed class SharedProjectAttachments(IDbContextFactory<WorkbenchDbContext> contexts, IStorageCatalogService catalog,
    IStorageDriverRegistry drivers, ProjectManagedStoragePhysicalIdentityPolicy physicalIdentity) : ISharedProjectAttachments {
    public const int MaximumContentBytes = 8 * 1024 * 1024;

    public async Task<SharedAttachmentPage> ListAsync(Guid projectId, IReadOnlyList<Guid>? visible, int offset, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var rows = Files(db, projectId);
        if (visible is not null) {
            rows = rows.Where(row => visible.Contains(row.NodeId));
        }
        var candidates = await rows.OrderBy(row => row.NodeId).Skip(offset).Take(SharedAttachmentPage.Size + 1).ToListAsync(token);
        return new(candidates.Take(SharedAttachmentPage.Size).Select(row => row.Describe(projectId)).OfType<SharedAttachment>().ToArray(),
            candidates.Count > SharedAttachmentPage.Size ? checked(offset + SharedAttachmentPage.Size) : null);
    }

    public async Task<SharedAttachmentPage> ListForMemberAsync(Guid projectId, IReadOnlyDictionary<Guid, ProjectMemberFileGrant> decisions,
        int offset, int size, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var approved = decisions.Values.Where(row => row.Decision == ProjectFileDecision.PinnedContent).Select(row => row.NodeId).ToArray();
        var folder = "/" + projectId.ToString("N") + "/";
        var rows = from row in Files(db, projectId)
                   let canonicalPath = row.RelativePath.Replace("\\", "/")
                   where approved.Contains(row.NodeId) || canonicalPath.StartsWith("managed-files/project-media/") && canonicalPath.Contains(folder)
                   orderby row.NodeId
                   select row;
        var items = new List<SharedAttachment>(size);
        while (true) {
            var candidates = await rows.Skip(offset).Take(SharedAttachmentPage.Size).ToArrayAsync(token);
            foreach (var candidate in candidates) {
                var file = candidate.Describe(projectId);
                if (file is not null && SharedFileDecision.CanList(file, decisions.GetValueOrDefault(file.NodeId))) {
                    if (items.Count == size) { return new(items, offset); }
                    items.Add(file);
                }
                offset++;
            }
            if (candidates.Length < SharedAttachmentPage.Size) { return new(items, null); }
        }
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ReadNodeNamesAsync(Guid projectId, IReadOnlyList<Guid> nodeIds,
        IReadOnlyDictionary<Guid, ProjectMemberFileGrant>? decisions, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var result = new Dictionary<Guid, string>();
        var rows = Files(db, projectId).Where(row => nodeIds.Contains(row.NodeId));
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(token)) {
            if (row.Describe(projectId) is { } file && (decisions is null || SharedFileDecision.CanList(file, decisions.GetValueOrDefault(row.NodeId)))) {
                result.Add(row.NodeId, file.Name);
            }
        }
        return result;
    }

    private async Task<(SharedAttachment File, StorageDriverInput Storage, StorageObjectReference Reference)> ResolveAsync(
        Guid projectId, Guid nodeId, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await Files(db, projectId).SingleOrDefaultAsync(row => row.NodeId == nodeId, token);
        if (row?.Describe(projectId, out var reference) is not { StorageId: { } storageId } file || reference is null) {
            throw new UnauthorizedAccessException();
        }
        var storage = await catalog.GetDriverAsync(storageId, token);
        if (storage is not { IsEnabled: true, IsSystemDefault: true, ProviderKind: StorageProviderKind.FileSystem } ||
                !storage.CapabilityMask.HasFlag(StorageCapability.Read | StorageCapability.Download) ||
                ProjectManagedStorageProvenancePolicy.HasManagedMarker(reference) && (!ProjectManagedStorageProvenancePolicy.TryValidate(
                    reference, row.RelativePath, out _) || !ProjectManagedStorageProvenancePolicy.TryValidateCurrentStorage(reference, storage, physicalIdentity, out _))) {
            throw new UnauthorizedAccessException();
        }
        return (file, storage, reference);
    }

    private static bool SupportsTextChange(SharedAttachment file, StorageDriverInput storage, IStorageDriver driver) =>
        file.ProjectOwned && SharedAttachmentContent.IsText(file.Name) &&
        ProjectStructureFileInteractionPolicy.ResolveIntent(file.Name, null, storage, driver) == FileToolsKnownFileIntent.Edit;

    public async Task<SharedAttachmentContent> ReadAsync(Guid projectId, Guid nodeId, CancellationToken token) {
        var (file, storage, reference) = await ResolveAsync(projectId, nodeId, token);
        var driver = drivers.Resolve(storage.ProviderKind);
        await using var stream = await driver.OpenReadAsync(storage, reference, token);
        if (!stream.CanSeek || stream.Length > MaximumContentBytes) {
            throw new InvalidOperationException("The content exceeds the shared attachment limit.");
        }
        var content = new byte[checked((int)stream.Length)];
        await stream.ReadExactlyAsync(content, token);
        if (stream.Length != content.Length) {
            throw new IOException("The attachment changed during the read.");
        }
        return new(file, content) { StorageId = storage.Id, SupportsTextChange = SupportsTextChange(file, storage, driver) };
    }

    public async Task ReplaceTextAsync(Guid project, SharedAttachment expected, string expectedHash, byte[] bytes,
        Func<CancellationToken, ValueTask> authorizeCommit, CancellationToken token) {
        var (file, storage, reference) = await ResolveAsync(project, expected.NodeId, token);
        var driver = drivers.Resolve(storage.ProviderKind);
        var revision = new StorageContentRevision(expectedHash);
        if (file != expected || !revision.IsContentHash || !SupportsTextChange(file, storage, driver) ||
            driver is not IStorageRevisionedContentDriver writer) {
            throw new UnauthorizedAccessException();
        }
        async ValueTask VerifyAsync(CancellationToken ct) {
            await authorizeCommit(ct);
            var current = await ResolveAsync(project, file.NodeId, ct);
            if (current.File != file || !SupportsTextChange(current.File, current.Storage, driver)) {
                throw new UnauthorizedAccessException();
            }
        }
        await writer.ReplaceAsync(storage, new(reference, bytes, revision, allowOverwrite: false, authorizeCommit: VerifyAsync), token);
    }

    private static IQueryable<BoundFile> Files(WorkbenchDbContext db, Guid projectId) =>
        from node in db.Set<ProjectObjectRecord>().AsNoTracking()
        join binding in db.Set<ProjectNodeBindingRecord>().AsNoTracking() on node.Id equals binding.ProjectObjectId
        where node.ProjectId == projectId && binding.StorageObjectReferenceJson != ""
        select new BoundFile { NodeId = node.Id, BindingId = binding.Id, Name = binding.MediaOriginalFileName,
            Title = node.Title, RelativePath = binding.MediaRelativePath, ReferenceJson = binding.StorageObjectReferenceJson };

    private sealed record BoundFile {
        public Guid NodeId { get; init; }
        public Guid BindingId { get; init; }
        public required string Name { get; init; }
        public required string Title { get; init; }
        public required string RelativePath { get; init; }
        public required string ReferenceJson { get; init; }
        public SharedAttachment? Describe(Guid projectId) => Describe(projectId, out _);

        public SharedAttachment? Describe(Guid projectId, out StorageObjectReference? reference) {
            if (!StorageJson.TryParseReference(ReferenceJson, out reference) ||
                    reference is not { ProviderKind: StorageProviderKind.FileSystem, LocatorKind: StorageLocatorKind.RelativePath, StorageId: { } id } ||
                    id == Guid.Empty) {
                return null;
            }
            var name = string.IsNullOrWhiteSpace(Name) ? reference.DisplayName : Name;
            name = string.IsNullOrWhiteSpace(name) ? Title : name;
            if (name.Length is 0 or > 255 || name.Any(character => char.IsControl(character) || character is '/' or '\\')) {
                return null;
            }
            var owned = RelativePath.Replace('\\', '/').Split('/') switch {
                ["managed-files", "project-media", _, var owner, _] => owner == projectId.ToString("N"),
                ["managed-files", "project-media", "imports", var package, var owner, _] => Guid.TryParseExact(package, "N", out _) && owner == projectId.ToString("N"),
                _ => false
            };
            return new(NodeId, name, Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)))) {
                StorageId = reference.StorageId,
                ProjectOwned = owned && ProjectManagedStorageProvenancePolicy.TryValidate(reference, RelativePath, out _)
            };
        }
    }
}
