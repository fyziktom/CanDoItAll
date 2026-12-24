using CanDoItAll.Modules.Projects;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Editing;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.AspNetCore.Components.Authorization;

namespace CanDoItAll.Web.Api;

internal sealed class WebEditingUiAccess : IEditingUiAccess, IDisposable {
    private readonly WebCurrentPrincipalResolver principals;
    private readonly ICanonicalRuntimeDatabase database;
    private readonly AuthenticationStateProvider authentication;
    private readonly TimeProvider clock;
    private readonly IDatabaseRuntimeState runtimeState;
    private readonly IDatabaseSwitchNotificationService databaseChanges;
    private readonly Dictionary<EditingUiGrant, ITimer?> grants = [];
    private readonly object sync = new();
    private readonly SharedStructureScope? structure;
    private readonly record struct StructureGrant(Guid LifetimeId, ProjectWorkspaceFeatures Features);
    private readonly Dictionary<EditingUiGrant, StructureGrant> projects = [];
    private bool disposed;

    public WebEditingUiAccess(WebCurrentPrincipalResolver principals, ICanonicalRuntimeDatabase database,
        AuthenticationStateProvider authentication, TimeProvider clock, IDatabaseRuntimeState runtimeState,
        IDatabaseSwitchNotificationService databaseChanges, SharedStructureScope? structure = null) {
        this.structure = structure;
        this.principals = principals;
        this.database = database;
        this.authentication = authentication;
        this.clock = clock;
        this.runtimeState = runtimeState;
        this.databaseChanges = databaseChanges;
        authentication.AuthenticationStateChanged += OnAuthenticationChanged;
        databaseChanges.Changed += OnDatabaseChanged;
    }

