using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Collaboration.UI;
using CanDoItAll.Components.BaseLib;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Collaboration.Pages;

public partial class CollaborationHomePage {
    [SupplyParameterFromQuery(Name = CollaborationUrlCodec.ViewKey)]
    public string? ViewQuery { get; set; }

    [SupplyParameterFromQuery(Name = CollaborationUrlCodec.UnreadKey)]
    public string? UnreadQuery { get; set; }

    [SupplyParameterFromQuery(Name = CollaborationUrlCodec.ThreadKey)]
    public string? ThreadIdQuery { get; set; }

    [SupplyParameterFromQuery(Name = CollaborationUrlCodec.MessageKey)]
    public string? MessageIdQuery { get; set; }

    [Inject]
    private ICollaborationWorkspaceOwner Owner { get; set; } = default!;

    [Inject]
    private IEnumerable<IConversationAccounts> Accounts { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [Inject]
    private NotificationService Notifications { get; set; } = default!;

    [Inject]
    private ILogger<CollaborationWorkspaceSession> Logger { get; set; } = default!;

    private UrlStateBinding<CollaborationUrlState> url = default!;
    private CollaborationWorkspaceSession session = default!;
    private CollaborationChatLinks? chats;
    private readonly CancellationTokenSource lifetime = new();
    private bool interactive;

    protected override void OnInitialized() {
        url = new(Navigation, CollaborationUrlCodec.Instance, null, typeof(CollaborationHomePage));
        session = new(Owner, Logger, StateHasChanged, (route, mode) => url.Navigate(route, mode), route => Navigation.NavigateTo(route), Notify);
    }

    protected override Task OnParametersSetAsync() {
        var change = url.Apply(canonicalize: RendererInfo.IsInteractive);
        return change.IsChanged ? session.ApplyRouteAsync(change.Current) : Task.CompletedTask;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender) {
        if (!firstRender) {
            return;
        }
        interactive = true;
        StateHasChanged();
        if (Accounts.SingleOrDefault() is not { } accounts) {
            return;
        }
        try {
            await accounts.RequireCurrentAsync(lifetime.Token);
            if (!lifetime.IsCancellationRequested) {
                chats = new(PrivateConversationsPage.RoutePath, PrivateConversationsPage.StartAgentChatPath);
                StateHasChanged();
            }
        } catch (UnauthorizedAccessException) {
            // Organizational access does not imply a personal conversation account.
        } catch (OperationCanceledException) when (lifetime.IsCancellationRequested) {
        } catch (Exception exception) {
            Logger.LogWarning("Could not verify conversation shortcuts for Collaboration ({Failure}).", exception.GetType().Name);
        }
    }

    private bool KeepsCollaborationEditor(string target) => Uri.TryCreate(target, UriKind.Absolute, out var destination) &&
        string.Equals(destination.GetLeftPart(UriPartial.Path).TrimEnd('/'), Navigation.ToAbsoluteUri("collaboration").GetLeftPart(UriPartial.Path),
            StringComparison.OrdinalIgnoreCase);

    private void Notify(string message, bool error) {
        if (error) {
            Notifications.Error("Collaboration update failed", message);
        } else {
            Notifications.Success("Collaboration updated", message);
        }
    }

    public void Dispose() {
        lifetime.Cancel();
        lifetime.Dispose();
        session.Dispose();
    }
}
