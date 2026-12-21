using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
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
        await page.GetByTestId("workflow-wizard-tokens").FillAsync("150");
        await page.GetByTestId("workflow-wizard-tokens").PressAsync("Tab");
        await page.GetByTestId("workflow-wizard-next").ClickAsync();
        await Assertions.Expect(page.GetByTestId("workflow-call-wizard")).ToContainTextAsync("$.order.title");
        await page.GetByTestId("workflow-wizard-apply").ClickAsync();
        await Assertions.Expect(page.GetByTestId("workflow-call-wizard")).ToHaveCountAsync(0);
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

    private async Task<Guid> SeedPreviewProviderAsync(string baseUrl) {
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
