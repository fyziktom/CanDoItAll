namespace CanDoItAll.Conversations.Shell;

public sealed class ConversationShellCoordinator : IConversationShellCoordinator
{
    private readonly object gate = new();
    private ConversationShellState state = new(
        false,
        ConversationCatalogKindFilter.All,
        ConversationCatalogLifecycle.Available,
        null);

    public event EventHandler? Changed;

    public ConversationShellState Snapshot()
    {
        lock (gate)
        {
            return state;
        }
    }

    public void ShowCatalog(
        ConversationCatalogKindFilter kindFilter = ConversationCatalogKindFilter.All,
        ConversationCatalogLifecycle lifecycle = ConversationCatalogLifecycle.Available)
    {
        lock (gate)
        {
            state = state with
            {
                IsCatalogVisible = true,
                KindFilter = kindFilter,
                Lifecycle = lifecycle
            };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void HideCatalog()
    {
        lock (gate)
        {
            state = state with { IsCatalogVisible = false };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void FocusWindow(string sourceId, string windowId) {
        var key = new ConversationShellWindowKey(sourceId, windowId);
        lock (gate) {
            var slots = state.WindowSlots;
            if (!slots.ContainsKey(key)) {
                var occupied = slots.Values.ToHashSet();
                var slot = 0;
                while (occupied.Contains(slot)) {
                    slot++;
                }
                slots = slots.Add(key, slot);
            }

            state = state with {
                WindowSlots = slots,
                FocusedWindow = key,
                FocusGeneration = checked(state.FocusGeneration + 1)
            };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearFocusedWindow(string sourceId, string windowId) {
        var key = new ConversationShellWindowKey(sourceId, windowId);
        lock (gate) {
            if (!state.IsOpen(key)) {
                return;
            }

            state = state with {
                WindowSlots = state.WindowSlots.Remove(key),
                FocusedWindow = state.FocusedWindow == key ? null : state.FocusedWindow
            };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
