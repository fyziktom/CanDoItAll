using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Collaboration.UI;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Collaboration.Pages;

public sealed record ConversationSummaryDestination(Guid ProjectId, Guid LifetimeId, Guid? ParentId = null);

public sealed record ConversationLocation(Guid? ConversationId = null, Guid? MessageId = null,
    ConversationSummaryDestination? SummaryDestination = null, bool StartWithAgents = false,
    ConversationSearchLocation? Search = null, bool Archived = false, int ListPage = 1);

public sealed record ConversationSearchLocation(string Filter, ConversationTagMatch Match, ConversationResultTab Tab,
    int MessagePage = 1, int ChatPage = 1);

public sealed class ConversationLocationCodec : IUrlStateCodec<ConversationLocation> {
    public const string NewKey = "new";
    public const string AgentMode = "agents";
    public const string ConversationKey = "conversationId";
    public const string MessageKey = "messageId";
    public const string SummaryProjectKey = "summaryProject";
    public const string SummaryLifetimeKey = "summaryLifetime";
    public const string SummaryParentKey = "summaryParent";
    public const string FilterKey = "tagFilter";
    public const string MatchKey = "tagMatch";
    public const string TabKey = "tagTab";
    public const string MessagesKey = "messagePage";
    public const string ChatsKey = "chatPage";
    public const string ArchiveKey = "archived";
    public const string ListKey = "inboxPage";
    public static readonly IReadOnlyList<string> SearchKeys = [FilterKey, MatchKey, TabKey, MessagesKey, ChatsKey];
    private static readonly UrlTokenMap<ConversationTagMatch> Matches = new((ConversationTagMatch.All, "all"), (ConversationTagMatch.Any, "any"));
    private static readonly UrlTokenMap<ConversationResultTab> Tabs = new((ConversationResultTab.Chats, "chats"), (ConversationResultTab.Messages, "messages"));
    public IReadOnlyList<string> Keys { get; } = [NewKey, ConversationKey, MessageKey, SummaryProjectKey, SummaryLifetimeKey, SummaryParentKey, ArchiveKey, ListKey, .. SearchKeys];

    public static bool TryReadSearch(UrlQuery query, out ConversationSearchLocation? search) {
        search = null;
        if (!SearchKeys.Any(query.Contains)) {
            return true;
        }
        if (SearchKeys.Any(key => query.GetAll(key).Count > 1) ||
            query.Get(FilterKey) is not { Length: >= 32 and <= 4096 } filter ||
            filter.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) ||
            query.GetToken(MatchKey, Matches) is not { } match || query.GetToken(TabKey, Tabs) is not { } tab) {
            return false;
        }
        int? Page(string key) => query.Contains(key) ? query.GetNumber(key, 1, UrlQueryReader.MaximumPage) : 1;
        if (Page(MessagesKey) is not { } messages || Page(ChatsKey) is not { } chats) {
            return false;
        }
        search = new(filter, match, tab, messages, chats);
        return true;
    }

    public ConversationLocation Read(UrlQuery query) {
        var id = query.GetId(ConversationKey);
        var parent = query.GetId(SummaryParentKey);
        ConversationSummaryDestination? destination = null;
        if (query.GetAll(SummaryProjectKey).Count == 1 && query.GetId(SummaryProjectKey) is { } project &&
            query.GetAll(SummaryLifetimeKey).Count == 1 && query.GetId(SummaryLifetimeKey) is { } lifetime &&
            query.GetAll(SummaryParentKey).Count == (parent.HasValue ? 1 : 0)) {
            destination = new(project, lifetime, parent);
        }
        TryReadSearch(query, out var search);
        return new(id, id.HasValue ? query.GetId(MessageKey) : null, destination,
            query.GetAll(NewKey) is [AgentMode], search, query.GetFlag(ArchiveKey), query.GetPage(ListKey));
    }

    public void Write(ConversationLocation state, UrlQueryWriter query) {
        query.Text(NewKey, state.StartWithAgents ? AgentMode : null);
        query.Id(ConversationKey, state.ConversationId);
        query.Id(MessageKey, state.ConversationId.HasValue ? state.MessageId : null);
        query.Id(SummaryProjectKey, state.SummaryDestination?.ProjectId);
        query.Id(SummaryLifetimeKey, state.SummaryDestination?.LifetimeId);
        query.Id(SummaryParentKey, state.SummaryDestination?.ParentId);
        query.Flag(ArchiveKey, state.Archived);
        query.Page(ListKey, state.ListPage);
        if (state.Search is { } search) {
            query.Text(FilterKey, search.Filter);
            query.Token<ConversationTagMatch>(MatchKey, search.Match, Matches);
            query.Token<ConversationResultTab>(TabKey, search.Tab, Tabs);
            query.Page(MessagesKey, search.MessagePage);
            query.Page(ChatsKey, search.ChatPage);
        }
    }
}

