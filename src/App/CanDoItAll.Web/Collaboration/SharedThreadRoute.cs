using CanDoItAll.Modules.Collaboration.Pages;

namespace CanDoItAll.Web.Collaboration;

internal static class SharedThreadRoute {
    private const string QueryKey = "threadShare";
    private const string Prefix = PrivateConversationsPage.RoutePath + "/shared/";

    internal static string Path(Guid grant) => $"{Prefix}{grant:D}";

    internal static Guid? FromPath(string? path) =>
        path?.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) == true ? Parse(path[Prefix.Length..]) : null;

    internal static Guid? FromRequest(HttpRequest request) => Parse(request.Query[QueryKey].ToString());

    internal static string SignIn(string loginPath, Guid? grant) => grant.HasValue ? $"{loginPath}?{QueryKey}={grant:D}" : loginPath;

    internal static string AfterSignIn(HttpRequest request) =>
        FromRequest(request) is { } grant ? Path(grant) : SharedWorkspaceNavigation.HomePath;

    private static Guid? Parse(string value) =>
        value.Length == 36 && Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty &&
        string.Equals(id.ToString("D"), value, StringComparison.OrdinalIgnoreCase) ? id : null;
}
