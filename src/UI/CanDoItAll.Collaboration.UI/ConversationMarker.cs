namespace CanDoItAll.Collaboration.UI;

internal sealed record ConversationMarker(string Tag, string Label, string Icon) {
    public static readonly IReadOnlyList<ConversationMarker> Presets = [
        new("marker:thumbsup", "Approved", "thumb_up"),
        new("marker:question", "Question", "help"),
        new("marker:flag", "Follow up", "flag"),
        new("priority:1", "Urgent", "priority_high"),
        new("progress:1", "In progress", "timelapse"),
        new("progress:done", "Done", "check_circle")
    ];

    public static ConversationMarker? From(string? tag) =>
        Presets.FirstOrDefault(item => string.Equals(item.Tag, tag, StringComparison.OrdinalIgnoreCase));
}
