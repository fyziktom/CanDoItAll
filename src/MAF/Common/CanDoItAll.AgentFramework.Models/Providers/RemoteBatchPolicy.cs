using System.Text;

namespace CanDoItAll.AgentFramework.Models;

public static class RemoteBatchPolicy {
    public const int MaximumItems = 128;
    public const int MinimumOutputTokens = 16;
    public const int MaximumOutputTokens = 4096;
    public const int MaximumTextLength = 65536;
    public const int MaximumInstructionLength = 4096;
    public const int MaximumInputBytes = 16 * 1024 * 1024;
    public const string PriceRevision = "openai-text-usd-2026-12-21";

    private sealed record Rates(decimal Input, decimal? Cached, decimal Output);
    private sealed record Entry(string Model, string Snapshot, int Window, Rates Standard, Rates Batch);

    private static readonly Entry[] Catalog = [
        new(OpenAiModelIds.Gpt54Mini, "gpt-5.4-mini-2026-03-17", 400000,
            new(0.75m, 0.075m, 4.50m), new(0.375m, 0.0375m, 2.25m)),
        new("gpt-5.4-nano", "gpt-5.4-nano-2026-03-17", 400000,
            new(0.20m, 0.02m, 1.25m), new(0.10m, 0.01m, 0.625m)),
        new("gpt-4.1-mini", "gpt-4.1-mini-2025-04-14", 1047576,
            new(0.40m, 0.10m, 1.60m), new(0.20m, null, 0.80m)),
        new("gpt-4o-mini", "gpt-4o-mini-2024-07-18", 128000,
            new(0.15m, 0.075m, 0.60m), new(0.075m, null, 0.30m))
    ];

    public static bool Supports(ProviderProfile profile, string model) =>
        profile is { IsEnabled: true, Kind: ProviderKind.OpenAi, Purpose: ProviderProfilePurpose.Chat,
            IsSourceManaged: false, CredentialBinding: null, FeatureConstraints: null, ModelSelectionConstraint: null,
            NetworkAccessPolicy: ProviderNetworkAccessPolicy.Default, Transport: ProviderTransportKind.Responses or ProviderTransportKind.ChatCompletions } &&
        profile.Id != Guid.Empty && !string.IsNullOrWhiteSpace(profile.ApiKeyEnvironmentVariable) &&
        profile.ConnectorPluginKey is "" or ProviderProfile.OpenAiConnectorKey &&
        profile.BaseUrl?.Trim().TrimEnd('/') is "https://api.openai.com" or "https://api.openai.com/v1" &&
        Find(model) is not null && (profile.DefaultModel == model || profile.SuggestedModels.Contains(model, StringComparer.Ordinal)) &&
        DecisionModelPolicy.SupportsChat(profile, model);

    public static bool MatchesResponseModel(string requested, string reported) =>
        Find(requested) is { } entry && (requested == reported || requested == entry.Model && reported == entry.Snapshot);

    public static int MaximumInputTokens(string text, string? instruction) =>
        ValidateText(text, instruction, Catalog.Max(entry => entry.Window));

    public static int MaximumInputTokens(string model, string text, string? instruction) =>
        ValidateText(text, instruction, Find(model)?.Window ?? throw new ArgumentException("Unsupported model.", nameof(model)));

    public static decimal? MaximumCostUsd(ProviderProfile profile, string model, int maxInputTokens, int maxOutputTokens) =>
        Maximum(profile, model, maxInputTokens, maxOutputTokens, batch: true);

    public static decimal? MaximumSynchronousCostUsd(ProviderProfile profile, string model, int maxInputTokens, int maxOutputTokens) =>
        Maximum(profile, model, maxInputTokens, maxOutputTokens, batch: false);

    public static decimal? ActualSynchronousCostUsd(ProviderProfile profile, string model, int inputTokens, int cachedInputTokens, int outputTokens) =>
        Actual(profile, model, inputTokens, cachedInputTokens, outputTokens, batch: false);

    public static decimal? ActualCostUsd(ProviderProfile profile, string model, int inputTokens, int cachedInputTokens, int outputTokens) =>
        Actual(profile, model, inputTokens, cachedInputTokens, outputTokens, batch: true);

    private static Entry? Find(string model) => Catalog.FirstOrDefault(entry => model == entry.Model || model == entry.Snapshot);

    private static int ValidateText(string text, string? instruction, int window) {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaximumTextLength || instruction?.Length > MaximumInstructionLength ||
            Encoding.UTF8.GetByteCount(text) + Encoding.UTF8.GetByteCount(instruction ?? string.Empty) >= window) {
            throw new ArgumentException("Text exceeds the supported input or is empty.", nameof(text));
        }
        // The provider does not specify a fixed token overhead for server-side framing.
        return window;
    }

    private static decimal? Maximum(ProviderProfile profile, string model, int input, int output, bool batch) {
        if (!Supports(profile, model) || Find(model) is not { } entry || input < 1 ||
            output is < MinimumOutputTokens or > MaximumOutputTokens) {
            return null;
        }
        var prices = batch ? entry.Batch : entry.Standard;
        return (Math.Min(input, entry.Window) * prices.Input + output * prices.Output) / 1_000_000m;
    }

    private static decimal? Actual(ProviderProfile profile, string model, int input, int cached, int output, bool batch) {
        if (!Supports(profile, model) || Find(model) is not { } entry || input < 1 || input > entry.Window ||
            output is < 0 or > MaximumOutputTokens || cached < 0 || cached > input) {
            return null;
        }
        var prices = batch ? entry.Batch : entry.Standard;
        return cached > 0 && prices.Cached is null ? null :
            ((input - cached) * prices.Input + cached * prices.Cached.GetValueOrDefault() + output * prices.Output) / 1_000_000m;
    }
}
