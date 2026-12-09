namespace CanDoItAll.Modules.Projects;

public sealed record ProjectTransferPerson(Guid Id, string Name, string? PublicEmail, string? PrimaryOrganization);

public interface IProjectTransferPeople {
    Task<IReadOnlyList<ProjectTransferPerson>> DescribeAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    Task<IReadOnlyList<ProjectTransferPerson>> FindCandidatesAsync(ProjectTransferPerson person, CancellationToken token);
}
