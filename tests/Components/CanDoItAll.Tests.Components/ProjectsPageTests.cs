using Bunit;
using CanDoItAll.FileTools.FileBrowser;
using CanDoItAll.FileTools.FileInteraction;
using CanDoItAll.FileTools.FileInteraction.Components;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Projects.Pages;
using CanDoItAll.Modules.Projects.Pages.Components;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Components.ProjectStructure;

[Trait("Category", "HostPlatform")]
public sealed class ProjectsPageTests
{
    [Fact]
    public async Task Editor_route_policy_accepts_relative_and_absolute_targets_without_treating_another_route_as_the_same_editor() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projects = harness.Context.Services.GetRequiredService<ProjectsService>();
        var id = await CreateProjectAsync(projects, "Native route guard formats");
        var cut = RenderProjectsPage(harness);
        await cut.InvokeAsync(() => cut.FindComponent<ProjectsBoard>().Instance.OpenProjectPreview.InvokeAsync(id));
        var policy = cut.FindComponent<ProjectModalHost>().Instance.IsSameEditorRoute!;
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        string relative = $"{ProjectsUrlCodec.Path}?projectId={id:D}&mode=editor&step=phases";

        Assert.True(policy(relative));
        Assert.True(policy(navigation.ToAbsoluteUri(relative).AbsoluteUri));
        Assert.False(policy($"/projects/{id:D}/processes"));
        Assert.False(policy($"{ProjectsUrlCodec.Path}?projectId={Guid.NewGuid():D}"));
        Assert.False(policy("https://example.invalid/projects"));
    }

    [Fact]
    public async Task Replacing_a_dirty_editor_waits_for_discard_before_changing_the_url_or_acquiring_the_successor() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projects = harness.Context.Services.GetRequiredService<ProjectsService>();
        var first = await CreateProjectAsync(projects, "Original guarded Project");
        var second = await CreateProjectAsync(projects, "Successor guarded Project");
        var cut = RenderProjectsPage(harness);
        var board = cut.FindComponent<ProjectsBoard>();
        await cut.InvokeAsync(() => board.Instance.OpenProjectPreview.InvokeAsync(first));
        await cut.InvokeAsync(() => cut.FindComponent<ProjectModalHost>().Instance.SwitchToEditor.InvokeAsync());
        var original = cut.FindComponent<ProjectModalHost>().Instance.Draft;
        var originalContext = original.EditContext;
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = "Local text before replacement" }));
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        string before = navigation.Uri;

        var replace = cut.InvokeAsync(() => board.Instance.OpenProjectPreview.InvokeAsync(second));
        cut.WaitForElement("[data-testid='project-dirty-close']");
        Assert.Equal(before, navigation.Uri);
        Assert.Same(original, cut.FindComponent<ProjectModalHost>().Instance.Draft);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-dirty-continue']").ClickAsync(new()));
        await replace;
        Assert.Equal(before, navigation.Uri);
        Assert.Same(originalContext, cut.FindComponent<ProjectModalHost>().Instance.Draft.EditContext);
        Assert.Equal("Local text before replacement", original.Model.Name);

        replace = cut.InvokeAsync(() => board.Instance.OpenProjectPreview.InvokeAsync(second));
        cut.WaitForElement("[data-testid='project-dirty-close']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-dirty-discard']").ClickAsync(new()));
        await replace;
        Assert.Equal(second, cut.FindComponent<ProjectModalHost>().Instance.Editor.Id);
        Assert.Contains(second.ToString("D"), navigation.Uri);
        Assert.Equal("Original guarded Project", (await projects.GetAsync(first)).Name);
    }

    [Fact]
    public async Task Peer_definition_changes_refresh_cards_without_replacing_the_open_editor_or_unsaved_input() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projects = harness.Context.Services.GetRequiredService<ProjectsService>();
        var id = await CreateProjectAsync(projects, "Observed native project");
        var cut = RenderProjectsPage(harness);
        var board = cut.FindComponent<ProjectsBoard>();
        await cut.InvokeAsync(() => board.Instance.OpenProjectPreview.InvokeAsync(id));
        var modal = cut.FindComponent<ProjectModalHost>().Instance;
        var draft = modal.Draft;
        var context = draft.EditContext;
        await cut.InvokeAsync(() => modal.SwitchToEditor.InvokeAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = "My unsaved native text 東京" }));
        var input = cut.Find("[data-testid='project-name-input']");
        var peer = await projects.GetAsync(id);
        peer.Name = "Peer committed project name";

        Assert.True((await projects.SaveAsync(peer)).IsSuccess);

        cut.WaitForAssertion(() => Assert.Equal(peer.Name, Assert.Single(board.Instance.ProjectSummaries).Name), TimeSpan.FromSeconds(5));
        Assert.Same(modal, cut.FindComponent<ProjectModalHost>().Instance);
        Assert.Same(draft, modal.Draft);
        Assert.Same(context, modal.Draft.EditContext);
        Assert.Equal("My unsaved native text 東京", draft.Model.Name);
        Assert.Equal("My unsaved native text 東京", cut.Find("[data-testid='project-name-input']").GetAttribute("value"));
        Assert.Equal(id, draft.Model.Id);
        await CanDoItAll.Tests.Support.ProjectLifecycleTestCommands.DeleteAsync(harness.Context.Services, id);
        cut.WaitForAssertion(() => Assert.Empty(board.Instance.ProjectSummaries), TimeSpan.FromSeconds(5));
        Assert.Same(modal, cut.FindComponent<ProjectModalHost>().Instance);
        Assert.Same(context, modal.Draft.EditContext);
        Assert.Equal("My unsaved native text 東京", draft.Model.Name);
    }

    [Fact]
    public async Task Current_project_access_revocation_retires_the_workspace_and_open_private_editor() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projects = harness.Context.Services.GetRequiredService<ProjectsService>();
        var id = await CreateProjectAsync(projects, "Private native project");
        var cut = RenderProjectsPage(harness);
        await cut.InvokeAsync(() => cut.FindComponent<ProjectsBoard>().Instance.OpenProjectPreview.InvokeAsync(id));
        ((CanDoItAll.Tests.Support.EditingUiTestAccess)harness.Context.Services
            .GetRequiredService<CanDoItAll.Editing.IEditingUiAccess>()).Allowed = false;
        var peer = await projects.GetAsync(id);
        peer.Name = "Retired private project";

        Assert.True((await projects.SaveAsync(peer)).IsSuccess);

        cut.WaitForElement("[data-testid='projects-access-unavailable']", TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindComponents<ProjectsBoard>());
        Assert.Empty(cut.FindComponents<ProjectModalHost>());
        Assert.DoesNotContain(peer.Name, cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelled_new_project_cannot_transfer_planned_objects_to_another_editor() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projects = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid projectId = await CreateProjectAsync(projects, "Successor project");
        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Successor project", cut.Markup));
        await cut.InvokeAsync(() => cut.Find("[data-testid='projects-new-button']").ClickAsync(new()));
        for (int step = 0; step < 3; step++) {
            await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent.Trim() == "Next").ClickAsync(new()));
        }
        await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Trim() == "Add planned object").ClickAsync(new()));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-starter-title']").ChangeAsync(new() { Value = "Abandoned plan" }));
        await ProjectsPageTestActions.CloseEditorAsync(cut);
        await cut.InvokeAsync(() => cut.FindAll("[data-testid='project-card']")
            .Single(card => card.TextContent.Contains("Successor project", StringComparison.Ordinal))
            .QuerySelector("[data-testid='project-card-details-button']")!.ClickAsync(new()));
        Assert.Equal(projectId, cut.FindComponent<ProjectModalHost>().Instance.Editor.Id);
        Assert.Empty(cut.FindComponent<ProjectModalHost>().Instance.StarterObjects);
    }

    [Fact]
    public async Task Save_captures_the_last_unicode_name_input_without_blur() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projects = harness.Context.Services.GetRequiredService<ProjectsService>();
        var cut = RenderProjectsPage(harness);
        await cut.InvokeAsync(() => cut.Find("[data-testid='projects-new-button']").ClickAsync(new()));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = "Žluťoučký 東京" }));
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-testid='project-save-button']").HasAttribute("disabled")));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-save-button']").ClickAsync(new()));
        Assert.Equal("Žluťoučký 東京", Assert.Single(await projects.ListAsync()).Name);
    }

    [Fact]
    public async Task Project_files_pilot_accepts_each_registered_viewer_family()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var composition = harness.Context.Services.GetRequiredService<FileInteractionComponentComposition>();
        var coordinator = harness.Context.Services.GetRequiredService<IProjectFilesPilotCoordinator>();
        Guid projectId = await CreateProjectAsync(projectsService, "File viewer profiles");
        string projectFiles = CreateProjectFilesDirectory(harness, projectId);
        string[] fileNames =
        [
            "notes.txt",
            "README.md",
            "data.json",
            "diagram.mermaid",
            "diagram.svg",
            "image.png",
            "manual.pdf"
        ];
        foreach (string fileName in fileNames)
        {
            await File.WriteAllBytesAsync(Path.Combine(projectFiles, fileName), [1, 2, 3]);
        }

        await using ProjectFilesPilotWorkspace workspace = await coordinator.OpenAsync(
            projectId,
            "File viewer profiles");
        await workspace.Browser.InitializeAsync();
        Assert.Equal(fileNames.Length, workspace.Browser.Snapshot.Items.Count);

        foreach (FileBrowserItem item in workspace.Browser.Snapshot.Items)
        {
            await using ProjectFilesPilotInteraction interaction = await coordinator.ActivateAsync(workspace, item.Key);
            FileInteractionResolution resolution = composition.Core.Profiles.Resolve(interaction.Request);

            Assert.True(resolution.IsResolved, item.Name);
            Assert.NotEqual(FileInteractionMatchKind.Fallback, Assert.Single(resolution.Candidates).MatchKind);
            Assert.True(
                composition.Renderers.Resolve(resolution.Profile!.Id, FileInteractionMode.View).IsResolved,
                item.Name);
        }
    }

    [Fact]
    public async Task Project_files_pilot_opens_authorized_markdown_after_browser_replacement()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid projectId = await CreateProjectAsync(projectsService, "File pilot project");
        string projectFiles = CreateProjectFilesDirectory(harness, projectId);
        await File.WriteAllTextAsync(
            Path.Combine(projectFiles, "pilot-readme.md"),
            "# Project file pilot\n\nAuthorized content.");

        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("File pilot project", cut.Markup));
        var projectCard = cut.FindAll("[data-testid='project-card']")
            .Single(card => card.TextContent.Contains("File pilot project", StringComparison.Ordinal));

        projectCard.QuerySelector("[data-testid='project-card-files-button']")!.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.NotNull(cut.Find("[data-testid='project-files-dialog']"));
            Assert.Contains("pilot-readme.md", cut.Markup);
        });
        var fileButton = cut.FindAll(".ft-file-browser__item-main")
            .Single(button => button.TextContent.Contains("pilot-readme.md", StringComparison.Ordinal));
        await File.WriteAllTextAsync(
            Path.Combine(projectFiles, "pilot-readme.md"),
            "# Project file pilot\n\nReplaced authorized content.");
        fileButton.KeyUp("Enter");

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Replaced authorized content.", cut.Find("[data-testid='interaction-markdown-view']").TextContent);
            Assert.Empty(cut.FindAll(".ft-file-browser"));
            Assert.Empty(cut.FindAll("[data-testid='interaction-mode-edit']"));
        });
    }

    [Fact]
    public async Task Project_files_pilot_bounds_rendered_page_and_searches_progressively()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid projectId = await CreateProjectAsync(projectsService, "Bounded file project");
        string projectFiles = CreateProjectFilesDirectory(harness, projectId);
        foreach (int index in Enumerable.Range(0, 120))
        {
            string fileName = index == 119 ? "needle-119.md" : $"project-file-{index:D3}.txt";
            await File.WriteAllTextAsync(Path.Combine(projectFiles, fileName), $"content {index}");
        }

        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Bounded file project", cut.Markup));
        var projectCard = cut.FindAll("[data-testid='project-card']")
            .Single(card => card.TextContent.Contains("Bounded file project", StringComparison.Ordinal));
        projectCard.QuerySelector("[data-testid='project-card-files-button']")!.Click();

        cut.WaitForAssertion(() => Assert.Equal(50, cut.FindAll(".ft-file-browser__list tbody tr").Count));
        cut.Find("select[aria-label='Search scope']").Change("Progressive");
        cut.Find("input[aria-label='Search files and folders']").Input("needle-119");

        cut.WaitForAssertion(() =>
        {
            Assert.Single(cut.FindAll(".ft-file-browser__list tbody tr"));
            Assert.Contains("needle-119.md", cut.Find(".ft-file-browser__list tbody tr").TextContent);
            Assert.Contains("120 inspected", cut.Markup);
            Assert.Contains("1 retained", cut.Markup);
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Project_files_pilot_interaction_survives_browser_disposal_and_revokes_on_dispose()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid projectId = await CreateProjectAsync(projectsService, "Independent file interaction");
        string projectFiles = CreateProjectFilesDirectory(harness, projectId);
        await File.WriteAllTextAsync(
            Path.Combine(projectFiles, "independent.md"),
            "# Independent content");
        var coordinator = harness.Context.Services.GetRequiredService<IProjectFilesPilotCoordinator>();
        ProjectFilesPilotWorkspace workspace = await coordinator.OpenAsync(projectId, "Independent file interaction");
        await workspace.Browser.InitializeAsync();
        FileBrowserItem item = Assert.Single(workspace.Browser.Snapshot.Items);

        ProjectFilesPilotInteraction interaction = await coordinator.ActivateAsync(workspace, item.Key);
        await workspace.DisposeAsync();
        await using (FileContentLease lease = await interaction.Session.ContentSource.OpenReadAsync(
                         new FileContentReadRequest(interaction.Session.File)))
        using (var reader = new StreamReader(lease.Stream))
        {
            Assert.Equal("# Independent content", await reader.ReadToEndAsync());
        }

        await interaction.DisposeAsync();
        FileAccessDeniedException exception = await Assert.ThrowsAsync<FileAccessDeniedException>(() =>
            interaction.Session.ContentSource.OpenReadAsync(
                new FileContentReadRequest(interaction.Session.File)).AsTask());
        Assert.Equal(FileAccessFailureCode.Revoked, exception.Code);
    }

    [Fact]
    public async Task Project_files_pilot_open_error_waits_for_explicit_retry()
    {
        var coordinator = new FailingProjectFilesPilotCoordinator();
        await using var harness = await ComponentTestHarness.CreateAsync(services =>
        {
            services.RemoveAll<IProjectFilesPilotCoordinator>();
            services.AddSingleton<IProjectFilesPilotCoordinator>(coordinator);
        });
        Guid projectId = Guid.NewGuid();
        var cut = harness.Context.Render<ProjectFilesDialog>(parameters => parameters
            .Add(component => component.IsOpen, true)
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Revoked project"));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Project access was revoked.", cut.Markup);
            Assert.Equal(1, coordinator.OpenCalls);
        });
        cut.Render(parameters => parameters
            .Add(component => component.IsOpen, true)
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Revoked project"));
        Assert.Equal(1, coordinator.OpenCalls);

        cut.Find("[data-testid='project-files-retry']").Click();

        cut.WaitForAssertion(() => Assert.Equal(2, coordinator.OpenCalls));
    }

    [Fact]
    public async Task Project_files_pilot_cancellation_releases_granted_handle_without_cancelled_cleanup()
    {
        using var cancellation = new CancellationTokenSource();
        var file = new FileReference("authorized", "cancelled-handle");
        var activator = new CancellingBrowseItemActivator(cancellation, file);
        var releaser = new RecordingKnownFileSessionReleaser();
        await using var harness = await ComponentTestHarness.CreateAsync(services =>
        {
            services.RemoveAll<IFileToolsBrowseItemActivator>();
            services.AddSingleton<IFileToolsBrowseItemActivator>(activator);
            services.RemoveAll<IFileToolsKnownFileSessionFactory>();
            services.AddSingleton<IFileToolsKnownFileSessionFactory, CancelledKnownFileSessionFactory>();
            services.RemoveAll<IFileToolsKnownFileSessionReleaser>();
            services.AddSingleton<IFileToolsKnownFileSessionReleaser>(releaser);
        });
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid projectId = await CreateProjectAsync(projectsService, "Cancelled activation project");
        var coordinator = harness.Context.Services.GetRequiredService<IProjectFilesPilotCoordinator>();
        await using ProjectFilesPilotWorkspace workspace = await coordinator.OpenAsync(
            projectId,
            "Cancelled activation project");
        var itemKey = new FileBrowserItemKey(new FileBrowserSourceId("cancelled-source"), "cancelled-item");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            coordinator.ActivateAsync(workspace, itemKey, cancellation.Token).AsTask());

        Assert.Equal(file, releaser.ReleasedFile);
        Assert.False(releaser.CleanupTokenWasCancellationRequested);
    }

    [Fact]
    public async Task Project_file_portfolio_replaces_removed_source_location_and_rejects_stale_item()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid alphaId = await CreateProjectAsync(projectsService, "Portfolio Alpha");
        Guid betaId = await CreateProjectAsync(projectsService, "Portfolio Beta");
        string alphaDirectory = CreateProjectFilesDirectory(harness, alphaId);
        string betaDirectory = CreateProjectFilesDirectory(harness, betaId);
        await File.WriteAllTextAsync(Path.Combine(alphaDirectory, "alpha.txt"), "alpha");
        await File.WriteAllTextAsync(Path.Combine(betaDirectory, "beta.txt"), "beta");
        IReadOnlyList<ProjectSummary> projects = await projectsService.ListAsync();
        IReadOnlyList<ProjectHierarchyLinkSummary> links = await projectsService.ListHierarchyLinksAsync();
        ProjectFileFilterProjection allProjects = ProjectFileFilterProjection.Create(
            projects,
            links,
            new ProjectFileFilter());
        var coordinator = harness.Context.Services.GetRequiredService<IProjectFilePortfolioCoordinator>();
        await using ProjectFilePortfolioWorkspace workspace = await coordinator.OpenAsync(allProjects);
        FileBrowserSourceDescriptor betaSource = workspace.Browser.Snapshot.Sources
            .Single(source => source.Description == "Portfolio Beta");

        await workspace.Browser.InitializeAsync(betaSource.Id);
        FileBrowserItem betaFile = workspace.Browser.Snapshot.Items.Single(item => item.Name == "beta.txt");
        ProjectFileFilterProjection alphaOnly = ProjectFileFilterProjection.Create(
            projects,
            links,
            new ProjectFileFilter(hierarchyProjectId: alphaId, includeSubprojects: false));

        Assert.True(await coordinator.UpdateAsync(workspace, alphaOnly));

        Assert.Single(workspace.Browser.Snapshot.Sources);
        Assert.Equal("Portfolio Alpha", workspace.Browser.Snapshot.CurrentSource?.Description);
        Assert.Equal(workspace.Browser.Snapshot.CurrentSource?.Id, workspace.Browser.Snapshot.Location?.Current.Key.SourceId);
        FileBrowserProviderException exception = await Assert.ThrowsAsync<FileBrowserProviderException>(() =>
            coordinator.ActivateAsync(workspace, betaFile.Key).AsTask());
        Assert.Equal(FileBrowserErrorCode.Conflict, exception.Error.Code);
    }

    [Fact]
    public async Task Project_file_portfolio_catalog_revision_replaces_source_set_and_preserves_valid_source()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid projectId = await CreateProjectAsync(projectsService, "Revision Project");
        string projectDirectory = CreateProjectFilesDirectory(harness, projectId);
        await File.WriteAllTextAsync(Path.Combine(projectDirectory, "revision.txt"), "revision");
        ProjectFileFilterProjection projection = ProjectFileFilterProjection.Create(
            await projectsService.ListAsync(),
            await projectsService.ListHierarchyLinksAsync(),
            new ProjectFileFilter(hierarchyProjectId: projectId, includeSubprojects: false));
        var coordinator = harness.Context.Services.GetRequiredService<IProjectFilePortfolioCoordinator>();
        await using ProjectFilePortfolioWorkspace workspace = await coordinator.OpenAsync(projection);
        FileBrowserSourceDescriptor source = Assert.Single(workspace.Browser.Snapshot.Sources);
        await workspace.Browser.InitializeAsync(source.Id);
        ProjectFilePortfolioRevision firstRevision = workspace.Revision;
        var storageCatalog = harness.Context.Services.GetRequiredService<IStorageCatalogService>();
        StorageCatalogSnapshot storage = await storageCatalog.EnsureBootstrapFileSystemStorageAsync();
        var changeSink = harness.Context.Services.GetRequiredService<IFileCatalogChangeSink>();
        var scope = new FileToolsSemanticScope(
            FileToolsSemanticScopeKind.Project,
            new FileToolsSemanticScopeId(projectId.ToString("N")),
            "Revision Project");

        changeSink.PublishScopeChanged(scope, storage.Id);

        Assert.True(await coordinator.UpdateAsync(workspace, projection));
        Assert.NotEqual(firstRevision, workspace.Revision);
        Assert.Equal(source.Id, workspace.Browser.Snapshot.CurrentSource?.Id);
        Assert.Equal(source.Id, workspace.Browser.Snapshot.Location?.Current.Key.SourceId);
    }

    [Fact]
    public async Task Project_files_tab_and_cards_share_include_subprojects_projection()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid rootId = await CreateProjectAsync(projectsService, "Shared Root");
        Guid childId = await CreateProjectAsync(projectsService, "Shared Child");
        Guid unrelatedId = await CreateProjectAsync(projectsService, "Shared Unrelated");
        await ProjectLifecycleFixture.LinkSeededProjectsAsync(harness.Context.Services, rootId, childId);
        Assert.NotEqual(Guid.Empty, unrelatedId);
        await File.WriteAllTextAsync(
            Path.Combine(CreateProjectFilesDirectory(harness, rootId), "root.txt"),
            "root");
        await File.WriteAllTextAsync(
            Path.Combine(CreateProjectFilesDirectory(harness, childId), "child.txt"),
            "child");
        var cut = RenderProjectsPage(harness);

        await cut.InvokeAsync(() => cut.Find("[data-testid='hierarchy-filter-project']").ChangeAsync(new() { Value = rootId.ToString() }));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("[data-testid='project-card']").Count));
        await cut.InvokeAsync(() => cut.FindAll("button[role='tab']")
            .Single(tab => tab.TextContent.Contains("Files", StringComparison.Ordinal))
            .ClickAsync(new()));

        cut.WaitForAssertion(() =>
        {
            var pane = cut.Find("[data-testid='project-files-portfolio-pane']");
            Assert.Contains("2 project(s) · 2 source(s)", pane.TextContent);
        });

        await cut.InvokeAsync(() => cut.Find("[data-testid='project-include-subprojects-filter']").ChangeAsync(new() { Value = false }));

        cut.WaitForAssertion(() =>
        {
            var pane = cut.Find("[data-testid='project-files-portfolio-pane']");
            Assert.Contains("1 project(s) · 1 source(s)", pane.TextContent);
        });
        await cut.InvokeAsync(() => cut.FindAll("button[role='tab']")
            .Single(tab => tab.TextContent.Contains("Cards", StringComparison.Ordinal))
            .ClickAsync(new()));
        cut.WaitForAssertion(() =>
        {
            var card = Assert.Single(cut.FindAll("[data-testid='project-card']"));
            Assert.Contains("Shared Root", card.TextContent);
        });
    }

    [Fact]
    public async Task Project_files_portfolio_error_waits_for_explicit_retry()
    {
        var coordinator = new FailingProjectFilePortfolioCoordinator();
        await using var harness = await ComponentTestHarness.CreateAsync(services =>
        {
            services.RemoveAll<IProjectFilePortfolioCoordinator>();
            services.AddSingleton<IProjectFilePortfolioCoordinator>(coordinator);
        });
        var project = new ProjectSummary(
            Guid.NewGuid(),
            "Denied portfolio",
            ProjectStatus.Active,
            "Discovery",
            PhaseCount: 1,
            ParentCount: 0,
            ChildCount: 0,
            DateTimeOffset.UtcNow);
        ProjectFileFilterProjection projection = ProjectFileFilterProjection.Create(
            [project],
            [],
            new ProjectFileFilter());
        var cut = harness.Context.Render<ProjectFilesPortfolioPane>(parameters => parameters
            .Add(component => component.Projection, projection));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Portfolio access was revoked.", cut.Markup);
            Assert.Equal(1, coordinator.OpenCalls);
        });
        cut.Render(parameters => parameters
            .Add(component => component.Projection, projection));
        Assert.Equal(1, coordinator.OpenCalls);

        cut.Find("[data-testid='project-files-portfolio-retry']").Click();

        cut.WaitForAssertion(() => Assert.Equal(2, coordinator.OpenCalls));
    }

    [Fact]
    public async Task Project_files_portfolio_opens_authorized_file_after_browser_disposal()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        Guid projectId = await CreateProjectAsync(projectsService, "Portfolio open project");
        string projectDirectory = CreateProjectFilesDirectory(harness, projectId);
        await File.WriteAllTextAsync(
            Path.Combine(projectDirectory, "portfolio-open.md"),
            "# Portfolio interaction\n\nAuthorized aggregate content.");
        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Portfolio open project", cut.Markup));
        await cut.InvokeAsync(() => cut.FindAll("button[role='tab']")
            .Single(tab => tab.TextContent.Contains("Files", StringComparison.Ordinal))
            .ClickAsync(new MouseEventArgs()));
        cut.WaitForAssertion(() => Assert.Contains("portfolio-open.md", cut.Markup));

        await cut.InvokeAsync(() => cut.FindAll(".ft-file-browser__item-main")
            .Single(button => button.TextContent.Contains("portfolio-open.md", StringComparison.Ordinal))
            .KeyUpAsync(new KeyboardEventArgs { Key = "Enter" }));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Authorized aggregate content.", cut.Find("[data-testid='interaction-markdown-view']").TextContent);
            Assert.Empty(cut.FindAll(".ft-file-browser"));
            Assert.NotNull(cut.Find("[data-testid='project-files-portfolio-back']"));
        });
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-files-portfolio-back']").ClickAsync(new MouseEventArgs()));
        cut.WaitForAssertion(() => Assert.Contains("portfolio-open.md", cut.Markup));
    }

    [Fact]
    public async Task Saves_project_from_wizard_first_flow()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var cut = RenderProjectsPage(harness);

        await cut.InvokeAsync(() => cut.Find("[data-testid='projects-new-button']").ClickAsync(new()));
        cut.WaitForElement("[data-testid='project-name-input']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").ChangeAsync(new() { Value = "Wizard Project" }));
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-testid='project-save-button']").HasAttribute("disabled")));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-save-button']").ClickAsync(new()));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Wizard Project", cut.Markup);
            Assert.Contains("Project saved", cut.Markup);
        });
    }

    [Fact]
    public async Task Shows_saved_project_as_card_with_dashboard_action()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var cut = RenderProjectsPage(harness);

        await cut.InvokeAsync(() => cut.Find("[data-testid='projects-new-button']").ClickAsync(new()));
        cut.WaitForElement("[data-testid='project-name-input']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").ChangeAsync(new() { Value = "Card Modal Project" }));
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-testid='project-save-button']").HasAttribute("disabled")));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-save-button']").ClickAsync(new()));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Card Modal Project", cut.Markup);
            Assert.NotEmpty(cut.FindAll("[data-testid='project-card']"));
            Assert.Contains("Open dashboard tab", cut.Markup);
        });
    }

    [Fact]
    public async Task Loaded_project_editor_preserves_its_draft_and_blocks_save_after_same_id_recreation() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projects = harness.Context.Services.GetRequiredService<ProjectsService>();
        var projectId = await CreateProjectAsync(projects, "Original editor lifetime");
        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Original editor lifetime", cut.Markup));
        var card = cut.FindAll("[data-testid='project-card']")
            .Single(item => item.TextContent.Contains("Original editor lifetime", StringComparison.Ordinal));
        card.QuerySelector("[data-testid='project-card-details-button']")!.Click();
        cut.WaitForElement("[data-testid='projects-detail-modal']");
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Edit name and details").Click();
        cut.WaitForElement("[data-testid='project-name-input']");
        cut.Find("[data-testid='project-name-input']").Change("Stale editor attempt");
        var modal = cut.FindComponent<ProjectModalHost>();
        var draft = modal.Instance.Draft;
        var original = draft.Original;
        await ProjectLifecycleFixture.DeleteSeededProjectAsync(harness.Context.Services, projectId);
        Assert.True((await projects.CreateAsync(projectId, new() { Name = "Restored current lifetime" })).IsSuccess);
        cut.WaitForAssertion(() => Assert.True(cut.Find("[data-testid='project-save-button']").HasAttribute("disabled")));
        await cut.InvokeAsync(() => modal.Instance.Save.InvokeAsync(draft.Capture()));
        Assert.Same(original, draft.Original);
        Assert.Equal("Stale editor attempt", draft.Model.Name);
        Assert.True(draft.Definition.IsOutdated);
        Assert.True(draft.CanCompare);
        Assert.Equal("Restored current lifetime", (await projects.GetAsync(projectId)).Name);
    }

    [Fact]
    public async Task Project_overview_modal_explains_that_header_uses_saved_project_name()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var projectId = await CreateProjectAsync(projectsService, "Explained Project");

        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Explained Project", cut.Markup));
        var projectCard = cut.FindAll("[data-testid='project-card']")
            .Single(card => card.TextContent.Contains("Explained Project", StringComparison.Ordinal));

        projectCard.QuerySelector("[data-testid='project-card-details-button']")!.Click();

        cut.WaitForAssertion(() =>
        {
            var modal = cut.Find("[data-testid='projects-detail-modal']");

            Assert.Contains("Explained Project", modal.TextContent);
            Assert.Contains("This header uses the saved project name.", modal.TextContent);
            Assert.Contains("Edit name and details", modal.TextContent);
        });

        Assert.NotEqual(Guid.Empty, projectId);
    }

    [Fact]
    public async Task Cancelling_project_deletion_keeps_its_listed_file_and_binding() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var services = harness.Context.Services;
        var project = await CreateProjectAsync(services.GetRequiredService<ProjectsService>(), "Budget review");
        var workbench = services.GetRequiredService<ProjectWorkbenchService>();
        var admission = (await workbench.GetStructureAsync(project)).ExpectedProjectAdmission!;
        var file = await workbench.CreateObjectAsync(project, new(ProjectObjectType.File, "Budget", "", "", $"project:{project:D}",
            ObjectSubtype: "text", Media: new("budget.txt", "text/plain", Convert.ToBase64String("Materials"u8))) {
            ExpectedProjectAdmission = admission
        });
        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Budget review", cut.Markup));
        var card = cut.FindAll("[data-testid='project-card']").Single(row => row.TextContent.Contains("Budget review", StringComparison.Ordinal));
        card.QuerySelector("[data-testid='project-card-details-button']")!.Click();
        cut.WaitForElement("[data-testid='projects-detail-modal']");
        cut.FindAll("button").Single(button => button.TextContent.Contains("Edit name and details", StringComparison.Ordinal)).Click();
        cut.WaitForElement("[data-testid='project-delete-button']").Click();
        cut.WaitForAssertion(() => Assert.Contains("nodes: 1. File bindings: 1.", cut.Find("[data-testid='delete-impact-summary']").TextContent));
        cut.Find("[data-testid='destructive-action-cancel']").Click();
        Assert.Contains((await workbench.GetStructureAsync(project)).Nodes, node => node.Id == file.Id && node.MediaOriginalFileName == "budget.txt");
    }

    [Fact]
    public async Task Partial_project_deletion_closes_stale_editor_and_exposes_explicit_cleanup_retry()
    {
        var participant = new FailOnceProjectDeletionParticipant();
        await using var harness = await ComponentTestHarness.CreateAsync(services =>
            services.AddSingleton<IProjectDeletionParticipant>(participant));
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var projectId = await CreateProjectAsync(projectsService, "Partial deletion project");
        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Partial deletion project", cut.Markup));
        var projectCard = cut.FindAll("[data-testid='project-card']")
            .Single(card => card.TextContent.Contains("Partial deletion project", StringComparison.Ordinal));
        projectCard.QuerySelector("[data-testid='project-card-details-button']")!.Click();
        cut.WaitForElement("[data-testid='projects-detail-modal']");
        cut.FindAll("button")
            .Single(button => button.TextContent.Contains("Edit name and details", StringComparison.Ordinal))
            .Click();
        cut.WaitForElement("[data-testid='project-delete-button']").Click();
        cut.WaitForAssertion(() => Assert.Contains("File bindings: 0", cut.Find("[data-testid='delete-impact-summary']").TextContent));
        cut.Find("[data-testid='delete-confirm-name']").Input("wrong name");
        cut.Find("[data-testid='delete-confirm-impact']").Change(true);
        Assert.True(cut.Find("[data-testid='destructive-action-confirm']").HasAttribute("disabled"));
        cut.Find("[data-testid='destructive-action-cancel']").Click();
        Assert.Single(cut.FindAll("[data-testid='project-delete-button']"));
        cut.Find("[data-testid='project-delete-button']").Click();
        cut.WaitForAssertion(() => Assert.Contains("File bindings: 0", cut.Find("[data-testid='delete-impact-summary']").TextContent));
        cut.Find("[data-testid='delete-confirm-name']").Input("Partial deletion project");
        Assert.True(cut.Find("[data-testid='destructive-action-confirm']").HasAttribute("disabled"));
        cut.Find("[data-testid='delete-confirm-impact']").Change(true);
        cut.Find("[data-testid='destructive-action-confirm']").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Empty(cut.FindAll("[data-testid='projects-detail-modal']"));
            Assert.DoesNotContain(
                cut.FindAll("[data-testid='project-card']"),
                card => card.TextContent.Contains("Partial deletion project", StringComparison.Ordinal));
            Assert.Contains("Project deletion committed", cut.Find("[data-testid='project-deletion-notice']").TextContent);
            var pending = Assert.Single(cut.FindComponent<ProjectDeletionStatusSurface>().Instance.Pending);
            Assert.Equal(projectId, pending.Target.ProjectId);
            Assert.Equal(participant.Id, pending.Target.ParticipantId);
            Assert.NotNull(cut.Find("[data-testid='project-cleanup-open']"));
        });

        await cut.InvokeAsync(() => cut.Find("[data-testid='project-cleanup-open']").ClickAsync(new()));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-deletion-retry']").ClickAsync(new()));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Selected cleanup completed", cut.Find("[data-testid='project-deletion-notice']").TextContent);
            Assert.Empty(cut.FindAll("[data-testid='project-deletion-retry']"));
        });
        Assert.Equal(projectId, participant.LastProjectId);
        Assert.Equal(2, participant.CompleteCalls);
    }

    [Fact]
    public async Task Filters_direct_subprojects_of_the_selected_project()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var parentProjectId = await CreateProjectAsync(projectsService, "Alpha parent");
        var childProjectId = await CreateProjectAsync(projectsService, "Beta child");
        var unrelatedProjectId = await CreateProjectAsync(projectsService, "Gamma unrelated");

        await ProjectLifecycleFixture.LinkSeededProjectsAsync(harness.Context.Services, parentProjectId, childProjectId);
        Assert.NotEqual(Guid.Empty, unrelatedProjectId);

        var cut = RenderProjectsPage(harness);

        cut.WaitForAssertion(() => Assert.Contains("Alpha parent", cut.Find("[data-testid='hierarchy-filter-project']").InnerHtml));
        await cut.InvokeAsync(() => cut.Find("[data-testid='hierarchy-filter-project']").ChangeAsync(new() { Value = parentProjectId.ToString() }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='hierarchy-filter-mode']").ChangeAsync(new() { Value = ProjectHierarchyFilterMode.Children.ToString() }));

        cut.WaitForAssertion(() =>
        {
            var cards = cut.FindAll("[data-testid='project-card']");

            var card = Assert.Single(cards);
            Assert.Contains("Beta child", card.TextContent);
        });
    }

    [Fact]
    public async Task Shows_only_main_projects_until_a_project_is_selected()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var parentProjectId = await CreateProjectAsync(projectsService, "Main Alpha");
        var childProjectId = await CreateProjectAsync(projectsService, "Nested Beta");
        var unrelatedProjectId = await CreateProjectAsync(projectsService, "Main Gamma");

        await ProjectLifecycleFixture.LinkSeededProjectsAsync(harness.Context.Services, parentProjectId, childProjectId);
        Assert.NotEqual(Guid.Empty, unrelatedProjectId);

        var cut = RenderProjectsPage(harness);

        cut.WaitForAssertion(() =>
        {
            var cards = cut.FindAll("[data-testid='project-card']");
            Assert.Equal(2, cards.Count);
            Assert.Contains(cards, card => card.TextContent.Contains("Main Alpha", StringComparison.Ordinal));
            Assert.Contains(cards, card => card.TextContent.Contains("Main Gamma", StringComparison.Ordinal));
            Assert.DoesNotContain(cards, card => card.TextContent.Contains("Nested Beta", StringComparison.Ordinal));

            var projectSelector = cut.Find("[data-testid='hierarchy-filter-project']");
            Assert.Contains("Main Alpha", projectSelector.InnerHtml);
            Assert.DoesNotContain("Nested Beta", projectSelector.InnerHtml);
        });
    }

    [Fact]
    public async Task Project_tree_selection_filters_selected_project_and_subprojects()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var parentProjectId = await CreateProjectAsync(projectsService, "Scope Alpha");
        var childProjectId = await CreateProjectAsync(projectsService, "Scope Beta");
        var grandchildProjectId = await CreateProjectAsync(projectsService, "Scope Gamma");
        var unrelatedProjectId = await CreateProjectAsync(projectsService, "Scope Delta");

        await ProjectLifecycleFixture.LinkSeededProjectsAsync(harness.Context.Services, parentProjectId, childProjectId);
        await ProjectLifecycleFixture.LinkSeededProjectsAsync(harness.Context.Services, childProjectId, grandchildProjectId);
        Assert.NotEqual(Guid.Empty, unrelatedProjectId);

        var cut = RenderProjectsPage(harness);

        cut.WaitForAssertion(() => Assert.Contains("Scope Alpha", cut.Markup));
        cut.Find($"[data-testid='projects-tree-node-{parentProjectId:N}']").Click();

        cut.WaitForAssertion(() =>
        {
            var cards = cut.FindAll("[data-testid='project-card']");

            Assert.Equal(3, cards.Count);
            Assert.Contains(cards, card => card.TextContent.Contains("Scope Alpha", StringComparison.Ordinal));
            Assert.Contains(cards, card => card.TextContent.Contains("Scope Beta", StringComparison.Ordinal));
            Assert.Contains(cards, card => card.TextContent.Contains("Scope Gamma", StringComparison.Ordinal));
            Assert.DoesNotContain(cards, card => card.TextContent.Contains("Scope Delta", StringComparison.Ordinal));
            Assert.Empty(cut.FindAll("[data-testid='projects-detail-modal']"));
        });
    }

    [Fact]
    public async Task Project_tree_toggle_collapses_root_project_children()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var parentProjectId = await CreateProjectAsync(projectsService, "Collapsible parent");
        var childProjectId = await CreateProjectAsync(projectsService, "Hidden child");

        await ProjectLifecycleFixture.LinkSeededProjectsAsync(harness.Context.Services, parentProjectId, childProjectId);

        var cut = RenderProjectsPage(harness);

        cut.WaitForAssertion(() =>
        {
            Assert.NotEmpty(cut.FindAll($"[data-testid='projects-tree-children-{parentProjectId:N}']"));
            Assert.NotEmpty(cut.FindAll($"[data-testid='projects-tree-node-{childProjectId:N}']"));
        });

        var parentNode = cut.Find($"[data-testid='projects-tree-node-{parentProjectId:N}']");
        var toggle = parentNode.Closest(".cda-treeview__row-shell")
            ?.QuerySelector("button.cda-treeview__toggle")
            ?? throw new InvalidOperationException("The project tree toggle was not rendered.");

        toggle.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal("false", cut.Find($"[data-testid='projects-tree-node-{parentProjectId:N}']").GetAttribute("aria-expanded"));
            Assert.Empty(cut.FindAll($"[data-testid='projects-tree-children-{parentProjectId:N}']"));
            Assert.Empty(cut.FindAll($"[data-testid='projects-tree-node-{childProjectId:N}']"));
        });
    }

    [Fact]
    public async Task Subprojects_modal_supports_recursive_drill_down()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var parentProjectId = await CreateProjectAsync(projectsService, "Root project");
        var childProjectId = await CreateProjectAsync(projectsService, "Nested child");
        var grandchildProjectId = await CreateProjectAsync(projectsService, "Nested grandchild");

        await ProjectLifecycleFixture.LinkSeededProjectsAsync(harness.Context.Services, parentProjectId, childProjectId);
        await ProjectLifecycleFixture.LinkSeededProjectsAsync(harness.Context.Services, childProjectId, grandchildProjectId);

        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Root project", cut.Markup));

        var parentCard = cut.FindAll("[data-testid='project-card']")
            .Single(card => card.TextContent.Contains("Root project", StringComparison.Ordinal));
        parentCard.QuerySelector("[data-testid='project-card-subprojects-button']")!.Click();

        cut.WaitForAssertion(() =>
        {
            var modal = cut.Find("[data-testid='projects-hierarchy-modal']");

            Assert.Contains("Nested child", modal.TextContent);
        });

        var childCard = cut.FindAll("[data-testid='hierarchy-subproject-card']")
            .Single(card => card.TextContent.Contains("Nested child", StringComparison.Ordinal));
        childCard.QuerySelector("[data-testid='hierarchy-card-subprojects-button']")!.Click();

        cut.WaitForAssertion(() =>
        {
            var modal = cut.Find("[data-testid='projects-hierarchy-modal']");

            Assert.Contains("Nested grandchild", modal.TextContent);
        });
    }

    [Fact]
    public async Task Project_card_places_gantt_after_structure_and_opens_gantt_tab()
    {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var projectsService = harness.Context.Services.GetRequiredService<ProjectsService>();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var projectId = await CreateProjectAsync(projectsService, "Gantt tab project");

        var cut = RenderProjectsPage(harness);
        cut.WaitForAssertion(() => Assert.Contains("Gantt tab project", cut.Markup));
        var projectCard = cut.FindAll("[data-testid='project-card']")
            .Single(card => card.TextContent.Contains("Gantt tab project", StringComparison.Ordinal));
        var structureButton = projectCard.QuerySelector("[data-testid='project-card-structure-button']")
            ?? throw new InvalidOperationException("The project card structure button was not rendered.");
        var ganttButton = projectCard.QuerySelector("[data-testid='project-card-gantt-button']")
            ?? throw new InvalidOperationException("The project card Gantt button was not rendered.");

        Assert.Equal("Open Gantt tab", ganttButton.GetAttribute("title"));
        Assert.Equal("Open Gantt tab", ganttButton.GetAttribute("aria-label"));
        Assert.Equal("project-card-gantt-button", structureButton.NextElementSibling?.GetAttribute("data-testid"));

        ganttButton.Click();

        cut.WaitForAssertion(() =>
            Assert.Equal($"{navigation.BaseUri}projects/{projectId:D}/structure?tab=gantt", navigation.Uri));
    }

    [Fact]
    public async Task Package_import_requires_a_package_path()
    {
        var targetProfile = CreateDatabaseProfileSummary("Import target");
        await using var harness = await ComponentTestHarness.CreateAsync(services =>
        {
            services.RemoveAll<IDatabaseProfileService>();
            services.AddSingleton<IDatabaseProfileService>(
                new StubDatabaseProfileService([targetProfile]));
        });
        var cut = RenderProjectsPage(harness);

        Assert.Empty(cut.FindAll("[data-testid='projects-package-path-input']"));
        cut.Find("[data-testid='projects-package-dialog-button']").Click();
        cut.WaitForElement("[data-testid='projects-import-package-button']");
        Assert.True(cut.Find("[data-testid='projects-import-package-button']")
            .HasAttribute("disabled"));
        cut.Find("[data-testid='projects-package-target-profile-select']")
            .Change(targetProfile.Id.ToString());
        cut.WaitForAssertion(() =>
            Assert.False(cut.Find("[data-testid='projects-import-package-button']")
                .HasAttribute("disabled")));
        cut.Find("[data-testid='projects-import-package-button']").Click();

        cut.WaitForAssertion(() =>
        {
            var message = cut.Find("[data-testid='projects-package-message']");

            Assert.Contains("Choose a project package path", message.TextContent);
        });
    }

    [Fact]
    public async Task Package_import_lists_only_safe_targets_and_passes_the_selected_profile()
    {
        var activeProfile = CreateDatabaseProfileSummary(
            "Active profile",
            isActive: true);
        var pendingProfile = CreateDatabaseProfileSummary(
            "Pending restart profile",
            isPendingRestartActivation: true);
        var runtimeLockedProfile = CreateDatabaseProfileSummary(
            "Runtime override profile",
            isRuntimeLocked: true);
        var eligibleProfile = CreateDatabaseProfileSummary("Eligible target");
        var packageService = new RecordingProjectPackageService();
        await using var harness = await ComponentTestHarness.CreateAsync(services =>
        {
            services.RemoveAll<IDatabaseProfileService>();
            services.AddSingleton<IDatabaseProfileService>(
                new StubDatabaseProfileService([
                    activeProfile,
                    pendingProfile,
                    runtimeLockedProfile,
                    eligibleProfile
                ]));
            services.RemoveAll<IProjectPackageService>();
            services.AddSingleton<IProjectPackageService>(packageService);
        });
        var cut = RenderProjectsPage(harness);

        cut.Find("[data-testid='projects-package-dialog-button']").Click();
        cut.WaitForAssertion(() =>
        {
            var loadedSelector = cut.Find(
                "[data-testid='projects-package-target-profile-select']");
            Assert.Contains(eligibleProfile.DisplayName, loadedSelector.TextContent);
            Assert.DoesNotContain(activeProfile.DisplayName, loadedSelector.TextContent);
            Assert.DoesNotContain(pendingProfile.DisplayName, loadedSelector.TextContent);
            Assert.DoesNotContain(runtimeLockedProfile.DisplayName, loadedSelector.TextContent);
        });
        var selector = cut.Find(
            "[data-testid='projects-package-target-profile-select']");
        selector.Change(eligibleProfile.Id.ToString());
        cut.Find("[data-testid='projects-package-path-input']")
            .Input(@"C:\packages\portfolio.zip");
        cut.Find("[data-testid='projects-import-package-button']").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.NotNull(packageService.LastImportRequest);
            Assert.Equal(
                eligibleProfile.Id,
                packageService.LastImportRequest.TargetProfileId);
            Assert.Equal(
                @"C:\packages\portfolio.zip",
                packageService.LastImportRequest.PackagePath);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Package_import_cleanup_warning_or_unknown_outcome_preserves_evidence_and_blocks_repeat(bool unconfirmed) {
        var target = CreateDatabaseProfileSummary("Original import target");
        var otherTarget = CreateDatabaseProfileSummary("Later selected target");
        var profiles = new StubDatabaseProfileService([target, otherTarget]);
        var manifest = new ProjectPackageManifest { PackageId = Guid.NewGuid(), TotalRecordCount = 7 };
        const string unknownMessage = "Import acknowledgement is unconfirmed; inspect the original target and retained files.";
        var service = new RecordingProjectPackageService {
            ImportResult = unconfirmed
                ? Result<ProjectPackageImportResult>.Failure(Error.Failure(unknownMessage, ProjectPackageErrorCodes.ImportOutcomeUnconfirmed))
                : Result<ProjectPackageImportResult>.Success(new(manifest, 7, 3) { Warning = ProjectPackageImportWarning.CleanupIncomplete })
        };
        await using var harness = await ComponentTestHarness.CreateAsync(services => {
            services.RemoveAll<IDatabaseProfileService>();
            services.AddSingleton<IDatabaseProfileService>(profiles);
            services.RemoveAll<IProjectPackageService>();
            services.AddSingleton<IProjectPackageService>(service);
        });
        var cut = RenderProjectsPage(harness);
        cut.Find("[data-testid='projects-package-dialog-button']").Click();
        cut.WaitForAssertion(() => Assert.Contains(target.DisplayName,
            cut.Find("[data-testid='projects-package-target-profile-select']").TextContent));
        cut.Find("[data-testid='projects-package-target-profile-select']").Change(target.Id.ToString());
        cut.Find("[data-testid='projects-package-path-input']").Input("portfolio.zip");
        await cut.InvokeAsync(() => cut.Find("[data-testid='projects-import-package-button']").ClickAsync(new()));
        cut.WaitForAssertion(() => {
            var message = cut.Find("[data-testid='projects-package-message']");
            Assert.Contains("projects-board__package-message--error", message.ClassName);
            if (unconfirmed) {
                Assert.Contains(unknownMessage, message.TextContent);
                Assert.DoesNotContain("Imported 7", message.TextContent);
            } else {
                Assert.Contains($"Imported 7 project record(s) from {manifest.PackageId:N} into {target.Id:D}", message.TextContent);
                Assert.Contains("The import committed, but cleanup needs operator review", message.TextContent);
                Assert.Contains("Do not repeat this import", message.TextContent);
            }
            Assert.True(cut.Find("[data-testid='projects-import-package-button']").HasAttribute("disabled"));
        });
        var terminalMessage = cut.Find("[data-testid='projects-package-message']").TextContent;
        cut.Find("[data-testid='projects-package-target-profile-select']").Change(otherTarget.Id.ToString());
        cut.Find("[data-testid='projects-package-path-input']").Input("later-package.zip");
        profiles.FailReads = true;
        await cut.InvokeAsync(() => cut.FindComponent<ProjectsBoard>().Instance.OpenProjectPreview.InvokeAsync(Guid.NewGuid()));
        await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent == "Retry project reads").ClickAsync(new()));
        cut.WaitForAssertion(() => {
            Assert.Contains("Unable to read package targets", cut.Find("[data-testid='projects-read-error']").TextContent);
            Assert.Equal(terminalMessage, cut.Find("[data-testid='projects-package-message']").TextContent);
            Assert.True(cut.Find("[data-testid='projects-import-package-button']").HasAttribute("disabled"));
        });
        await cut.InvokeAsync(() => cut.FindComponent<ProjectsBoard>().Instance.ImportProjectsPackage.InvokeAsync());
        Assert.Equal(1, service.ImportCalls);
        Assert.Equal(target.Id, service.LastImportRequest!.TargetProfileId);
    }

    // The router renders the page only at its own route, and the page applies and writes its URL state only there.
    private static IRenderedComponent<ProjectsPage> RenderProjectsPage(ComponentTestHarness harness) {
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo("/projects");
        var cut = harness.Context.Render<ProjectsPage>();
        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<ProjectModalHost>().Instance.SubmissionReady));
        return cut;
    }

    private static async Task<Guid> CreateProjectAsync(ProjectsService projectsService, string name)
    {
        var result = await projectsService.SaveAsync(new ProjectEditorModel
        {
            Name = name,
            Description = $"{name} description",
            Objective = $"{name} objective",
            CurrentPhase = "Discovery"
        });

        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private static DatabaseProfileSummary CreateDatabaseProfileSummary(
        string displayName,
        bool isActive = false,
        bool isRuntimeLocked = false,
        bool isPendingRestartActivation = false)
        => new(
            Guid.NewGuid(),
            displayName,
            DatabaseProviderKind.PostgreSql,
            DatabaseProfileSourceKind.PostgresConnection,
            $"{displayName} descriptor",
            $"{displayName} fingerprint",
            isActive,
            isRuntimeLocked,
            DateTimeOffset.UtcNow,
            LastUsedUtc: null)
        {
            IsPendingRestartActivation = isPendingRestartActivation
        };

    private static string CreateProjectFilesDirectory(ComponentTestHarness harness, Guid projectId)
    {
        var workspacePaths = harness.Context.Services.GetRequiredService<IWorkspacePathResolver>();
        string path = Path.Combine(
            workspacePaths.ResolveWorkspaceRoot(),
            "managed-files",
            "project-media",
            "files",
            projectId.ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class FailingProjectFilesPilotCoordinator : IProjectFilesPilotCoordinator
    {
        public int OpenCalls { get; private set; }

        public ValueTask<ProjectFilesPilotWorkspace> OpenAsync(
            Guid projectId,
            string projectName,
            CancellationToken cancellationToken = default)
        {
            OpenCalls++;
            return ValueTask.FromException<ProjectFilesPilotWorkspace>(new FileBrowserProviderException(
                new FileBrowserError(FileBrowserErrorCode.Forbidden, "Project access was revoked.")));
        }

        public ValueTask<ProjectFilesPilotInteraction> ActivateAsync(
            ProjectFilesPilotWorkspace workspace,
            FileBrowserItemKey itemKey,
            CancellationToken cancellationToken = default)
            => ValueTask.FromException<ProjectFilesPilotInteraction>(new NotSupportedException());
    }

    private sealed class FailingProjectFilePortfolioCoordinator : IProjectFilePortfolioCoordinator
    {
        public int OpenCalls { get; private set; }

        public ValueTask<ProjectFilePortfolioWorkspace> OpenAsync(
            ProjectFileFilterProjection projection,
            CancellationToken cancellationToken = default)
        {
            OpenCalls++;
            return ValueTask.FromException<ProjectFilePortfolioWorkspace>(new FileBrowserProviderException(
                new FileBrowserError(FileBrowserErrorCode.Forbidden, "Portfolio access was revoked.")));
        }

        public ValueTask<bool> UpdateAsync(
            ProjectFilePortfolioWorkspace workspace,
            ProjectFileFilterProjection projection,
            CancellationToken cancellationToken = default)
            => ValueTask.FromException<bool>(new NotSupportedException());

        public ValueTask<ProjectFilesPilotInteraction> ActivateAsync(
            ProjectFilePortfolioWorkspace workspace,
            FileBrowserItemKey itemKey,
            CancellationToken cancellationToken = default)
            => ValueTask.FromException<ProjectFilesPilotInteraction>(new NotSupportedException());
    }

    private sealed class CancellingBrowseItemActivator(
        CancellationTokenSource cancellation,
        FileReference file) : IFileToolsBrowseItemActivator
    {
        public ValueTask<FileToolsKnownFileActivation> ActivateAsync(
            FileToolsSemanticScope scope,
            FileBrowserItemKey itemKey,
            FileToolsKnownFileIntent intent,
            CancellationToken cancellationToken = default)
        {
            cancellation.Cancel();
            return ValueTask.FromResult(new FileToolsKnownFileActivation(
                new FileToolsKnownFileRequest(scope, file, intent),
                "cancelled.txt",
                "text/plain",
                size: 1));
        }
    }

    private sealed class CancelledKnownFileSessionFactory : IFileToolsKnownFileSessionFactory
    {
        public ValueTask<FileToolsKnownFileSession> CreateAsync(
            FileToolsKnownFileRequest request,
            CancellationToken cancellationToken = default,
            Func<CancellationToken, ValueTask>? authorizeRead = null,
            Func<CancellationToken, ValueTask>? authorizeWrite = null)
            => ValueTask.FromCanceled<FileToolsKnownFileSession>(cancellationToken);
    }

    private sealed class RecordingKnownFileSessionReleaser : IFileToolsKnownFileSessionReleaser
    {
        public FileReference? ReleasedFile { get; private set; }

        public bool CleanupTokenWasCancellationRequested { get; private set; }

        public ValueTask ReleaseAsync(
            FileReference file,
            CancellationToken cancellationToken = default)
        {
            ReleasedFile = file;
            CleanupTokenWasCancellationRequested = cancellationToken.IsCancellationRequested;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FailOnceProjectDeletionParticipant : IProjectDeletionParticipant
    {
        private bool pending;
        private ProjectDeletionPreparationContext? original;

        public Task<ProjectDeletionParticipantPreparation?> PrepareAsync(ProjectDeletionPreparationContext context,
            CancellationToken cancellationToken = default) {
            original = context;
            return PrepareAsync(context.Project.ProjectId, cancellationToken);
        }

        public Task<ProjectDeletionParticipantObservation> ObserveCompletionAsync(ProjectDeletionPreparationContext context, Guid recoveryId,
            CancellationToken cancellationToken = default) {
            Assert.Equal(original, context);
            Assert.Equal(RecoveryId, recoveryId);
            return Task.FromResult<ProjectDeletionParticipantObservation>(pending
                ? new ProjectDeletionParticipantObservation.Pending(ProjectDeletionRecoveryStatus.Failed)
                : new ProjectDeletionParticipantObservation.Completed(ProjectDeletionParticipantCompletion.Empty(RecoveryId)));
        }

        public ProjectDeletionParticipantId Id { get; } = new("component-test");

        public int RecoveryProtocolVersion => 1;

        public IReadOnlyCollection<ProjectDeletionPreparationScopeKey> PreparationScopeKeys { get; } = [];

        public Guid RecoveryId { get; } = Guid.NewGuid();

        public Guid LastProjectId { get; private set; }

        public int CompleteCalls { get; private set; }

        public Task<ProjectDeletionParticipantPreparation?> PrepareAsync(
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            LastProjectId = projectId;
            pending = true;
            return Task.FromResult<ProjectDeletionParticipantPreparation?>(
                new(projectId, RecoveryId));
        }

        public Task<ProjectDeletionParticipantCompletion> CompleteAsync(
            ProjectDeletionParticipantPreparation preparation,
            CancellationToken cancellationToken = default)
        {
            CompleteCalls++;
            if (CompleteCalls == 1)
            {
                return Task.FromException<ProjectDeletionParticipantCompletion>(
                    new IOException("Injected component cleanup failure."));
            }

            pending = false;
            return Task.FromResult(ProjectDeletionParticipantCompletion.Empty(RecoveryId));
        }

        public Task<IReadOnlyList<ProjectDeletionParticipantRecovery>> ListPendingRecoveriesAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProjectDeletionParticipantRecovery>>(
                pending
                    ? [new(
                        LastProjectId,
                        RecoveryId,
                        ProjectDeletionRecoveryStatus.Failed,
                        true,
                        null,
                        "Retry the exact test recovery.")]
                    : []);

        public Task<IReadOnlyList<ProjectDeletionParticipantCompletionNotice>> ListCompletionNoticesAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProjectDeletionParticipantCompletionNotice>>(
                pending || CompleteCalls == 0
                    ? []
                    : [new(
                        LastProjectId,
                        RecoveryId,
                        ProjectDeletionCompletionOperation.ProjectDeletion,
                        [])]);
    }

    private sealed class StubDatabaseProfileService(
        IReadOnlyList<DatabaseProfileSummary> profiles) : IDatabaseProfileService
    {
        public bool FailReads { get; set; }

        public Task<Result<Guid>> SaveEditorAsync(DatabaseProfileEditorModel model, ResolvedDatabaseProfile runtimeProfile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result> DeleteEditorAsync(Guid id, Guid? expectedConfigurationRevision, ResolvedDatabaseProfile runtimeProfile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DatabaseProfileSummary>> ListAsync(
            CancellationToken cancellationToken = default)
            => FailReads
                ? Task.FromException<IReadOnlyList<DatabaseProfileSummary>>(new IOException("Injected package target read failure."))
                : Task.FromResult(profiles);

        public Task<DatabaseProfileEditorModel> GetEditorAsync(
            Guid? id = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Result Validate(DatabaseProfileEditorModel model)
            => throw new NotSupportedException();

        public Task<Result<Guid>> SaveAsync(
            DatabaseProfileEditorModel model,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Result> DeleteAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Result> ActivateAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Result> RebindWorkspaceAsync(
            Guid id,
            string workspaceRoot,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Result> RollbackWorkspacePathMigrationAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<DatabaseSelectionStateModel> GetCurrentSelectionAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class RecordingProjectPackageService : IProjectPackageService
    {
        public ProjectPackageImportRequest? LastImportRequest { get; private set; }
        public Result<ProjectPackageImportResult>? ImportResult { get; init; }
        public int ImportCalls { get; private set; }

        public Task<Result<ProjectPackageExportResult>> ExportAllAsync(
            ProjectPackageExportRequest request,
            CancellationToken cancellationToken = default, Func<CancellationToken, ValueTask>? requireCurrentAccess = null)
            => throw new NotSupportedException();

        public Task<Result<ProjectPackageImportResult>> ImportAllAsync(
            ProjectPackageImportRequest request,
            CancellationToken cancellationToken = default, Func<CancellationToken, ValueTask>? requireCurrentAccess = null)
        {
            ImportCalls++;
            LastImportRequest = request;
            return Task.FromResult(ImportResult ?? Result<ProjectPackageImportResult>.Success(
                new ProjectPackageImportResult(
                    new ProjectPackageManifest
                    {
                        PackageId = Guid.NewGuid(),
                        TotalRecordCount = 1
                    },
                    RecordsImported: 1,
                    StorageFilesImported: 0)));
        }

        public Task<Result<ProjectPackageManifest>> ReadManifestAsync(
            string packagePath,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