public partial class PrivateConversationsPage {
    public const string RoutePath = "/conversations";
    public const string StartAgentChatPath = RoutePath + "?" + ConversationLocationCodec.NewKey + "=" + ConversationLocationCodec.AgentMode;

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.NewKey)]
    public string? NewQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.ConversationKey)]
    public string? ConversationIdQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.MessageKey)]
    public string? MessageIdQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.FilterKey)]
    public string? TagFilterQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.MatchKey)]
    public string? TagMatchQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.TabKey)]
    public string? TagTabQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.MessagesKey)]
    public string? MessagePageQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.ChatsKey)]
    public string? ChatPageQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.ArchiveKey)]
    public string? ArchivedQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.ListKey)]
    public string? InboxPageQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.SummaryProjectKey)]
    public string? SummaryProjectQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.SummaryLifetimeKey)]
    public string? SummaryLifetimeQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.SummaryParentKey)]
    public string? SummaryParentQuery { get; set; }

    [Inject] private IEnumerable<IPrivateConversations> Owners { get; set; } = default!;
    [Inject] private IEnumerable<IConversationAccounts> Accounts { get; set; } = default!;
    [Inject] private IEnumerable<IConversationLinks> Links { get; set; } = default!;
    [Inject] private IEnumerable<IConversationAgentDirectory> Directories { get; set; } = default!;
    [Inject] private IEnumerable<IConversationRounds> Rounds { get; set; } = default!;
    [Inject] private IEnumerable<ConversationSearchScope> SearchScopes { get; set; } = default!;
    [Inject] private IEnumerable<IConversationSearchPolicy> SearchPolicies { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private ILogger<PrivateConversationSession> Logger { get; set; } = default!;

    [CascadingParameter(Name = "RefreshPrivateConversations")]
    private EventCallback RefreshPrivateConversations { get; set; }

    private UrlStateBinding<ConversationLocation> url = default!;
    private PrivateConversationSession? session;
    private PeriodicTimer? timer;
    private Task? polling;
    private bool interactive;

    protected override void OnInitialized() {
        if (Owners.SingleOrDefault() is not { } owner) {
            return;
        }
        url = new(Navigation, new ConversationLocationCodec(), null, typeof(PrivateConversationsPage));
        session = new(owner, Accounts.Single(), Links.Single(), Logger, StateHasChanged, (location, mode) => {
                if (RendererInfo.IsInteractive) {
                    url.Navigate(location, mode);
                }
            },
            route => Navigation.NavigateTo(route),
            () => RefreshPrivateConversations.HasDelegate ? RefreshPrivateConversations.InvokeAsync() : Task.CompletedTask,
            SearchScopes.Single().Protection, SearchPolicies.SingleOrDefault(), Directories.SingleOrDefault(), Rounds.SingleOrDefault());
    }

    protected override Task OnParametersSetAsync() {
        if (session is null) {
            return Task.CompletedTask;
        }
        var change = url.Apply(canonicalize: RendererInfo.IsInteractive);
        return change.IsChanged ? session.ApplyAsync(change.Current) : Task.CompletedTask;
    }

    protected override void OnAfterRender(bool firstRender) {
        if (firstRender && session is not null) {
            interactive = true;
            timer = new(TimeSpan.FromSeconds(5));
            polling = PollAsync(timer, session);
            StateHasChanged();
        }
    }

    private async Task PollAsync(PeriodicTimer clock, PrivateConversationSession current) {
        while (await clock.WaitForNextTickAsync()) {
            await InvokeAsync(current.PollAsync);
        }
    }

    private bool KeepsEditor(string destination) =>
        Uri.TryCreate(destination, UriKind.Absolute, out var uri) &&
        string.Equals(uri.GetLeftPart(UriPartial.Path).TrimEnd('/'), Navigation.ToAbsoluteUri(RoutePath).GetLeftPart(UriPartial.Path), StringComparison.OrdinalIgnoreCase);

    public async ValueTask DisposeAsync() {
        timer?.Dispose();
        session?.Dispose();
        if (polling is not null) {
            await polling;
        }
    }
}
