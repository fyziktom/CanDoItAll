using System.Data;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed class SharedProjectContextReader(IDbContextFactory<WorkbenchDbContext> contexts, CoordinatedDatabaseTransaction transactions,
    ProjectWriteAdmissionService admissions, IProjectAssigneeDisclosure disclosure) : ISharedProjectContextReader {
    private const int PageSize = 50;

    public async Task<ProjectAutomationPage> ReadAutomationsAsync(ProjectWriteAdmission project, int offset, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        using var participation = transactions.Enter(db);
        await admissions.RequireManyForMutationAsync([project], token);
        var rows = await db.Set<ProjectObjectRecord>().AsNoTracking().Where(node => node.ProjectId == project.ProjectId &&
                (node.ObjectType == ProjectObjectType.WorkflowDefinition || node.ObjectType == ProjectObjectType.ProcessDefinition))
            .OrderBy(node => node.NodeKey).Skip(offset).Take(PageSize + 1)
            .Select(node => new ProjectAutomationReference(node.ObjectType == ProjectObjectType.WorkflowDefinition
                ? ProjectAutomationKind.Workflow : ProjectAutomationKind.Process, node.Title)).ToArrayAsync(token);
        return new(rows.Take(PageSize).ToArray(), rows.Length > PageSize ? checked(offset + PageSize) : null);
    }

    public async Task<bool> HasAssignmentAsync(ProjectWriteAdmission project, Guid partyId, CancellationToken token) {
        await using var context = await contexts.CreateDbContextAsync(token);
        return await context.Set<ProjectWorkAssignmentRecord>().AnyAsync(assignment => assignment.ProjectId == project.ProjectId &&
            assignment.ProjectLifetimeId == project.LifetimeId && assignment.PartyId == partyId && context.Set<ProjectObjectRecord>().Any(node =>
                node.ProjectId == assignment.ProjectId && node.NodeKey == assignment.NodeKey && node.ObjectType == ProjectObjectType.WorkItem &&
                node.ObjectSubtype == ProjectObjectSubtypePolicy.Task), token);
    }

    public async Task<SharedProjectTaskPage> ReadAsync(ProjectWriteAdmission project, SharedProjectActor audience, int offset, CancellationToken cancellationToken) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        using var participation = transactions.Enter(database);
        await admissions.RequireManyForMutationAsync([project], cancellationToken);
        var assignments = database.Set<ProjectWorkAssignmentRecord>().AsNoTracking()
            .Where(row => row.ProjectId == project.ProjectId && row.ProjectLifetimeId == project.LifetimeId);
        var query = from node in database.Set<ProjectObjectRecord>().AsNoTracking()
                    where node.ProjectId == project.ProjectId && node.ObjectType == ProjectObjectType.WorkItem &&
                        node.ObjectSubtype == ProjectObjectSubtypePolicy.Task
                    join assignment in assignments on node.NodeKey equals assignment.NodeKey into taskAssignments
                    from assignment in taskAssignments.DefaultIfEmpty()
                    orderby node.NodeKey, assignment.Id
                    select new { node.Title, PartyId = (Guid?)assignment.PartyId };
        var rows = await query.Skip(offset).Take(PageSize + 1).ToArrayAsync(cancellationToken);
        var page = rows.Take(PageSize).ToArray();
        var ids = page.Select(row => row.PartyId).OfType<Guid>().Distinct().ToArray();
        var names = ids.Length == 0 ? null : await disclosure.ReadNamesAsync(project, audience, ids, cancellationToken);
        var result = page.Select(row => new SharedProjectTaskAssignment(row.Title,
            row.PartyId is { } id && names!.TryGetValue(id, out var name) ? name : null, row.PartyId.HasValue)).ToArray();
        return new(result, rows.Length > PageSize ? checked(offset + PageSize) : null);
    }
}
