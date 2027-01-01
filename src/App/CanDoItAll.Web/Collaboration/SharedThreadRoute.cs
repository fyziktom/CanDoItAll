using CanDoItAll.Modules.Collaboration.Pages;

namespace CanDoItAll.Web.Collaboration;

public sealed class SharedThreadRoute {
    private const string QueryKey = "threadShare";
    private const string Prefix = PrivateConversationsPage.RoutePath + "/shared/";
    private readonly Guid? grant;
    private readonly string query;

    private SharedThreadRoute(Guid grantId) {
        grant = grantId;
        query = $"?{QueryKey}={grantId:D}";
    }

    private SharedThreadRoute(Guid conversationId, Guid? messageId) {
        query = $"?{ConversationLocationCodec.ConversationKey}={conversationId:D}";
        if (messageId.HasValue) {
            query += $"&{ConversationLocationCodec.MessageKey}={messageId:D}";
        }
    }

    internal static string Path(Guid grant) => $"{Prefix}{grant:D}";

    internal static Guid? FromPath(string? path) =>
        path?.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) == true ? Parse(path[Prefix.Length..]) : null;

    internal static SharedThreadRoute? FromRequest(HttpRequest request) {
        var path = request.Path;
        var values = request.Query;
        if (FromPath(path.Value) is { } grantId) {
            return values.Count == 0 ? new(grantId) : null;
        }
        var login = path == SharedWebAuthentication.LoginPath || path == SharedWebAuthentication.ExternalLoginPath;
        if (login && values.Count == 1 && Parse(values[QueryKey].ToString()) is { } grant) {
            return new(grant);
        }
        if (!login && path != PrivateConversationsPage.RoutePath && path != PrivateConversationsPage.RoutePath + "/") {
            return null;
        }
        if (Parse(values[ConversationLocationCodec.ConversationKey].ToString()) is not { } conversation) {
            return null;
        }
        if (values.Count == 1) {
            return new(conversation, null);
        }
        return values.Count == 2 && Parse(values[ConversationLocationCodec.MessageKey].ToString()) is { } message
            ? new(conversation, message) : null;
    }

    internal static string SignIn(string loginPath, SharedThreadRoute? target) => loginPath + target?.query;

    internal static string AfterSignIn(HttpRequest request) => FromRequest(request) switch {
        { grant: { } id } => Path(id),
        { } target => PrivateConversationsPage.RoutePath + target.query,
        null => SharedWorkspaceNavigation.HomePath
    };

    private static Guid? Parse(string value) =>
        value.Length == 36 && Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty &&
        string.Equals(id.ToString("D"), value, StringComparison.OrdinalIgnoreCase) ? id : null;
}
