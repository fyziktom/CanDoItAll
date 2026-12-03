using CanDoItAll.Components.OverlayLib;

namespace CanDoItAll.Editing.UI;

public sealed class NodeSettingsWindowSet<TKey> where TKey : notnull {
    private readonly List<Window> windows = [];

    internal sealed class Window(TKey key, bool onLeft) {
        internal TKey Key { get; } = key;
        internal string Id { get; } = $"node-settings-{Guid.NewGuid():N}";
        internal bool OnLeft { get; } = onLeft;
        internal OverlayWindowState State { get; set; } = new();
    }

    internal IReadOnlyList<Window> Windows => windows;
    internal event Action? Changed;
    internal long FocusVersion { get; private set; }
    internal string? FocusWindowId { get; private set; }
    public int Count => windows.Count;

    public bool Contains(TKey key) => Find(key) is not null;

    public void Open(TKey key) {
        var window = Find(key);
        if (window is null) {
            var leftCount = windows.Count(item => item.OnLeft);
            window = new(key, leftCount < windows.Count - leftCount);
            windows.Add(window);
        } else if (window.State.IsMinimized) {
            window.State = window.State.Clone();
            window.State.IsMinimized = false;
        }
        FocusWindowId = window.Id;
        FocusVersion++;
        Changed?.Invoke();
    }

    public bool Close(TKey key) => Find(key) is { } window && Close(window);

    public void Retain(Func<TKey, bool> exists) {
        if (windows.RemoveAll(window => !exists(window.Key)) > 0) {
            Changed?.Invoke();
        }
    }

    public void Clear() => Retain(_ => false);

    internal bool Close(Window window) {
        if (!windows.Remove(window)) {
            return false;
        }
        FocusWindowId = null;
        FocusVersion++;
        Changed?.Invoke();
        return true;
    }

    private Window? Find(TKey key) =>
        windows.Find(window => EqualityComparer<TKey>.Default.Equals(window.Key, key));
}
