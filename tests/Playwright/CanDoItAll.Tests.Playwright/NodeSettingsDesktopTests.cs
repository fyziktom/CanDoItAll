using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed class NodeSettingsDesktopTests : IClassFixture<PlaywrightAppFixture> {
    private readonly PlaywrightAppFixture fixture;

    public NodeSettingsDesktopTests(PlaywrightAppFixture fixture) {
        this.fixture = fixture;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_canvas_nodes_can_be_compared_and_edited_without_retargeting(bool workflow) {
        await using var context = await fixture.Browser.NewContextAsync(new() {
            ViewportSize = new() { Width = 1600, Height = 1000 },
            Permissions = ["clipboard-read", "clipboard-write"]
        });
        var page = await context.NewPageAsync();
        var route = workflow ? "/agents/workflows/new" : "/processes/workspace?definitionKey=dotnet-architecture-design-review";
        await page.GotoAsync(fixture.BaseUrl + route);
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        var canvas = page.Locator(".cw-canvas-host").First;
        await canvas.ScrollIntoViewIfNeededAsync();
        var windows = page.Locator(".node-settings-windows [data-cda-overlay-window]");
        await Assertions.Expect(windows).ToHaveCountAsync(0);
        var capture = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, ".artifacts", "node-settings-windows");
        Directory.CreateDirectory(capture);
        var first = await OpenVisibleNodeAsync(page, workflow, null);
        await Assertions.Expect(windows).ToHaveCountAsync(1);
        var second = await OpenVisibleNodeAsync(page, workflow, first);
        await Assertions.Expect(windows).ToHaveCountAsync(2);

        var body = workflow ? "workflow-node-settings" : "processes-node-settings";
        var key = workflow ? "data-node-id" : "data-node-key";
        var source = page.GetByTestId(body).And(page.Locator($"[{key}='{first}']"));
        var target = page.GetByTestId(body).And(page.Locator($"[{key}='{second}']"));
        var input = workflow ? "workflow-canvas-node-name" : "processes-step-title";
        var a = source.GetByTestId(input);
        var b = target.GetByTestId(input);
        await CheckSettingsTabsAsync(target);
        var original = await a.InputValueAsync();
        Assert.NotEqual(original, await b.InputValueAsync());
        await a.FocusAsync();
        await a.PressAsync("ControlOrMeta+a");
        await a.PressAsync("ControlOrMeta+c");
        await b.FocusAsync();
        await b.PressAsync("ControlOrMeta+a");
        await b.PressAsync("ControlOrMeta+v");
        await Assertions.Expect(b).ToHaveValueAsync(original);
        await b.FillAsync("Independent destination");
        await b.PressAsync("Tab");
        await Assertions.Expect(a).ToHaveValueAsync(original);

        var pinned = windows.Filter(new() { Has = target });
        var reference = windows.Filter(new() { Has = source });
        var before = await pinned.BoundingBoxAsync() ?? throw new InvalidOperationException("Missing destination window.");
        var other = await reference.BoundingBoxAsync() ?? throw new InvalidOperationException("Missing reference window.");
        Assert.True(before.X + before.Width <= other.X + 2 || other.X + other.Width <= before.X + 2);
        var handle = await pinned.Locator("[data-cda-overlay-drag]").BoundingBoxAsync() ?? throw new InvalidOperationException("Missing drag handle.");
        await page.Mouse.MoveAsync(handle.X + 24, handle.Y + 12);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(handle.X + 72, handle.Y + 24, new() { Steps = 8 });
        await page.Mouse.UpAsync();
        var element = await pinned.ElementHandleAsync();
        await page.WaitForFunctionAsync("([window, x]) => Math.abs(window.getBoundingClientRect().x - x) > 12", new object?[] { element, (double)before.X });
        var moved = (await pinned.BoundingBoxAsync())!;
        await page.Mouse.MoveAsync(moved.X + moved.Width - 3, moved.Y + moved.Height - 3);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(moved.X + moved.Width - 48, moved.Y + moved.Height - 42, new() { Steps = 8 });
        await page.Mouse.UpAsync();
        await page.WaitForFunctionAsync("([window, w]) => window.getBoundingClientRect().width < w - 12", new object?[] { element, (double)moved.Width });
        await target.GetByTestId(workflow ? "workflow-node-tab-payload" : "processes-settings-tab-contracts").ClickAsync();
        await Assertions.Expect(a).ToBeVisibleAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(capture, workflow ? "workflow-comparison.png" : "process-comparison.png") });
        await pinned.GetByRole(AriaRole.Button, new() { NameRegex = new("^Close ") }).ClickAsync();
        await Assertions.Expect(windows).ToHaveCountAsync(1);
        await Assertions.Expect(a).ToHaveValueAsync(original);
    }

    internal static async Task CheckSettingsTabsAsync(ILocator settings) {
        var list = settings.GetByRole(AriaRole.Tablist).First;
        var frame = settings.Locator("xpath=ancestor::*[@data-cda-overlay-window][1]");
        await Assertions.Expect(frame).ToHaveCSSAsync("width", "440px");
        await Assertions.Expect(list).ToBeVisibleAsync();
        Assert.True(await list.EvaluateAsync<bool>("""
            list => {
                const bounds = list.getBoundingClientRect();
                const frame = list.closest('[data-cda-overlay-window]').getBoundingClientRect();
                const tabs = [...list.querySelectorAll('[role=tab]')];
                return Math.abs(frame.width - 440) <= 1 && list.scrollWidth <= list.clientWidth + 1 &&
                    tabs.length > 1 && tabs.every(tab => {
                        const button = tab.getBoundingClientRect();
                        return button.left >= Math.max(bounds.left, frame.left) - 1 &&
                            button.right <= Math.min(bounds.right, frame.right) + 1 &&
                            button.top >= bounds.top - 1 && button.bottom <= bounds.bottom + 1;
                    });
            }
            """), "Every settings tab must fit inside the 440 px window without horizontal scrolling.");
        var tabs = list.GetByRole(AriaRole.Tab);
        await tabs.First.PressAsync("End");
        await Assertions.Expect(tabs.Last).ToBeFocusedAsync();
        await tabs.Last.PressAsync("Enter");
        await Assertions.Expect(tabs.Last).ToHaveAttributeAsync("aria-selected", "true");
        await tabs.First.ClickAsync();
        await Assertions.Expect(tabs.First).ToHaveAttributeAsync("aria-selected", "true");
    }

    private static async Task<string> OpenVisibleNodeAsync(IPage page, bool workflow, string? exclude) {
        var pointHandle = await page.WaitForFunctionAsync("""
            ({ workflow, exclude }) => {
                const host = document.querySelector('.cw-canvas-host');
                const scene = host && window.CanDoItAll?.canvasWorkbench?.getSceneSnapshot(host);
                if (!scene) return false;
                const rect = host.getBoundingClientRect();
                for (const node of Array.from(scene.nodes).sort((a,b) => b.left-a.left)) {
                    if (node.id === exclude || (!workflow && !node.id.startsWith('step:'))) continue;
                    const x = rect.left + node.left + Math.min(48, node.width / 2);
                    const y = rect.top + node.top + Math.min(46, node.height / 2);
                    if (document.elementFromPoint(x,y)?.closest('.cw-canvas-host') === host)
                        return { id: node.id, x, y };
                }
                return false;
            }
            """, new { workflow, exclude });
        var point = await pointHandle.JsonValueAsync<CanvasPoint>();
        await page.Mouse.DblClickAsync(point.X, point.Y);
        return point.Id;
    }

    private sealed class CanvasPoint {
        public string Id { get; set; } = string.Empty;
        public float X { get; set; }
        public float Y { get; set; }
    }
}
