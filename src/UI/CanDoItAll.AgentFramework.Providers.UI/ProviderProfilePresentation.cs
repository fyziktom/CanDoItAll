using System.Globalization;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers.UI;

public static class ProviderProfilePresentation {
    internal static string KindLabel(ProviderKind kind) => kind switch {
        ProviderKind.OpenAi => "OpenAI",
        ProviderKind.AzureOpenAi => "Azure OpenAI",
        ProviderKind.ComfyUi => "ComfyUI",
        ProviderKind.VoiceHttp => "Voice HTTP",
        _ => kind.ToString()
    };

    public static (string Text, string Tone) BuildEnabledBadge(ProviderProfile provider) =>
        provider.IsEnabled ? ("Enabled", "success") : ("Disabled", "warning");

    public static string BuildStatusText(ProviderProfile provider) {
        if (provider.Kind == ProviderKind.VoiceHttp) {
            return "Voice HTTP · Test transcription and speech separately in Agents → Voice defaults.";
        }
        var checkedAt = provider.LastCheckedAtUtc is { } time
            ? $" Last checked {time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)}."
            : " Health has not been checked.";
        return $"{KindLabel(provider.Kind)} / {provider.Transport} / {NormalizeHealthStatus(provider.HealthStatus)}.{checkedAt}";
    }

    public static string BuildTreeTooltip(ProviderProfile provider) =>
        $"{provider.Name}. {KindLabel(provider.Kind)}, {provider.Transport}, {provider.GetModelDisplayName(provider.DefaultModel)}. {BuildEnabledBadge(provider).Text}. {NormalizeHealthStatus(provider.HealthStatus)}.";
    private static string NormalizeHealthStatus(string value) => string.IsNullOrWhiteSpace(value) ? "Not checked" : value.Trim();
}
