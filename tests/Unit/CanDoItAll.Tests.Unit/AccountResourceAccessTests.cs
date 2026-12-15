using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Tests.Unit;

public sealed class AccountResourceAccessTests {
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
