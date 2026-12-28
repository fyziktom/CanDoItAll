using CanDoItAll.Components.OverlayLib;
using CanDoItAll.Conversations.Components.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Conversations.Shell;

public partial class ConversationShellHost
{
    [Parameter] public IReadOnlyList<IConversationShellContributor>? Sources { get; set; }

    private static readonly (ConversationCatalogKindFilter Value, string Label, string Icon)[] KindFilters =
    [
        (ConversationCatalogKindFilter.All, "All", "forum"),
        (ConversationCatalogKindFilter.Agents, "Agents", "smart_toy"),
        (ConversationCatalogKindFilter.Chats, "Chats", "chat")
    ];

    private readonly CancellationTokenSource lifetime = new();
    private CancellationToken lifetimeToken;
    private readonly Dictionary<ConversationShellWindowKey, OverlayWindowState> windowStates = [];
    private IReadOnlyList<IConversationShellContributor> contributors = [];
    private ConversationShellState state = new(
        false,
        ConversationCatalogKindFilter.All,
        ConversationCatalogLifecycle.Available,
        null);
    private OverlayWindowState catalogWindowState = new() { IsVisible = true };
    private string searchText = string.Empty;
    private bool attached;
    private bool isInitializing;
    private bool isRefreshing;
    private string refreshFailure = string.Empty;
    private int disposed;

    internal Task Initialization { get; private set; } = Task.CompletedTask;

    private int SelectedLifecycleIndex
        => state.Lifecycle == ConversationCatalogLifecycle.Active ? 1 : 0;

    private IReadOnlyList<ConversationParticipantCompactItemPresentation> AvailableItems
        => ContributorSnapshots
            .SelectMany(snapshot => snapshot.Snapshot.Available)
            .Where(item => MatchesKind(item.Kind))
            .Where(item => MatchesSearch(item.Presentation.Participant.SearchText))
            .OrderBy(item => item.Presentation.Participant.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Presentation)
            .ToArray();

    private IReadOnlyList<ConversationActiveItemPresentation> ActiveItems
        => ContributorSnapshots
            .SelectMany(snapshot => snapshot.Snapshot.Active)
            .Where(item => MatchesKind(item.Kind))
            .Where(item => MatchesSearch(item.Presentation.DisplayName))
            .OrderBy(item => item.Presentation.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Presentation)
            .ToArray();

    private IReadOnlyList<PresentationBadge> VisibleStatusBadges
        => state.KindFilter switch
        {
            ConversationCatalogKindFilter.Agents => ContributorSnapshots
                .Where(snapshot => snapshot.Kind == ConversationParticipantKind.Agent)
                .SelectMany(snapshot => snapshot.Snapshot.StatusBadges)
                .ToArray(),
            ConversationCatalogKindFilter.Chats => ContributorSnapshots
                .Where(snapshot => snapshot.Kind == ConversationParticipantKind.Chat)
                .SelectMany(snapshot => snapshot.Snapshot.StatusBadges)
                .ToArray(),
            _ => []
        };

    private IReadOnlyList<string> VisibleFailureMessages
        => ContributorSnapshots
            .Where(snapshot => MatchesKind(snapshot.Kind))
            .Select(snapshot => snapshot.Snapshot.FailureMessage)
            .Where(message => !string.IsNullOrWhiteSpace(message))
            .Select(message => message!)
            .ToArray();

    private IEnumerable<ConversationShellWindowDescriptor> RenderedWindows =>
        ContributorSnapshots.SelectMany(source => source.Snapshot.Windows)
            .Where(window => window.KeepContentMounted || state.IsOpen(window.Key))
            .OrderBy(window => window.Key.SourceId, StringComparer.Ordinal)
            .ThenBy(window => window.Key.WindowId, StringComparer.Ordinal);

    private IReadOnlyList<(string SourceId, ConversationParticipantKind Kind, ConversationShellContributorSnapshot Snapshot)> ContributorSnapshots
        => contributors.Select(item => (item.SourceId, item.Kind, item.Snapshot())).ToArray();

