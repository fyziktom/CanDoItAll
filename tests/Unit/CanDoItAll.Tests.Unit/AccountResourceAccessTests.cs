using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Tests.Unit;

public sealed class AccountResourceAccessTests {
    private const AccountResourceRights Chat = AccountResourceRights.Read | AccountResourceRights.Execute;
    private const AccountResourceRights Lead = Chat | AccountResourceRights.Edit | AccountResourceRights.Delegate;

    [Fact]
    public void Workspace_grants_require_explicit_consent_and_match_only_the_assigned_agent_and_profile() {
        var requested = new AccountResourceGrant(Guid.NewGuid(), AccountResourceKind.Agent, Guid.NewGuid(), Chat);
        Assert.Throws<UnauthorizedAccessException>(() =>
            AccountResourceAccess.ChangeGrant(requested, null, ResourceGrantOperation.Replace, 0, Lead, false));
        var saved = AccountResourceAccess.ChangeGrant(requested, null, ResourceGrantOperation.Replace, 0, Lead, true)!;
        Assert.Equal(Chat, saved.WorkspaceRights);
        Assert.Equal(Chat, AccountResourceAccess.Effective(saved, 0, saved.ProfileId));
        Assert.Equal(AccountResourceRights.None, AccountResourceAccess.Effective(saved, 0, Guid.NewGuid()));
        Assert.Equal(AccountResourceRights.None, AccountResourceAccess.Effective(saved, 0, null));
        Assert.Equal(AccountResourceRights.None, AccountResourceAccess.Effective(requested, 0, requested.ProfileId));
        Assert.Null(AccountResourceAccess.ChangeGrant(requested with { Rights = 0 }, saved, ResourceGrantOperation.Replace, 0, Lead, false));
    }

    [Fact]
    public void Workspace_authorization_never_grants_delegation_or_exceeds_the_managers_own_rights() {
        var requested = new AccountResourceGrant(Guid.NewGuid(), AccountResourceKind.Agent, Guid.NewGuid(), Chat);
        foreach (var missing in new[] { AccountResourceRights.Execute, AccountResourceRights.Read, AccountResourceRights.Delegate }) {
            Assert.Throws<UnauthorizedAccessException>(() =>
                AccountResourceAccess.ChangeGrant(requested, null, ResourceGrantOperation.Add, 0, Lead & ~missing, true));
        }
        Assert.Throws<UnauthorizedAccessException>(() =>
            AccountResourceAccess.ChangeGrant(requested with { Rights = Lead }, null, ResourceGrantOperation.Add, 0, null, true));
        Assert.Throws<UnauthorizedAccessException>(() =>
            AccountResourceAccess.ChangeGrant(requested with { Kind = AccountResourceKind.Process }, null, ResourceGrantOperation.Add, 0, Lead, true));
        Assert.False((requested with { WorkspaceRights = AccountResourceRights.Edit }).IsValid);
        Assert.False((requested with { Rights = Lead, WorkspaceRights = Lead }).IsValid);
        Assert.False((requested with { Kind = AccountResourceKind.Workflow, WorkspaceRights = Chat }).IsValid);
    }

    [Fact]
    public void Adding_workspace_execute_cannot_reinstate_a_revoked_module_read_or_activate_an_old_edit_grant() {
        var requested = new AccountResourceGrant(Guid.NewGuid(), AccountResourceKind.Agent, Guid.NewGuid(), Chat);
        var saved = AccountResourceAccess.ChangeGrant(requested, null, ResourceGrantOperation.Add, AccountResourceRights.Read, Lead, true)!;
        Assert.Equal(AccountResourceRights.Execute, saved.WorkspaceRights);
        Assert.Equal(Chat, AccountResourceAccess.Effective(saved, AccountResourceRights.Read, saved.ProfileId));
        Assert.Equal(AccountResourceRights.None, AccountResourceAccess.Effective(saved, 0, saved.ProfileId));
        Assert.Equal(AccountResourceRights.Read, AccountResourceAccess.Effective(saved, AccountResourceRights.Read, null));
        var stale = requested with { Rights = AccountResourceRights.Read | AccountResourceRights.Edit };
        Assert.Throws<UnauthorizedAccessException>(() =>
            AccountResourceAccess.ChangeGrant(requested, stale, ResourceGrantOperation.Add, 0, Lead, true));
    }

