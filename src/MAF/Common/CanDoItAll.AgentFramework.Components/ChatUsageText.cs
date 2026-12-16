using System.Globalization;

namespace CanDoItAll.AgentFramework.Components;

public static class ChatUsageText {
    public static string Summary(int requests, long? tokens, decimal? knownUsd, int missing) {
        if (requests == 0) {
            return "No recorded usage";
        }
        var price = knownUsd is null || (missing == requests && knownUsd == 0) ? "Price unavailable" : $"USD {knownUsd.Value.ToString("0.00########", CultureInfo.InvariantCulture)}";
        var partial = missing > 0 && (missing < requests || knownUsd > 0) ? $" · {missing} incompletely priced" : string.Empty;
        var count = tokens is null || tokens == 0 && missing == requests ? "Tokens unavailable" : $"{tokens:N0} tokens";
        return $"{count} · {price}{partial}";
    }
}
