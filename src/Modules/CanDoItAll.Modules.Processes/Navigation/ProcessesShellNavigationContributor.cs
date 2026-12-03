using CanDoItAll.SharedKernel;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.Processes.Pages;
using CanDoItAll.Processes.Application;

namespace CanDoItAll.Modules.Processes;

public sealed class ProcessesShellNavigationContributor : IShellNavigationContributor
{
    private static readonly ShellNavigationContribution ProcessesContribution = new(
        ModuleId: "processes",
        ParentRoute: "/agents",
        Item: new ShellNavigationItem(
            "Processes",
            "/processes",
            "account_tree",
            "Projection-first process definitions, launch planning, live runs, and history.",
            PinnedByDefault: false),
        IsSubItem: false,
        Order: 20,
        DesignNote: "Processes are shown beside Agents until nested module navigation is introduced.");

    private static readonly ShellNavigationContribution LiveProcessesContribution = new(
        ModuleId: "processes",
        ParentRoute: "/processes",
        Item: new ShellNavigationItem(
            "Live Processes",
            "/processes/live",
            "monitor_heart",
            "Runtime process runs, attention queues, projection freshness, and manager context.",
            PinnedByDefault: false),
        IsSubItem: true,
        Order: 21,
        DesignNote: "Rendered directly after the process module entry, matching the Agent Workflows navigation treatment.");

    public IEnumerable<ShellNavigationContribution> GetShellNavigationContributions()
        => [ProcessesContribution, LiveProcessesContribution];

    public WorkbenchTabDescriptor? ResolveDefinitionTab(Uri location) {
        var path = location.AbsolutePath.TrimEnd('/');
        const string workspaceSuffix = "/workspace";
        var isWorkspace = path.EndsWith(workspaceSuffix, StringComparison.OrdinalIgnoreCase);
        var basePath = isWorkspace ? path[..^workspaceSuffix.Length] : path;
        Guid? projectId = null;
        if (!basePath.Equals(ProcessesContribution.Item.Route, StringComparison.OrdinalIgnoreCase)) {
            var segments = basePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length != 3 || !segments[0].Equals("projects", StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParse(segments[1], out var id) || !segments[2].Equals("processes", StringComparison.OrdinalIgnoreCase)) {
                return null;
            }
            projectId = id;
        }
        var query = UrlQuery.Parse(location.Query);
        var state = ProcessWorkspaceUrlCodec.Instance.Read(query);
        var definitionId = state.DefinitionKey is { } definitionKey
            ? ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new(definitionKey)).Value
            : state.ProcessId;
        var selection = definitionId is { } idValue ? $"id:{idValue:N}" :
            state.RunId is { } runId ? $"run:{runId:N}" :
            state.LaunchPlanId is { } planId ? $"plan:{planId:N}" : null;
        if (!isWorkspace && selection is null && query.GetToken(ProcessWorkspaceUrlCodec.TabKey, ProcessWorkspaceUrlCodec.Tabs) is null) {
            return null;
        }
        var key = $"{WorkbenchTabKinds.ProcessDefinition}:{projectId?.ToString("N") ?? "global"}:{selection ?? "workspace"}";
        return new(key, state.DefinitionKey ?? "Process", location.PathAndQuery, WorkbenchTabKinds.ProcessDefinition,
            ProjectId: projectId, ArtifactId: definitionId, ArtifactKind: WorkbenchTabKinds.ProcessDefinition, ArtifactKey: key, RestoreKey: key,
            TabGroup: ProcessesContribution.Item.Title);
    }
}