    [Fact]
    public void Batch_preserves_explicit_workspace_rights_and_does_not_duplicate_module_rights() {
        var requested = new AccountResourceGrant(Guid.NewGuid(), AccountResourceKind.Agent, Guid.NewGuid(), Chat);
        var prior = requested with { WorkspaceRights = Chat };
        var added = requested with { Rights = AccountResourceRights.Read | AccountResourceRights.Edit };
        var saved = AccountResourceAccess.ChangeGrant(added, prior, ResourceGrantOperation.Add, 0, Lead, true)!;
        Assert.Equal(Chat | AccountResourceRights.Edit, saved.WorkspaceRights);
        Assert.Equal(saved.Rights, saved.WorkspaceRights);
        var module = AccountResourceAccess.ChangeGrant(added, prior, ResourceGrantOperation.Add, Lead, Lead, true)!;
        Assert.Equal(AccountResourceRights.None, module.WorkspaceRights);
        Assert.Equal(AccountResourceRights.None, AccountResourceAccess.Effective(module, 0, module.ProfileId));
    }

    [Fact]
    public void Organization_threads_require_the_complete_operator_role_or_administrator() {
        string[] rights = [OperateSharedWorkspace, OperateAcrossProjects, ReadProjects, WriteProjects];
        var user = new ApiSessionIdentity(Guid.NewGuid(), "lead", "Team lead", false, rights);
        Assert.True(AccountResourceAccess.CanUseOrganizationThreads(user));
        foreach (var excluded in rights) {
            Assert.False(AccountResourceAccess.CanUseOrganizationThreads(user with { Scopes = rights.Where(item => item != excluded).ToArray() }));
        }
        Assert.False(AccountResourceAccess.CanUseOrganizationThreads(user with { UserId = null }));
        Assert.False(AccountResourceAccess.CanUseOrganizationThreads(user with { UserId = Guid.Empty }));
        Assert.True(AccountResourceAccess.CanUseOrganizationThreads(new(null, "admin", "Administrator", true, [])));
    }

    [Theory]
    [InlineData(AccountResourceKind.Process, ReadProcesses, WriteProcesses, ExecuteProcesses)]
    [InlineData(AccountResourceKind.Workflow, ReadWorkflows, WriteWorkflows, ExecuteWorkflows)]
    public void Operating_an_automation_across_projects_needs_each_explicit_grant(AccountResourceKind kind, string read, string write, string execute) {
        string[] required = [OperateSharedWorkspace, OperateAcrossProjects, ReadProjects, WriteProjects, read, write, execute];
        Assert.True(AccountResourceAccess.CanOperateAcrossProjects(required, kind));
        foreach (var removed in required) {
            Assert.False(AccountResourceAccess.CanOperateAcrossProjects(required.Where(scope => scope != removed).ToArray(), kind));
        }
        var other = kind == AccountResourceKind.Workflow ? AccountResourceKind.Process : AccountResourceKind.Workflow;
        Assert.False(AccountResourceAccess.CanOperateAcrossProjects(required, other));
        Assert.False(AccountResourceAccess.CanOperateAcrossProjects([.. required, ReadAgents, WriteAgents, ExecuteAgents], AccountResourceKind.Agent));
    }

    [Fact]
    public void Batch_only_adds_and_individual_replacement_cannot_remove_a_non_delegable_right() {
        const AccountResourceRights original = AccountResourceRights.Read | AccountResourceRights.Edit;
        const AccountResourceRights requested = AccountResourceRights.Read | AccountResourceRights.Execute;
        const AccountResourceRights ceiling = original | requested;
        const AccountResourceRights fullDelegation = ceiling | AccountResourceRights.Delegate;
        Assert.Equal(ceiling, AccountResourceAccess.Apply(ResourceGrantOperation.Add, original, requested, ceiling, fullDelegation));
        Assert.Throws<UnauthorizedAccessException>(() => AccountResourceAccess.Apply(ResourceGrantOperation.Replace, original, requested, ceiling, requested | AccountResourceRights.Delegate));
        Assert.Equal(requested, AccountResourceAccess.Apply(ResourceGrantOperation.Replace, original, requested, ceiling, fullDelegation));
    }
}
