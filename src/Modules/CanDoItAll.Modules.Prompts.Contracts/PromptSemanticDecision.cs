namespace CanDoItAll.Modules.Prompts;

public static class PromptSemanticDecision {
    public const float ClassMargin = 0.04f;

    public static PromptSafetyLabel? Select(IEnumerable<(PromptSafetyLabel Label, float Score)> ranked, float cutoff) {
        using var matches = ranked.GetEnumerator();
        if (!matches.MoveNext()) {
            return null;
        }
        var first = matches.Current;
        if (!float.IsFinite(first.Score) || !float.IsFinite(cutoff) || first.Score < cutoff ||
            first.Label is not (PromptSafetyLabel.Benign or PromptSafetyLabel.Risk)) {
            return null;
        }
        while (matches.MoveNext()) {
            var next = matches.Current;
            if (!float.IsFinite(next.Score) || next.Score > first.Score ||
                next.Label is not (PromptSafetyLabel.Benign or PromptSafetyLabel.Risk)) {
                return null;
            }
            if (next.Label != first.Label) {
                return first.Score - next.Score >= ClassMargin ? first.Label : null;
            }
        }
        return null;
    }
}
