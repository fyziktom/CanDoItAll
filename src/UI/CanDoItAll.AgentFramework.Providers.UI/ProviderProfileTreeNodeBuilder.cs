using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.Components.BaseLib;

namespace CanDoItAll.Modules.AgentFramework.Pages.Components;

internal sealed record ProviderCatalogItem(ProviderProfile Profile, ProviderCatalogCategory Category);

internal static class ProviderProfileTreeNodeBuilder {
    private const string ProviderNodePrefix = "providers-provider:";
    private const string CategoryNodePrefix = "providers-category:";
    private static readonly ProviderCatalogCategory[] Categories = [
        ProviderCatalogCategory.Local, ProviderCatalogCategory.Private, ProviderCatalogCategory.Online
    ];

    public static IReadOnlyList<TreeViewNode> Build(IReadOnlyList<ProviderCatalogItem> items,
        Guid? selectedProviderId, ProviderCatalogCategory? selectedCategory, IReadOnlySet<string> collapsed) {
        var groups = items.ToLookup(item => item.Category);
        return Categories.Select(category => {
            var id = CategoryNodePrefix + category;
            var token = category.ToString().ToLowerInvariant();
            var children = groups[category].Select(item => BuildProviderNode(item.Profile, selectedProviderId)).ToArray();
            return new TreeViewNode {
                Id = id,
                Text = category.ToString(),
                Icon = CategoryIcon(category),
                BadgeText = children.Length.ToString(),
                Children = children,
                IsExpanded = !collapsed.Contains(id),
                IsSelectable = true,
                IsSelected = selectedCategory == category,
                Tooltip = $"Show {category} provider cards",
                DataTestId = $"providers-tree-category-{token}",
                ChildrenDataTestId = $"providers-tree-category-children-{token}"
            };
        }).ToArray();
    }

    public static ProviderCatalogCategory? ReadCategory(string nodeId) {
        foreach (var category in Categories) {
            if (nodeId == CategoryNodePrefix + category) {
                return category;
            }
        }
        return null;
    }

    public static bool TryReadProviderId(string nodeId, out Guid providerId) {
        providerId = Guid.Empty;
        return nodeId.StartsWith(ProviderNodePrefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(nodeId.AsSpan(ProviderNodePrefix.Length), "N", out providerId);
    }

    private static TreeViewNode BuildProviderNode(ProviderProfile provider, Guid? selectedProviderId) => new() {
        Id = $"{ProviderNodePrefix}{provider.Id:N}",
        Text = provider.Name,
        Icon = ResolveProviderIcon(provider),
        Tooltip = ProviderProfilePresentation.BuildTreeTooltip(provider),
        BadgeText = provider.IsEnabled ? "On" : "Off",
        IsSelected = selectedProviderId == provider.Id,
        DataTestId = "providers-tree-provider"
    };

    private static string CategoryIcon(ProviderCatalogCategory category) => category switch {
        ProviderCatalogCategory.Local => "dns",
        ProviderCatalogCategory.Private => "lock",
        ProviderCatalogCategory.Online => "cloud",
        _ => throw new ArgumentOutOfRangeException(nameof(category))
    };

    internal static string ResolveProviderIcon(ProviderProfile provider) => provider.Kind switch {
        ProviderKind.Ollama => "memory",
        ProviderKind.ComfyUi => "image",
        ProviderKind.VoiceHttp => "mic",
        ProviderKind.OpenAi or ProviderKind.AzureOpenAi => provider.Purpose == ProviderProfilePurpose.ImageGeneration
            ? "image"
            : "auto_awesome",
        _ => "hub"
    };
}
