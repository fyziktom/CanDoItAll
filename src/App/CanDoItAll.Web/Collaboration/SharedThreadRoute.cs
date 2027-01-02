using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.Collaboration.Pages;
using Microsoft.AspNetCore.WebUtilities;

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

    private SharedThreadRoute(ConversationLocation location) {
        query = new ConversationLocationCodec().Format(location);
    }

    internal static string Path(Guid grant) => $"{Prefix}{grant:D}";

    internal static Guid? FromPath(string? path) =>
        path?.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) == true ? Parse(path[Prefix.Length..]) : null;

    internal static SharedThreadRoute? FromRequest(HttpRequest request) => Read(request.Path, request.Query);

    internal static string SignInAgain(string baseRelativeUri) {
        var location = UrlLocation.Split(baseRelativeUri);
        var target = Read(new("/" + location.Path), new QueryCollection(QueryHelpers.ParseQuery(location.Query)));
        return SignIn(SharedWebAuthentication.LoginPath, target);
    }

    private static SharedThreadRoute? Read(PathString path, IQueryCollection values) {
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
        if (values.Any(pair => pair.Value.Count != 1 || !IsPrivateKey(pair.Key))) {
            return null;
        }
        var conversation = Parse(values[ConversationLocationCodec.ConversationKey].ToString());
        var message = Parse(values[ConversationLocationCodec.MessageKey].ToString());
        if (values.ContainsKey(ConversationLocationCodec.ConversationKey) && conversation is null ||
            values.ContainsKey(ConversationLocationCodec.MessageKey) && (conversation is null || message is null)) {
            return null;
        }
        var query = UrlQuery.FromPairs(values.Select(pair => new UrlQueryPair(pair.Key, pair.Value.ToString())));
        if (!ConversationLocationCodec.TryReadSearch(query, out var search) || conversation is null && search is null) {
            return null;
        }
        return new(new ConversationLocation(conversation, message, Search: search,
            Archived: query.GetFlag(ConversationLocationCodec.ArchiveKey), ListPage: query.GetPage(ConversationLocationCodec.ListKey)));
    }

    private static bool IsPrivateKey(string key) =>
        UrlQuery.KeyEquals(key, ConversationLocationCodec.ArchiveKey) ||
        UrlQuery.KeyEquals(key, ConversationLocationCodec.ListKey) ||
        UrlQuery.KeyEquals(key, ConversationLocationCodec.ConversationKey) ||
        UrlQuery.KeyEquals(key, ConversationLocationCodec.MessageKey) ||
        ConversationLocationCodec.SearchKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

    internal static string SignIn(string loginPath, SharedThreadRoute? target) => loginPath switch {
        SharedWebAuthentication.LoginPath or SharedWebAuthentication.ExternalLoginPath => loginPath + target?.query,
        _ => throw new ArgumentOutOfRangeException(nameof(loginPath))
    };

    internal static string AfterSignIn(HttpRequest request) => FromRequest(request) switch {
        { grant: { } id } => Path(id),
        { } target => PrivateConversationsPage.RoutePath + target.query,
        null => SharedWorkspaceNavigation.HomePath
    };

    private static Guid? Parse(string value) =>
        value.Length == 36 && Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty &&
        string.Equals(id.ToString("D"), value, StringComparison.OrdinalIgnoreCase) ? id : null;
}
