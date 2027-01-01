using CanDoItAll.AppComponents.Navigation;

namespace CanDoItAll.Modules.Workbench.Pages;

public enum ProjectStructureView {
    Canvas,
    Gantt,
    ManagerSummary
}

public sealed record ProjectStructureAnchor(Guid RecordId, Guid LifetimeId);

public sealed record ProjectStructureUrlState(ProjectStructureView View = ProjectStructureView.Canvas, ProjectStructureAnchor? Anchor = null);

public sealed class ProjectStructureUrlCodec : IUrlStateCodec<ProjectStructureUrlState> {
    public const string TabKey = "tab";
    public const string ObjectKey = "objectId";
    public const string LifetimeKey = "lifetimeId";

    public static ProjectStructureUrlCodec Instance { get; } = new();

    public static UrlTokenMap<ProjectStructureView> Views { get; } = new(
        (ProjectStructureView.Canvas, "canvas"),
        (ProjectStructureView.Gantt, "gantt"),
        (ProjectStructureView.ManagerSummary, "manager-summary"));

    public IReadOnlyList<string> Keys { get; } = [TabKey, ObjectKey, LifetimeKey];

    public ProjectStructureUrlState Read(UrlQuery query)
        => new(query.GetToken(TabKey, Views, ProjectStructureView.Canvas),
            query.GetId(ObjectKey) is { } id && query.GetId(LifetimeKey) is { } lifetime ? new(id, lifetime) : null);

    public void Write(ProjectStructureUrlState state, UrlQueryWriter query) {
        query.Token(TabKey, state.View, Views, ProjectStructureView.Canvas);
        query.Id(ObjectKey, state.Anchor?.RecordId);
        query.Id(LifetimeKey, state.Anchor?.LifetimeId);
    }

    public static string ObjectRoute(Guid projectId, ProjectStructureAnchor anchor, ProjectStructureView view = ProjectStructureView.Canvas) =>
        Instance.Href(Route(projectId), new(view, anchor));

    public static string Route(Guid projectId, ProjectStructureView view = ProjectStructureView.Canvas) {
        if (projectId == Guid.Empty) {
            throw new ArgumentException("A project structure route needs a project identifier.", nameof(projectId));
        }
        return Instance.Href($"/projects/{projectId:D}/structure", new(view));
    }
}
