using Bunit;
using Bunit.TestDoubles;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AgentFramework.Workflows.UI;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.AppComponents;
using CanDoItAll.Editing;
using CanDoItAll.Modules.AgentFramework.Pages;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class WorkflowsUrlStateTests {
    private const string Path = "/agents/workflows";

    [Fact]
    public async Task Legacy_identity_opens_the_editor_and_history_keeps_the_definition_in_the_path() {
        await using var fixture = await UrlFixture.CreateAsync();
        var workspace = $"{Path}/{fixture.First.Id.Value:D}";
        fixture.Navigation.NavigateTo($"{Path}?workflowId={fixture.First.Id.Value:D}");
        fixture.Render();
        Assert.Equal(workspace, fixture.Location);
        Assert.Equal(WorkflowTab.Editor, fixture.Surface.Presentation.ActiveTab);
        Assert.Empty(fixture.Cut.FindAll("[data-testid='workflows-tab-workflows']"));

        await fixture.Tab(WorkflowTab.History);
        fixture.Cut.WaitForAssertion(() => Assert.NotNull(fixture.Surface.History.SelectedRun));
        Assert.Equal(workspace + "?tab=history", fixture.Location);
        Assert.Equal(AgentChatNavigationIdentity.CreateForLocation(fixture.Navigation.BaseUri, fixture.Navigation.Uri),
            fixture.Cut.FindComponent<WorkflowAgentChatContextProvider>().Instance.ContextNavigationIdentity);
        await fixture.Emit(WorkflowAction.SelectRun, fixture.FirstRun.RunId.Value);
        var runLocation = $"{workspace}?runId={fixture.FirstRun.RunId.Value:D}";
        Assert.Equal(runLocation, fixture.Location);

        fixture.Navigation.NavigateTo(runLocation);
        fixture.Cut.WaitForAssertion(() => {
            Assert.Equal(WorkflowTab.History, fixture.Surface.Presentation.ActiveTab);
            Assert.Equal(fixture.First.Id.Value, fixture.Surface.Catalog.Definition?.Id);
            Assert.Equal(fixture.FirstRun.RunId.Value, fixture.Surface.History.SelectedRun?.Id);
        });
    }

    [Fact]
    public async Task Tab_only_back_and_forward_switch_the_tab_without_reloading_the_page() {
        await using var fixture = await UrlFixture.CreateAsync();
        fixture.Navigation.NavigateTo($"{Path}/{fixture.First.Id.Value:D}");
        fixture.Render();
        await fixture.Tab(WorkflowTab.History);
        var history = fixture.Location;
        fixture.Cut.WaitForAssertion(() => Assert.NotNull(fixture.Surface.History.SelectedRun));
        var reads = fixture.CatalogReads;

        fixture.Navigation.NavigateTo($"{Path}/{fixture.First.Id.Value:D}");
        fixture.Cut.WaitForAssertion(() => Assert.Equal(WorkflowTab.Editor, fixture.Surface.Presentation.ActiveTab));
        fixture.Navigation.NavigateTo(history);
        fixture.Cut.WaitForAssertion(() => Assert.Equal(WorkflowTab.History, fixture.Surface.Presentation.ActiveTab));

        Assert.Equal($"{Path}/{fixture.First.Id.Value:D}?tab=history", history);
        Assert.Equal(reads, fixture.CatalogReads);
        Assert.Equal(fixture.First.Id.Value, fixture.Surface.Catalog.Definition?.Id);
        Assert.Equal(fixture.FirstRun.RunId.Value, fixture.Surface.History.SelectedRun?.Id);
    }

    [Fact]
    public async Task Run_details_are_an_overlay_that_closes_back_and_reopens_from_its_link() {
        await using var fixture = await UrlFixture.CreateAsync();
        var runLocation = $"{Path}/{fixture.First.Id.Value:D}?runId={fixture.FirstRun.RunId.Value:D}";
        fixture.Navigation.NavigateTo(runLocation);
        fixture.Render();
        fixture.Cut.WaitForAssertion(() => Assert.Equal(fixture.FirstRun.RunId.Value, fixture.Surface.History.SelectedRun?.Id));
        Assert.Equal(WorkflowTab.History, fixture.Surface.Presentation.ActiveTab);

        await fixture.Emit(WorkflowAction.RunDetails, fixture.FirstRun.RunId.Value);
        fixture.Cut.WaitForElement("[data-testid='workflows-run-detail-dialog']");
        var opened = fixture.Navigation.History.First();
        Assert.Equal(runLocation + "&dialog=run-details", fixture.Location);
        Assert.Equal(AgentChatNavigationIdentity.CreateForLocation(fixture.Navigation.BaseUri, fixture.Navigation.Uri),
            fixture.Cut.FindComponent<WorkflowAgentChatContextProvider>().Instance.ContextNavigationIdentity);
        Assert.Equal("cda-nav-parent:" + runLocation, opened.Options.HistoryEntryState);

        await fixture.Cut.InvokeAsync(() => fixture.Cut.Find("[data-testid='workflows-run-detail-dialog'] [aria-label='Close']").ClickAsync(new()));
        fixture.Cut.WaitForAssertion(() => Assert.Equal(runLocation, fixture.Location));
        Assert.Equal(1, fixture.Back.BackCount);
        Assert.Empty(fixture.Cut.FindAll("[data-testid='workflows-run-detail-dialog']"));

        fixture.Navigation.NavigateTo(runLocation + "&dialog=run-details");
        fixture.Cut.WaitForElement("[data-testid='workflows-run-detail-dialog']");
        fixture.Navigation.NavigateTo(runLocation);
        fixture.Cut.WaitForAssertion(() => Assert.Empty(fixture.Cut.FindAll("[data-testid='workflows-run-detail-dialog']")));
        Assert.Equal(1, fixture.Back.BackCount);
    }

    [Fact]
    public async Task A_deep_linked_run_detail_opens_with_the_page_and_closing_replaces_the_location() {
        await using var fixture = await UrlFixture.CreateAsync();
        var runLocation = $"{Path}/{fixture.First.Id.Value:D}?runId={fixture.FirstRun.RunId.Value:D}";
        fixture.Navigation.NavigateTo(runLocation + "&dialog=run-details");
        fixture.Render();

        fixture.Cut.WaitForElement("[data-testid='workflows-run-detail-dialog']");
        await fixture.Cut.InvokeAsync(() => fixture.Cut.Find("[data-testid='workflows-run-detail-dialog'] [aria-label='Close']").ClickAsync(new()));

        fixture.Cut.WaitForAssertion(() => Assert.Equal(runLocation, fixture.Location));
        Assert.Single(fixture.Navigation.History);
        Assert.True(fixture.Navigation.History.First().Options.ReplaceHistoryEntry);
        Assert.Equal(0, fixture.Back.BackCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Returning_to_an_open_tab_rechecks_the_actor_and_keeps_the_original_edit_version(bool changePrincipal) {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-tab-retention");
        var access = new EditingUiTestAccess();
        await using var harness = await WorkflowsPageTests.CreateInMemoryWorkflowHarnessAsync(environment,
            services => services.AddSingleton<IEditingUiAccess>(access));
        var catalog = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var original = await WorkflowsPageTests.CreateHistoryDefinitionAsync(catalog);
        using var slot = new WorkbenchDraftSlot(_ => Task.CompletedTask);
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"{Path}/{original.Id.Value:D}");
        var first = RenderWithSlot();
        await first.WaitForElement("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        first.WaitForElement("[data-testid='workflow-canvas-name']").Change("Local review");
        await harness.Context.DisposeComponentsAsync();
        var peer = await catalog.SaveDefinitionAsync(new(original.Id, original.VersionId, "Changed while away", original.Description,
            original.Status, original.Graph, original.RuntimePolicy));
        if (changePrincipal) {
            access.Principal = "second-test-operator";
        }
        var returned = RenderWithSlot();
        var settings = returned.WaitForElement("[data-testid='workflow-canvas-toggle-inspector']");
        if (changePrincipal) {
            Assert.Equal("false", settings.GetAttribute("aria-pressed"));
            await settings.ClickAsync();
        }
        var name = returned.WaitForElement("[data-testid='workflow-canvas-name']").GetAttribute("value");
        Assert.Equal(changePrincipal ? peer.Name : "Local review", name);
        if (!changePrincipal) {
            returned.WaitForElement("[data-testid='workflow-canvas-updates']");
            await returned.InvokeAsync(() => returned.Find("[data-testid='workflow-canvas-save']").ClickAsync());
            returned.WaitForAssertion(() => Assert.Contains("Your draft is retained",
                returned.Find("[data-testid='workflow-canvas-operation-error']").TextContent));
        }
        Assert.Equal(peer.VersionId, (await catalog.GetDefinitionAsync(original.Id))!.Definition.VersionId);

        IRenderedComponent<CascadingValue<WorkbenchDraftSlot>> RenderWithSlot()
            => harness.Context.Render<CascadingValue<WorkbenchDraftSlot>>(parameters => parameters
                .Add(component => component.Value, slot).AddChildContent<WorkflowsPage>());
    }

    private sealed class UrlFixture : IAsyncDisposable {
        private IRenderedComponent<WorkflowsPage>? cut;

        private UrlFixture(CanDoItAllTestEnvironment environment, ComponentTestHarness harness, CountingCatalog catalog) {
            Environment = environment;
            Harness = harness;
            Back = (TestNavigationHistory)harness.Context.Services.GetRequiredService<IAppNavigationHistory>();
            Catalog = catalog;
            Navigation = (BunitNavigationManager)harness.Context.Services.GetRequiredService<NavigationManager>();
        }

        public CanDoItAllTestEnvironment Environment { get; }
        public ComponentTestHarness Harness { get; }
        public TestNavigationHistory Back { get; }
        private CountingCatalog Catalog { get; }
        public BunitNavigationManager Navigation { get; }
        public WorkflowDefinition First { get; private set; } = default!;
        public WorkflowDefinition Second { get; private set; } = default!;
        public WorkflowRunSnapshot FirstRun { get; private set; } = default!;
        public IRenderedComponent<WorkflowsPage> Cut => cut ?? throw new InvalidOperationException("The page is not rendered.");
        public WorkflowShellSurface Surface => Cut.FindComponent<WorkflowShellSurface>().Instance;
        public string Location => "/" + Navigation.ToBaseRelativePath(Navigation.Uri);
        public int CatalogReads => Catalog.Reads;

        public static async Task<UrlFixture> CreateAsync() {
            var environment = CanDoItAllTestEnvironment.Create("workflow-url-state");
            var catalog = new CountingCatalog();
            var harness = await WorkflowsPageTests.CreateInMemoryWorkflowHarnessAsync(environment, services => {
                var descriptor = services.Last(item => item.ServiceType == typeof(IWorkflowCatalogSearchService));
                services.AddScoped<IWorkflowCatalogSearchService>(provider => catalog.Wrap(Resolve(provider, descriptor)));
                services.AddScoped<IAppNavigationHistory, TestNavigationHistory>();
            });
            var fixture = new UrlFixture(environment, harness, catalog);
            var service = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
            fixture.First = await WorkflowsPageTests.CreateHistoryDefinitionAsync(service);
            fixture.Second = await WorkflowsPageTests.CreateHistoryDefinitionAsync(service);
            var store = harness.Context.Services.GetRequiredService<IWorkflowRunStore>();
            fixture.FirstRun = new(new(Guid.NewGuid()), fixture.First.Id, fixture.First.VersionId, WorkflowRunState.Completed,
                WorkflowRuntimeBackendKind.InProcess, "url-run", "Completed URL run", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            await store.SaveRunAsync(fixture.FirstRun);
            return fixture;
        }

        public void Render() {
            cut = Harness.Context.Render<WorkflowsPage>();
            cut.WaitForAssertion(() => Assert.False(Surface.Presentation.IsLoading), TimeSpan.FromSeconds(10));
        }

        public Task Emit(WorkflowAction action, Guid? id = null)
            => Cut.InvokeAsync(() => Surface.Intent.InvokeAsync(new(Surface.Presentation.Revision, action, id)));

        public Task Select(WorkflowDefinition definition) => Cut.InvokeAsync(() => Surface.Intent.InvokeAsync(new(
            Surface.Presentation.Revision, WorkflowAction.SelectDefinition,
            TreeKey: new(WorkflowDefinitionTreeNodeBuilder.BuildDefinitionNodeId(definition.Id)))));

        public Task Tab(WorkflowTab tab) => Cut.InvokeAsync(() => Surface.Intent.InvokeAsync(new(
            Surface.Presentation.Revision, WorkflowAction.ChangeTab, Tab: tab)));

        public async ValueTask DisposeAsync() {
            await Harness.DisposeAsync();
            await Environment.DisposeAsync();
        }

        private static IWorkflowCatalogSearchService Resolve(IServiceProvider provider, ServiceDescriptor descriptor)
            => (IWorkflowCatalogSearchService)(descriptor.ImplementationFactory?.Invoke(provider)
                ?? descriptor.ImplementationInstance
                ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!));
    }

    private sealed class CountingCatalog {
        public int Reads { get; private set; }

        public IWorkflowCatalogSearchService Wrap(IWorkflowCatalogSearchService inner) {
            var proxy = System.Reflection.DispatchProxy.Create<IWorkflowCatalogSearchService, CatalogProxy>();
            var recorder = (CatalogProxy)(object)proxy;
            recorder.Inner = inner;
            recorder.Listed = () => Reads++;
            return proxy;
        }
    }

    public class CatalogProxy : System.Reflection.DispatchProxy {
        public IWorkflowCatalogSearchService Inner { get; set; } = default!;
        public Action Listed { get; set; } = default!;

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) {
            if (targetMethod!.Name == nameof(IWorkflowCatalogSearchService.SearchDefinitionsAsync)) {
                Listed();
            }
            return targetMethod.Invoke(Inner, args);
        }
    }

}
