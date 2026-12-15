using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Modules.Workbench;

public sealed partial class ProjectProcessLaunchAuthorityService(
    ICanonicalRuntimeDatabase database,
    IAgentCatalogReadLeaseStore catalog,
    IAgentExecutionProfileGenerationSource generations,
    ProjectWriteAdmissionService projectAdmissions,
    ProjectProcessLaunchTargetQuery targets,
    IOptionsMonitor<ApiAccessOptions> apiOptions,
    TimeProvider clock, IWorkflowScheduledAuthorityPolicy? schedules = null, IProcessAccountExecutionPolicy? accountPolicy = null,
    ResolveProcessOperatorSession? browserSession = null) : IProcessLaunchAuthorityPolicy, IProcessLaunchOperatorAuthoritySource, IProcessSourceAuthorityObservationPolicy {
    public async Task<ProcessLaunchAuthority> CaptureInteractiveLaunchAsync(Guid? projectId, CancellationToken cancellationToken = default) {
        if (accountPolicy is null && browserSession is null) {
            return await CaptureLocalAsync(projectId, ProcessLaunchOperatorSurface.UserInterface, cancellationToken);
        }
        var (session, expires) = await (browserSession ?? throw Denied("The process operator session is unavailable."))(cancellationToken);
        if (projectId is not null) {
            await (accountPolicy ?? throw Denied("The operator session policy is unavailable.")).RequireCurrentOperatorAsync(session, cancellationToken);
        }
        var authority = new ProcessLaunchAuthority(new ProcessLaunchPrincipal.AuthenticatedOperator(session.SubjectId, expires.ToUniversalTime()),
            database.Profile.Profile.Id, await CaptureProjectAsync(projectId, cancellationToken), true, true,
            OperatorFingerprint(ProcessLaunchOperatorSurface.Api), new(true, true, true, true)) { OperatorSession = session };
        await RequireCurrentAsync(authority, cancellationToken);
        return authority;
    }

    public async Task<ProcessLaunchAuthority> CaptureLocalAsync(Guid? projectId, ProcessLaunchOperatorSurface surface,
        CancellationToken cancellationToken = default) {
        var authority = new ProcessLaunchAuthority(new ProcessLaunchPrincipal.LocalOperator(surface), database.Profile.Profile.Id,
            await CaptureProjectAsync(projectId, cancellationToken), true, true, OperatorFingerprint(surface), new(true, true, true, true));
        await RequireCurrentAsync(authority, cancellationToken);
        return authority;
    }

    public async Task<ProcessLaunchAuthority> CaptureAuthenticatedAsync(Guid? projectId, string subjectId,
        DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default) {
        var authority = new ProcessLaunchAuthority(new ProcessLaunchPrincipal.AuthenticatedOperator(subjectId, expiresAtUtc.ToUniversalTime()),
            database.Profile.Profile.Id, await CaptureProjectAsync(projectId, cancellationToken), true, true,
            OperatorFingerprint(ProcessLaunchOperatorSurface.Api), new(true, true, true, true));
        await RequireCurrentAsync(authority, cancellationToken);
        return authority;
    }

    public async Task<ProcessLaunchAuthority> CaptureAgentAsync(ProcessProjectAdmission expectedProject,
        AgentExecutionGovernanceSnapshot governance, ProcessLaunchAgentOperation operation,
        CancellationToken cancellationToken = default, AgentTurnContextReference? originalTurnContext = null) {
        ArgumentNullException.ThrowIfNull(expectedProject);
        ArgumentNullException.ThrowIfNull(governance);
        if (governance.DatabaseProfileId != database.Profile.Profile.Id || expectedProject.DatabaseProfileId != governance.DatabaseProfileId) {
            throw Denied("The process source authority belongs to a different database profile.");
        }
        var legacySource = await RequireLegacySourceCaptureAsync(governance, originalTurnContext, cancellationToken);
        if (legacySource is not null && legacySource != expectedProject) {
            throw Denied("The Process target differs from the proven original source project lifetime.");
        }
        await using var held = await catalog.AcquireAgentReadLeaseAsync(governance.AgentId, cancellationToken);
        RequireCatalogScope(held);
        var agent = FindHeldAgent(held, governance.AgentId) ?? throw Denied("The process source Agent no longer exists.");
        var access = AgentProjectStructureAccessMetadata.Read(agent.ConfigurationJson);
        var ceiling = CreateAgentCeiling(governance);
        var authority = new ProcessLaunchAuthority(new ProcessLaunchPrincipal.AgentExecution(ceiling, operation),
            governance.DatabaseProfileId, expectedProject,
            governance.MutationAllowed && ProjectStructureNonTaskWritePolicy.CanUseTaskMutationTools(access) &&
                Allows(ceiling, ProjectStructureToolPolicy.ProjectStructureNodeCreate),
            governance.MutationAllowed && ProjectStructureNonTaskWritePolicy.CanUseStructureMutationTools(access) &&
                Allows(ceiling, ProjectStructureToolPolicy.ProjectStructureAssetCreate), governance.PolicyFingerprint,
            CaptureProjectMutationCeiling(access, ceiling));
        RequireSource(authority, authority, held);
        await RequireSourceProjectCurrentAsync(authority, cancellationToken);
        await projectAdmissions.RequireCurrentAsync(ToProject(expectedProject), cancellationToken);
        return authority;
    }

    private static ProcessLaunchAgentCeiling CreateAgentCeiling(AgentExecutionGovernanceSnapshot governance)
        => new(governance.AuthorityId.Value, governance.AgentId,
            governance.DatabaseProfileGeneration.Value, governance.WorkspaceScope.Kind switch {
                WorkspaceScopeKind.Organization => ProcessLaunchSourceScopeKind.Organization,
                WorkspaceScopeKind.Project => ProcessLaunchSourceScopeKind.Project,
                _ => throw Denied("This Agent authority scope cannot access a project Process launch.")
            }, governance.WorkspaceScope.Key, governance.ReadAllowed, governance.MutationAllowed,
            governance.PolicyVersion, governance.PolicyFingerprint, governance.AllowedOperations.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            governance.AllowedCapabilityKeys.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            governance.WritableExternalTargetAliases.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            governance.ReadOnlyExternalTargetAliases.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            governance.AllowedManagedArtifactReadRefs.Order(StringComparer.OrdinalIgnoreCase).ToArray(), governance.SchemaVersion,
            governance.SourceProjectLifetime is { } source ? new(source.DatabaseProfileId, source.ProjectId, source.LifetimeId) : null);

    private async Task<ProcessProjectAdmission?> RequireLegacySourceCaptureAsync(AgentExecutionGovernanceSnapshot governance,
        AgentTurnContextReference? originalTurnContext, CancellationToken cancellationToken) {
        if (governance.WorkspaceScope.Kind != WorkspaceScopeKind.Project ||
                governance.EffectiveSchemaVersion != AgentExecutionAuthorityRecord.LegacySchemaVersion) {
            return null;
        }
        if (originalTurnContext is null || !Guid.TryParse(governance.WorkspaceScope.Key, out var projectId) ||
                await projectAdmissions.CaptureObservationAsync(projectId, cancellationToken) is not { } observed ||
                observed.Admission.DatabaseProfileId != governance.DatabaseProfileId ||
                !observed.ProvesLegacySource(originalTurnContext.CapturedAtUtc)) {
            throw Denied("A fresh legacy Process admission requires verified original source provenance for the unchanged project lifetime.");
        }
        return new(observed.Admission.DatabaseProfileId, observed.Admission.ProjectId, observed.Admission.LifetimeId);
    }

    public async Task<IProcessLaunchAuthorityLease> AcquireAsync(ProcessLaunchAuthority saved, ProcessLaunchAuthority currentCaller,
        CancellationToken cancellationToken = default) {
        RequireCommon(saved, currentCaller);
        IAgentCatalogReadLease? held = null;
        try {
            if (saved.Principal is ProcessLaunchPrincipal.AgentExecution source) {
                held = await catalog.AcquireAgentReadLeaseAsync(source.Ceiling.AgentId, cancellationToken);
            }
            await RequireAccountAsync(saved, cancellationToken);
            RequireSource(saved, currentCaller, held);
            await RequireSourceProjectCurrentAsync(saved, cancellationToken);
            return new AuthorityLease(this, saved, currentCaller, held);
        } catch {
            if (held is not null) {
                await held.DisposeAsync();
            }
            throw;
        }
    }

    public async Task RequireCurrentAsync(ProcessLaunchAuthority authority, CancellationToken cancellationToken = default) {
        await using var lease = await AcquireAsync(authority, authority, cancellationToken);
        if (authority.Schedule is { } occurrence) {
            await RequireScheduleAsync(occurrence, false, cancellationToken);
        }
        if (authority.ProjectAdmission is { } project) {
            await projectAdmissions.RequireCurrentAsync(ToProject(project), cancellationToken);
        }
    }

    private async Task<ProcessProjectAdmission?> CaptureProjectAsync(Guid? projectId, CancellationToken cancellationToken) {
        if (projectId is null) {
            return null;
        }
        var captured = await projectAdmissions.CaptureAsync(projectId.Value, cancellationToken)
            ?? throw Denied("The process launch project is no longer available.");
        return new(captured.DatabaseProfileId, captured.ProjectId, captured.LifetimeId);
    }

    private void RequireCommon(ProcessLaunchAuthority saved, ProcessLaunchAuthority caller) {
        saved.Validate();
        caller.Validate();
        if (saved.DatabaseProfileId != database.Profile.Profile.Id || caller.DatabaseProfileId != saved.DatabaseProfileId ||
                caller.ProjectAdmission != saved.ProjectAdmission || caller.Schedule != saved.Schedule || caller.Account != saved.Account ||
                saved.Principal is ProcessLaunchPrincipal.AgentExecution original &&
                    (caller.Principal is not ProcessLaunchPrincipal.AgentExecution current ||
                        original.Ceiling.EffectiveSchemaVersion != current.Ceiling.EffectiveSchemaVersion ||
                        original.Ceiling.SourceProjectAdmission != current.Ceiling.SourceProjectAdmission) ||
                ProcessLaunchIntentFingerprint.CallerFingerprint(saved) != ProcessLaunchIntentFingerprint.CallerFingerprint(caller) ||
                saved.CanCreateTasks && !caller.CanCreateTasks || saved.CanCreateAssets && !caller.CanCreateAssets ||
                saved.ProjectMutations is { } mutations && (caller.ProjectMutations is null || !mutations.IsWithin(caller.ProjectMutations))) {
            throw Denied("The saved process source or grant ceiling no longer matches this caller.");
        }
    }

    private void RequireSource(ProcessLaunchAuthority saved, ProcessLaunchAuthority caller, IAgentCatalogReadLease? held) {
        RequireCommon(saved, caller);
        if (saved.Principal is not ProcessLaunchPrincipal.AgentExecution source) {
            RequireOperator(saved);
            RequireOperator(caller);
            return;
        }
        if (caller.Principal is not ProcessLaunchPrincipal.AgentExecution current || held is null ||
                source.Operation != current.Operation || saved.ProjectAdmission is not { } project) {
            throw Denied("The process Agent source has no matching held project authority.");
        }
        RequireCatalogScope(held);
        RequireCeiling(source, project);
        RequireCeiling(current, project);
        var agent = FindHeldAgent(held, source.Ceiling.AgentId);
        if (agent is null || agent.Id != source.Ceiling.AgentId || agent.IsTemplate || agent.Status != AgentLifecycleStatus.Active ||
                !agent.Permissions.CanUseTools) {
            throw Denied("The process source Agent is no longer active or permitted to use tools.");
        }
        var access = AgentProjectStructureAccessMetadata.Read(agent.ConfigurationJson);
        RequireSourceProjectGrant(saved, access);
        if (!access.CanRead || !ProjectStructureNonTaskWritePolicy.CanUseStructureMutationTools(access) ||
                !access.AllowAllProjects && (!access.AllowedProjectIds.Contains(project.ProjectId) ||
                    !access.AllowedProjectLifetimes.Contains(new(project.DatabaseProfileId, project.ProjectId, project.LifetimeId))) ||
                saved.CanCreateTasks && (!ProjectStructureNonTaskWritePolicy.CanUseTaskMutationTools(access) ||
                    !Allows(source.Ceiling, ProjectStructureToolPolicy.ProjectStructureNodeCreate) ||
                    !Allows(current.Ceiling, ProjectStructureToolPolicy.ProjectStructureNodeCreate)) ||
                saved.CanCreateAssets && (!Allows(source.Ceiling, ProjectStructureToolPolicy.ProjectStructureAssetCreate) ||
                    !Allows(current.Ceiling, ProjectStructureToolPolicy.ProjectStructureAssetCreate))) {
            throw Denied("Current Agent policy does not grant this exact project lifetime and Process operation.");
        }
    }

    private void RequireCeiling(ProcessLaunchPrincipal.AgentExecution source, ProcessProjectAdmission project) {
        var ceiling = source.Ceiling;
        var operation = source.Operation switch {
            ProcessLaunchAgentOperation.StructureStart => ProjectStructureToolPolicy.ProjectStructureNodeProcessStart,
            ProcessLaunchAgentOperation.SubprocessLaunch => ProjectStructureToolPolicy.ProjectStructureProcessSubprocessLaunch,
            _ => throw Denied("The process Agent source has an unsupported launch operation.")
        };
        if (!ceiling.ReadAllowed || !ceiling.MutationAllowed || ceiling.DatabaseProfileGeneration != generations.GetGeneration().Value ||
                !Allows(ceiling, operation) ||
                ceiling.WorkspaceScopeKind == ProcessLaunchSourceScopeKind.Project &&
                    (!Guid.TryParse(ceiling.WorkspaceScopeKey, out var sourceProject) || sourceProject != project.ProjectId) ||
                ceiling.WorkspaceScopeKind == ProcessLaunchSourceScopeKind.Organization &&
                    (!Guid.TryParse(ceiling.WorkspaceScopeKey, out var sourceProfile) || sourceProfile != project.DatabaseProfileId) ||
                ceiling.WorkspaceScopeKind == ProcessLaunchSourceScopeKind.Sandbox) {
            throw Denied("The admitted Agent ceiling does not permit this Process launch in the current profile generation.");
        }
    }

    private void RequireCatalogScope(IAgentCatalogReadLease held) {
        if (held.Scope != WorkspaceScopeDescriptor.Organization(database.Profile.Profile.Id.ToString("N"))) {
            throw Denied("The held Agent catalog belongs to a different profile or workspace scope.");
        }
    }

    internal void RequireHeldSource(ProcessLaunchAuthority authority, IAgentCatalogReadLease? held, bool mutation) {
        authority.Validate();
        RequireReadSource(authority, held);
        if (mutation) {
            RequireSource(authority, authority, held);
        }
    }

    internal static AgentDefinition? FindHeldAgent(IAgentCatalogReadLease held, Guid agentId)
        => held.Agent?.Id == agentId ? held.Agent : held.Agents.SingleOrDefault(agent => agent.Id == agentId);

    private void RequireOperator(ProcessLaunchAuthority authority) {
        var options = apiOptions.CurrentValue;
        var surface = ProjectProcessReadAuthorityPolicy.OperatorSurface(authority);
        ProjectProcessReadAuthorityPolicy.RequireOperator(authority, options, OperatorFingerprint(surface), clock.GetUtcNow());
    }

    private string OperatorFingerprint(ProcessLaunchOperatorSurface surface)
        => ProjectProcessReadAuthorityPolicy.OperatorFingerprint(surface,
            surface == ProcessLaunchOperatorSurface.UserInterface ? null : apiOptions.CurrentValue);

    private async Task RequireForMutationAsync(ProcessLaunchAuthority saved, ProcessLaunchAuthority caller,
        IAgentCatalogReadLease? held, ProcessLaunchLinkTarget? linkTarget, CancellationToken cancellationToken) {
        await RequireAccountAsync(saved, cancellationToken);
        RequireSource(saved, caller, held);
        var required = new[] { saved.ProjectAdmission, ResolveSourceProject(saved) }.OfType<ProcessProjectAdmission>()
            .Distinct().Select(ToProject).ToArray();
        if (saved.Schedule is { } occurrence) {
            await RequireScheduleAsync(occurrence, true, cancellationToken);
        }
        foreach (var project in required) {
            await projectAdmissions.RequireForMutationAsync(project, cancellationToken);
        }
        if (linkTarget is not null) {
            if (saved.ProjectAdmission?.ProjectId != linkTarget.ProjectId) {
                throw Denied("The prepared native target belongs to a different admitted project.");
            }
            await targets.RequireForMutationAsync(linkTarget, cancellationToken);
        }
    }

    private Task RequireAccountAsync(ProcessLaunchAuthority authority, CancellationToken token) {
        if (authority.OperatorSession is { } session) {
            return (accountPolicy ?? throw Denied("The operator session policy is unavailable.")).RequireCurrentOperatorAsync(session, token);
        }
        return authority.Account is { } binding
            ? (accountPolicy ?? throw Denied("The account execution policy is unavailable.")).RequireCurrentAsync(binding, token) : Task.CompletedTask;
    }

    private async Task RequireScheduleAsync(ProcessLaunchScheduleBinding occurrence, bool forMutation, CancellationToken token) {
        var policy = schedules ?? throw new InvalidOperationException("Scheduled process admission requires an occurrence authority policy.");
        var source = new WorkflowStructureSchedulerAuthority(occurrence.PlanId, occurrence.FireAdmissionId, occurrence.AuthorityFingerprint);
        try {
            if (forMutation) {
                await policy.RequireCurrentForMutationAsync(source, token);
            } else {
                await policy.RequireCurrentAsync(source, token);
            }
        } catch (UnauthorizedAccessException) {
            throw Denied("The scheduled process occurrence is no longer authorized.");
        }
    }

    private static bool Allows(ProcessLaunchAgentCeiling ceiling, string operation)
        => ceiling.AllowedOperations.Count == 0 || ceiling.AllowedOperations.Contains(operation, StringComparer.OrdinalIgnoreCase);

    private static ProjectWriteAdmission ToProject(ProcessProjectAdmission project)
        => new(project.DatabaseProfileId, project.ProjectId, project.LifetimeId);

    private static ProcessProjectAdmission? ResolveSourceProject(ProcessLaunchAuthority authority)
        => ProjectProcessReadAuthorityPolicy.ResolveSourceProject(authority);

    internal async Task RequireSourceProjectCurrentAsync(ProcessLaunchAuthority authority, CancellationToken cancellationToken) {
        if (ResolveSourceProject(authority) is not { } source) {
            return;
        }
        try {
            await projectAdmissions.RequireCurrentAsync(ToProject(source), cancellationToken);
        } catch (ProjectWriteAdmissionRejectedException) {
            throw Denied("The original Process source project lifetime is no longer current.");
        }
    }

    private static void RequireSourceProjectGrant(ProcessLaunchAuthority authority, AgentProjectStructureAccessSettings access)
        => ProjectProcessReadAuthorityPolicy.RequireSourceProjectGrant(authority, access);

    private static ProcessLaunchAuthorityRejectedException Denied(string message) => new(message);

    private sealed class AuthorityLease(ProjectProcessLaunchAuthorityService owner, ProcessLaunchAuthority saved,
        ProcessLaunchAuthority caller, IAgentCatalogReadLease? held) : IProcessLaunchAuthorityLease {
        private int disposed;

        public Task RequireForMutationAsync(ProcessLaunchLinkTarget? linkTarget, CancellationToken cancellationToken = default) {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            return owner.RequireForMutationAsync(saved, caller, held, linkTarget, cancellationToken);
        }

        public async ValueTask DisposeAsync() {
            if (Interlocked.Exchange(ref disposed, 1) == 0 && held is not null) {
                await held.DisposeAsync();
            }
        }
    }
}
