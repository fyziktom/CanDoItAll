using CanDoItAll.AppComponents.Navigation;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Collaboration.Pages;

public sealed record ConversationLocation(Guid? ConversationId = null, Guid? MessageId = null);

public sealed class ConversationLocationCodec : IUrlStateCodec<ConversationLocation> {
    public const string ConversationKey = "conversationId";
    public const string MessageKey = "messageId";
    public IReadOnlyList<string> Keys { get; } = [ConversationKey, MessageKey];

    public ConversationLocation Read(UrlQuery query) => query.GetId(ConversationKey) is { } id
        ? new(id, query.GetId(MessageKey)) : new();

    public void Write(ConversationLocation state, UrlQueryWriter query) {
        query.Id(ConversationKey, state.ConversationId);
        query.Id(MessageKey, state.ConversationId.HasValue ? state.MessageId : null);
    }
}

public partial class PrivateConversationsPage {
    public const string RoutePath = "/conversations";

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.ConversationKey)]
    public string? ConversationIdQuery { get; set; }

    [SupplyParameterFromQuery(Name = ConversationLocationCodec.MessageKey)]
    public string? MessageIdQuery { get; set; }

    [Inject] private IEnumerable<IPrivateConversations> Owners { get; set; } = default!;
    [Inject] private IEnumerable<IConversationAccounts> Accounts { get; set; } = default!;
    [Inject] private IEnumerable<IConversationLinks> Links { get; set; } = default!;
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
        session = new(owner, Accounts.Single(), Links.Single(), Logger, StateHasChanged, (location, mode) => url.Navigate(location, mode),
            route => Navigation.NavigateTo(route),
            () => RefreshPrivateConversations.HasDelegate ? RefreshPrivateConversations.InvokeAsync() : Task.CompletedTask);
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
