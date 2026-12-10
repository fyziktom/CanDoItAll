using CanDoItAll.Modules.AgentFramework.Pages.Navigation;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Composition;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Web.Collaboration;

internal enum SharedWorkspacePage { Unavailable, Native, Dashboard, Projects, WorkflowCatalog, ProcessCatalog }

internal sealed record SharedShellSession(ApiSessionIdentity Account, IReadOnlyList<ShellNavigationItem> Items);

internal sealed class SharedWorkspaceNavigation : IShellNavigationContributor {
    internal const string HomePath = "/";
    internal const string LegacyPath = "/team";
    internal const string ProjectsPath = "/projects";
    internal const string MembershipsPath = "/team/projects";
    internal const string TransfersPath = "/team/requests";
    internal const string AccountsPath = "/team/accounts";
    internal const string ProcessesPath = "/processes";

    public IEnumerable<ShellNavigationContribution> GetShellNavigationContributions() => [
        new(nameof(SharedWorkspaceNavigation), "/settings", new("Project access", MembershipsPath, "group", "Manage project membership and access to linked data."), Order: 10),
        new(nameof(SharedWorkspaceNavigation), "/settings", new("Transfer requests", TransfersPath, "move_to_inbox", "Tickets, submissions and reviews."), Order: 20),
        new(nameof(SharedWorkspaceNavigation), "/settings", new("User accounts", AccountsPath, "manage_accounts", "Manage shared workspace accounts."), Order: 30)
    ];

    internal static IReadOnlyList<ShellNavigationItem> Items(ApiSessionIdentity account, bool transfersEnabled,
        IEnumerable<IShellNavigationContributor> contributors) => ShellNavigation.GetItems(0, contributors)
        .Where(item => Resolve(item.Route, account, transfersEnabled) != SharedWorkspacePage.Unavailable).ToArray();

    // Both callers resolve an actual Blazor page before applying this policy. Unreviewed pages are administrator-only.
    internal static SharedWorkspacePage Resolve(string path, ApiSessionIdentity account, bool transfersEnabled) {
        var route = path.TrimEnd('/').ToLowerInvariant();
        if (route == TransfersPath) {
            var transfer = SharedProjectWebSession.TransferAccess(account);
            return transfersEnabled && (transfer.CanIssue || transfer.MaySubmit) ? SharedWorkspacePage.Native : SharedWorkspacePage.Unavailable;
        }
        if (route == LegacyPath) {
            return SharedWorkspacePage.Unavailable;
        }
        if (account.IsAdministrator) {
            return SharedWorkspacePage.Native;
        }
        if (route == ProjectsPath) {
            return SharedWorkspacePage.Projects;
        }
        bool Has(string scope) => account.Scopes.Contains(scope, StringComparer.Ordinal);
        var operations = Has(OperateSharedWorkspace);
        bool CanOperate(string read, string write, string execute) => operations && Has(read) && Has(write) && Has(execute);
        if (route is "" or "/dashboard") {
            return CanOperate(ReadWorkflows, WriteWorkflows, ExecuteWorkflows) && CanOperate(ReadProcesses, WriteProcesses, ExecuteProcesses) &&
                CanOperate(ReadAgents, WriteAgents, ExecuteAgents) ? SharedWorkspacePage.Native : SharedWorkspacePage.Dashboard;
        }
        if (WorkflowsUrlCodec.ForPath(route) is { } workflow) {
            if (CanOperate(ReadWorkflows, WriteWorkflows, ExecuteWorkflows)) {
                return SharedWorkspacePage.Native;
            }
            return Has(ReadWorkflows) && !workflow.IsNewDraft
                ? SharedWorkspacePage.WorkflowCatalog : SharedWorkspacePage.Unavailable;
        }
        if (route is ProcessesPath or "/processes/workspace" or "/processes/live") {
            if (CanOperate(ReadProcesses, WriteProcesses, ExecuteProcesses)) {
                return SharedWorkspacePage.Native;
            }
            return route == ProcessesPath && Has(ReadProcesses) ? SharedWorkspacePage.ProcessCatalog : SharedWorkspacePage.Unavailable;
        }
        var businessPage = route switch {
            "/collaboration" or "/resources" => true,
            "/scheduler" or "/test-lab" => CanOperate(ReadWorkflows, WriteWorkflows, ExecuteWorkflows) && CanOperate(ReadProcesses, WriteProcesses, ExecuteProcesses),
            "/agents" or "/chats" => Has(ReadAgents) && Has(WriteAgents) && Has(ExecuteAgents),
            "/crm-hr" or "/crm-hr/directory" or "/crm-hr/crm" or "/crm-hr/workforce" or "/crm-hr/recruiting" or
                "/crm-hr/agents" or "/crm-hr/assignments" => Has(ReadCrmHr) && Has(WriteCrmHr),
            "/prompt-gallery" => Has(ReadPrompts) && Has(WritePrompts),
            _ => false
        };
        return operations && businessPage ? SharedWorkspacePage.Native : SharedWorkspacePage.Unavailable;
    }
}
