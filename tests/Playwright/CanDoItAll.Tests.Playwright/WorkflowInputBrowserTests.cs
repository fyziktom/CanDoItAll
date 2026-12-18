using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed class WorkflowInputBrowserTests {
    [Fact]
    public async Task Cancellation_and_response_after_reopening_history_affect_only_the_selected_workflow_run() {
        await using var wire = await AgentResponseFixture.StartAsync("unused");
        await using var host = await ProcessNativeBrowserHost.StartAsync(wire.BaseUrl);
        var workflow = host.Workflows[ProcessNativeBrowserHost.WaitingDefinition];
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1680, Height = 1050 } });
        var route = $"{host.BaseUrl}/agents/workflows?workflowId={workflow.Id.Value:D}";
        var pending = page.GetByTestId("workflows-pending-response");
        var rows = page.GetByTestId("workflows-run-item");
        var cancel = page.GetByTestId("workflows-cancel-run");
        await ValidateAndRepairGraphAsync();
        await OpenHistoryAsync(route);
        await StartAsync("First inventory");
        var first = Assert.Single(await ReadRunsAsync());
        Assert.Equal(WorkflowRunState.WaitingForInput, first.State);
        await cancel.ClickAsync();
        await Assertions.Expect(rows).ToContainTextAsync("Cancelled");
        await Assertions.Expect(pending).ToHaveCountAsync(0);
        Assert.Equal(WorkflowRunState.Cancelled, Assert.Single(await ReadRunsAsync()).State);
        await StartAsync("Second inventory");
        var second = Assert.Single(await ReadRunsAsync(), run => run.State == WorkflowRunState.WaitingForInput);
        Assert.NotEqual(first.RunId, second.RunId);
        await OpenHistoryAsync($"{route}&runId={second.RunId.Value:D}");
        await pending.FillAsync("""{"answer":"Inventory checked"}""");
        await pending.PressAsync("Tab");
        await page.GetByTestId("workflows-respond-request").ClickAsync();
        await Assertions.Expect(pending).ToHaveCountAsync(0);
        await Assertions.Expect(rows.Filter(new() { HasTextString = "Completed" })).ToHaveCountAsync(1);
        await Assertions.Expect(rows.Filter(new() { HasTextString = "Cancelled" })).ToHaveCountAsync(1);
        await Assertions.Expect(cancel).ToBeDisabledAsync();
        var final = await ReadRunsAsync();
        Assert.Equal(2, final.Count);
        Assert.Equal(WorkflowRunState.Cancelled, Assert.Single(final, run => run.RunId == first.RunId).State);
        Assert.Equal(WorkflowRunState.Completed, Assert.Single(final, run => run.RunId == second.RunId).State);
        Assert.Equal(0, wire.Requests);
        await page.ScreenshotAsync(new() { Path = Path.Combine(host.Evidence, "input-history.png") });

        async Task ValidateAndRepairGraphAsync() {
            await page.GotoAsync(route);
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await page.GetByTestId("workflows-tab-editor").ClickAsync();
            await WorkflowCanvasUi.SetGraphSettingsAsync(page, true);
            var routes = page.GetByTestId("workflow-canvas-tab-routes");
            var preview = page.GetByTestId("workflow-canvas-tab-preview");
            var edges = page.GetByTestId("workflow-canvas-edge-row");
            await routes.ClickAsync();
            await Assertions.Expect(edges).ToHaveCountAsync(2);
            var link = edges.Filter(new() { HasTextString = "start -> outcome" });
            await link.GetByTestId("workflow-canvas-remove-edge").ClickAsync();
            await page.GetByTestId("confirm-link-removal").ClickAsync();
            await Assertions.Expect(edges).ToHaveCountAsync(1);
            await preview.ClickAsync();
            await page.GetByTestId("workflow-canvas-run-preview").ClickAsync();
            var detached = page.GetByTestId("workflow-canvas-validation-issue").Filter(new() { HasTextString = nameof(WorkflowValidationIssueCode.DisconnectedNode) });
            await Assertions.Expect(detached.Filter(new() { HasTextString = "outcome" })).ToBeVisibleAsync();
            Assert.Empty(await ReadRunsAsync());
            await page.ScreenshotAsync(new() { Path = Path.Combine(host.Evidence, "graph-invalid.png") });
            await routes.ClickAsync();
            await page.GetByTestId("workflow-canvas-edge-source").SelectOptionAsync("start");
            await page.GetByTestId("workflow-canvas-edge-target").SelectOptionAsync("outcome");
            await page.GetByTestId("workflow-canvas-add-edge").ClickAsync();
            await Assertions.Expect(link).ToHaveCountAsync(1);
            await preview.ClickAsync();
            await page.GetByTestId("workflow-canvas-validate").ClickAsync();
            await Assertions.Expect(page.GetByTestId("workflow-canvas-validation-panel")).ToContainTextAsync("No validation issues");
            await page.GetByTestId("workflow-canvas-save").ClickAsync();
            await page.GetByText("Workflow saved", new() { Exact = true }).WaitForAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(host.Evidence, "graph-fixed.png") });
        }

        async Task OpenHistoryAsync(string url) {
            await page.GotoAsync(url);
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await page.GetByTestId("workflows-tab-history").ClickAsync();
        }

        async Task StartAsync(string message) {
            var input = page.GetByTestId("workflows-test-input");
            await input.FillAsync(System.Text.Json.JsonSerializer.Serialize(new { message }));
            await input.PressAsync("Tab");
            await page.GetByTestId("workflows-run-test").ClickAsync();
            var dialog = page.GetByTestId("workflows-run-detail-dialog");
            await Assertions.Expect(dialog).ToBeVisibleAsync(new() { Timeout = 30_000 });
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).Last.ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
            await Assertions.Expect(pending).ToBeVisibleAsync(new() { Timeout = 30_000 });
        }

        Task<IReadOnlyList<WorkflowRunSnapshot>> ReadRunsAsync() => host.ReadAsync(services =>
            services.GetRequiredService<IWorkflowRuntimeManager>().ListRunsAsync(workflow.Id));
    }
}
