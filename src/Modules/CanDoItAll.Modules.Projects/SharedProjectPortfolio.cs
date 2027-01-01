using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using System.Data;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Projects;

public abstract record SharedProjectActor {
    private SharedProjectActor() { }
    public sealed record Administrator : SharedProjectActor;
    public sealed record Member(Guid AccountId, bool CanReviewTransferCandidates = false, bool CanReadProjects = true,
        bool CanEditStructure = false, bool CanEditMetadata = false, bool CanDelegate = false, bool AllProjects = false, bool CanCreate = false) : SharedProjectActor;
}

public interface ISharedProjectSession {
    Task<SharedProjectActor> RequireCurrentAsync(CancellationToken cancellationToken);
    Task<ProjectWorkspaceFeatures> GetAccountFeaturesAsync(Guid accountId, CancellationToken cancellationToken);
    Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken);
}

public sealed record SharedProjectSummary {
    public Guid Id { get; init; }
    public Guid LifetimeId { get; init; }
    public Guid Revision { get; init; }
    public required string Name { get; init; }
    public ProjectMemberRole Role { get; init; }
    public ProjectWorkspaceFeatures? AssignedFeatures { get; init; }
    public ProjectWorkspaceFeatures AccountCeiling { get; init; } = ProjectWorkspaceAccess.All;
    public ProjectWorkspaceFeatures EffectiveFeatures => ProjectWorkspaceAccess.Effective(Role, AssignedFeatures, AccountCeiling);
    public ProjectStatus Status { get; init; }
    public string CurrentPhase { get; init; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; init; }
    public int PhaseCount { get; init; }
    public int ParentCount { get; init; }
    public int ChildCount { get; init; }
}

public sealed record RecentProject(Guid Id, Guid LifetimeId, string Name, ProjectStatus Status, string CurrentPhase, DateTimeOffset UpdatedAtUtc);

