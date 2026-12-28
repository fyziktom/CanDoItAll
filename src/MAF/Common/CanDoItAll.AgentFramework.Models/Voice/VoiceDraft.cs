namespace CanDoItAll.AgentFramework.Models;

public readonly record struct VoiceDraft(long Version, bool WasEmpty) {
    public static VoiceDraft Capture(string text, int attachments, long version) =>
        new(version, text.Length == 0 && attachments == 0);

    public bool CanSend(string current, int attachments, long version) =>
        WasEmpty && Version == version && current.Length == 0 && attachments == 0;

    public (string Text, bool Send) Append(string current, int attachments, long version, string transcript) {
        if (string.IsNullOrWhiteSpace(transcript)) {
            return (current, false);
        }
        return (current.Length == 0 ? transcript.Trim() : $"{current.TrimEnd()} {transcript.Trim()}",
            CanSend(current, attachments, version));
    }
}
