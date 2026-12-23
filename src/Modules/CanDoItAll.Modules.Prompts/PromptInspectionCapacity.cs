namespace CanDoItAll.Modules.Prompts;

internal sealed class PromptInspectionCapacity {
    private const int MaximumInspections = 64;
    private const int MaximumBackground = 16;
    private const int MaximumObserveOnly = 8;
    private const int MaximumTextBytes = 4 * 1024 * 1024;

    private readonly Lock gate = new();
    private int active;
    private int background;
    private int observers;
    private int textBytes;

    public IDisposable? TryReserve(int characters, bool isBackground, bool observeOnly) {
        ArgumentOutOfRangeException.ThrowIfNegative(characters);
        lock (gate) {
            if (active >= MaximumInspections || isBackground && background >= MaximumBackground ||
                observeOnly && observers >= MaximumObserveOnly || characters > (MaximumTextBytes - textBytes) / sizeof(char)) {
                return null;
            }
            var bytes = characters * sizeof(char);
            var backgroundCount = isBackground ? 1 : 0;
            var observerCount = observeOnly ? 1 : 0;
            active++;
            background += backgroundCount;
            observers += observerCount;
            textBytes += bytes;
            return new Reservation(this, bytes, backgroundCount, observerCount);
        }
    }

    private sealed class Reservation(PromptInspectionCapacity owner, int bytes, int backgroundCount, int observerCount) : IDisposable {
        private bool released;

        public void Dispose() {
            lock (owner.gate) {
                if (released) {
                    return;
                }
                released = true;
                owner.active--;
                owner.background -= backgroundCount;
                owner.observers -= observerCount;
                owner.textBytes -= bytes;
            }
        }
    }
}
