using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.WorkflowAuthoring.UI;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Modules.Security;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright.Smoke;

public sealed class WorkflowShellSmokeTests : IAsyncLifetime {
    private readonly PlaywrightAppFixture fixture = new();

    public Task InitializeAsync() => fixture.InitializeAsync();

    public Task DisposeAsync() => fixture.DisposeAsync();

    [Fact]
    public async Task Workflow_shell_creates_and_runs_starter_preview_on_large_screen()
    {
        const string output = "The starter workflow completed through its owned model fixture.";
        await using var upstream = await WorkflowResponseFixture.StartAsync(output, maximumOutputTokens: 800, temperature: 0.2);
        var providerId = await SeedPreviewProviderAsync(upstream.BaseUrl);
        var artifactDirectory = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, ".artifacts", "agent-independent", "browser-captures");
        Directory.CreateDirectory(artifactDirectory);

        await using var context = await fixture.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize
            {
                Width = 1600,
                Height = 1000
            }
        });
        var page = await context.NewPageAsync();

        var response = await page.GotoAsync($"{fixture.BaseUrl}/agents/workflows");
        Assert.NotNull(response);
        Assert.True(response!.Ok, $"Expected /agents/workflows to return 2xx, got {(int)response.Status}.");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByTestId("workflows-tabs").WaitForAsync();
        await page.GetByTestId("workflows-tab-workflows").ClickAsync();
        await page.GetByTestId("workflows-catalog").WaitForAsync();
        await Assertions.Expect(page.GetByTestId("workflows-tab-editor")).ToHaveCountAsync(0);
        await page.GetByTestId("workflows-create-starter").WaitForAsync();
        await page.GetByTestId("workflows-create-starter").ClickAsync();
        await page.GetByTestId("workflows-starter-cancel").ClickAsync();
        await Assertions.Expect(page.GetByTestId("workflows-starter-dialog")).ToHaveCountAsync(0);
        await page.GetByTestId("workflows-create-starter").ClickAsync();
        await page.GetByTestId("workflows-starter-provider").First.ClickAsync();
        await ExpectTextContainsAsync(page.Locator("body"), "Starter workflow and LLM component were created.", timeoutMs: 30_000);

        await Assertions.Expect(page.GetByTestId("workflows-tab-editor")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(page.GetByTestId("workflow-canvas-toggle-selection")).ToHaveAttributeAsync("aria-pressed", "false");
        await Assertions.Expect(page.GetByTestId("workflow-canvas-selection-window")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Toolbox", Exact = true })).ToHaveAttributeAsync("aria-pressed", "false");
        await Assertions.Expect(page.GetByTestId("workflow-canvas-toolbox-window")).ToHaveCountAsync(0);
        await page.WaitForFunctionAsync("""
            () => {
                const host = document.querySelector('.cw-canvas-host');
                const scene = host && window.CanDoItAll?.canvasWorkbench?.getSceneSnapshot(host);
                const start = scene?.nodes.find(node => node.id === 'start' && node.title === 'start');
                if (!start || scene.minimap?.nodeCount !== 3) return false;
                const bounds = host.getBoundingClientRect();
                const titleLeft = bounds.left + start.left + 16;
                const titleY = bounds.top + start.top + 45;
                return [titleLeft, titleLeft + 32].every(x =>
                    document.elementFromPoint(x, titleY)?.closest('.cw-canvas-host') === host);
            }
            """);
        await CaptureAsync("workflow-workspace-entry-large.png");
        await Assertions.Expect(page.GetByTestId("workflow-canvas-toggle-inspector")).ToHaveAttributeAsync("aria-pressed", "false");
        await WorkflowCanvasUi.OpenDefinitionAsync(page);
        var starterName = await page.GetByTestId("workflow-canvas-name").InputValueAsync();
        const string referenceName = "Reference workflow";
        const string localName = "Unsaved review draft";
        await page.GetByTestId("workflow-canvas-name").FillAsync(localName);
        await page.GetByTestId("workflow-canvas-name").PressAsync("Tab");

        await using (var services = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
            "Workflow.Smoke.Readback", TestSchemaBootstrapModules.Full)) {
            await using var scope = services.CreateAsyncScope();
            var library = scope.ServiceProvider.GetRequiredService<IWorkflowComponentLibraryService>();
            var created = Assert.Single(await library.ListComponentsAsync(), component => component.Name.StartsWith("Starter LLM call ", StringComparison.Ordinal));
            Assert.Equal(providerId, created.ProviderProfileId);
            var catalog = scope.ServiceProvider.GetRequiredService<IWorkflowCatalogService>();
            var starter = Assert.Single(await catalog.ListDefinitionsAsync());
            var source = (await catalog.GetDefinitionAsync(starter.Id))!.Definition;
            await catalog.SaveDefinitionAsync(new(null, null, referenceName, source.Description, source.Status, source.Graph, source.RuntimePolicy));

        }
        var appTabs = page.GetByRole(AriaRole.Tablist, new() { Name = "Open workspace tabs" });
        await appTabs.GetByTitle("Workflows", new() { Exact = true }).ClickAsync();
        await page.GetByTestId("workflows-tab-workflows").ClickAsync();
        var referenceRow = page.GetByTestId("workflows-catalog-item").Filter(new() { HasTextString = referenceName });
        var cards = page.GetByTestId("workflows-catalog-cards");
        var referenceCard = cards.GetByRole(AriaRole.Article, new() { Name = referenceName, Exact = true });
        await Assertions.Expect(referenceRow).ToBeVisibleAsync();
        var treeWidth = await page.GetByTestId("workflows-tree-scroll").EvaluateAsync<double>("tree => tree.clientWidth");
        var catalogWidth = await page.GetByTestId("workflows-catalog").EvaluateAsync<double>("catalog => catalog.clientWidth");
        var cardsWidth = await cards.EvaluateAsync<double>("grid => grid.clientWidth");
        Assert.True(treeWidth >= 200 && treeWidth < catalogWidth * 0.35 && cardsWidth > catalogWidth * 0.6,
            $"The workflow catalog is {catalogWidth}px wide, with {treeWidth}px for navigation and {cardsWidth}px for cards.");
        Assert.True(await referenceRow.Locator(".cda-treeview__text").EvaluateAsync<bool>(
            "label => label.clientWidth > 0 && label.scrollWidth <= label.clientWidth + 1"), "The short workflow name was clipped.");
        await Assertions.Expect(referenceCard).ToBeVisibleAsync();
        await CaptureAsync("workflow-catalog-large.png");
        await page.GetByTestId("workflows-catalog-filter-backend").SelectOptionAsync(((int)WorkflowRuntimeBackendKind.DurableTask).ToString());
        await Assertions.Expect(cards).ToContainTextAsync("No matching workflows");
        await Assertions.Expect(referenceRow).ToHaveCountAsync(0);
        await page.GetByTestId("workflows-catalog-filters-reset").ClickAsync();
        await page.GetByTestId("workflows-catalog-search").FillAsync(referenceName);
        await Assertions.Expect(cards.GetByTestId("workflows-catalog-card-open")).ToHaveCountAsync(1);
        await referenceRow.ClickAsync();
        await page.GetByTestId("workflows-detail").WaitForAsync();
        await CaptureAsync("workflow-catalog-details-large.png");
        await page.GetByTestId("workflows-detail").GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await referenceCard.GetByTestId("workflows-catalog-card-open").ClickAsync();
        await WorkflowCanvasUi.OpenDefinitionAsync(page);
        await Assertions.Expect(page.GetByTestId("workflow-canvas-name")).ToHaveValueAsync(referenceName);
        await appTabs.GetByTitle("Workflows", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("workflows-catalog-search")).ToHaveValueAsync(referenceName);
        await Assertions.Expect(cards.GetByTestId("workflows-catalog-card-open")).ToHaveCountAsync(1);
        await appTabs.GetByTitle(starterName, new() { Exact = true }).ClickAsync();
        await WorkflowCanvasUi.OpenDefinitionAsync(page);
        await Assertions.Expect(page.GetByTestId("workflow-canvas-name")).ToHaveValueAsync(localName);
        var canvas = page.GetByTestId("workflow-canvas-editor").Locator(".cw-canvas-host");
        var withWindow = await canvas.BoundingBoxAsync() ?? throw new InvalidOperationException("The workflow canvas has no visible bounds.");
        await WorkflowCanvasUi.SetGraphSettingsAsync(page, false);
        var clear = await canvas.BoundingBoxAsync() ?? throw new InvalidOperationException("The unobstructed workflow canvas is unavailable.");
        Assert.InRange(Math.Abs(clear.Width - withWindow.Width), 0, 1);
        await CaptureAsync("workflow-workspace-expanded-large.png");
        await page.GetByTestId("workflows-tab-analytics").ClickAsync();
        await page.GetByTestId("workflow-analytics-content").WaitForAsync();
        await Assertions.Expect(page.GetByTestId("workflow-analytics-scope")).ToHaveCountAsync(0);
        await page.GetByTestId("workflows-tab-history").ClickAsync();
        await page.GetByTestId("workflows-run-test").WaitForAsync();
        await page.GetByTestId("workflows-run-test").ClickAsync();
        try {
            await upstream.ResponseWritten.WaitAsync(TimeSpan.FromSeconds(30));
            await Assertions.Expect(page.GetByTestId("workflows-test-result"))
                .ToContainTextAsync("Succeeded", new() { Timeout = 30_000 });
        } catch (Exception exception) {
            throw new InvalidOperationException($"The starter workflow did not complete. Model requests: {upstream.Requests}. " +
                $"Browser: {await page.Locator("body").InnerTextAsync()}. Host: {fixture.GetLogSnapshot(30)}", exception);
        }
        await page.GetByTestId("workflows-run-event").First.WaitForAsync();
        Assert.Equal(1, upstream.Requests);
        await CaptureAsync("workflow-shell-runtime-large.png");
        Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync());

        async Task CaptureAsync(string name) {
            if (Environment.GetEnvironmentVariable("CANDOITALL_PLAYWRIGHT_CAPTURE_EVIDENCE") == "true") {
                await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(artifactDirectory, name) });
            }
        }
    }

    [Fact]
    public async Task Workflow_toolbox_authors_saves_and_runs_a_standard_call_from_a_blank_canvas() {
        const string expectedSystem = "Summarize each order in one sentence.";
        const string expectedUser = "Order title";
        await using var upstream = await WorkflowResponseFixture.StartAsync("Order shipped.", verifyRequest: body => {
            var json = body.ToString();
            Assert.Contains(expectedSystem, json, StringComparison.Ordinal);
            Assert.Contains(expectedUser, json, StringComparison.Ordinal);
            Assert.Contains("Shipped yesterday", json, StringComparison.Ordinal);
            Assert.DoesNotContain("keep local", json, StringComparison.Ordinal);
        });
        await SeedPreviewProviderAsync(upstream.BaseUrl);
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1480, Height = 950 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{fixture.BaseUrl}/agents/workflows");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByTestId("workflows-new").ClickAsync();
        await page.GetByTestId("workflow-canvas-toggle-toolbox").ClickAsync();
        await page.GetByTestId("workflow-toolbox-group-workflow-nodes").ClickAsync();
        await page.GetByTestId("workflow-toolbox-node-LlmCall").ClickAsync();
        await page.GetByTestId("workflow-wizard-decision").ClickAsync();
        await Assertions.Expect(page.GetByTestId("workflow-wizard-target")).ToBeVisibleAsync();
        await page.GetByTestId("workflow-wizard-back").ClickAsync();
        await page.GetByTestId("workflow-wizard-standard").ClickAsync();
        await page.GetByTestId("workflow-wizard-provider").SelectOptionAsync("0");
        await page.GetByTestId("workflow-wizard-name").FillAsync("Summarize order");
        await page.GetByTestId("workflow-wizard-next").ClickAsync();
        await page.GetByTestId("workflow-wizard-system").FillAsync(expectedSystem);
        await page.GetByTestId("workflow-wizard-user").FillAsync(expectedUser);
        await page.GetByTestId("workflow-wizard-path").FillAsync("$.order.title");
        await page.GetByTestId("workflow-wizard-next").ClickAsync();
        await page.GetByTestId("workflow-wizard-tokens").FillAsync("150");
        await page.GetByTestId("workflow-wizard-tokens").PressAsync("Tab");
        await page.GetByTestId("workflow-wizard-next").ClickAsync();
        await Assertions.Expect(page.GetByTestId("workflow-floating-call")).ToContainTextAsync("$.order.title");
        await page.GetByTestId("workflow-wizard-apply").ClickAsync();
        await Assertions.Expect(page.GetByTestId("workflow-floating-call")).ToHaveCountAsync(0);
        await page.GetByTestId("workflow-canvas-save").ClickAsync();
        await page.GetByText("Workflow saved", new() { Exact = true }).WaitForAsync();
        await page.GetByTestId("workflows-tab-history").ClickAsync();
        await page.GetByTestId("workflows-test-input").FillAsync("""{"order":{"title":"Shipped yesterday","private":"keep local"}}""");
        await page.GetByTestId("workflows-test-input").PressAsync("Tab");
        await page.GetByTestId("workflows-run-test").ClickAsync();
        await upstream.ResponseWritten.WaitAsync(TimeSpan.FromSeconds(30));
        await Assertions.Expect(page.GetByTestId("workflows-test-result")).ToContainTextAsync("Succeeded", new() { Timeout = 30_000 });
        Assert.Equal(1, upstream.Requests);
        Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync());
    }

    [Fact]
    public async Task Workflow_canvas_plus_cancels_a_decision_and_right_click_inserts_a_call_before_the_existing_successor() {
        await using var upstream = await WorkflowResponseFixture.StartAsync("Unused for authoring");
        await SeedPreviewProviderAsync(upstream.BaseUrl, enableDecisions: true);
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1180, Height = 900 } });
        var page = await OpenBlankCanvasAsync(context);
        var plus = page.GetByRole(AriaRole.Button, new() { Name = "Open quick create actions", Exact = true });
        await plus.ClickAsync();
        await ChooseNodeAsync(page, WorkflowNodeKind.LlmCall);
        var floating = page.GetByTestId("workflow-floating-call");
        await PrepareDecisionAsync(floating);
        await floating.GetByTestId("workflow-wizard-cancel").ClickAsync();
        await Assertions.Expect(floating).ToHaveCountAsync(0);
        await ExpectNodeCountAsync(page, 2);

        await plus.ClickAsync();
        await ChooseNodeAsync(page, WorkflowNodeKind.HumanInput);
        var request = page.Locator(".cw-canvas-composer[data-setup-renderer='workflow-node-humaninput']");
        await request.GetByLabel("Node name").FillAsync("Review text");
        var requestKind = request.GetByLabel("Request kind");
        await CanvasComposerUi.ShowFieldAsync(request, requestKind);
        await requestKind.SelectOptionAsync(nameof(WorkflowExternalRequestKind.Approval));
        await request.Locator("button[data-tone='accent']").ClickAsync();
        await ExpectNodeCountAsync(page, 3);

        await AddAfterAsync(page, "start", WorkflowNodeKind.LlmCall);
        await ExpectSetupFitsAsync(floating, "workflow-wizard-standard");
        await floating.GetByTestId("workflow-wizard-standard").ClickAsync();
        await ExpectSetupFitsAsync(floating, "workflow-wizard-provider");
        await floating.GetByTestId("workflow-wizard-provider").SelectOptionAsync("0");
        await floating.GetByTestId("workflow-wizard-name").FillAsync("Condense text");
        await floating.GetByTestId("workflow-wizard-next").ClickAsync();
        await ExpectSetupFitsAsync(floating, "workflow-wizard-system");
        const string instructions = "Shorten the paragraph while retaining the original language.";
        await floating.GetByTestId("workflow-wizard-system").FillAsync(instructions);
        await floating.GetByTestId("workflow-wizard-next").ClickAsync();
        await ExpectSetupFitsAsync(floating, "workflow-wizard-tokens");
        var output = floating.GetByTestId("workflow-wizard-output");
        await output.SelectOptionAsync(nameof(WorkflowValueShapeKind.Json));
        await ExpectSetupFitsAsync(floating, "workflow-wizard-schema");
        await output.SelectOptionAsync(nameof(WorkflowValueShapeKind.Text));
        await Assertions.Expect(floating.GetByTestId("workflow-wizard-schema")).ToBeHiddenAsync();
        await floating.GetByTestId("workflow-wizard-next").ClickAsync();
        await ExpectSetupFitsAsync(floating, "workflow-wizard-apply");
        await floating.GetByTestId("workflow-wizard-apply").ClickAsync();
        await ExpectNodeCountAsync(page, 4);
        var graph = await SaveAndReadGraphAsync(page);
        var call = Assert.Single(graph.Nodes, node => node.Kind == WorkflowNodeKind.LlmCall);
        var review = Assert.Single(graph.Nodes, node => node.Kind == WorkflowNodeKind.HumanInput);
        var end = Assert.Single(graph.Nodes, node => node.Kind == WorkflowNodeKind.End);
        Assert.Equal(instructions, call.Settings.Instructions);
        Assert.Null(call.Settings.Decision);
        Assert.Equal(WorkflowExternalRequestKind.Approval, review.Settings.ExternalRequestKind);
        Assert.Equal(3, graph.Edges.Count);
        Assert.Contains(graph.Edges, edge => edge.SourceNodeId == graph.StartNodeId && edge.TargetNodeId == call.Id);
        Assert.Contains(graph.Edges, edge => edge.SourceNodeId == call.Id && edge.TargetNodeId == review.Id);
        Assert.Contains(graph.Edges, edge => edge.SourceNodeId == review.Id && edge.TargetNodeId == end.Id);
        Assert.Equal(graph.Nodes.Count, graph.Nodes.Select(node => (node.CanvasX, node.CanvasY)).Distinct().Count());
        Assert.Equal(0, upstream.Requests);
    }

    [Fact]
    public async Task Workflow_canvas_right_click_adds_a_decision_and_inserts_only_on_the_selected_route() {
        await using var upstream = await WorkflowResponseFixture.StartAsync("Unused for authoring");
        await SeedPreviewProviderAsync(upstream.BaseUrl, enableDecisions: true);
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1680, Height = 1050 } });
        var page = await OpenBlankCanvasAsync(context);
        await AddAfterAsync(page, "start", WorkflowNodeKind.LlmCall);
        var floating = page.GetByTestId("workflow-floating-call");
        await PrepareDecisionAsync(floating);
        await floating.GetByTestId("workflow-wizard-apply").ClickAsync();
        await ExpectNodeCountAsync(page, 6);

        await AddAfterAsync(page, "llm", WorkflowNodeKind.StrictLogic);
        var route = page.GetByTestId("workflow-insert-route");
        var choice = route.Locator("option").Filter(new() { HasTextString = WorkflowDecisionBinding.Uncertain });
        await Assertions.Expect(choice).ToHaveCountAsync(1);
        await route.SelectOptionAsync((await choice.GetAttributeAsync("value"))!);
        await page.GetByTestId("workflow-insert-continue").ClickAsync();
        var logic = page.Locator(".cw-canvas-composer[data-setup-renderer='workflow-node-strictlogic']");
        const string label = "Inspect uncertainty";
        await logic.GetByLabel("Node name").FillAsync(label);
        var input = logic.GetByLabel("Input shape");
        await CanvasComposerUi.ShowFieldAsync(logic, input);
        await input.SelectOptionAsync(nameof(WorkflowValueShapeKind.Json));
        await logic.GetByLabel("Result shape").SelectOptionAsync(nameof(WorkflowValueShapeKind.Json));
        await logic.Locator("button[data-tone='accent']").ClickAsync();
        await ExpectNodeCountAsync(page, 7);
        var graph = await SaveAndReadGraphAsync(page);
        var decision = Assert.Single(graph.Nodes, node => node.Kind == WorkflowNodeKind.LlmCall);
        Assert.Equal(new WorkflowDecisionBinding(DecisionProtocol.OpenAI, "$.text", 0.2, 0.8), decision.Settings.Decision);
        var inserted = Assert.Single(graph.Nodes, node => node.Name == label);
        var branches = graph.Edges.Where(edge => edge.SourceNodeId == decision.Id).ToArray();
        Assert.Equal(3, branches.Length);
        foreach (var outcome in new[] { WorkflowDecisionBinding.Yes, WorkflowDecisionBinding.No, WorkflowDecisionBinding.Uncertain }) {
            var branch = Assert.Single(branches, edge => edge.Routing.Label == outcome);
            var successor = Assert.Single(graph.Nodes, node => node.Name == $"{decision.Name} · {outcome}");
            Assert.Equal(WorkflowRouteKind.SwitchCase, branch.Routing.Kind);
            if (outcome == WorkflowDecisionBinding.Uncertain) {
                Assert.Equal(inserted.Id, branch.TargetNodeId);
                Assert.Contains(graph.Edges, edge => edge.SourceNodeId == inserted.Id && edge.TargetNodeId == successor.Id);
            } else {
                Assert.Equal(successor.Id, branch.TargetNodeId);
            }
        }
        Assert.Equal(0, upstream.Requests);
    }

    private async Task<IPage> OpenBlankCanvasAsync(IBrowserContext context) {
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{fixture.BaseUrl}/agents/workflows");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByTestId("workflows-new").ClickAsync();
        await ExpectNodeCountAsync(page, 2);
        return page;
    }

    private static async Task ExpectNodeCountAsync(IPage page, int count) {
        await page.WaitForFunctionAsync("""
            count => {
                const host = document.querySelector('.cw-canvas-host');
                return host && window.CanDoItAll?.canvasWorkbench?.getSceneSnapshot(host)?.minimap?.nodeCount === count;
            }
            """, count);
    }

    private static async Task AddAfterAsync(IPage page, string sourceId, WorkflowNodeKind kind) {
        await page.Locator(".cw-canvas-host").ScrollIntoViewIfNeededAsync();
        var point = await page.WaitForFunctionAsync("""
            id => {
                const host = document.querySelector('.cw-canvas-host');
                const node = window.CanDoItAll.canvasWorkbench.getSceneSnapshot(host)?.nodes.find(node => node.id === id);
                if (!node) return false;
                const rect = host.getBoundingClientRect();
                const x = rect.left + node.left + node.width / 2;
                const y = rect.top + node.top + node.height / 2;
                return document.elementFromPoint(x, y)?.closest('.cw-canvas-host') === host && [x, y];
            }
            """, sourceId);
        var xy = await point.JsonValueAsync<float[]>();
        await page.Mouse.ClickAsync(xy[0], xy[1], new() { Button = MouseButton.Right });
        await page.Locator($".cw-context-menu__action[data-action-id='{WorkflowCanvasDefinitionMapper.AddAfterActionId}']").HoverAsync();
        await ChooseNodeAsync(page, kind);
    }

    private static Task ChooseNodeAsync(IPage page, WorkflowNodeKind kind) =>
        page.Locator($".cw-context-menu__action[data-action-id='{WorkflowCanvasDefinitionMapper.BuildCreateActionId(kind)}']").ClickAsync();

    private static async Task PrepareDecisionAsync(ILocator window) {
        await ExpectSetupFitsAsync(window, "workflow-wizard-decision");
        await window.GetByTestId("workflow-wizard-decision").ClickAsync();
        await ExpectSetupFitsAsync(window, "workflow-wizard-target");
        await window.GetByTestId("workflow-wizard-target").SelectOptionAsync("0");
        await window.GetByTestId("workflow-wizard-name").FillAsync("Detect language");
        await window.GetByTestId("workflow-wizard-next").ClickAsync();
        await Assertions.Expect(window.GetByTestId("workflow-wizard-system")).ToBeHiddenAsync();
        await ExpectSetupFitsAsync(window, "workflow-wizard-question");
        await window.GetByTestId("workflow-wizard-question").FillAsync("Is the text in Czech?");
        await window.GetByTestId("workflow-wizard-path").FillAsync("$.text");
        await window.GetByTestId("workflow-wizard-no").FillAsync("20");
        await window.GetByTestId("workflow-wizard-yes").FillAsync("80");
        await window.GetByTestId("workflow-wizard-yes").PressAsync("Tab");
        await window.GetByTestId("workflow-wizard-next").ClickAsync();
        await Assertions.Expect(window).ToContainTextAsync("$.text");
        await ExpectSetupFitsAsync(window, "workflow-wizard-apply");
    }

    private static async Task ExpectSetupFitsAsync(ILocator window, string field) {
        await Assertions.Expect(window.GetByTestId(field)).ToBeVisibleAsync();
        await Assertions.Expect(window.GetByTestId("workflow-wizard-actions")).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.True(await window.EvaluateAsync<bool>("""
            dialog => {
                const bounds = dialog.getBoundingClientRect();
                const host = dialog.closest('.cw-stage-surface').querySelector('.cw-canvas-host');
                const canvas = host.getBoundingClientRect();
                const anchor = window.CanDoItAll.canvasWorkbench.getSceneSnapshot(host).nodes.find(node => node.id === 'start');
                const center = canvas.left + anchor.left + anchor.width / 2;
                const fits = element => element.scrollWidth <= element.clientWidth + 1 && element.scrollHeight <= element.clientHeight + 1;
                return bounds.width >= 600 && bounds.left >= canvas.left - 1 && bounds.right <= canvas.right + 1 &&
                    center >= bounds.left && center <= bounds.right &&
                    [dialog, dialog.querySelector('.cw-floating-window__body'), dialog.querySelector('[data-testid=workflow-wizard-fields]')].every(fits);
            }
            """), $"The floating wizard must open at the start node and fit {field} and all actions without scrolling.");
    }

    private async Task<WorkflowGraph> SaveAndReadGraphAsync(IPage page) {
        const string workflowName = "Canvas insertion proof";
        await WorkflowCanvasUi.OpenDefinitionAsync(page);
        await page.GetByTestId("workflow-canvas-name").FillAsync(workflowName);
        await page.GetByTestId("workflow-canvas-name").PressAsync("Tab");
        await WorkflowCanvasUi.SetGraphSettingsAsync(page, false);
        await page.GetByTestId("workflow-canvas-save").ClickAsync();
        await page.GetByText("Workflow saved", new() { Exact = true }).WaitForAsync();
        await using var services = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
            "Workflow.Smoke.Insert", TestSchemaBootstrapModules.Full);
        await using var scope = services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IWorkflowCatalogService>();
        var definition = Assert.Single(await catalog.ListDefinitionsAsync(), item => item.Name == workflowName);
        return (await catalog.GetDefinitionAsync(definition.Id))!.Definition.Graph;
    }

    private async Task<Guid> SeedPreviewProviderAsync(string baseUrl, bool enableDecisions = false) {
        await using var services = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
            "Workflow.Smoke.Seed", TestSchemaBootstrapModules.Full);
        await using var scope = services.CreateAsyncScope();
        var secret = await scope.ServiceProvider.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Workflow smoke fixture credential", Kind = SecretKind.ApiKey,
            SecretValue = "local-fixture-credential", Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var model = ManagedSeedProviderFallbacks.OpenAiDefaultModel;
        var providerId = await scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>().SaveProviderAsync(new ProviderProfileEditorModel {
            Name = "000 Workflow smoke fixture", Kind = ProviderKind.OpenAi, Transport = ProviderTransportKind.Responses,
            BaseUrl = baseUrl, ApiKeyEnvironmentVariable = $"secret:{secret.Value:D}", DefaultModel = model,
            ConfigurationJson = enableDecisions ? DecisionModelPolicy.Write("{}", [new(model, DecisionProtocol.OpenAI, baseUrl)]) : string.Empty,
            SuggestedModels = [model], SupportsStreaming = false, SupportsTools = false,
            ModelPrices = [new() { Model = model, TariffKind = ProviderTariffKind.ExplicitFree }]
        });
        Assert.Equal(providerId, (await scope.ServiceProvider.GetRequiredService<IWorkflowComponentLibraryService>()
            .ListProviderOptionsAsync()).First(option => option.IsEnabled).ProviderProfileId);
        return providerId;
    }

    private static async Task ExpectTextContainsAsync(ILocator locator, string expectedValue, int timeoutMs)
    {
        var timeoutAt = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTimeOffset.UtcNow < timeoutAt)
        {
            if ((await locator.InnerTextAsync()).Contains(expectedValue, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"Timed out waiting for text '{expectedValue}'.");
    }
}
