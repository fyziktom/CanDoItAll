namespace CanDoItAll.AppComponents;

public sealed class WorkbenchDraftSlot(Func<string, Task> updateTitle, Action<Uri>? move = null) : IDisposable {
    private object? draft;
    private bool retired;

    public string? Title { get; private set; }
    public Func<bool>? CanLeave { get; set; }

    public T? Read<T>() where T : class => (T?)draft;

    public void Store<T>(T value) where T : class {
        if (!retired) {
            draft = value;
        }
    }

    public void Clear() => draft = null;

    public void MoveTo(Uri destination) {
        if (!retired) {
            move?.Invoke(destination);
        }
    }

    public async Task SetTitleAsync(string title) {
        if (retired || string.IsNullOrWhiteSpace(title) || Title == title) {
            return;
        }
        Title = title;
        await updateTitle(title);
    }

    public void Dispose() {
        retired = true;
        CanLeave = null;
        Clear();
    }
}
