using CanDoItAll.AppComponents.Navigation;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Collaboration.Pages;

public sealed record ConversationSummaryDestination(Guid ProjectId, Guid LifetimeId, Guid? ParentId = null);

public sealed record ConversationLocation(Guid? ConversationId = null, Guid? MessageId = null,
    ConversationSummaryDestination? SummaryDestination = null, bool StartWithAgents = false);

public sealed class ConversationLocationCodec : IUrlStateCodec<ConversationLocation> {
    public const string NewKey = "new";
    public const string AgentMode = "agents";
    public const string ConversationKey = "conversationId";
    public const string MessageKey = "messageId";
    public const string SummaryProjectKey = "summaryProject";
    public const string SummaryLifetimeKey = "summaryLifetime";
    public const string SummaryParentKey = "summaryParent";
    public IReadOnlyList<string> Keys { get; } = [NewKey, ConversationKey, MessageKey, SummaryProjectKey, SummaryLifetimeKey, SummaryParentKey];

    public ConversationLocation Read(UrlQuery query) {
        var id = query.GetId(ConversationKey);
        var parent = query.GetId(SummaryParentKey);
        ConversationSummaryDestination? destination = null;
        if (query.GetAll(SummaryProjectKey).Count == 1 && query.GetId(SummaryProjectKey) is { } project &&
            query.GetAll(SummaryLifetimeKey).Count == 1 && query.GetId(SummaryLifetimeKey) is { } lifetime &&
            query.GetAll(SummaryParentKey).Count == (parent.HasValue ? 1 : 0)) {
            destination = new(project, lifetime, parent);
        }
        return new(id, id.HasValue ? query.GetId(MessageKey) : null, destination,
            query.GetAll(NewKey) is [AgentMode]);
    }

    public void Write(ConversationLocation state, UrlQueryWriter query) {
        query.Text(NewKey, state.StartWithAgents ? AgentMode : null);
        query.Id(ConversationKey, state.ConversationId);
        query.Id(MessageKey, state.ConversationId.HasValue ? state.MessageId : null);
        query.Id(SummaryProjectKey, state.SummaryDestination?.ProjectId);
        query.Id(SummaryLifetimeKey, state.SummaryDestination?.LifetimeId);
        query.Id(SummaryParentKey, state.SummaryDestination?.ParentId);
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
            Directories.SingleOrDefault(), Rounds.SingleOrDefault());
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
