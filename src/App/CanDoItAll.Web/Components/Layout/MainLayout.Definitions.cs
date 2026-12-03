using CanDoItAll.AppComponents;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Components.Layout;

public partial class MainLayout {
    private readonly Dictionary<string, WorkbenchDraftSlot> definitionDrafts = new(StringComparer.Ordinal);
    private Uri? definitionLocation;
    private WorkbenchTabDescriptor? definitionTab;
    private (string Source, string Target)? promotedDefinition;

    private WorkbenchTabDescriptor? ResolveDefinition(Uri location) =>
        ShellNavigationContributors.Select(contributor => contributor.ResolveDefinitionTab(location)).FirstOrDefault(tab => tab is not null);

    private WorkbenchTabDescriptor? CurrentDefinitionTab {
        get {
            var location = CurrentUri;
            if (definitionLocation != location) {
                definitionLocation = location;
                definitionTab = ResolveDefinition(location);
            }
            return definitionTab;
        }
    }

    private WorkbenchDraftSlot? CurrentDefinitionDraft {
        get {
            if (CurrentDefinitionTab is not { } tab || !IsLayoutCurrent) {
                return null;
            }
            if (!definitionDrafts.TryGetValue(tab.TabId, out var slot)) {
                var tabId = tab.TabId;
                slot = new(title => RunLayoutWorkAsync(nameof(Workbench.RenameAsync),
                    () => Workbench.RenameAsync(tabId, title, layoutLifetime.Token)), destination => {
                        if (!IsLayoutCurrent || CurrentDefinitionTab?.TabId != tabId ||
                            ResolveDefinition(destination) is not { } saved || saved.TabKind != tab.TabKind ||
                            saved.ArtifactId is null || saved.TabId == tabId) {
                            return;
                        }
                        promotedDefinition = (tabId, saved.TabId);
                        if (!definitionDrafts.Remove(tabId, out var moving)) {
                            return;
                        }
                        if (!definitionDrafts.TryAdd(saved.TabId, moving)) {
                            moving.Dispose();
                        }
                        tabId = saved.TabId;
                    });
                definitionDrafts.Add(tab.TabId, slot);
            }
            return slot;
        }
    }

    private void ReleaseClosedDefinitionDrafts() {
        var open = Workbench.Tabs.Select(tab => tab.TabId).ToHashSet(StringComparer.Ordinal);
        foreach (var key in definitionDrafts.Keys.Where(key => !open.Contains(key) &&
                key != promotedDefinition?.Target && (key != CurrentDefinitionTab?.TabId || Workbench.RecentTabs.Any(tab => tab.TabId == key))).ToArray()) {
            definitionDrafts[key].Dispose();
            definitionDrafts.Remove(key);
        }
    }
}
