using System.Text.Json;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

internal static class ConversationTagSuggestions {
    private const int MaxLabels = 5;
    private const int MaxLength = 32;
    private const string Invalid = "Expected up to five short topic tags. Review the AI response or enter tags manually.";
    internal static readonly string Instructions =
        $"Suggest 2 to {MaxLabels} distinct topics people would search for in this selection. Use one if little is said. " +
        $"Prefer single nouns or technical terms. Allow two words only for established names. Limit each to {MaxLength} characters. " +
        "Preserve accents. Skip greetings, names of people, sentences, commands, hashtags and status markers. Do not invent topics.";

    internal static string[] Candidates(ConversationReviewSource source, IReadOnlyList<string> known) {
        var text = source.Text.Replace(ConversationReviewSource.UploadPlaceholder, " ", StringComparison.Ordinal).Normalize();
        return known.Where(label => IsLabel(label) && ContainsTerm(text, label))
            .OrderByDescending(label => label.Length).Take(6).ToArray();
    }

    private static bool ContainsTerm(string text, string label) {
        var index = text.IndexOf(label, StringComparison.OrdinalIgnoreCase);
        while (index >= 0) {
            var end = index + label.Length;
            if ((index == 0 || !char.IsLetterOrDigit(text[index - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]))) {
                return true;
            }
            index = text.IndexOf(label, end, StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    internal static string[] Parse(string response, string[]? candidates = null) {
        var text = response.Trim();
        if (text.StartsWith("```json", StringComparison.OrdinalIgnoreCase) && text.EndsWith("```", StringComparison.Ordinal) && text.Length > 10) {
            text = text[7..^3].Trim();
        }
        try {
            using var json = JsonDocument.Parse(text, new() { AllowDuplicateProperties = false, MaxDepth = 3 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 1 ||
                !root.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Array ||
                tags.GetArrayLength() is < 1 or > MaxLabels) {
                throw new ConversationRejectedException(Invalid);
            }
            return Validate(tags.EnumerateArray().Select(tag => tag.GetString()), candidates);
        } catch (Exception error) when (error is JsonException or InvalidOperationException) {
            throw new ConversationRejectedException(Invalid);
        }
    }

    internal static string[] ParseAgent(string response) =>
        Validate(response.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), null);

    private static string[] Validate(IEnumerable<string?> labels, string[]? candidates) {
        var result = new List<string>();
        foreach (var label in labels) {
            var value = label?.Trim().TrimStart('#').TrimStart().Normalize();
            if (value is null || !IsLabel(value)) {
                throw new ConversationRejectedException(Invalid);
            }
            if (!result.Contains(value, StringComparer.OrdinalIgnoreCase)) {
                result.Add(candidates?.FirstOrDefault(candidate => candidate.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? value);
            }
        }
        return result.Count is >= 1 and <= MaxLabels ? result.ToArray() : throw new ConversationRejectedException(Invalid);
    }

    private static bool IsLabel(string label) =>
        label.Length is >= 1 and <= MaxLength && label[^1] != '.' && label.Any(char.IsLetter) && label.Count(c => c == ' ') <= 1 &&
        label.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '+' or '#' or '/');
}
