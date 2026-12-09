using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using System.Data;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Projects;

public abstract record SharedProjectActor {
    private SharedProjectActor() { }
    public sealed record Administrator : SharedProjectActor;
    public sealed record Member(Guid AccountId, bool CanReviewTransferCandidates = false) : SharedProjectActor;
}

public interface ISharedProjectSession {
    Task<SharedProjectActor> RequireCurrentAsync(CancellationToken cancellationToken);
    Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken);
}

public sealed record SharedProjectSummary {
    public Guid Id { get; init; }
    public Guid LifetimeId { get; init; }
    public Guid Revision { get; init; }
    public required string Name { get; init; }
    public ProjectMemberRole Role { get; init; }
}

public sealed class SharedProjectPortfolio(IDbContextFactory<ProjectsDbContext> contexts, ISharedProjectSession session,
    ICanonicalRuntimeDatabase database, ProjectDefinitionReader reader, ProjectDefinitionOperationProtocol protocol, ProjectDefinitionWriter writer,
    ISharedProjectContextReader work, IProjectAssigneeDisclosure disclosure, CoordinatedDatabaseTransaction transactions) {
    public Task<IReadOnlyList<SharedProjectSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        ReadListAsync(null, cancellationToken);

    public Task<IReadOnlyList<SharedProjectSummary>> DashboardProjectsAsync(CancellationToken cancellationToken) =>
        ReadListAsync(6, cancellationToken);

    private async Task<IReadOnlyList<SharedProjectSummary>> ReadListAsync(int? limit, CancellationToken cancellationToken) {
        var actor = await session.RequireCurrentAsync(cancellationToken);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var projects = Visible(context, actor).OrderBy(row => row.Name).ThenBy(row => row.Id);
        return await (limit is { } count ? projects.Take(count) : projects).ToListAsync(cancellationToken);
    }

    public sealed record TransferCandidate(Guid Id, string Name, Guid Revision);

    public async Task<IReadOnlyList<TransferCandidate>> FindTransferCandidatesAsync(Guid sourceId, string name, CancellationToken token) {
        if (await session.RequireCurrentAsync(token) is not (SharedProjectActor.Administrator or SharedProjectActor.Member { CanReviewTransferCandidates: true })) {
            throw new UnauthorizedAccessException();
        }
        await using var context = await contexts.CreateDbContextAsync(token);
        var normalized = name.ToUpperInvariant();
        return await context.Set<Project>().AsNoTracking().Where(row => row.Id == sourceId || row.Name.ToUpper() == normalized)
            .OrderBy(row => row.Id).Take(101).Select(row => new TransferCandidate(row.Id, row.Name, row.ConcurrencyToken)).ToListAsync(token);
    }

    public async Task<ProjectDefinitionSnapshot> OpenAsync(Guid id, Guid lifetime, CancellationToken cancellationToken = default) {
        var actor = await session.RequireCurrentAsync(cancellationToken);
        await RequireAsync(actor, id, lifetime, ProjectMemberRole.Reader, cancellationToken);
        var result = await reader.ReadAsync(id, cancellationToken);
        if (result.IsFailure || result.Value!.Expectation.Project.LifetimeId != lifetime) {
            throw new UnauthorizedAccessException();
        }
        await RequireAsync(actor, id, lifetime, ProjectMemberRole.Reader, cancellationToken);
        return result.Value;
    }

    public Task<SharedProjectTaskPage> ReadTasksAsync(Guid id, Guid lifetime, int offset, CancellationToken cancellationToken = default) =>
        ReadContextAsync(id, lifetime, (project, actor) => work.ReadAsync(project, actor, offset, cancellationToken), cancellationToken);

    public Task<ProjectAutomationPage> ReadAutomationsAsync(Guid id, Guid lifetime, int offset, CancellationToken cancellationToken = default) =>
        ReadContextAsync(id, lifetime, (project, _) => work.ReadAutomationsAsync(project, offset, cancellationToken), cancellationToken);

    private async Task<T> ReadContextAsync<T>(Guid id, Guid lifetime, Func<ProjectWriteAdmission, SharedProjectActor, Task<T>> read, CancellationToken cancellationToken) {
        var actor = await session.RequireCurrentAsync(cancellationToken);
        await RequireAsync(actor, id, lifetime, ProjectMemberRole.Reader, cancellationToken);
        var page = await read(new(database.Profile.Profile.Id, id, lifetime), actor);
        await RequireAsync(actor, id, lifetime, ProjectMemberRole.Reader, cancellationToken);
        return page;
    }

    public async Task SetNameDisclosureAsync(Guid id, Guid lifetime, Guid accountId, Guid partyId, bool allow, CancellationToken token) {
        if (await session.RequireCurrentAsync(token) is not SharedProjectActor.Administrator) {
            throw new UnauthorizedAccessException();
        }
        var project = new ProjectWriteAdmission(database.Profile.Profile.Id, id, lifetime);
        await using var context = await contexts.CreateDbContextAsync(token);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(context, [ProjectMutationScopeKeys.ForProject(id)], token);
        if (await session.RequireCurrentAsync(token) is not SharedProjectActor.Administrator ||
                !await Visible(context, new SharedProjectActor.Member(accountId)).AnyAsync(row => row.Id == id && row.LifetimeId == lifetime, token)) {
            throw new UnauthorizedAccessException();
        }
        if (allow && (!await session.IsActiveAccountAsync(accountId, token) || !await work.HasAssignmentAsync(project, partyId, token))) {
            throw new InvalidOperationException("Select a current member and a CRM party assigned to a task in this project.");
        }
        using (transactions.Enter(context)) {
            await disclosure.SetAsync(project, accountId, partyId, allow, token);
        }
        await transaction.CommitAsync(token);
    }

    public async Task SetMembershipAsync(Guid id, Guid lifetime, Guid accountId, ProjectMemberRole? expected,
        ProjectMemberRole? replacement, CancellationToken cancellationToken = default) {
        if (accountId == Guid.Empty || replacement.HasValue && !Enum.IsDefined(replacement.Value)) {
            throw new ArgumentException("A valid account and project role are required.");
        }
        var actor = await session.RequireCurrentAsync(cancellationToken);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var scope = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(context, [ProjectMutationScopeKeys.ForProject(id)], cancellationToken);
        if (actor != await session.RequireCurrentAsync(cancellationToken) ||
                !await Visible(context, actor).AnyAsync(row => row.Id == id && row.LifetimeId == lifetime && row.Role == ProjectMemberRole.Manager, cancellationToken)) {
            throw new UnauthorizedAccessException();
        }
        if (replacement.HasValue && !await session.IsActiveAccountAsync(accountId, cancellationToken)) {
            throw new InvalidOperationException("The selected account is unavailable.");
        }
        var members = context.Set<ProjectMembership>();
        var current = await members.FindAsync([id, lifetime, accountId], cancellationToken);
        if (current?.Role != expected) {
            throw new InvalidOperationException("Project membership has changed. Refresh the member list.");
        }
        if (replacement is { } role) {
            if (current is null) {
                members.Add(new() { ProjectId = id, LifetimeId = lifetime, AccountId = accountId, Role = role });
            } else {
                current.Role = role;
            }
        } else if (current is not null) {
            using (transactions.Enter(context)) {
                await disclosure.RemoveMemberAsync(new(database.Profile.Profile.Id, id, lifetime), accountId, cancellationToken);
            }
            members.Remove(current);
        }
        await context.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectMembership>> MembersAsync(Guid id, Guid lifetime, CancellationToken cancellationToken = default) {
        var actor = await session.RequireCurrentAsync(cancellationToken);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from access in Visible(context, actor)
                      join member in context.Set<ProjectMembership>().AsNoTracking() on new { access.Id, access.LifetimeId } equals new { Id = member.ProjectId, member.LifetimeId }
                      where access.Id == id && access.LifetimeId == lifetime && access.Role == ProjectMemberRole.Manager
                      orderby member.AccountId
                      select member).ToListAsync(cancellationToken);
    }

    public async Task<ProjectDefinitionOutcome<ProjectDefinitionScalarsAcknowledgement>> UpdateAsync(ProjectDefinitionExpectation expected,
        ProjectDefinitionScalars scalars, Guid operationId, CancellationToken cancellationToken = default) {
        var actor = await session.RequireCurrentAsync(cancellationToken);
        var admission = expected.Project;
        await RequireAsync(actor, admission.ProjectId, admission.LifetimeId, ProjectMemberRole.Editor, cancellationToken);
        var caller = Caller(actor);
        var context = await protocol.GetWriteContextAsync(caller, cancellationToken);
        var access = new CurrentAccess(this, actor, admission);
        return await writer.UpdateScalarsAsync(new(new(context.Namespace, context.Epoch, operationId, context.CallerBinding),
            ProjectDefinitionRequestVersion.VersionOne, new(expected, scalars)), new(caller, access, currentWrite: access), cancellationToken);
    }

    public async Task<ProjectDefinitionOutcome<ProjectEditorAcknowledgement>> CreateAsync(string name, Guid operationId,
        CancellationToken cancellationToken = default) {
        if (await session.RequireCurrentAsync(cancellationToken) is not SharedProjectActor.Administrator admin) {
            throw new UnauthorizedAccessException();
        }
        var caller = Caller(admin);
        var context = await protocol.GetWriteContextAsync(caller, cancellationToken);
        var access = new CurrentAccess(this, admin, null);
        return await writer.CreateAsync(new ProjectDefinitionRequest<CreateProjectDefinitionCommand>(new(context.Namespace, context.Epoch, operationId, context.CallerBinding),
            ProjectDefinitionRequestVersion.VersionOne, new(new(name, "", "", ProjectStatus.Draft, "", null), [], [], null)),
            new(caller, access, currentWrite: access), cancellationToken);
    }

    private ProjectMutationCallerScope Caller(SharedProjectActor actor) => ProjectMutationCallerScope.FromVerifiedSubject(
        database.Profile.Profile.Id.ToString("D"), actor is SharedProjectActor.Member member ? member.AccountId.ToString("D") : "workspace-administrator");

    private static IQueryable<SharedProjectSummary> Visible(ProjectsDbContext context, SharedProjectActor actor) {
        var projects = context.Set<Project>().AsNoTracking();
        if (actor is SharedProjectActor.Administrator) {
            return projects.Select(project => new SharedProjectSummary { Id = project.Id, LifetimeId = project.LifetimeId,
                Revision = project.ConcurrencyToken, Name = project.Name, Role = ProjectMemberRole.Manager });
        }
        var accountId = ((SharedProjectActor.Member)actor).AccountId;
        return from member in context.Set<ProjectMembership>().AsNoTracking()
               join project in projects on new { Id = member.ProjectId, member.LifetimeId } equals new { project.Id, project.LifetimeId }
               where member.AccountId == accountId
               select new SharedProjectSummary { Id = project.Id, LifetimeId = project.LifetimeId, Revision = project.ConcurrencyToken,
                   Name = project.Name, Role = member.Role };
    }

    private async Task<bool> CanAsync(SharedProjectActor actor, Guid id, Guid lifetime, ProjectMemberRole role, CancellationToken token) {
        if (!await IsCurrentAsync(actor, token)) {
            return false;
        }
        await using var context = await contexts.CreateDbContextAsync(token);
        return await Visible(context, actor).AnyAsync(row => row.Id == id && row.LifetimeId == lifetime && row.Role >= role, token);
    }

    private async Task<bool> IsCurrentAsync(SharedProjectActor actor, CancellationToken token) => actor == await session.RequireCurrentAsync(token);

    private async Task RequireAsync(SharedProjectActor actor, Guid id, Guid lifetime, ProjectMemberRole role, CancellationToken token) {
        if (!await CanAsync(actor, id, lifetime, role, token)) {
            throw new UnauthorizedAccessException();
        }
    }

    private sealed class CurrentAccess(SharedProjectPortfolio owner, SharedProjectActor actor, ProjectWriteAdmission? target)
        : IProjectDefinitionReceiptAccess, IProjectDefinitionCurrentWriteAccess {
        public Task<bool> CanReadAsync(ProjectWriteAdmission project, CancellationToken token) =>
            owner.CanAsync(actor, project.ProjectId, project.LifetimeId, ProjectMemberRole.Reader, token);

        public async ValueTask<ProjectDefinitionWriteAccessDecision> ObserveAsync(CancellationToken token) {
            try {
                var allowed = target is null ? actor is SharedProjectActor.Administrator && await owner.IsCurrentAsync(actor, token)
                    : await owner.CanAsync(actor, target.ProjectId, target.LifetimeId, ProjectMemberRole.Editor, token);
                return allowed ? ProjectDefinitionWriteAccessDecision.Allowed : ProjectDefinitionWriteAccessDecision.Denied;
            } catch (UnauthorizedAccessException) {
                return ProjectDefinitionWriteAccessDecision.Denied;
            }
        }
    }
}
