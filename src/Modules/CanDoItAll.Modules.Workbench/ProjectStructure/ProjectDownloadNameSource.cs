using CanDoItAll.FileTools.Integration;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

internal sealed class ProjectDownloadNameSource(IDbContextFactory<WorkbenchDbContext> contexts) : IFileToolsDownloadNameSource {
    public FileToolsSemanticScopeKind ScopeKind => FileToolsSemanticScopeKind.Project;

    public async ValueTask<string?> FindAsync(FileToolsSemanticScope scope, Guid storageId, string locator, CancellationToken cancellationToken) {
        if (scope.Kind != ScopeKind || !Guid.TryParseExact(scope.Id.Value, "N", out var projectId) || projectId == Guid.Empty) {
            return null;
        }
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var candidates = await (from node in db.Set<ProjectObjectRecord>()
                                join binding in db.Set<ProjectNodeBindingRecord>() on node.Id equals binding.ProjectObjectId
                                where node.ProjectId == projectId && binding.MediaRelativePath == locator
                                select new { binding.StorageObjectReferenceJson, binding.MediaOriginalFileName })
            .ToListAsync(cancellationToken);
        string? name = null;
        foreach (var candidate in candidates) {
            if (!StorageJson.TryParseReference(candidate.StorageObjectReferenceJson, out var reference) ||
                reference is not { ProviderKind: StorageProviderKind.FileSystem, LocatorKind: StorageLocatorKind.RelativePath } ||
                reference.StorageId != storageId || reference.Locator != locator) {
                continue;
            }
            if (string.IsNullOrWhiteSpace(candidate.MediaOriginalFileName) || name is not null && name != candidate.MediaOriginalFileName) {
                return null;
            }
            name = candidate.MediaOriginalFileName;
        }
        return name;
    }
}
