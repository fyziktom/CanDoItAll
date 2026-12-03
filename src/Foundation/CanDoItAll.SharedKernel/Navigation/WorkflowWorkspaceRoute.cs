namespace CanDoItAll.SharedKernel;

public static class WorkflowWorkspaceRoute {
    public const string Catalog = "/agents/workflows";
    public const string ProjectKey = "projectId";
    public const string RunKey = "runId";

    public static string ForDefinition(Guid workflowId, Guid? projectId = null, Guid? runId = null) {
        var route = $"{Catalog}/{workflowId:D}";
        if (projectId is { } project) {
            route += $"?{ProjectKey}={project:D}";
        }
        if (runId is { } run) {
            var separator = projectId.HasValue ? '&' : '?';
            route += $"{separator}{RunKey}={run:D}";
        }
        return route;
    }
}
