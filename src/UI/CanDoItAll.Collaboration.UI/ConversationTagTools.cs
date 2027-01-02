using CanDoItAll.Modules.Collaboration;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Collaboration.UI;

public sealed record ConversationTagTools(int DefaultCount, RenderFragment<ConversationTagSelection> Assistant);

public sealed record ConversationTagSelection(ConversationMembershipKey Membership, ConversationEntry Last, int Count,
    bool Disabled, EventCallback<IReadOnlyList<string>> Apply, EventCallback<bool> BusyChanged);

public sealed class ConversationTagDraft {
    public IReadOnlyList<string> Selected { get; private set; } = [];
    public string Pending { get; set; } = string.Empty;
    public bool HasValue => Selected.Count > 0 || !string.IsNullOrWhiteSpace(Pending);
    private const string InvalidLabel = "Check the tag length and remove any control characters.";
    private static readonly string LimitReached = $"Select up to {ConversationLimits.TagBatch} tags. Remove a tag to make room.";
    private string? error;
    private bool OverLimit => Selected.Count >= ConversationLimits.TagBatch && !string.IsNullOrWhiteSpace(Pending)
        && Combine([Pending]).Length > ConversationLimits.TagBatch;
    public bool CanSubmit => HasValue && !OverLimit;
    public string? Error => OverLimit ? LimitReached : error;

    public void Replace(IReadOnlyList<string> values) {
        Selected = values;
        error = null;
    }

    public void Toggle(string tag) {
        if (Selected.Contains(tag, StringComparer.OrdinalIgnoreCase)) {
            Replace(Selected.Where(item => !string.Equals(item, tag, StringComparison.OrdinalIgnoreCase)).ToArray());
        } else {
            Add([tag]);
        }
    }

    public bool Commit() => Add([Pending], clearPending: true);

    public bool Add(IReadOnlyList<string> values, bool clearPending = false) {
        var next = Combine(values);
        if (next.Length > ConversationLimits.TagBatch) {
            error = LimitReached;
            return false;
        }
        if (next.Any(tag => tag.Length > ConversationLimits.Tag || tag.Any(char.IsControl))) {
            error = InvalidLabel;
            return false;
        }
        Replace(next);
        if (clearPending) {
            Pending = string.Empty;
        }
        return true;
    }

    private string[] Combine(IEnumerable<string> values) => Selected.Concat(values
            .Select(value => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Normalize())
            .Where(value => value.Length > 0))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