public sealed class SharedProjectPortfolio(IDbContextFactory<ProjectsDbContext> contexts, ISharedProjectSession session,
    ICanonicalRuntimeDatabase database, ProjectDefinitionReader reader, ProjectDefinitionOperationProtocol protocol, ProjectDefinitionWriter writer,
    ISharedProjectContextReader work, IProjectAssigneeDisclosure disclosure, CoordinatedDatabaseTransaction transactions) {
    public async Task<IReadOnlyList<SharedProjectSummary>> ListAsync(CancellationToken cancellationToken = default) {
        var actor = await session.RequireCurrentAsync(cancellationToken);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await Visible(context, actor).OrderBy(row => row.Name).ThenBy(row => row.Id).ToListAsync(cancellationToken);
    }

    public Task<IReadOnlyList<SharedProjectSummary>> SearchAsync(string name, CancellationToken token) =>
        BrowseAsync(name, null, false, 0, 50, token);

    public async Task<IReadOnlyList<SharedProjectSummary>> BrowseAsync(string name, ProjectStatus? status, bool recent,
        int offset, int count, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 50);
        var actor = await session.RequireCurrentAsync(token);
        if (actor is SharedProjectActor.Member { CanReadProjects: false }) {
            return [];
        }
        await using var context = await contexts.CreateDbContextAsync(token);
        var query = Visible(context, actor);
        var prefix = name.Trim().ToUpperInvariant();
        if (prefix.Length > 0) {
            query = query.Where(project => project.Name.ToUpper().Contains(prefix));
        }
        if (status.HasValue) {
            query = query.Where(project => project.Status == status.Value);
        }
        var sorted = recent ? query.OrderByDescending(project => project.UpdatedAtUtc) : query.OrderBy(project => project.Name);
        var results = await sorted.ThenBy(project => project.Id).Skip(offset).Take(count).ToArrayAsync(token);
        if (actor != await session.RequireCurrentAsync(token)) {
            throw new UnauthorizedAccessException();
        }
        return results;
    }

    public async Task<(IReadOnlyList<SharedProjectSummary> Projects, IReadOnlyList<ProjectHierarchyLinkSummary> Links)> ReadBoardAsync(
        CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var context = await contexts.CreateDbContextAsync(token);
        await using var read = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var visible = Visible(context, actor);
        var projects = await visible.OrderBy(row => row.Name).ThenBy(row => row.Id).ToListAsync(token);
        var ids = visible.Select(row => row.Id);
        var links = await context.Set<ProjectHierarchyLink>().AsNoTracking()
            .Where(link => ids.Contains(link.ParentProjectId) && ids.Contains(link.ChildProjectId))
            .OrderBy(link => link.ParentProjectId).ThenBy(link => link.ChildProjectId)
            .Select(link => new ProjectHierarchyLinkSummary(link.ParentProjectId, link.ChildProjectId, link.CreatedAtUtc))
            .ToListAsync(token);
        await read.CommitAsync(token);
        if (actor != await session.RequireCurrentAsync(token)) {
            throw new UnauthorizedAccessException();
        }
        var parents = links.CountBy(link => link.ChildProjectId).ToDictionary();
        var children = links.CountBy(link => link.ParentProjectId).ToDictionary();
        return (projects.Select(project => project with {
            ParentCount = parents.GetValueOrDefault(project.Id),
            ChildCount = children.GetValueOrDefault(project.Id)
        }).ToArray(), links);
    }

    public async Task<IReadOnlyList<RecentProject>> DashboardProjectsAsync(CancellationToken cancellationToken) {
        var actor = await session.RequireCurrentAsync(cancellationToken);
        if (actor is SharedProjectActor.Member { CanReadProjects: false }) {
            return [];
        }
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await Visible(context, actor).OrderByDescending(row => row.UpdatedAtUtc).ThenBy(row => row.Id)
            .Take(6).Select(row => new RecentProject(row.Id, row.LifetimeId, row.Name, row.Status, row.CurrentPhase, row.UpdatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SharedProjectSummary>> FindManageableAsync(string name, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var query = Visible(db, actor).Where(project => project.Role == ProjectMemberRole.Manager);
        var search = name.Trim().ToUpperInvariant();
        if (search.Length > 0) { query = query.Where(project => project.Name.ToUpper().Contains(search)); }
        return await query.OrderBy(project => project.Name).ThenBy(project => project.Id).ToArrayAsync(token);
    }

    public async Task<IReadOnlyDictionary<Guid, ProjectMemberRole>> AssignedProjectsAsync(Guid accountId, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        if (actor is SharedProjectActor.Member manager && (!manager.CanDelegate || manager.AccountId == accountId)) {
            throw new UnauthorizedAccessException();
        }
        await using var db = await contexts.CreateDbContextAsync(token);
        var query = from project in Visible(db, actor)
                    join member in db.Set<ProjectMembership>().AsNoTracking()
                        on new { project.Id, project.LifetimeId } equals new { Id = member.ProjectId, member.LifetimeId }
                    where project.Role == ProjectMemberRole.Manager && member.AccountId == accountId
                    select new { project.Id, member.Role };
        return await query.ToDictionaryAsync(row => row.Id, row => row.Role, token);
    }

    public async Task<Dictionary<Guid, Guid>> ReadVisibleLifetimesAsync(CancellationToken token, Guid[]? only = null) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var visible = Visible(db, actor);
        if (only is not null) {
            visible = visible.Where(project => only.Contains(project.Id));
        }
        return await visible.Select(project => new { project.Id, project.LifetimeId })
            .ToDictionaryAsync(project => project.Id, project => project.LifetimeId, token);
    }

    public async Task<SharedProjectSummary> RequireProjectAsync(Guid id, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        return await Visible(db, actor).SingleOrDefaultAsync(row => row.Id == id, token) ?? throw new UnauthorizedAccessException();
    }

    public async ValueTask RequireStructureAsync(ProjectWriteAdmission project, bool write, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        if (project.DatabaseProfileId != database.Profile.Profile.Id || write && actor is SharedProjectActor.Member { CanEditStructure: false }) {
            throw new UnauthorizedAccessException();
        }
        await RequireAsync(actor, project.ProjectId, project.LifetimeId, write ? ProjectMemberRole.Editor : ProjectMemberRole.Reader, token,
            write ? ProjectWorkspaceFeatures.EditStructure : ProjectWorkspaceFeatures.None);
    }

    public async ValueTask RequireFeatureAsync(ProjectWriteAdmission project, ProjectWorkspaceFeatures feature, CancellationToken token) {
        var current = await RequireProjectAsync(project.ProjectId, token);
        if (database.Profile.Profile.Id != project.DatabaseProfileId || current.LifetimeId != project.LifetimeId || !current.EffectiveFeatures.HasFlag(feature)) {
            throw new UnauthorizedAccessException();
        }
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

    public async Task<IReadOnlyDictionary<Guid, string>> ReadGrantedAssigneesAsync(ProjectWriteAdmission project,
        IReadOnlyCollection<Guid> candidates, CancellationToken token) {
        if (project.DatabaseProfileId != database.Profile.Profile.Id) {
            throw new UnauthorizedAccessException();
        }
        return await ReadContextAsync(project.ProjectId, project.LifetimeId, async (current, actor) => {
            if (transactions.HasOwner) {
                return await disclosure.ReadNamesAsync(current, actor, candidates, token);
            }
            await using var context = await contexts.CreateDbContextAsync(token);
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
            IReadOnlyDictionary<Guid, string> names;
            using (transactions.Enter(context)) {
                names = await disclosure.ReadNamesAsync(current, actor, candidates, token);
            }
            await transaction.CommitAsync(token);
            return names;
        }, token);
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

    public sealed record FeatureChange(ProjectWorkspaceFeatures? Expected, ProjectWorkspaceFeatures Requested);

    public async Task SetMembershipAsync(Guid id, Guid lifetime, Guid accountId, ProjectMemberRole? expected,
        ProjectMemberRole? replacement, CancellationToken cancellationToken = default, FeatureChange? features = null) {
        if (accountId == Guid.Empty || replacement.HasValue && !Enum.IsDefined(replacement.Value)) {
            throw new ArgumentException("A valid account and project role are required.");
        }
        var actor = await session.RequireCurrentAsync(cancellationToken);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var scope = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(context, [ProjectMutationScopeKeys.ForProject(id)], cancellationToken);
        var managing = await Visible(context, actor).SingleOrDefaultAsync(row => row.Id == id && row.LifetimeId == lifetime, cancellationToken);
        if (actor != await session.RequireCurrentAsync(cancellationToken) || managing?.Role != ProjectMemberRole.Manager) {
            throw new UnauthorizedAccessException();
        }
        if (replacement.HasValue && !await session.IsActiveAccountAsync(accountId, cancellationToken)) {
            throw new InvalidOperationException("The selected account is unavailable.");
        }
        var members = context.Set<ProjectMembership>();
        var current = await members.FindAsync([id, lifetime, accountId], cancellationToken);
        if (actor is SharedProjectActor.Member manager && (!manager.CanDelegate || manager.AccountId == accountId ||
                current?.Role == ProjectMemberRole.Manager || replacement == ProjectMemberRole.Manager)) {
            throw new UnauthorizedAccessException();
        }
        if (current?.Role != expected || features is not null && current?.Features != features.Expected) {
            throw new SharedProjectAccessConflictException("Project membership has changed. Refresh the member list.");
        }
        var assigned = features?.Requested ?? current?.Features;
        if (replacement is { } nextRole && assigned is { } flags) {
            if (features is null) {
                assigned = flags & ProjectWorkspaceAccess.Ceiling(nextRole);
            } else if ((flags & ~(ProjectWorkspaceAccess.Ceiling(nextRole) & await session.GetAccountFeaturesAsync(accountId, cancellationToken))) != 0 ||
                    flags.HasFlag(ProjectWorkspaceFeatures.EditSchedule) && !flags.HasFlag(ProjectWorkspaceFeatures.Gantt) ||
                    flags.HasFlag(ProjectWorkspaceFeatures.SendFilesToModel) && !flags.HasFlag(ProjectWorkspaceFeatures.Files)) {
                throw new UnauthorizedAccessException();
            }
        }
        if (actor is SharedProjectActor.Member) {
            var before = current is null ? 0 : ProjectWorkspaceAccess.Effective(current.Role, current.Features, ProjectWorkspaceAccess.All);
            var after = replacement is { } next ? ProjectWorkspaceAccess.Effective(next, assigned, ProjectWorkspaceAccess.All) : 0;
            if (((before ^ after) & ~managing.EffectiveFeatures) != 0) {
                throw new UnauthorizedAccessException();
            }
        }
        if (replacement is { } role) {
            if (current is null) {
                members.Add(new() { ProjectId = id, LifetimeId = lifetime, AccountId = accountId, Role = role, Features = assigned });
            } else {
                current.Role = role;
                current.Features = assigned;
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
        if (actor is SharedProjectActor.Member { CanEditMetadata: false }) {
            throw new UnauthorizedAccessException();
        }
        await RequireAsync(actor, admission.ProjectId, admission.LifetimeId, ProjectMemberRole.Editor, cancellationToken, ProjectWorkspaceFeatures.EditMetadata);
        var caller = Caller(actor);
        var context = await protocol.GetWriteContextAsync(caller, cancellationToken);
        var access = new CurrentAccess(this, actor, admission);
        return await writer.UpdateScalarsAsync(new(new(context.Namespace, context.Epoch, operationId, context.CallerBinding),
            ProjectDefinitionRequestVersion.VersionOne, new(expected, scalars)), new(caller, access, currentWrite: access), cancellationToken);
    }

    public async Task<ProjectDefinitionOutcome<ProjectEditorAcknowledgement>> ReplaceAsync(ProjectEditorModel model, Guid operationId,
        CancellationToken token = default) {
        if (model.ExpectedDefinition is not { } expected || expected.Project.ProjectId != model.Id ||
            expected.Project.LifetimeId != model.ExpectedLifetimeId) {
            throw new UnauthorizedAccessException();
        }
        var actor = await session.RequireCurrentAsync(token);
        if (actor is SharedProjectActor.Member { CanEditMetadata: false }) {
            throw new UnauthorizedAccessException();
        }
        var project = expected.Project;
        await RequireAsync(actor, project.ProjectId, project.LifetimeId, ProjectMemberRole.Editor, token, ProjectWorkspaceFeatures.EditMetadata);
        var caller = Caller(actor);
        var context = await protocol.GetWriteContextAsync(caller, token);
        ProjectDefinitionInputBounds.Validate(model, context.Limits);
        var definition = Pages.ProjectNativeDefinitionOperations.MapDefinition(model);
        var current = await OpenAsync(project.ProjectId, project.LifetimeId, token);
        if (definition.ExternalIdentity != current.ExternalIdentity) {
            throw new UnauthorizedAccessException();
        }
        var access = new CurrentAccess(this, actor, project);
        return await writer.ReplaceAsync(new ProjectDefinitionRequest<ReplaceProjectDefinitionCommand>(
            new(context.Namespace, context.Epoch, operationId, context.CallerBinding), ProjectDefinitionRequestVersion.VersionOne,
            new(expected, definition.Scalars, definition.Phases, definition.Options, current.ExternalIdentity)),
            new(caller, access, currentWrite: access), token);
    }

    public Task<ProjectDefinitionOutcome<ProjectEditorAcknowledgement>> CreateAsync(string name, Guid operationId,
        CancellationToken cancellationToken = default) =>
        CreateAsync(new ProjectEditorModel { Name = name, Status = ProjectStatus.Draft }, operationId, cancellationToken);

    public Task<ProjectDefinitionOutcome<ProjectEditorAcknowledgement>> CreateAsync(ProjectEditorModel model, Guid operationId,
        CancellationToken cancellationToken = default) => CreateAsync(model, operationId, null, cancellationToken);

    public async Task<ProjectDefinitionOutcome<ProjectEditorAcknowledgement>> CreateAsync(ProjectEditorModel model, Guid operationId,
        Func<ProjectWriteAdmission, CancellationToken, Task>? initializeProject, CancellationToken cancellationToken) {
        var actor = await session.RequireCurrentAsync(cancellationToken);
        if (!CanCreateProject(actor) || model.Id.HasValue || model.ExternalKey is not null || model.ExternalNamespace is not null) {
            throw new UnauthorizedAccessException();
        }
        var caller = Caller(actor);
        var context = await protocol.GetWriteContextAsync(caller, cancellationToken);
        ProjectDefinitionInputBounds.Validate(model, context.Limits);
        var access = new CurrentAccess(this, actor, null);
        var invocation = new ProjectDefinitionInvocation(caller, access, currentWrite: access) {
            CreatorAccountId = (actor as SharedProjectActor.Member)?.AccountId,
            InitializeProject = initializeProject
        };
        return await writer.CreateAsync(new ProjectDefinitionRequest<CreateProjectDefinitionCommand>(new(context.Namespace, context.Epoch, operationId, context.CallerBinding),
            ProjectDefinitionRequestVersion.VersionOne, Pages.ProjectNativeDefinitionOperations.MapDefinition(model)),
            invocation, cancellationToken);
    }

    public static bool CanCreateProject(SharedProjectActor? actor) => actor is SharedProjectActor.Administrator or SharedProjectActor.Member { CanCreate: true, CanReadProjects: true };

    private ProjectMutationCallerScope Caller(SharedProjectActor actor) => ProjectMutationCallerScope.FromVerifiedSubject(
        database.Profile.Profile.Id.ToString("D"), actor is SharedProjectActor.Member member ? member.AccountId.ToString("D") : "workspace-administrator");

    private static IQueryable<SharedProjectSummary> Visible(ProjectsDbContext context, SharedProjectActor actor) {
        var projects = context.Set<Project>().AsNoTracking();
        if (actor is SharedProjectActor.Administrator or SharedProjectActor.Member { AllProjects: true, CanReadProjects: true, CanEditMetadata: true }) {
            var memberId = (actor as SharedProjectActor.Member)?.AccountId;
            var ceiling = actor is SharedProjectActor.Member global ? ProjectWorkspaceAccess.AccountCeiling(global.CanEditStructure, global.CanEditMetadata) : ProjectWorkspaceAccess.All;
            return projects.Select(project => new SharedProjectSummary { Id = project.Id, LifetimeId = project.LifetimeId,
                Revision = project.ConcurrencyToken, Name = project.Name,
                AccountCeiling = ceiling,
                AssignedFeatures = memberId == null ? ProjectWorkspaceAccess.All : context.Set<ProjectMembership>().Where(m =>
                    m.ProjectId == project.Id && m.LifetimeId == project.LifetimeId && m.AccountId == memberId).Select(m => m.Features).FirstOrDefault(),
                Role = memberId == null || context.Set<ProjectMembership>().Any(m => m.ProjectId == project.Id && m.LifetimeId == project.LifetimeId &&
                    m.AccountId == memberId && m.Role == ProjectMemberRole.Manager) ? ProjectMemberRole.Manager : ProjectMemberRole.Editor, Status = project.Status,
                UpdatedAtUtc = project.UpdatedAtUtc, CurrentPhase = project.CurrentPhase, PhaseCount = context.Set<ProjectPhase>().Count(p => p.ProjectId == project.Id) });
        }
        var account = (SharedProjectActor.Member)actor;
        var memberCeiling = ProjectWorkspaceAccess.AccountCeiling(account.CanEditStructure, account.CanEditMetadata);
        return from member in context.Set<ProjectMembership>().AsNoTracking()
               join project in projects on new { Id = member.ProjectId, member.LifetimeId } equals new { project.Id, project.LifetimeId }
               where account.CanReadProjects && member.AccountId == account.AccountId
               select new SharedProjectSummary { Id = project.Id, LifetimeId = project.LifetimeId, Revision = project.ConcurrencyToken,
                   Name = project.Name, Role = member.Role, AssignedFeatures = member.Features, AccountCeiling = memberCeiling, Status = project.Status, UpdatedAtUtc = project.UpdatedAtUtc,
                   CurrentPhase = project.CurrentPhase, PhaseCount = context.Set<ProjectPhase>().Count(p => p.ProjectId == project.Id) };
    }

    private async Task<bool> CanAsync(SharedProjectActor actor, Guid id, Guid lifetime, ProjectMemberRole role, CancellationToken token, ProjectWorkspaceFeatures feature = ProjectWorkspaceFeatures.None) {
        if (!await IsCurrentAsync(actor, token)) {
            return false;
        }
        await using var context = await contexts.CreateDbContextAsync(token);
        var row = await Visible(context, actor).SingleOrDefaultAsync(row => row.Id == id && row.LifetimeId == lifetime && row.Role >= role, token);
        return row is not null && row.EffectiveFeatures.HasFlag(feature);
    }

    private async Task<bool> IsCurrentAsync(SharedProjectActor actor, CancellationToken token) => actor == await session.RequireCurrentAsync(token);

    private async Task RequireAsync(SharedProjectActor actor, Guid id, Guid lifetime, ProjectMemberRole role, CancellationToken token, ProjectWorkspaceFeatures feature = ProjectWorkspaceFeatures.None) {
        if (!await CanAsync(actor, id, lifetime, role, token, feature)) {
            throw new UnauthorizedAccessException();
        }
    }

    private sealed class CurrentAccess(SharedProjectPortfolio owner, SharedProjectActor actor, ProjectWriteAdmission? target)
        : IProjectDefinitionReceiptAccess, IProjectDefinitionCurrentWriteAccess {
        public Task<bool> CanReadAsync(ProjectWriteAdmission project, CancellationToken token) =>
            owner.CanAsync(actor, project.ProjectId, project.LifetimeId, ProjectMemberRole.Reader, token);

        public async ValueTask<ProjectDefinitionWriteAccessDecision> ObserveAsync(CancellationToken token) {
            try {
                var allowed = target is null ? CanCreateProject(actor) && await owner.IsCurrentAsync(actor, token)
                    : await owner.CanAsync(actor, target.ProjectId, target.LifetimeId, ProjectMemberRole.Editor, token, ProjectWorkspaceFeatures.EditMetadata);
                return allowed ? ProjectDefinitionWriteAccessDecision.Allowed : ProjectDefinitionWriteAccessDecision.Denied;
            } catch (UnauthorizedAccessException) {
                return ProjectDefinitionWriteAccessDecision.Denied;
            }
        }
    }
}
