using CanDoItAll.Modules.Projects;
using CanDoItAll.Processes.Runtime;

namespace CanDoItAll.Modules.Processes;

public sealed class ProjectProcessAdmissionPolicy(ProjectWriteAdmissionService admissions) : IProcessProjectAdmissionPolicy {
    public Task RequireCurrentAsync(ProcessProjectAdmission admission, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(admission);
        return admissions.RequireCurrentAsync(new(admission.DatabaseProfileId, admission.ProjectId, admission.LifetimeId), cancellationToken);
    }

    public Task AcquireMutationGatesAsync(IReadOnlyCollection<ProcessProjectAdmission> projects, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(projects);
        return admissions.AcquireMutationGatesAsync(projects.Select(project =>
            new ProjectWriteAdmission(project.DatabaseProfileId, project.ProjectId, project.LifetimeId)).ToArray(), cancellationToken);
    }

    public Task RequireForMutationAsync(ProcessProjectAdmission admission, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(admission);
        return admissions.RequireUnderMutationGateAsync(
            new(admission.DatabaseProfileId, admission.ProjectId, admission.LifetimeId), cancellationToken);
    }
}
