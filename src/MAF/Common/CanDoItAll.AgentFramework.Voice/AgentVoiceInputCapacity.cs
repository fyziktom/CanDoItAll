using System.Diagnostics.Metrics;

namespace CanDoItAll.AgentFramework.Voice;

public sealed class AgentVoiceInputCapacity {
    public const int MaximumAudioBytes = 25 * 1024 * 1024;
    public const int MaximumChunks = 12;
    public const int MaximumRequestBytes = MaximumAudioBytes + 64 * 1024;
    private const int MaximumReaders = 8;
    private const int MaximumRetainedBytes = 2 * MaximumAudioBytes;
    private const int MaximumEncodedBytes = 2 * ((MaximumAudioBytes + 2) / 3 + MaximumChunks) * 8;
    private static readonly Meter Meter = new("CanDoItAll.Voice.Input");
    private static readonly UpDownCounter<long> Audio = Meter.CreateUpDownCounter<long>("voice.audio.reserved", "By");
    private static readonly UpDownCounter<long> Encoded = Meter.CreateUpDownCounter<long>("voice.encoded.reserved", "By");
    private readonly Lock gate = new();
    private readonly Dictionary<string, int> readers = new(StringComparer.Ordinal);
    private int count;
    private int audioBytes;
    private int encodedBytes;

    public IDisposable Reserve(string account, int decoded, int encoded) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(decoded);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(encoded);
        lock (gate) {
            var active = readers.GetValueOrDefault(account);
            if (count >= MaximumReaders || active >= MaximumReaders / 2 ||
                decoded > MaximumRetainedBytes - audioBytes || encoded > MaximumEncodedBytes - encodedBytes) {
                throw new AgentVoiceException(AgentVoiceFailureKind.Capacity, "Audio input capacity is exhausted.");
            }
            count++;
            readers[account] = active + 1;
            audioBytes += decoded;
            encodedBytes += encoded;
        }
        Audio.Add(decoded);
        Encoded.Add(encoded);
        return new Reservation(this, account, decoded, encoded);
    }

    private void Release(string account, int decoded, int encoded) {
        lock (gate) {
            if (--readers[account] == 0) {
                readers.Remove(account);
            }
            count--;
            audioBytes -= decoded;
            encodedBytes -= encoded;
        }
        Audio.Add(-decoded);
        Encoded.Add(-encoded);
    }

    private sealed class Reservation(AgentVoiceInputCapacity owner, string account, int decoded, int encoded) : IDisposable {
        private int released;

        public void Dispose() {
            if (Interlocked.Exchange(ref released, 1) == 0) {
                owner.Release(account, decoded, encoded);
            }
        }
    }
}
