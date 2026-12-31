using System.Text.RegularExpressions;

namespace CanDoItAll.AgentFramework.Models;

public static class OpenAiModelIds
{
    public const string Gpt63Astra = "gpt-6.3-astra";
    public const string Gpt62Astra = "gpt-6.2-astra";
    public const string Gpt62Sol = "gpt-6.2-sol";
    public const string Gpt61Terra = "gpt-6.1-terra";
    public const string GptImage26Sunburst = "gpt-image-2.6-sunburst";
    public const string GptImage26Flare = "gpt-image-2.6-flare";
    public const string DefaultImageModel = GptImage26Sunburst;
    public const string Gpt54Mini = "gpt-5.4-mini";
    public const string GptImage1Mini = "gpt-image-1-mini";
    public const string GptImage2 = "gpt-image-2";
    public const string GptImage25Sunburst = "gpt-image-2.5-sunburst";
    public const string GptImage25Flare = "gpt-image-2.5-flare";
    public const string Gpt6Astra = "gpt-6-astra";
    public const string Gpt61Sol = "gpt-6.1-sol";
    public const string Gpt6Sol = "gpt-6-sol";
    public const string Gpt6Luna = "gpt-6-luna";
    public const string Gpt56 = "gpt-5.6";
    public const string Gpt56Luna = "gpt-5.6-luna";
    public const string Gpt56Terra = "gpt-5.6-terra";
    public const string Gpt56Sol = "gpt-5.6-sol";

    public static IReadOnlyList<string> ImageModels { get; } =
    [
        GptImage26Sunburst,
        GptImage26Flare,
        GptImage25Sunburst,
        GptImage25Flare,
        GptImage2,
        GptImage1Mini
    ];

    public static bool SupportsChatTransport(string model, ProviderTransportKind transport) =>
        OpenAiThinkingEffortModelRegistry.Find(model)?.AllowedTransports.Contains(transport) == true;

    public static bool SupportsExtendedImageQuality(string model) {
        var normalized = NormalizeKnownModelOrSnapshot(model);
        return normalized is GptImage26Sunburst or GptImage26Flare or GptImage25Sunburst or GptImage25Flare;
    }

    public static bool IsPreviousDefaultImageModel(string model) => model is GptImage1Mini or GptImage2;

    public static IReadOnlyList<string> Gpt56Models { get; } =
    [
        Gpt56,
        Gpt56Luna,
        Gpt56Terra,
        Gpt56Sol
    ];

    public static string NormalizeKnownModelOrSnapshot(string? model)
    {
        var normalizedModel = model?.Trim() ?? string.Empty;
        return OpenAiThinkingEffortModelRegistry.Find(normalizedModel)?.Model
            ?? ImageModels.FirstOrDefault(candidate => OpenAiThinkingEffortModelRegistry.MatchesModelOrSnapshot(normalizedModel, candidate))
            ?? normalizedModel;
    }
}

public static class OpenAiModelPricingPolicy
{
    public const int Gpt56LongContextThresholdTokens = 272_000;
    public const int Gpt6LongContextThresholdTokens = 272_000;
}

public static partial class OpenAiModelSuggestions {
    private static readonly HashSet<string> MainModels = new(ManagedSeedProviderFallbacks.OpenAiSuggestedModels, StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\A(?:(?:chat)?gpt-(?:[1-4]o?(?:[.-]|$)|5(?:-|$|\.[0-4](?:[.-]|$)))|o[1-4](?:[.-]|$))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RetiredChatModelFamily();

    public static bool IsRetiredChatModel(string model) => RetiredChatModelFamily().IsMatch(model.Trim());

    public static bool IsMainModel(string model) => MainModels.Contains(model);
}
