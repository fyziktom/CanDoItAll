using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Operation = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;
using ProviderProfile = CanDoItAll.AgentFramework.Models.ProviderProfile;
using ProviderKind = CanDoItAll.AgentFramework.Models.ProviderKind;

namespace CanDoItAll.Modules.AgentFramework;

internal sealed record ModelReference(
    ModelUseKey Key, string Name, Guid? ProviderId, string Stored, Operation Operation, bool Active, bool AllowDefault,
    string? Href, string Guidance, DateTimeOffset? AgentRevision = null, DecisionProtocol? Decision = null,
    AgentVoiceDriverKind? VoiceDriver = null, ModelUseKey? Dependency = null);

internal static class ModelReviewPolicy {
    public static ModelUse Evaluate(ModelReference reference, ProviderProfile? provider, ProviderInventory? inventory,
        ProviderLifecycleSnapshot rules, DateOnly today) {
        var model = reference.Stored.Trim();
        var inherited = reference.AllowDefault && model.Length == 0;
        if (inherited) {
            model = provider is null ? string.Empty : InferenceServices.DefaultModel(provider, reference.Operation);
        }
        var (check, detail) = Classify(reference, provider, model, inventory);
        var remote = inventory?.Models.FirstOrDefault(item => item.Id == model);
        var rule = provider is null ? null : rules.Find(provider, reference.Operation, model);
        var retirement = rule?.Notice(today);
        if (remote is not null && provider is not null && ProviderLifecycleRules.IsPublicOpenAi(provider)) {
            if (remote.Shutdown is { } shutdown && shutdown != rule?.Shutdown) {
                retirement = $"Catalog retirement date {shutdown:yyyy-MM-dd}. {retirement}".Trim();
            } else if (remote.Shutdown is null) {
                detail += remote.HasShutdownDate ? " The catalog reports no scheduled date."
                    : " The catalog omitted retirement information.";
            }
        }
        var choices = rules.ConfigurationError is null &&
            reference is { AgentRevision: not null, Key.Kind: ModelUseKind.AgentChat, Active: true } &&
            provider is not null && check is ModelCheck.Missing or ModelCheck.Listed &&
            inventory is { Status: ProviderInventoryStatus.Complete }
            ? Choices(provider, model, inventory, rules)
            : [];
        var shared = provider?.IsSourceManaged == true;
        string Display(string value) => shared && value.Length > 0 ? provider!.GetModelDisplayName(value) : value;
        return new(reference.Key, reference.Name, reference.ProviderId, provider?.Name ?? "No matching profile",
            Display(reference.Stored), Display(model), reference.Operation, reference.Active, inherited,
            check, detail, retirement, rule?.Replacement, inventory?.CheckedAtUtc,
            Pricing(provider, model), choices, reference.Href, shared
                ? "This imported provider is managed by its source. Review the published models or contact its administrator."
                : reference.Guidance, reference.Dependency);
    }