    public async Task<EditingUiGrant> OpenAsync(EditingTopic topic, CancellationToken cancellationToken) {
        if (topic.Scope != CurrentScope || !IsSupported(topic.Owner)) {
            throw new UnauthorizedAccessException("The editing dataset or owner has changed.");
        }
        var principal = await ResolveAsync(cancellationToken);
        var project = await DemandAsync(principal, topic, write: false, null, cancellationToken);
        var grant = new EditingUiGrant(topic, principal.Stamp, principal.Subject);
        ITimer? expiry = null;
        if (long.TryParse(principal.Principal.FindFirst("exp")?.Value, out var seconds)) {
            var remaining = DateTimeOffset.FromUnixTimeSeconds(seconds) - clock.GetUtcNow();
            expiry = clock.CreateTimer(_ => grant.Revoke(), null, remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
        grant.Disposed += () => {
            lock (sync) {
                projects.Remove(grant);
                if (grants.Remove(grant, out var timer)) {
                    timer?.Dispose();
                }
            }
        };
        try {
            lock (sync) {
                if (disposed) {
                    expiry?.Dispose();
                    throw new ObjectDisposedException(nameof(WebEditingUiAccess));
                }
                grants.Add(grant, expiry);
                if (project is { } opening) {
                    projects.Add(grant, opening);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (topic.Scope != CurrentScope) {
                throw new UnauthorizedAccessException("The editing dataset changed while opening access.");
            }
            return grant;
        } catch {
            grant.Dispose();
            throw;
        }
    }

    public async ValueTask ValidateAsync(EditingUiGrant grant, bool write, CancellationToken cancellationToken) {
        try {
            grant.Lifetime.ThrowIfCancellationRequested();
            if (grant.Topic.Scope != CurrentScope || !IsSupported(grant.Topic.Owner)) {
                throw new UnauthorizedAccessException("The editing dataset or owner has changed.");
            }
            var principal = await ResolveAsync(cancellationToken);
            if (principal.Stamp != grant.PrincipalStamp) {
                throw new UnauthorizedAccessException("Editing access has changed. Reopen this editor.");
            }
            StructureGrant? project;
            lock (sync) {
                if (!grants.ContainsKey(grant)) {
                    throw new UnauthorizedAccessException("This editor belongs to a different session.");
                }
                project = projects.TryGetValue(grant, out var original) ? original : null;
            }
            var current = await DemandAsync(principal, grant.Topic, write, project, cancellationToken);
            if (current != project || grant.Topic.Scope != CurrentScope) {
                throw new UnauthorizedAccessException("The original editing target is no longer available.");
            }
            grant.Lifetime.ThrowIfCancellationRequested();
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception exception) {
            grant.Revoke();
            throw new UnauthorizedAccessException("Editing access changed. Reopen with current access.", exception);
        }
    }

    private async Task<StructureGrant?> DemandAsync(WebCurrentPrincipal principal, EditingTopic topic, bool write,
        StructureGrant? opening, CancellationToken cancellationToken) {
        if (principal.IsLocalOperator) {
            return null;
        }
        try {
            var rule = RuleFor(topic.Owner) ?? throw new UnauthorizedAccessException("Unsupported editor.");
            if (topic.Owner is EditingOwner.ProviderModelReview or EditingOwner.ScheduledModelReview &&
                !principal.Principal.IsInRole(SharedWebAuthentication.AdminRole)) {
                throw new UnauthorizedAccessException("Reviewing models across the workspace requires an administrator.");
            }
            await principals.RequireScopeAsync(principal, rule.Read, rule.Read, cancellationToken);
            if (topic.Owner == EditingOwner.ScheduledModelReview) {
                await principals.RequireScopeAsync(principal, ReadAgents, ReadAgents, cancellationToken);
                await principals.RequireScopeAsync(principal, ReadProcesses, ReadProcesses, cancellationToken);
            }
            if (structure is not null && topic.Owner == EditingOwner.ProjectStructure &&
                !principal.Principal.IsInRole(SharedWebAuthentication.AdminRole)) {
                if (topic.ResourceId is not { } id || id == Guid.Empty) {
                    throw new UnauthorizedAccessException("Open the project before editing its structure.");
                }
                var project = await structure(id, cancellationToken);
                var current = new StructureGrant(project.LifetimeId, project.EffectiveFeatures);
                if (project.Id != id || project.LifetimeId == Guid.Empty || opening is { } previous && previous != current ||
                    write && !current.Features.HasFlag(ProjectWorkspaceFeatures.EditStructure)) {
                    throw new UnauthorizedAccessException("Project access changed. Reopen the project.");
                }
                return current;
            }
            if (write || rule.RequireWriteOnOpen && topic.ResourceId.HasValue) {
                await principals.RequireScopeAsync(principal, rule.Write, rule.Write, cancellationToken);
            }
            return null;
        } catch (WebCurrentPrincipalDeniedException exception) {
            throw new UnauthorizedAccessException("Current native editing access is required.", exception);
        }
    }

    internal readonly record struct EditingRule(string Read, string Write, bool RequireWriteOnOpen = false);

    internal static EditingRule? RuleFor(EditingOwner owner) => owner switch {
        EditingOwner.Project => new(ReadProjects, WriteProjects),
        EditingOwner.ProjectStructure => new(ReadProjects, WriteProjectStructure),
        EditingOwner.WorkflowDefinition or EditingOwner.WorkflowComponent => new(ReadWorkflows, WriteWorkflows),
        EditingOwner.ProcessAuthoring => new(ReadProcesses, WriteProcesses),
        EditingOwner.ScheduledModelReview => new(ReadWorkflows, ReadWorkflows),
        EditingOwner.AgentDefinition or EditingOwner.AgentTeam or EditingOwner.AgentCapability or EditingOwner.ProviderProfile or EditingOwner.ProviderModelReview or
            EditingOwner.SharedProviderSource or EditingOwner.AgentVoiceSettings or EditingOwner.FloatingChatSettings => new(ReadAgents, WriteAgents),
        EditingOwner.AgentVoicePreview => new(ReadAgents, ExecuteAgents),
        EditingOwner.SimpleChatDefinition => new(ReadLlmChats, ManageLlmChats, true),
        EditingOwner.SimpleChatConversation => new(ReadLlmChats, ManageLlmChats),
        EditingOwner.CrmHrParty or EditingOwner.CrmAccountProfile or EditingOwner.CrmHrAffiliations or
            EditingOwner.CrmHrRelationships or EditingOwner.CrmOpportunity or EditingOwner.CrmAccountRecords or
            EditingOwner.CrmWorkforceProfile or EditingOwner.CrmWorkforceRecords or EditingOwner.CrmSkillCatalog or
            EditingOwner.CrmRecruitmentApplication or EditingOwner.CrmRecruitmentInterviews or EditingOwner.CrmRecruitmentTasks or
            EditingOwner.CrmAiStewardProfile or EditingOwner.CrmStaffingRequest or EditingOwner.CrmStaffingRecords or
            EditingOwner.ProjectAssignment or EditingOwner.ProjectAssignmentRecords => new(ReadCrmHr, WriteCrmHr, true),
        _ => null
    };

    private async Task<WebCurrentPrincipal> ResolveAsync(CancellationToken cancellationToken) {
        try {
            return await principals.ResolveAsync(cancellationToken);
        } catch (WebCurrentPrincipalDeniedException exception) {
            throw new UnauthorizedAccessException("Current editing authority is required.", exception);
        }
    }

    private EditingScope CurrentScope {
        get {
            var active = runtimeState.GetSnapshot();
            if (active.ActiveProfileId != database.Profile.Profile.Id || active.Generation != database.Generation ||
                !string.Equals(active.ActiveFingerprint, database.Profile.Profile.Runtime.Fingerprint, StringComparison.Ordinal)) {
                throw new UnauthorizedAccessException("The original web runtime dataset or activation is no longer current.");
            }
            return new(EditingScopeKind.Dataset, database.Profile.Profile.Id, database.Generation);
        }
    }
    private static bool IsSupported(EditingOwner owner) => RuleFor(owner).HasValue;

    private void OnAuthenticationChanged(Task<AuthenticationState> state) {
        EditingUiGrant[] current;
        lock (sync) {
            current = [.. grants.Keys];
        }
        foreach (var grant in current) {
            _ = RevalidateAsync(grant);
        }
    }

    private void OnDatabaseChanged(object? sender, DatabaseProfileChangedNotification notification) {
        EditingUiGrant[] current;
        lock (sync) {
            current = [.. grants.Keys];
        }
        foreach (var grant in current) {
            if (grant.Topic.Scope.Id != notification.CurrentProfileId || grant.Topic.Scope.ActivationGeneration != notification.Generation) {
                grant.Revoke();
            }
        }
    }

    private async Task RevalidateAsync(EditingUiGrant grant) {
        try {
            await ValidateAsync(grant, write: false, CancellationToken.None);
        } catch (UnauthorizedAccessException) {
        }
    }

    public void Dispose() {
        authentication.AuthenticationStateChanged -= OnAuthenticationChanged;
        databaseChanges.Changed -= OnDatabaseChanged;
        KeyValuePair<EditingUiGrant, ITimer?>[] current;
        lock (sync) {
            current = [.. grants];
            grants.Clear();
            disposed = true;
            projects.Clear();
        }
        foreach (var (grant, timer) in current) {
            timer?.Dispose();
            grant.Dispose();
        }
    }
}