    private async Task RefreshAsync(IEnumerable<Func<CancellationToken, Task>> sources) {
        if (isRefreshing || Volatile.Read(ref disposed) != 0) {
            return;
        }
        isRefreshing = true;
        refreshFailure = string.Empty;
        try {
            foreach (var refresh in sources) {
                if (lifetimeToken.IsCancellationRequested) {
                    break;
                }
                try {
                    await refresh(lifetimeToken);
                } catch (OperationCanceledException) when (lifetimeToken.IsCancellationRequested) {
                    break;
                } catch (Exception exception) {
                    refreshFailure = "Some conversations could not be refreshed. Try again.";
                    Logger.LogWarning("Conversation catalog refresh failed with {FailureType}.", exception.GetType().Name);
                }
            }
        } finally {
            isRefreshing = false;
        }
    }

    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || Volatile.Read(ref disposed) != 0)
        {
            return Task.CompletedTask;
        }

        contributors = (Sources ?? Contributors)
            .OrderBy(item => item.Kind)
            .ThenBy(item => item.SourceId, StringComparer.Ordinal)
            .ToArray();
        ValidateContributors(contributors);
        Coordinator.Changed += HandleShellChanged;
        foreach (var contributor in contributors)
        {
            contributor.Changed += HandleContributorChanged;
        }

        attached = true;
        state = Coordinator.Snapshot();
        lifetimeToken = lifetime.Token;
        Initialization = InitializeContributorsAsync();
        return Task.CompletedTask;
    }

    private async Task InitializeContributorsAsync() {
        isInitializing = true;
        await RenderIfAliveAsync();
        foreach (var contributor in contributors) {
            if (Volatile.Read(ref disposed) != 0 || lifetimeToken.IsCancellationRequested) {
                return;
            }
            try {
                await contributor.InitializeAsync(lifetimeToken);
            } catch (OperationCanceledException) when (lifetimeToken.IsCancellationRequested) {
                return;
            } catch (Exception exception) {
                if (Volatile.Read(ref disposed) == 0) {
                    Logger.LogError(
                        exception,
                        "Unable to initialize conversation shell contributor. SourceId={SourceId} FailureType={FailureType}.",
                        contributor.SourceId,
                        exception.GetType().Name);
                }
            }
        }

        if (Volatile.Read(ref disposed) == 0) {
            isInitializing = false;
            await RenderIfAliveAsync();
        }
    }

    private Task HandleLifecycleChangedAsync(int selectedIndex)
    {
        Coordinator.ShowCatalog(
            state.KindFilter,
            selectedIndex == 1
                ? ConversationCatalogLifecycle.Active
                : ConversationCatalogLifecycle.Available);
        return Task.CompletedTask;
    }

    private void ChangeKindFilter(ConversationCatalogKindFilter kindFilter)
        => Coordinator.ShowCatalog(kindFilter, state.Lifecycle);

    private Task HandleSearchChangedAsync(string? value)
    {
        searchText = value?.Trim() ?? string.Empty;
        return Task.CompletedTask;
    }

    private Task HandleCatalogWindowStateChangedAsync(OverlayWindowState value)
    {
        catalogWindowState = OverlayWindowState.Normalize(value);
        if (!catalogWindowState.IsVisible)
        {
            Coordinator.HideCatalog();
        }

        return Task.CompletedTask;
    }

    private OverlayWindowState ResolveCatalogWindowState()
    {
        catalogWindowState = OverlayWindowState.Normalize(catalogWindowState);
        catalogWindowState.IsVisible = true;
        return catalogWindowState;
    }

    private string ResolvePlacement(ConversationShellWindowDescriptor window) =>
        state.WindowSlots.GetValueOrDefault(window.Key) == 1 ? "top-center" : window.DefaultPlacement;

    private OverlayWindowState ResolveWindowState(ConversationShellWindowDescriptor window) {
        var geometry = OverlayWindowState.Normalize(windowStates.GetValueOrDefault(window.Key));
        geometry.IsVisible = state.WindowSlots.TryGetValue(window.Key, out var slot);
        if (slot >= 2 && !geometry.HasCustomGeometry) {
            const int cascadeSteps = 8;
            var step = (slot - 2) % cascadeSteps + 1;
            geometry.Left = 16 + 56 * step;
            geometry.Top = 16 + 48 * step;
        }
        windowStates[window.Key] = geometry;
        return geometry;
    }

    private Task HandleWindowStateChangedAsync(
        ConversationShellWindowDescriptor window,
        OverlayWindowState value) {
        if (!state.IsOpen(window.Key)) {
            return Task.CompletedTask;
        }

        if (!value.IsVisible) {
            return ResolveContributor(window.Key.SourceId).HandleWindowCloseAsync(window.Key.WindowId, lifetimeToken);
        }

        windowStates[window.Key] = OverlayWindowState.Normalize(value);
        return Task.CompletedTask;
    }

    private async Task HandleParticipantDoubleClickedAsync(ConversationPresentationKey key)
    {
        var participant = ResolveParticipant(key);
        var action = participant.Presentation.Actions.FirstOrDefault(item => !item.IsDisabled);
        if (action is null)
        {
            return;
        }

        await ResolveContributor(participant.SourceId).HandleParticipantActionAsync(
            new(key, action.Key),
            lifetimeToken);
    }

    private Task HandleParticipantActionAsync(ParticipantActionRequest request)
    {
        var participant = ResolveParticipant(request.ParticipantKey);
        return ResolveContributor(participant.SourceId).HandleParticipantActionAsync(request, lifetimeToken);
    }

    private Task HandleActiveActionAsync(ConversationActionRequest request)
    {
        var activeItem = ResolveActiveItem(request.ItemKey);
        return ResolveContributor(activeItem.SourceId).HandleActiveActionAsync(request, lifetimeToken);
    }

    private ConversationShellParticipant ResolveParticipant(ConversationPresentationKey key)
        => ContributorSnapshots
            .SelectMany(snapshot => snapshot.Snapshot.Available)
            .SingleOrDefault(item => item.Presentation.Participant.Key == key)
            ?? throw new InvalidOperationException($"Conversation participant '{key.Value}' is not available.");

    private ConversationShellActiveItem ResolveActiveItem(ConversationPresentationKey key)
        => ContributorSnapshots
            .SelectMany(snapshot => snapshot.Snapshot.Active)
            .SingleOrDefault(item => item.Presentation.Key == key)
            ?? throw new InvalidOperationException($"Active conversation '{key.Value}' is not available.");

    private IConversationShellContributor ResolveContributor(string sourceId)
        => contributors.Single(item => string.Equals(item.SourceId, sourceId, StringComparison.Ordinal));

    private bool ShowKindFilter(ConversationCatalogKindFilter filter) => Sources is null || filter switch {
        ConversationCatalogKindFilter.All => true,
        ConversationCatalogKindFilter.Agents => Sources.Any(source => source.Kind == ConversationParticipantKind.Agent),
        ConversationCatalogKindFilter.Chats => Sources.Any(source => source.Kind == ConversationParticipantKind.Chat),
        _ => false
    };

    private bool MatchesKind(ConversationParticipantKind kind)
        => state.KindFilter switch
        {
            ConversationCatalogKindFilter.All => true,
            ConversationCatalogKindFilter.Agents => kind == ConversationParticipantKind.Agent,
            ConversationCatalogKindFilter.Chats => kind == ConversationParticipantKind.Chat,
            _ => throw new ArgumentOutOfRangeException(nameof(state.KindFilter), state.KindFilter, "Unknown conversation kind filter.")
        };

    private bool MatchesSearch(string value)
        => string.IsNullOrWhiteSpace(searchText) ||
           value.Contains(searchText, StringComparison.OrdinalIgnoreCase);

    private void HandleShellChanged(object? sender, EventArgs eventArgs)
        => _ = RenderIfAliveAsync(refreshState: true);

    private void HandleContributorChanged(object? sender, EventArgs eventArgs)
        => _ = RenderIfAliveAsync(changed: sender as IConversationShellContributor);

    private void RetireMissingWindows(IConversationShellContributor source) {
        var known = windowStates.Keys.Where(key => key.SourceId == source.SourceId).ToArray();
        if (known.Length == 0) {
            return;
        }

        var live = source.Snapshot().Windows.Select(window => window.Key).ToHashSet();
        foreach (var key in known) {
            if (!live.Contains(key)) {
                windowStates.Remove(key);
                Coordinator.ClearFocusedWindow(key.SourceId, key.WindowId);
            }
        }
    }

    private async Task RenderIfAliveAsync(bool refreshState = false, IConversationShellContributor? changed = null) {
        if (Volatile.Read(ref disposed) != 0) {
            return;
        }
        try {
            await InvokeAsync(() => {
                if (Volatile.Read(ref disposed) != 0) {
                    return;
                }
                if (changed is not null) {
                    RetireMissingWindows(changed);
                }
                if (refreshState) {
                    var next = Coordinator.Snapshot();
                    if (next.FocusGeneration != state.FocusGeneration && next.FocusedWindow is { } focused &&
                        windowStates.TryGetValue(focused, out var current)) {
                        var restored = OverlayWindowState.Normalize(current);
                        restored.IsMinimized = false;
                        windowStates[focused] = restored;
                    }
                    state = next;
                }
                StateHasChanged();
            });
        } catch (Exception exception) {
            if (Volatile.Read(ref disposed) == 0) {
                Logger.LogError(exception, "Unable to update conversation shell. FailureType={FailureType}.", exception.GetType().Name);
            }
        }
    }

    private static void ValidateContributors(IReadOnlyList<IConversationShellContributor> items)
    {
        var duplicate = items
            .GroupBy(item => item.SourceId, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Conversation contributor source id '{duplicate.Key}' is registered more than once.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        if (attached)
        {
            Coordinator.Changed -= HandleShellChanged;
            foreach (var contributor in contributors)
            {
                contributor.Changed -= HandleContributorChanged;
            }
        }

        await lifetime.CancelAsync();
        _ = ReleaseLifetimeAsync();
    }

    private async Task ReleaseLifetimeAsync() {
        try {
            await Initialization;
        } catch (Exception exception) {
            Logger.LogError(exception, "Conversation shell initialization failed during shutdown. FailureType={FailureType}.", exception.GetType().Name);
        } finally {
            lifetime.Dispose();
        }
    }
}
