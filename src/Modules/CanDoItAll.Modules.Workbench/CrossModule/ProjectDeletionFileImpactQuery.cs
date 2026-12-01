using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

internal sealed class ProjectDeletionFileImpactQuery(IDbContextFactory<WorkbenchDbContext> contexts,
    ProjectWriteAdmissionService admissions) : IProjectDeletionFileImpactQuery {
    public async Task<ProjectDeletionFileImpact> ReadAsync(ProjectWriteAdmission project, CancellationToken cancellationToken) {
        await admissions.RequireCurrentAsync(project, cancellationToken);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var nodes = db.Set<ProjectObjectRecord>().Where(node => node.ProjectId == project.ProjectId);
        var assets = await nodes.CountAsync(node => node.ObjectType == ProjectObjectType.File ||
            node.ObjectType == ProjectObjectType.ImageAsset || node.ObjectType == ProjectObjectType.VideoAsset, cancellationToken);
        var bindings = await db.Set<ProjectNodeBindingRecord>().CountAsync(binding =>
            nodes.Any(node => node.Id == binding.ProjectObjectId) && (binding.MediaRelativePath != string.Empty ||
                binding.MediaOriginalFileName != string.Empty || binding.StorageObjectReferenceJson != string.Empty), cancellationToken);
        await admissions.RequireCurrentAsync(project, cancellationToken);
        return new(assets, bindings);
    }
}
