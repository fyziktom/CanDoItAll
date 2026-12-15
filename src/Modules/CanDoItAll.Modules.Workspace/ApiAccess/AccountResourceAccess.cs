using CanDoItAll.Infrastructure.ControlPlane;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Modules.Workspace.ApiAccess;

public enum ResourceGrantOperation { Add, Replace }

public static class AccountResourceAccess {
    public static bool CanManageAllProjects(IReadOnlyList<string> scopes) =>
        scopes.Contains(OperateAcrossProjects) && scopes.Contains(ReadProjects) && scopes.Contains(WriteProjects);

    public static bool CanUseOrganizationThreads(ApiSessionIdentity account) =>
        account.IsAdministrator || account.UserId is { } id && id != Guid.Empty &&
        account.Scopes.Contains(OperateSharedWorkspace) && CanManageAllProjects(account.Scopes);

    public static bool CanOperateAcrossProjects(IReadOnlyList<string> scopes, AccountResourceKind kind) =>
        kind is AccountResourceKind.Process or AccountResourceKind.Workflow &&
        scopes.Contains(OperateSharedWorkspace) && CanManageAllProjects(scopes) &&
        ModuleRights(scopes, kind).HasFlag(AccountResourceRights.Read | AccountResourceRights.Edit | AccountResourceRights.Execute);

    public static AccountResourceRights ModuleRights(IReadOnlyList<string> scopes, AccountResourceKind kind) {
        var (read, write, execute) = kind switch {
            AccountResourceKind.Agent => (ReadAgents, WriteAgents, ExecuteAgents),
            AccountResourceKind.Process => (ReadProcesses, WriteProcesses, ExecuteProcesses),
            AccountResourceKind.Workflow => (ReadWorkflows, WriteWorkflows, ExecuteWorkflows),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return !scopes.Contains(read) ? AccountResourceRights.None : AccountResourceRights.Read |
            (scopes.Contains(write) ? AccountResourceRights.Edit : 0) | (scopes.Contains(execute) ? AccountResourceRights.Execute : 0) |
            (scopes.Contains(DelegateWorkspaceAccess) ? AccountResourceRights.Delegate : 0);
    }

    public static AccountResourceRights Rights(ApiUserRecord user, Guid profile, AccountResourceKind kind, Guid id) =>
        (user.ResourceGrants.SingleOrDefault(row => row.ProfileId == profile && row.Kind == kind && row.ResourceId == id)?.Rights ?? 0) &
        ModuleRights(user.AllowedScopes, kind);

    public static AccountResourceRights Apply(ResourceGrantOperation operation, AccountResourceRights previous,
        AccountResourceRights requested, AccountResourceRights recipientCeiling, AccountResourceRights? delegated) {
        var next = operation switch {
            ResourceGrantOperation.Add when requested.HasFlag(AccountResourceRights.Read) => previous | requested,
            ResourceGrantOperation.Replace => requested,
            _ => throw new ArgumentException("Choose the access to add.", nameof(requested))
        };
        if (next != AccountResourceRights.None && !next.HasFlag(AccountResourceRights.Read) || (next & ~recipientCeiling) != 0) {
            throw new UnauthorizedAccessException();
        }
        if (delegated is { } ceiling && (!ceiling.HasFlag(AccountResourceRights.Delegate) ||
            (next | previous).HasFlag(AccountResourceRights.Delegate) || ((next | previous) & ~ceiling) != 0)) {
            throw new UnauthorizedAccessException();
        }
        return next;
    }
}
