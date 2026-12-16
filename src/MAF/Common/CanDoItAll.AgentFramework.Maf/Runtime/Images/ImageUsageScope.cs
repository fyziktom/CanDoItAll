using System.Collections.Concurrent;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Maf;

internal sealed class ImageUsageScope : IDisposable {
    private static readonly AsyncLocal<ImageUsageScope?> Current = new();
    private readonly ImageUsageScope? previous = Current.Value;
    private readonly ConcurrentQueue<ProviderUsageObservation> calls = new();

    internal ImageUsageScope() {
        Current.Value = this;
    }

    public void Dispose() => Current.Value = previous;

    internal bool IsEmpty => calls.IsEmpty;

    internal IReadOnlyList<ProviderUsageObservation> IncludeIn(IReadOnlyList<ProviderUsageObservation> observations)
        => IsEmpty ? observations : [.. observations, .. calls];

    internal static void Record(ProviderProfile provider, ProviderImageGenerationResult result) {
        if (Current.Value is not { } scope || provider.IsSourceManaged || provider.Kind != ProviderKind.OpenAi) {
            return;
        }

        var usage = result.Usage;
        var input = (usage?.TextInput ?? 0) + (usage?.ImageInput ?? 0);
        var output = usage?.Output ?? 0;
        scope.calls.Enqueue(new(
            Guid.NewGuid(), DateTimeOffset.UtcNow, provider.Name, provider.Kind, result.Model, provider.Transport,
            ProviderUsageSourcePhases.ImageGeneration,
            usage is null ? ProviderUsageObservationStatus.UsageUnavailable : ProviderUsageObservationStatus.Observed,
            input, usage?.CachedInput ?? 0, output, ReasoningTokens: 0, TotalTokens: input + output, ToolCallCount: 0) {
            ProviderProfileId = provider.Id,
            CalculatedCostUsd = usage is null ? null : Price(provider, result.Model, usage),
            RawUsageJson = usage is null ? string.Empty : JsonSerializer.Serialize(usage, JsonSerializerOptions.Web)
        });
    }

    private static decimal? Price(ProviderProfile provider, string model, ProviderImageTokenUsage usage) {
        if (!ProviderPricingDefaults.TryFindPrice(provider.ModelPrices, model, out var price)) {
            return null;
        }
        if (price.TariffKind == ProviderTariffKind.ExplicitFree) {
            return 0m;
        }

        // Mixed cached inputs and text outputs have no unambiguous image tariff.
        if (usage.TextOutput != 0 || usage.ImageInput > 0 && (usage.CachedInput > 0 || price.ImageInputPerMillionTokensUsd is null or < 0)
            || !ProviderPricingCalculator.TryCalculate(price, usage.TextInput, usage.CachedInput, 0, usage.Output, out var cost)) {
            return null;
        }
        try {
            return cost.TotalUsd + usage.ImageInput / 1_000_000m * (price.ImageInputPerMillionTokensUsd ?? 0m);
        } catch (OverflowException) {
            return null;
        }
    }
}
