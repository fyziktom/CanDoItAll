using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Components.Gantt;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.Modules.Workbench.Pages;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Tests.Unit.ProjectStructure;

public sealed class ProjectStructureUrlCodecTests {
    private static readonly Guid Project = Guid.Parse("4b1f0a51-6a3d-4a8f-9f0e-0c2d6f7a4b11");
    private static readonly ProjectStructureUrlCodec Codec = ProjectStructureUrlCodec.Instance;

    [Fact]
    public void Gantt_links_encode_the_view_and_scoped_record_together() {
        var anchor = new ProjectStructureAnchor(Guid.NewGuid(), Guid.NewGuid());
        var route = ProjectStructureUrlCodec.ObjectRoute(Project, anchor, ProjectStructureView.Gantt);
        Assert.Equal($"/projects/{Project:D}/structure?tab=gantt&objectId={anchor.RecordId:D}&lifetimeId={anchor.LifetimeId:D}", route);
        Assert.Equal(new ProjectStructureUrlState(ProjectStructureView.Gantt, anchor), Codec.Read(UrlQuery.Parse(route[route.IndexOf('?')..])));
    }

    [Fact]
    public void Only_an_authorized_visible_task_in_the_current_projection_can_be_linked() {
        var admission = new ProjectWriteAdmission(Guid.NewGuid(), Project, Guid.NewGuid());
        var item = new SharedStructureItem("task-1", Guid.NewGuid(), ProjectObjectType.WorkItem, "Design", "", null);
        var graph = new SharedStructureGraph(admission, "Release", "root", ProjectWorkspaceFeatures.Gantt, [item]);
        Assert.False(graph.CanLinkGanttTask(item));
        graph = graph with { Plan = Plan(item.Id) };
        Assert.True(graph.CanLinkGanttTask(item));
        Assert.False((graph with { Features = ProjectWorkspaceFeatures.None }).CanLinkGanttTask(item));
        Assert.False((graph with { Plan = Plan("different") }).CanLinkGanttTask(item));
        Assert.False(graph.CanLinkGanttTask(item with { RecordId = Guid.NewGuid() }));
        foreach (var kind in new[] { ProjectObjectType.Phase, ProjectObjectType.Milestone }) {
            var other = item with { Kind = kind };
            Assert.False((graph with { Nodes = [other] }).CanLinkGanttTask(other));
        }
    }

    [Fact]
    public void Gantt_landing_rejects_reused_task_keys_and_replaced_project_lifetimes() {
        var admission = new ProjectWriteAdmission(Guid.NewGuid(), Project, Guid.NewGuid());
        var anchor = new ProjectStructureAnchor(Guid.NewGuid(), admission.LifetimeId);
        var task = new ProjectStructureNode("task-1", null, ProjectObjectType.WorkItem, "task", "Design", "", "", "", "", "", null,
            "", "", "", 0, 0, new("rect", "", "", "Task"), [], "", 0, "", "", "", [], 0) { RecordId = anchor.RecordId };
        var surface = new ProjectStructureSurface(Project, "Release", [task], [], null) { ExpectedProjectAdmission = admission };
        var recycled = surface with { Nodes = [task with { RecordId = Guid.NewGuid() }] };
        var plan = Plan(task.Id);
        Assert.Same(Assert.Single(plan.Tasks), ProjectStructureGanttPanel.ResolveLinkedTask(anchor, surface, surface, plan));
        Assert.Null(ProjectStructureGanttPanel.ResolveLinkedTask(anchor, recycled, surface, plan));
        Assert.Null(ProjectStructureGanttPanel.ResolveLinkedTask(anchor, surface, recycled, plan));
        Assert.Null(ProjectStructureGanttPanel.ResolveLinkedTask(anchor with { LifetimeId = Guid.NewGuid() }, surface, surface, plan));
        Assert.Null(ProjectStructureGanttPanel.ResolveLinkedTask(null, surface, surface, plan));
    }

    private static ProjectStructureGanttProjectionResult Plan(string id) =>
        new([new GanttTask(new(id), "Design", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1))], [], [], []);

    [Fact]
    public void Object_links_require_both_the_record_and_project_lifetime() {
        var anchor = new ProjectStructureAnchor(Guid.NewGuid(), Guid.NewGuid());
        var route = ProjectStructureUrlCodec.ObjectRoute(Project, anchor);
        Assert.Equal($"/projects/{Project:D}/structure?objectId={anchor.RecordId:D}&lifetimeId={anchor.LifetimeId:D}", route);
        Assert.Equal(anchor, Codec.Read(UrlQuery.Parse(route[route.IndexOf('?')..])).Anchor);
        Assert.Null(Codec.Read(UrlQuery.Parse($"?objectId={anchor.RecordId:D}")).Anchor);
        Assert.Null(Codec.Read(UrlQuery.Parse($"?lifetimeId={anchor.LifetimeId:D}")).Anchor);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("?tab=canvas", "")]
    [InlineData("?tab=GANTT", "?tab=gantt")]
    [InlineData("?Tab=manager-summary", "?tab=manager-summary")]
    [InlineData("?tab=timeline", "")]
    [InlineData("?tab=", "")]
    public void Locations_have_one_stable_canonical_form(string query, string canonical) {
        var state = Codec.Read(UrlQuery.Parse(query));

        Assert.Equal(canonical, Codec.Format(state));
        Assert.Equal(state, Codec.Normalize(state));
        Assert.Equal(canonical, Codec.Format(Codec.Read(UrlQuery.Parse(canonical))));
    }

    [Theory]
    [InlineData(ProjectStructureView.Canvas, "")]
    [InlineData(ProjectStructureView.Gantt, "?tab=gantt")]
    [InlineData(ProjectStructureView.ManagerSummary, "?tab=manager-summary")]
    public void Structure_routes_carry_the_view_token(ProjectStructureView view, string query) {
        Assert.Equal($"/projects/{Project:D}/structure{query}", ProjectStructureUrlCodec.Route(Project, view));
    }

    [Fact]
    public void A_route_without_a_project_is_rejected() {
        Assert.Throws<ArgumentException>(() => ProjectStructureUrlCodec.Route(Guid.Empty));
    }

    [Fact]
    public void Composing_a_view_keeps_foreign_parameters_and_the_fragment() {
        var composed = UrlLocation.Compose(
            $"http://localhost/projects/{Project:D}/structure?source=mail&tab=gantt#node",
            Codec,
            new ProjectStructureUrlState(ProjectStructureView.ManagerSummary));

        Assert.Equal($"http://localhost/projects/{Project:D}/structure?tab=manager-summary&source=mail#node", composed);
    }

    [Fact]
    public void Every_codec_key_has_a_query_trigger_on_the_page() {
        Assert.Empty(UrlStateTriggers.Missing(typeof(ProjectStructurePage), Codec.Keys));
    }
}
