using System.Text.RegularExpressions;
using CanDoItAll.Processes.Templates;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright.Smoke;

public sealed class ProcessShellSmokeTests : IAsyncLifetime {
    private readonly PlaywrightAppFixture fixture = new();

    public Task InitializeAsync() => fixture.InitializeAsync();

    public Task DisposeAsync() => fixture.DisposeAsync();

    [Fact]
    public async Task Process_workspaces_retain_independent_drafts_and_reuse_the_open_definition_tab() {
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{fixture.BaseUrl}/processes");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByTestId("processes-dashboard").WaitForAsync();
        var tabs = page.GetByRole(AriaRole.Tablist, new() { Name = "Open workspace tabs", Exact = true });
        var catalog = tabs.GetByRole(AriaRole.Tab, new() { Name = "Processes", Exact = true });
        await page.GetByTestId("processes-catalog-definitions").ClickAsync();

        var first = await OpenDefinitionAsync("software-delivery", fromCard: true);
        await page.GetByTestId("processes-tab-definitions").ClickAsync();
        var name = page.GetByTestId("processes-definition-editor-name");
        await name.FillAsync("Unsaved process A");
        await name.PressAsync("Tab");

        await catalog.ClickAsync();
        var second = await OpenDefinitionAsync("architecture-decision-governance", fromCard: false);
        Assert.NotEqual(first, second);
        await page.GetByTestId("processes-tab-definitions").ClickAsync();
        await Assertions.Expect(name).Not.ToHaveValueAsync("Unsaved process A");
        await name.FillAsync("Unsaved process B");
        await name.PressAsync("Tab");

        await tabs.GetByRole(AriaRole.Tab, new() { Name = first, Exact = true }).ClickAsync();
        await Assertions.Expect(name).ToHaveValueAsync("Unsaved process A");
        await catalog.ClickAsync();
        await page.GetByTestId("processes-definition-architecture-decision-governance").ClickAsync();
        await Assertions.Expect(tabs.GetByRole(AriaRole.Tab, new() { Name = second, Exact = true })).ToHaveCountAsync(1);
        // Reopening an existing record can restore its last subtab or enter through the step editor.
        await page.GetByTestId("processes-tab-definitions").ClickAsync();
        await Assertions.Expect(name).ToHaveValueAsync("Unsaved process B");

        async Task<string> OpenDefinitionAsync(string key, bool fromCard) {
            var entry = fromCard ? $"processes-definition-open-{key}" : $"processes-definition-{key}";
            await page.GetByTestId(entry).ClickAsync();
            await page.GetByTestId("processes-definition-canvas").WaitForAsync();
            await Assertions.Expect(page.GetByTestId("processes-definition-tree")).ToHaveCountAsync(0);
            var title = new ProcessTemplatePackLoader().LoadDefinition(key).DisplayName;
            await Assertions.Expect(page.GetByRole(AriaRole.Navigation, new() { Name = "Breadcrumb" })).ToContainTextAsync(title);
            await Assertions.Expect(tabs.GetByRole(AriaRole.Tab, new() { Name = title, Exact = true })).ToHaveAttributeAsync("aria-selected", "true");
            return title;
        }
    }

