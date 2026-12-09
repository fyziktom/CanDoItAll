using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Collaboration;

internal enum SharedWorkspacePage { Dashboard, Projects, Transfers, Accounts }

internal static class SharedWorkspaceNavigation {
    internal const string HomePath = "/";
    internal const string LegacyPath = "/team";
    internal const string ProjectsPath = "/projects";
    internal const string TransfersPath = "/team/requests";
    internal const string AccountsPath = "/team/accounts";

    private static readonly (SharedWorkspacePage Page, ShellNavigationItem Item)[] Entries = [
        (SharedWorkspacePage.Dashboard, new("Dashboard", HomePath, "dashboard", "Your shared workspace.")),
        (SharedWorkspacePage.Projects, new("Projects", ProjectsPath, "folder_open", "Projects you can open with your team.")),
        (SharedWorkspacePage.Transfers, new("Transfer requests", TransfersPath, "move_to_inbox", "Tickets, submissions and reviews.")),
        (SharedWorkspacePage.Accounts, new("User accounts", AccountsPath, "manage_accounts", "Manage shared workspace accounts."))
    ];

    internal static SharedWorkspacePage? Match(PathString path) {
        var route = path.Value?.TrimEnd('/');
        if (string.IsNullOrEmpty(route) || string.Equals(route, "/dashboard", StringComparison.OrdinalIgnoreCase)) {
            return SharedWorkspacePage.Dashboard;
        }
        foreach (var (page, item) in Entries) {
            if (string.Equals(item.Route, route, StringComparison.OrdinalIgnoreCase)) {
                return page;
            }
        }
        return null;
    }

    internal static bool CanOpen(SharedWorkspacePage page, ApiSessionIdentity account, bool transfersEnabled) => page switch {
        SharedWorkspacePage.Dashboard or SharedWorkspacePage.Projects => true,
        SharedWorkspacePage.Transfers => transfersEnabled && SharedProjectWebSession.TransferAccess(account) is { CanIssue: true } or { MaySubmit: true },
        SharedWorkspacePage.Accounts => account.IsAdministrator,
        _ => false
    };

    internal static IReadOnlyList<ShellNavigationItem> Items(ApiSessionIdentity account, bool transfersEnabled) =>
        Entries.Where(entry => CanOpen(entry.Page, account, transfersEnabled)).Select(entry => entry.Item).ToArray();

    internal static ShellNavigationItem Item(SharedWorkspacePage page) => Entries.Single(entry => entry.Page == page).Item;
}
