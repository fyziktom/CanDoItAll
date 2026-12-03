using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Projects.Pages.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.ProjectsUi;

public sealed class ProjectsBoardViewTests {
    [Fact]
    public async Task Portfolio_search_and_card_actions_keep_the_project_identity() {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        var project = new ProjectSummary(Guid.NewGuid(), "Retained project title", ProjectStatus.Active,
            "Delivery", 0, 0, 0, DateTimeOffset.UnixEpoch);
        var searches = new List<string>();
        var previews = new List<Guid>();
        var structures = new List<Guid>();
        var cut = context.Render<ProjectsBoard>(parameters => parameters
            .Add(board => board.ProjectSummaries, [project])
            .Add(board => board.ProjectProjection, ProjectFileFilterProjection.Create([project], [], new ProjectFileFilter()))
            .Add(board => board.ProjectSearchChanged, searches.Add)
            .Add(board => board.OpenProjectPreview, previews.Add)
            .Add(board => board.OpenStructure, structures.Add));

        var card = cut.Find("[data-testid='project-card']");
        Assert.Equal(project.Name, card.GetAttribute("aria-label"));
        Assert.Equal(project.Name, card.QuerySelector("h3")!.TextContent);
        Assert.Contains(project.CurrentPhase, card.TextContent, StringComparison.Ordinal);
        await cut.Find("[data-testid='project-card-details-button']").ClickAsync();
        await cut.Find("[data-testid='project-card-structure-button']").ClickAsync();
        await cut.Find("[data-testid='projects-search-input']").InputAsync(new ChangeEventArgs { Value = "delivery" });
        Assert.Equal([project.Id], previews);
        Assert.Equal([project.Id], structures);
        Assert.Equal(["delivery"], searches);
    }

    [Fact]
    public void A_project_with_two_parents_has_distinct_keyboard_targets_that_open_the_same_project() {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        var first = Project("First parent");
        var second = Project("Second parent");
        var shared = Project("Shared child");
        ProjectSummary[] projects = [first, second, shared];
        ProjectHierarchyLinkSummary[] links = [
            new(first.Id, shared.Id, DateTimeOffset.UnixEpoch),
            new(second.Id, shared.Id, DateTimeOffset.UnixEpoch)
        ];
        var selected = new List<Guid?>();
        var cut = context.Render<ProjectsBoard>(parameters => parameters
            .Add(board => board.ProjectSummaries, projects)
            .Add(board => board.HierarchyLinks, links)
            .Add(board => board.ProjectProjection, ProjectFileFilterProjection.Create(projects, links, new ProjectFileFilter()))
            .Add(board => board.FilesContent, (RenderFragment<ProjectFileFilterProjection>)(_ => builder => builder.AddContent(0, "Files")))
            .Add(board => board.HierarchyFilterProjectIdChanged, selected.Add));

        var rows = cut.FindAll($"[data-testid='projects-tree-node-{shared.Id:N}']");
        Assert.Equal(2, rows.Count);
        Assert.NotEqual(rows[0].Id, rows[1].Id);
        rows[1].Click();
        Assert.Equal(shared.Id, Assert.Single(selected));

        static ProjectSummary Project(string name) => new(Guid.NewGuid(), name, ProjectStatus.Active,
            string.Empty, 0, 0, 0, DateTimeOffset.UnixEpoch);
    }

    [Fact]
    public void The_host_owned_portfolio_view_selects_its_tab_and_a_tab_click_only_raises_the_intent() {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        var raised = new List<ProjectsAgentChatView>();
        var cut = context.Render<ProjectsBoard>(parameters => parameters
            .Add(board => board.ProjectSummaries, Array.Empty<ProjectSummary>())
            .Add(board => board.ProjectProjection, ProjectFileFilterProjection.Create([], [], new ProjectFileFilter()))
            .Add(board => board.FilesContent, (RenderFragment<ProjectFileFilterProjection>)(_ => builder => builder.AddContent(0, "Files slot")))
            .Add(board => board.PortfolioView, ProjectsAgentChatView.Files)
            .Add(board => board.PortfolioViewChanged, view => raised.Add(view)));

        Assert.Equal("true", Tab(cut, "Files").GetAttribute("aria-selected"));

        Tab(cut, "Cards").Click();

        Assert.Equal([ProjectsAgentChatView.Cards], raised);
        cut.Render(parameters => parameters.Add(board => board.PortfolioView, ProjectsAgentChatView.Cards));
        Assert.Equal("true", Tab(cut, "Cards").GetAttribute("aria-selected"));

        cut.Render(parameters => parameters.Add(board => board.PortfolioView, ProjectsAgentChatView.Files));
        Assert.Equal("true", Tab(cut, "Files").GetAttribute("aria-selected"));
    }

    private static AngleSharp.Dom.IElement Tab(IRenderedComponent<ProjectsBoard> cut, string label)
        => cut.Find("[data-testid='projects-portfolio-tabs']").QuerySelectorAll(".cad-tabs__tab")
            .Single(tab => tab.TextContent.Contains(label, StringComparison.Ordinal));
}
