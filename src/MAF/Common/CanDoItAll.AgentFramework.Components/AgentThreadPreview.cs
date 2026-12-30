using CanDoItAll.SharedKernel;

namespace CanDoItAll.AgentFramework.Components;

public static class AgentThreadPreview {
    public static string Content(string? text, int messageCount) {
        if (!string.IsNullOrWhiteSpace(text)) {
            return text;
        }
        return messageCount == 0 ? "No messages captured yet." : "Open this thread to read the messages.";
    }

    public static (string Preview, string Tooltip) Inline(string? text, int messageCount, int maxLength) {
        var content = Content(text, messageCount);
        var tooltip = string.Join(' ', content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var preview = tooltip.Length <= maxLength ? tooltip : $"{TextBounds.Prefix(tooltip, maxLength).TrimEnd()}...";
        return (preview, tooltip);
    }
}