    [Theory]
    [InlineData(2048, 1200)]
    [InlineData(1920, 1080)]
    public async Task Process_canvas_stays_maximized_through_selection_and_recomposition(int width, int height)
    {
        await using var context = await fixture.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize
            {
                Width = width,
                Height = height
            }
        });
        var page = await context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, message) => pageErrors.Add(message);

        var response = await page.GotoAsync($"{fixture.BaseUrl}/processes");
        Assert.NotNull(response);
        Assert.True(response!.Ok, $"Expected /processes to return 2xx, got {(int)response.Status}.");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByTestId("processes-shell").WaitForAsync();
        await page.GetByTestId("processes-catalog-definitions").ClickAsync();
        await page.GetByTestId("processes-definition-search").FillAsync("software-delivery");
        await page.GetByTestId("processes-definition-search-submit").ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("[?&]q=software-delivery(&|$)"));
        await Assertions.Expect(page.GetByTestId("processes-definition-card-architecture-decision-governance")).ToHaveCountAsync(0);
        await page.GetByTestId("processes-definition-open-software-delivery").ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("/processes/workspace[?]definitionKey=software-delivery$"));
        await page.GetByTestId("processes-definition-canvas").WaitForAsync();
        await page.Locator(".cw-canvas-host").WaitForAsync();
        await page.WaitForFunctionAsync("() => !!document.querySelector('.cw-canvas-host')?.__canvasWorkbenchState");

        var initial = await ReadProcessCanvasRuntimeAsync(page);
        await AssertUnobstructedInitialStepAsync(page, "step:feature-intake");
        await page.GetByTitle("Maximize canvas", new() { Exact = true }).ClickAsync();
        await page.Locator(".cw-workbench-shell.is-maximized").WaitForAsync();
        await WaitForTwoAnimationFramesAsync(page);

        var maximized = await ReadProcessCanvasRuntimeAsync(page);
        Assert.True(maximized.IsMaximized);
        Assert.True(maximized.StateIsMaximized);
        Assert.True(maximized.BodyLocked);
        Assert.InRange(maximized.RenderCount - initial.RenderCount, 1, 10);

        var point = await ProcessCanvasBrowser.ReadNodePointAsync(page, "step:feature-intake");
        await page.Mouse.ClickAsync(point.X, point.Y);
        await ExpectTextContainsAsync(page.GetByTestId("processes-canvas-selection"), "Clarify .NET scope");
        await WaitForTwoAnimationFramesAsync(page);

        var selected = await ReadProcessCanvasRuntimeAsync(page);
        Assert.True(selected.IsMaximized);
        Assert.True(selected.StateIsMaximized);
        Assert.True(selected.BodyLocked);
        Assert.InRange(selected.RenderCount - maximized.RenderCount, 0, 6);

        await page.Mouse.ClickAsync(point.X, point.Y, new() { Button = MouseButton.Right });
        await page.Locator("[data-action-id='process-canvas.add-artifact-expectation']").ClickAsync();
        await Assertions.Expect(page.GetByTestId("process-canvas-add-window")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("process-wizard-parent")).ToHaveValueAsync("step:feature-intake");
        await page.GetByTestId("process-wizard-cancel").ClickAsync();
        await Assertions.Expect(page.GetByTestId("process-canvas-add-window")).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Button, new() { Name = "Open quick create actions", Exact = true }).ClickAsync();
        await page.Locator("[data-action-id='process-step.decision']").ClickAsync();
        await Assertions.Expect(page.GetByTestId("process-wizard-attach-router")).ToBeVisibleAsync();
        await page.GetByTestId("process-wizard-cancel").ClickAsync();

        await page.GetByTestId("processes-canvas-recompose").ClickAsync();
        await Assertions.Expect(page.GetByTestId("processes-canvas-command-receipt"))
            .ToContainTextAsync("recomposed", new() { Timeout = 30_000 });
        await page.WaitForFunctionAsync("""
            () => {
                const nodes = document.querySelector('.cw-canvas-host')?.__canvasWorkbenchState?.surface?.nodes ?? [];
                const y = id => nodes.find(node => node.id === id)?.y;
                return y('step:feature-intake') === y('step:post-release-learning') &&
                    y('step:feature-intake') !== y('step:quality-repair');
            }
            """);

        var recomposed = await ReadProcessCanvasRuntimeAsync(page);
        Assert.True(recomposed.IsMaximized);
        Assert.True(recomposed.StateIsMaximized);
        Assert.True(recomposed.BodyLocked);
        Assert.Equal(recomposed.IntakeY, recomposed.SuccessTerminalY);
        Assert.NotEqual(recomposed.IntakeY, recomposed.RepairY);
        await page.GetByTitle("Dock canvas", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("body")).Not.ToHaveClassAsync(new Regex("cw-body-lock"));
        Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync());
        Assert.Empty(pageErrors);
    }

    [Fact]
    public async Task Process_shell_routes_render_global_and_project_scoped_workspaces()
    {
        var artifactDirectory = Path.Combine(
            PlaywrightTestHostPaths.RepositoryRoot,
            "output",
            "playwright",
            "process-shell-route-proof");
        Directory.CreateDirectory(artifactDirectory);

        await using var context = await fixture.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize
            {
                Width = 1440,
                Height = 900
            }
        });
        var page = await context.NewPageAsync();
        var consoleMessages = new List<string>();
        var failedRequests = new List<string>();
        var ignoredFailedRequests = new List<string>();
        var pageErrors = new List<string>();
        page.Console += (_, message) => consoleMessages.Add($"{message.Type}: {message.Text}");
        page.RequestFailed += (_, request) =>
        {
            var failure = $"{request.Method} {request.Url} {request.Failure}";
            if (request.Url.Contains("/_blazor/disconnect", StringComparison.OrdinalIgnoreCase))
            {
                ignoredFailedRequests.Add(failure);
                return;
            }

            failedRequests.Add(failure);
        };
        page.PageError += (_, message) => pageErrors.Add(message);

        var globalResponse = await page.GotoAsync($"{fixture.BaseUrl}/processes");
        Assert.NotNull(globalResponse);
        Assert.True(globalResponse!.Ok, $"Expected /processes to return 2xx, got {(int)globalResponse.Status}.");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByTestId("processes-shell").WaitForAsync();
        await page.GetByTestId("processes-command-strip").WaitForAsync();
        await page.GetByTestId("processes-dashboard").WaitForAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifactDirectory, "processes-global-dashboard.png") });
        await page.GetByTestId("processes-catalog-definitions").ClickAsync();
        await page.GetByTestId("processes-definition-tree").WaitForAsync();
        var firstCatalogRow = page.GetByTestId("processes-definition-list-scroll").Locator("[role=treeitem][aria-level='2']").First;
        await firstCatalogRow.WaitForAsync();
        var readableCatalog = await firstCatalogRow.EvaluateAsync<bool>("""
            row => {
                const region = row.closest("[data-testid='processes-definition-list-scroll']").getBoundingClientRect();
                const cards = document.querySelector("[data-testid='processes-definition-cards']").getBoundingClientRect();
                const firstCard = document.querySelector("[data-testid='processes-definition-cards'] [role=article]").getBoundingClientRect();
                const bounds = row.getBoundingClientRect();
                const label = row.querySelector(".cda-treeview__text").getBoundingClientRect();
                return bounds.left >= region.left && bounds.right <= region.right + 1 &&
                    region.width >= 220 && region.width <= 390 && cards.left >= region.right &&
                    cards.width >= 700 && firstCard.right <= cards.right && firstCard.top < innerHeight - 120 &&
                    label.width >= 140 && label.left >= region.left && label.right <= region.right + 1;
            }
            """);
        Assert.True(readableCatalog, "The desktop catalog must show a readable left tree beside the visible cards.");
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifactDirectory, "processes-global-definition-catalog.png") });
        const string architectureKey = "architecture-decision-governance";
        await page.GetByTestId("processes-definition-search").FillAsync(architectureKey);
        await Assertions.Expect(page).ToHaveURLAsync(new Regex($"[?&]q={architectureKey}(&|$)"));
        var architectureCard = page.GetByTestId($"processes-definition-card-{architectureKey}");
        await Assertions.Expect(architectureCard).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("processes-definition-card-software-delivery")).ToHaveCountAsync(0);
        await page.GetByTestId("processes-definition-filter-status").SelectOptionAsync("Draft");
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("[?&]status=draft(&|$)"));
        await Assertions.Expect(architectureCard).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId($"processes-definition-{architectureKey}")).ToHaveCountAsync(0);
        await page.GoBackAsync();
        await Assertions.Expect(architectureCard).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("processes-definition-search")).ToHaveValueAsync(architectureKey);
        await page.GetByTestId("processes-definition-filters-reset").ClickAsync();
        await Assertions.Expect(page.GetByTestId("processes-definition-card-software-delivery")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("processes-definition-search")).ToHaveValueAsync(string.Empty);
        await page.GetByTestId("processes-definition-filter-scope").SelectOptionAsync("Global");
        var onboarding = page.GetByTestId("processes-definition-card-customer-onboarding");
        await Assertions.Expect(onboarding).ToBeVisibleAsync();
        await page.GetByTestId("processes-definition-search").FillAsync("architecture");
        await page.GetByTestId("processes-definition-search").PressAsync("Enter");
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("[?&]q=architecture(&|$)"));
        await Assertions.Expect(onboarding).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("processes-definition-card-software-delivery")).ToContainTextAsync("architecture design and review");
        await Assertions.Expect(page.GetByTestId($"processes-definition-{architectureKey}")).ToBeVisibleAsync();
        await page.GetByTestId($"processes-definition-open-{architectureKey}").ClickAsync();
        await page.GetByTestId("processes-definition-canvas").WaitForAsync();
        await AssertUnobstructedInitialStepAsync(page, "step:decision-intake");
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifactDirectory, "processes-initial-canvas.png") });
        await page.GetByTestId("processes-tab-definitions").ClickAsync();
        await page.GetByTestId("processes-definition-editor").WaitForAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("[?&]definitionKey=architecture-decision-governance(&|$)"));
        Assert.DoesNotContain("q=architecture", page.Url, StringComparison.Ordinal);
        await Assertions.Expect(page.GetByTestId("processes-definition-editor-name"))
            .ToHaveValueAsync(new ProcessTemplatePackLoader().LoadDefinition("architecture-decision-governance").DisplayName);
        await page.GetByTestId("processes-definition-editor-name").FillAsync("Architecture decision governance regression");
        await page.GetByTestId("processes-definition-editor-owner").FillAsync("Architecture board");
        await page.GetByTestId("processes-definition-editor-manager-override").FillAsync("Use the architecture board manager.");
        await page.GetByTestId("processes-definition-save").ClickAsync();
        await ExpectTextContainsAsync(page.GetByTestId("processes-definition-editor-receipt"), "Draft saved");
        await page.GetByTestId("processes-definition-publish").ClickAsync();
        await ExpectTextContainsAsync(page.GetByTestId("processes-definition-editor-receipt"), "published");
        await page.GetByTestId("processes-detail-tab-steps").ClickAsync();
        await page.GetByTestId("processes-detail-panel-steps").WaitForAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("/processes/workspace[?]definitionKey=architecture-decision-governance$"));
        await page.GetByTestId("processes-definition-canvas").WaitForAsync();
        await page.Locator(".cw-workbench").WaitForAsync();
        await page.Locator(".cw-workbench__canvas--nodes").WaitForAsync();
        await Assertions.Expect(page.GetByTestId("processes-canvas-node-step-decision-intake"))
            .ToHaveTextAsync("Capture architecture decision demand");
        await page.GetByTestId("processes-canvas-node-step-decision-intake")
            .EvaluateAsync("element => element.click()");
        await ExpectTextContainsAsync(page.GetByTestId("processes-canvas-selection"), "Capture architecture decision demand");
        await page.GetByTestId("processes-canvas-toggle-toolbox").ClickAsync();
        await page.GetByTestId("processes-canvas-toolbox-process-step-implementation").ClickAsync();
        await Assertions.Expect(page.GetByTestId("process-wizard-parent")).ToHaveValueAsync("step:decision-intake");
        await page.GetByTestId("process-wizard-apply").ClickAsync();
        await ExpectTextContainsAsync(page.GetByTestId("processes-canvas-command-receipt"), "accepted");
        await page.GetByTestId("processes-canvas-node-step-implementation")
            .WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await page.GetByTestId("processes-canvas-node-step-implementation")
            .EvaluateAsync("element => element.click()");
        await ExpectTextContainsAsync(page.GetByTestId("processes-canvas-selection"), "Implementation");
        await page.GetByTestId("processes-canvas-recompose").ClickAsync();
        await ExpectTextContainsAsync(page.GetByTestId("processes-canvas-command-receipt"), "recomposed");
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(artifactDirectory, "processes-definition-canvas.png"),
            FullPage = true
        });
        await ProcessCanvasBrowser.OpenStepSettingsAsync(page, "decision-intake");
        await Assertions.Expect(page.GetByTestId("processes-step-title")).ToHaveValueAsync("Capture architecture decision demand");
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(artifactDirectory, "processes-definition-step-editor.png"),
            FullPage = true
        });
        await page.GetByTestId("processes-detail-tab-exchange").ClickAsync();
        await page.GetByTestId("processes-detail-panel-exchange").WaitForAsync();
        await page.GetByTestId("processes-template-library").WaitForAsync();
        await page.GetByTestId("processes-template-library-search").FillAsync("AI-assisted");
        await page.GetByTestId("processes-template-library-search-submit").ClickAsync();
        await ExpectTextContainsAsync(page.GetByTestId("processes-template-library-preview"), "AI-assisted");
        await page.GetByTestId("processes-template-library-category-processes").ClickAsync();
        var selectedStyle = new Regex(@"\bui-button--tone-primary\b");
        await Assertions.Expect(page.GetByTestId("processes-template-library-category-processes")).ToHaveClassAsync(selectedStyle);
        var templateItem = page.GetByTestId("processes-template-library-item-process-ai-assisted-change-delivery");
        await templateItem.WaitForAsync();
        if (!selectedStyle.IsMatch(await templateItem.GetAttributeAsync("class") ?? string.Empty)) {
            await templateItem.ClickAsync();
        }
        await Assertions.Expect(templateItem).ToHaveClassAsync(selectedStyle);
        await ExpectTextContainsAsync(page.GetByTestId("processes-template-library-preview"), "AI-assisted");
        await page.GetByTestId("processes-template-library-import-process").WaitForAsync();
        await page.GetByTestId("processes-template-library-preview-tab-markdown").ClickAsync();
        await page.GetByTestId("processes-template-library-markdown").WaitForAsync();
        await page.GetByTestId("processes-template-library-preview-tab-diagram").ClickAsync();
        await page.GetByTestId("processes-template-library-diagram").WaitForAsync();
        await page.GetByTestId("processes-template-library-preview-tab-json").ClickAsync();
        await page.GetByTestId("processes-template-library-json").WaitForAsync();
        await page.GetByTestId("processes-template-library-preview-tab-structure").ClickAsync();
        await page.GetByTestId("processes-template-library-structure").WaitForAsync();
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(artifactDirectory, "processes-template-library-preview.png"),
            FullPage = true
        });
        await page.GetByTestId("processes-detail-tab-roles").ClickAsync();
        await page.GetByTestId("processes-detail-panel-roles").WaitForAsync();
        await page.GetByTestId("processes-definition-role-editor").WaitForAsync();
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(artifactDirectory, "processes-definition-role-editor.png"),
            FullPage = true
        });
        await page.GetByTestId("processes-detail-tab-graphs").ClickAsync();
        await page.GetByTestId("processes-process-graphs-tab").WaitForAsync();
        await page.GetByTestId("processes-detail-tab-manager-chat").ClickAsync();
        await page.GetByTestId("processes-manager-chat-tab").WaitForAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("[?&]tab=manager-chat(&|$)"));
        // A refresh reproduces the selected definition and its detail tab.
        await page.GoBackAsync();
        await page.GetByTestId("processes-process-graphs-tab").WaitForAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("[?&]tab=graphs(&|$)"));
        await page.GoForwardAsync();
        await page.GetByTestId("processes-manager-chat-tab").WaitForAsync();
        await page.ReloadAsync();
        await page.GetByTestId("processes-manager-chat-tab").WaitForAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("[?&]definitionKey=architecture-decision-governance(&|$)"));
        Assert.DoesNotContain("q=architecture", page.Url, StringComparison.Ordinal);
        Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync());

        var liveResponse = await page.GotoAsync($"{fixture.BaseUrl}/processes/live");
        Assert.NotNull(liveResponse);
        Assert.True(liveResponse!.Ok, $"Expected /processes/live to return 2xx, got {(int)liveResponse.Status}.");
        await page.GetByTestId("live-processes-dashboard").WaitForAsync();
        await page.GetByTestId("live-processes-command-strip").WaitForAsync();
        await page.GetByTestId("live-processes-tabs").WaitForAsync();
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(artifactDirectory, "processes-live-dashboard.png"),
            FullPage = true
        });
        Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync());

        var projectId = await CreateProjectAsync(page, "Playwright Process Shell", "Discovery");
        var projectResponse = await page.GotoAsync($"{fixture.BaseUrl}/projects/{projectId:D}/processes");
        Assert.NotNull(projectResponse);
        Assert.True(projectResponse!.Ok, $"Expected project-scoped processes route to return 2xx, got {(int)projectResponse.Status}.");
        await Assertions.Expect(page.GetByRole(AriaRole.Tablist, new() { Name = "Open workspace tabs", Exact = true })
            .GetByRole(AriaRole.Tab, new() { Name = "Playwright Process Shell · Processes", Exact = true }))
            .ToHaveAttributeAsync("aria-selected", "true");
        await page.GetByTestId("processes-shell").WaitForAsync();
        await page.GetByTestId("processes-catalog-definitions").ClickAsync();
        await page.GetByTestId("processes-definition-architecture-decision-governance").ClickAsync();
        await page.GetByTestId("processes-detail-tab-runs").ClickAsync();
        await page.GetByTestId("processes-detail-panel-runs").WaitForAsync();
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(artifactDirectory, "processes-project-shell.png"),
            FullPage = true
        });
        Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync());
        var runId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var deniedResponse = await page.GotoAsync($"{fixture.BaseUrl}/projects/{projectId:D}/processes?runId={runId:D}");
        Assert.NotNull(deniedResponse);
        Assert.True(deniedResponse.Ok);
        await Assertions.Expect(page.GetByTestId("processes-shell-error"))
            .ToContainTextAsync("The selected Process run does not belong to this exact project lifetime.");
        await Assertions.Expect(page.GetByTestId("processes-shell")).ToHaveCountAsync(0);
        await WriteBrowserValidationSummaryAsync(artifactDirectory, consoleMessages, failedRequests, ignoredFailedRequests, pageErrors);
        Assert.Empty(pageErrors);
        Assert.Empty(failedRequests);
    }

    private async Task<Guid> CreateProjectAsync(IPage page, string projectName, string phase)
    {
        await page.GotoAsync($"{fixture.BaseUrl}/projects");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByTestId("projects-new-button").WaitForAsync();
        await page.GetByTestId("projects-new-button").ClickAsync();

        try
        {
            await page.GetByTestId("project-name-input").WaitForAsync(new() { Timeout = 2_000 });
        }
        catch (TimeoutException)
        {
            await page.GetByTestId("projects-new-button").ClickAsync();
            await page.GetByTestId("project-name-input").WaitForAsync();
        }

        await page.GetByTestId("project-name-input").FillAsync(projectName);
        await page.GetByTestId("project-phase-input").FillAsync(phase);
        await Task.WhenAll(
            page.WaitForURLAsync("**/projects/*/structure"),
            page.GetByRole(AriaRole.Button, new() { Name = "Save and open structure" }).ClickAsync());

        var match = Regex.Match(page.Url, @"/projects/(?<projectId>[0-9a-fA-F-]+)/structure$", RegexOptions.IgnoreCase);
        Assert.True(match.Success, $"Could not parse project id from {page.Url}.");
        return Guid.Parse(match.Groups["projectId"].Value);
    }

    private static async Task AssertUnobstructedInitialStepAsync(IPage page, string nodeId) {
        await Assertions.Expect(page.GetByTestId("processes-canvas-toolbox-window")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("processes-canvas-selection-window")).ToHaveCountAsync(0);
        await ProcessCanvasBrowser.ReadNodePointAsync(page, nodeId);
        await page.EvaluateAsync("() => document.fonts.ready.then(() => true)");
        await page.WaitForFunctionAsync("""
            id => {
                const host = document.querySelector(".cw-canvas-host");
                const state = host?.__canvasWorkbenchState;
                const point = state?.layoutPositions.get(id);
                const size = state?.measuredNodeSizes?.get(id) ?? state?.estimatedNodeSizes?.get(id)?.size;
                if (!point || !size) return false;
                const bounds = host.getBoundingClientRect();
                const toolbar = host.closest(".cw-workbench-frame").querySelector(".cw-toolbar").getBoundingClientRect();
                const left = bounds.left + (point.x - size.width / 2) * state.ui.zoom + state.ui.panX;
                const top = bounds.top + (point.y - size.height / 2) * state.ui.zoom + state.ui.panY;
                const right = left + size.width * state.ui.zoom;
                return left >= bounds.left && right <= bounds.right && top >= toolbar.bottom &&
                    document.elementFromPoint(left + 12, top + 20)?.closest(".cw-canvas-host") === host;
            }
            """, nodeId);
    }

    private static async Task ExpectTextContainsAsync(ILocator locator, string expectedText)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        string? renderedText = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            renderedText = await locator.TextContentAsync();
            if (renderedText?.Contains(expectedText, StringComparison.OrdinalIgnoreCase) == true)
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"Expected locator text to contain '{expectedText}', but saw '{renderedText}'.");
    }

    private static Task WaitForTwoAnimationFramesAsync(IPage page)
        => page.EvaluateAsync(
            "() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");

    private static Task<ProcessCanvasRuntimeSnapshot> ReadProcessCanvasRuntimeAsync(IPage page)
        => page.EvaluateAsync<ProcessCanvasRuntimeSnapshot>(
            @"() => {
                const shell = document.querySelector('.cw-workbench-shell');
                const host = document.querySelector('.cw-canvas-host');
                const state = host?.__canvasWorkbenchState;
                const nodes = Array.isArray(state?.surface?.nodes) ? state.surface.nodes : [];
                const y = nodeId => nodes.find(node => node.id === nodeId)?.y ?? Number.NaN;
                return {
                    isMaximized: shell?.classList.contains('is-maximized') === true,
                    stateIsMaximized: state?.ui?.isMaximized === true,
                    bodyLocked: document.body.classList.contains('cw-body-lock'),
                    renderCount: state?.metrics?.renderCount ?? 0,
                    intakeY: y('step:feature-intake'),
                    successTerminalY: y('step:post-release-learning'),
                    repairY: y('step:quality-repair')
                };
            }");

    private static Task WriteBrowserValidationSummaryAsync(
        string artifactDirectory,
        IReadOnlyCollection<string> consoleMessages,
        IReadOnlyCollection<string> failedRequests,
        IReadOnlyCollection<string> ignoredFailedRequests,
        IReadOnlyCollection<string> pageErrors)
    {
        var lines = new List<string>
        {
            "# Process Shell Browser Validation Summary",
            string.Empty,
            $"ConsoleMessages={consoleMessages.Count}",
            $"FailedRequests={failedRequests.Count}",
            $"IgnoredFailedRequests={ignoredFailedRequests.Count}",
            $"PageErrors={pageErrors.Count}",
            string.Empty,
            "## Console",
        };
        lines.AddRange(consoleMessages.Count == 0 ? ["None."] : consoleMessages);
        lines.Add(string.Empty);
        lines.Add("## Failed Requests");
        lines.AddRange(failedRequests.Count == 0 ? ["None."] : failedRequests);
        lines.Add(string.Empty);
        lines.Add("## Ignored Failed Requests");
        lines.AddRange(ignoredFailedRequests.Count == 0 ? ["None."] : ignoredFailedRequests);
        lines.Add(string.Empty);
        lines.Add("## Page Errors");
        lines.AddRange(pageErrors.Count == 0 ? ["None."] : pageErrors);

        return File.WriteAllLinesAsync(
            Path.Combine(artifactDirectory, "browser-validation-summary.txt"),
            lines);
    }

    private sealed class ProcessCanvasRuntimeSnapshot
    {
        public bool IsMaximized { get; set; }

        public bool StateIsMaximized { get; set; }

        public bool BodyLocked { get; set; }

        public int RenderCount { get; set; }

        public double IntakeY { get; set; }

        public double SuccessTerminalY { get; set; }

        public double RepairY { get; set; }
    }
}
