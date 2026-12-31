using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework.Pages.Navigation;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Composition;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Web.Collaboration;

internal enum SharedWorkspacePage { Unavailable, Native, Projects, ProjectStructure, ProjectCalendar, Resources, Directory, WorkforceAssignments, AssignedAgents, WorkflowCatalog, ProcessCatalog }

internal sealed record SharedShellSession(ApiSessionIdentity Account, IReadOnlyList<ShellNavigationItem> Items,
    SharedProjectPortfolio Projects, Func<CancellationToken, Task<int>> ReadPrivateUnread) {
    public event Func<CancellationToken, Task>? Reviewing;

    public async Task ReviewAsync(CancellationToken token) {
        if (Reviewing is { } handler) {
            foreach (Func<CancellationToken, Task> review in handler.GetInvocationList()) {
                token.ThrowIfCancellationRequested();
                await review(token);
            }
        }
    }
}

internal sealed class SharedWorkspaceNavigation : IShellNavigationContributor {
    internal const string HomePath = "/";
    internal const string LegacyPath = "/team";
    internal const string ProjectsPath = "/projects";
    internal const string MembershipsPath = "/team/projects";
    internal const string TransfersPath = "/team/requests";
    internal const string AccountsPath = "/team/accounts";
    internal const string ProcessesPath = "/processes";

    public IEnumerable<ShellNavigationContribution> GetShellNavigationContributions() => [
        new(nameof(SharedWorkspaceNavigation), "/collaboration", new("Conversations", PrivateConversationsPage.RoutePath,
            "chat", "Direct and group conversations with workspace members."), IsSubItem: false),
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
        if (route == PrivateConversationsPage.RoutePath ||
            route.Split('/') is ["", "conversations", "transcript" or "contact" or "workflow-run" or "process-run", var grant] &&
                Guid.TryParseExact(grant, "D", out _)) {
            return SharedConversationAccounts.IsPerson(account) ? SharedWorkspacePage.Native : SharedWorkspacePage.Unavailable;
        }
        if (account.IsAdministrator) {
            return SharedWorkspacePage.Native;
        }
        bool Has(string scope) => account.Scopes.Contains(scope, StringComparer.Ordinal);
        bool CanOperate(AccountResourceKind kind) => AccountResourceAccess.CanOperateAcrossProjects(account.Scopes, kind);
        if (route == ProjectsPath) {
            return Has(ReadProjects) ? SharedWorkspacePage.Projects : SharedWorkspacePage.Unavailable;
        }
        if (route.Split('/') is ["", "projects", var project, var view] && Guid.TryParseExact(project, "D", out _) && Has(ReadProjects)) {
            return view switch {
                "structure" => SharedWorkspacePage.ProjectStructure,
                "calendar" => SharedWorkspacePage.ProjectCalendar,
                "processes" => SharedWorkspacePage.ProcessCatalog,
                _ => SharedWorkspacePage.Unavailable
            };
        }
        if (route.Split('/') is ["", "projects", var owner, "processes", var section] &&
            Guid.TryParseExact(owner, "D", out var projectId) && projectId != Guid.Empty && Has(ReadProjects)) {
            return section switch {
                "workspace" => SharedWorkspacePage.ProcessCatalog,
                "live" when CanOperate(AccountResourceKind.Process) => SharedWorkspacePage.Native,
                _ => SharedWorkspacePage.Unavailable
            };
        }
        if (route == "/prompt-gallery") {
            return Has(ReadPrompts) ? SharedWorkspacePage.Native : SharedWorkspacePage.Unavailable;
        }
        if (route == "/resources") {
            return Has(ReadProjects) ? SharedWorkspacePage.Resources : SharedWorkspacePage.Unavailable;
        }
        if (route is "/agents" or "/chats") {
            return account.CanReadAssignedAgents || Has(ReadLlmChats) ? SharedWorkspacePage.AssignedAgents : SharedWorkspacePage.Unavailable;
        }
        var operations = Has(OperateSharedWorkspace);
        if (route == "/collaboration") {
            return AccountResourceAccess.CanUseOrganizationThreads(account) ? SharedWorkspacePage.Native : SharedWorkspacePage.Unavailable;
        }
        if (route is "" or "/dashboard") {
            return SharedWorkspacePage.Native;
        }
        if (WorkflowsUrlCodec.ForPath(route) is { } workflow) {
            if (CanOperate(AccountResourceKind.Workflow)) {
                return SharedWorkspacePage.Native;
            }
            return (Has(ReadWorkflows) || Has(ReadProjects)) && !workflow.IsNewDraft
                ? SharedWorkspacePage.WorkflowCatalog : SharedWorkspacePage.Unavailable;
        }
        if (route is ProcessesPath or "/processes/workspace" or "/processes/live") {
            if (CanOperate(AccountResourceKind.Process)) {
                return SharedWorkspacePage.Native;
            }
            return route is ProcessesPath or "/processes/workspace" && (Has(ReadProcesses) || Has(ReadProjects)) ? SharedWorkspacePage.ProcessCatalog : SharedWorkspacePage.Unavailable;
        }
        if (route is "/crm-hr" or "/crm-hr/workforce" && Has(DelegateWorkspaceAccess) && !(operations && Has(ReadCrmHr) && Has(WriteCrmHr))) {
            return SharedWorkspacePage.WorkforceAssignments;
        }
        if (route is "/crm-hr" or "/crm-hr/directory" && Has(ReadCrmHr) && !(operations && Has(WriteCrmHr))) {
            return SharedWorkspacePage.Directory;
        }
        var businessPage = route switch {
            "/scheduler" or "/test-lab" => CanOperate(AccountResourceKind.Workflow) && CanOperate(AccountResourceKind.Process),
            "/crm-hr" or "/crm-hr/directory" or "/crm-hr/crm" or "/crm-hr/workforce" or "/crm-hr/recruiting" or
                "/crm-hr/agents" or "/crm-hr/assignments" => Has(ReadCrmHr) && Has(WriteCrmHr),
            _ => false
        };
        return operations && businessPage ? SharedWorkspacePage.Native : SharedWorkspacePage.Unavailable;
    }
}