    private static (ModelCheck, string) Classify(ModelReference reference, ProviderProfile? provider, string model, ProviderInventory? inventory) {
        if (provider is null || model.Length == 0) {
            return (ModelCheck.Unresolved, "No explicit route could be resolved. Check the default selection in the editor.");
        }
        if (!provider.IsEnabled) {
            return (ModelCheck.Restricted, "The provider is disabled.");
        }
        try {
            InferenceServices.EnsureAllowed(provider, reference.Operation, model);
        } catch (ProviderModelSelectionException) {
            return (ModelCheck.Restricted, "This model is not allowed for the selected service.");
        }
        if (reference.Decision is { } protocol && !DecisionModelPolicy.Supports(provider, new(provider.Id, model, protocol))) {
            return (ModelCheck.Restricted, "The exact decision model and protocol are not approved.");
        }
        if (reference.Key.Kind is ModelUseKind.FirewallInput or ModelUseKind.FirewallOutput &&
            !DecisionModelPolicy.IsLocal(provider, new(provider.Id, model, DecisionProtocol.Ollama))) {
            return (ModelCheck.Restricted, "The firewall requires an approved local decision target.");
        }
        if (reference.Operation is Operation.CompleteChat or Operation.AnalyzeImage &&
            (!InferenceServices.Supports(provider, reference.Operation) || !DecisionModelPolicy.SupportsChat(DecisionModelPolicy.Read(provider.ConfigurationJson), model))) {
            return (ModelCheck.Restricted, "This selection cannot be used for chat.");
        }
        if (reference.Operation is Operation.GenerateImage or Operation.EditImage && !InferenceServices.Supports(provider, reference.Operation)) {
            return (ModelCheck.Restricted, "The selected profile is not configured for images.");
        }
        if (reference.VoiceDriver is { } driver && (!ProviderAudioCapabilityPolicy.IsAvailable(provider, reference.Operation) ||
            driver == AgentVoiceDriverKind.VoiceHttp != (provider.Kind == ProviderKind.VoiceHttp))) {
            return (ModelCheck.Restricted, "The configured voice driver and operation cannot use this profile.");
        }
        if (provider.IsSourceManaged || provider.Kind == ProviderKind.VoiceHttp) {
            return (ModelCheck.Unsupported, "Uses saved configuration only. No catalog request was sent.");
        }
        if (inventory is null) {
            return (ModelCheck.Offline, "Local review only. Availability was not checked.");
        }
        if (inventory.Status is ProviderInventoryStatus.Complete or ProviderInventoryStatus.Partial &&
            inventory.Models.Any(item => item.Id == model)) {
            return (ModelCheck.Listed, "Listed in the provider catalog. Operation support and inference were not tested.");
        }
        return inventory.Status switch {
            ProviderInventoryStatus.Complete => (ModelCheck.Missing, "The exact ID was absent from the current catalog. This alone does not prove retirement."),
            ProviderInventoryStatus.Partial => (ModelCheck.Unavailable, "The catalog was incomplete. Availability is unknown."),
            ProviderInventoryStatus.AccessDenied => (ModelCheck.Unavailable, "Catalog access was denied. Check credentials and permissions."),
            ProviderInventoryStatus.Throttled => (ModelCheck.Unavailable, "Catalog requests were rate limited. Try again later."),
            ProviderInventoryStatus.Unsupported => (ModelCheck.Unsupported, "This connector has no supported catalog check."),
            _ => (ModelCheck.Unavailable, "Could not read the catalog. Check the connection and try again.")
        };
    }

    private static IReadOnlyList<ModelOption> Choices(ProviderProfile provider, string current,
        ProviderInventory inventory, ProviderLifecycleSnapshot rules) {
        if (provider.IsSourceManaged || !InferenceServices.Supports(provider, Operation.CompleteChat) ||
            !(ProviderLifecycleRules.IsPublicOpenAi(provider) || provider.Kind == ProviderKind.Ollama)) {
            return [];
        }
        return inventory.Models
            .Where(item => item.Id != current && item.Shutdown is null &&
                (provider.Kind != ProviderKind.Ollama || !string.IsNullOrWhiteSpace(item.Digest)) &&
                ProviderModelSelectionPolicy.CanPinLocalAgentModel(provider, item.Id) &&
                DecisionModelPolicy.SupportsChat(provider, item.Id) && rules.Find(provider, Operation.CompleteChat, item.Id) is null)
            .Select(item => new ModelOption(item.Id, Pricing(provider, item.Id)))
            .Distinct().OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
    }

    private static string Pricing(ProviderProfile? provider, string model) {
        var price = provider?.ModelPrices.FirstOrDefault(item => item.Model == model);
        if (price is null || price is { TariffKind: not ProviderTariffKind.ExplicitFree,
            InputPerMillionTokensUsd: 0, OutputPerMillionTokensUsd: 0 }) {
            return "No configured token price";
        }
        return price.TariffKind == ProviderTariffKind.ExplicitFree
            ? "Configured as free"
            : $"Configured USD per million tokens · input {price.InputPerMillionTokensUsd:0.######}, output {price.OutputPerMillionTokensUsd:0.######}";
    }
}
