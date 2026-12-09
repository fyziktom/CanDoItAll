namespace CanDoItAll.Modules.Projects;

public sealed record SharedProjectTaskAssignment(string Task, string? Assignee, bool Assigned);
public sealed record SharedProjectTaskPage(IReadOnlyList<SharedProjectTaskAssignment> Assignments, int? NextOffset);
public enum ProjectAutomationKind { Workflow, Process }
public sealed record ProjectAutomationReference(ProjectAutomationKind Kind, string ProjectLabel);
public sealed record ProjectAutomationPage(IReadOnlyList<ProjectAutomationReference> Items, int? NextOffset);

public interface ISharedProjectContextReader {
    Task<SharedProjectTaskPage> ReadAsync(ProjectWriteAdmission project, SharedProjectActor audience, int offset, CancellationToken cancellationToken);
    Task<ProjectAutomationPage> ReadAutomationsAsync(ProjectWriteAdmission project, int offset, CancellationToken cancellationToken);
    Task<bool> HasAssignmentAsync(ProjectWriteAdmission project, Guid partyId, CancellationToken token);
}

public interface IProjectAssigneeDisclosure {
    Task<IReadOnlyDictionary<Guid, string>> ReadNamesAsync(ProjectWriteAdmission project, SharedProjectActor audience,
        IReadOnlyCollection<Guid> partyIds, CancellationToken token);
    Task SetAsync(ProjectWriteAdmission project, Guid accountId, Guid partyId, bool allowed, CancellationToken token);
    Task RemoveMemberAsync(ProjectWriteAdmission project, Guid accountId, CancellationToken token);
}
