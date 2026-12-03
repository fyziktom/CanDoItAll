using CanDoItAll.SharedKernel;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.AgentFramework.Pages.Navigation;

namespace CanDoItAll.Modules.AgentFramework;

public sealed class AgentFrameworkShellNavigationContributor : IShellNavigationContributor
{
    private static readonly ShellNavigationContribution WorkflowsContribution = new(
        ModuleId: "agent-framework",
        ParentRoute: "/agents",
        Item: new ShellNavigationItem(
            "Workflows",
            WorkflowsUrlCodec.Path,
            "account_tree",
            "Workflow definitions, components, test runs, and runtime execution.",
            PinnedByDefault: false),
        IsSubItem: true,
        Order: 10,
        DesignNote: "Rendered as a flat main menu item for now; the subitem marker prepares the later nested menu treatment.");

    public IEnumerable<ShellNavigationContribution> GetShellNavigationContributions()
        => [WorkflowsContribution];

    public WorkbenchTabDescriptor? ResolveDefinitionTab(Uri location) {
        var codec = WorkflowsUrlCodec.ForPath(location.AbsolutePath);
        if (codec is { IsWorkspace: false }) {
            codec = WorkflowsUrlCodec.ForLegacyWorkspace(codec.Read(location.PathAndQuery));
        }
        if (codec is null) {
            return null;
        }
        var definitionId = codec.DefinitionId;
        var key = $"{WorkbenchTabKinds.WorkflowDefinition}:{definitionId?.ToString("N") ?? "new"}";
        return new(key, codec.IsNewDraft ? "New workflow" : "Workflow", location.PathAndQuery, WorkbenchTabKinds.WorkflowDefinition,
            ArtifactId: definitionId, ArtifactKind: WorkbenchTabKinds.WorkflowDefinition, ArtifactKey: key, RestoreKey: key,
            TabGroup: WorkflowsContribution.Item.Title);
    }
}
