namespace CanDoItAll.Modules.Projects;

public sealed record ProjectDeletionFileImpact(int AssetNodes, int FileBindings);

public interface IProjectDeletionFileImpactQuery {
    Task<ProjectDeletionFileImpact> ReadAsync(ProjectWriteAdmission project, CancellationToken cancellationToken);
}
