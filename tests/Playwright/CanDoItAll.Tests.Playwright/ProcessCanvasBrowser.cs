using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

internal static class ProcessCanvasBrowser {
    internal static async Task OpenStepSettingsAsync(IPage page, string? stepKey = null) {
        var host = page.Locator(".cw-canvas-host");
        await host.ScrollIntoViewIfNeededAsync();
        var nodeId = stepKey is null ? null : $"step:{stepKey}";
        await page.WaitForFunctionAsync("""
            () => {
                const canvas = document.querySelector('.cw-canvas-host');
                return canvas && window.CanDoItAll?.canvasWorkbench?.getSceneSnapshot(canvas)?.nodes.some(node => node.id.startsWith('step:'));
            }
            """);
        var key = nodeId ?? await host.EvaluateAsync<string>("host => CanDoItAll.canvasWorkbench.getSceneSnapshot(host).nodes.find(node => node.id.startsWith('step:')).id");
        await host.EvaluateAsync("(host, key) => CanDoItAll.canvasWorkbench.focusNode(host, key)", key);
        var point = await page.WaitForFunctionAsync("""
            key => {
                const host = document.querySelector('.cw-canvas-host');
                const node = CanDoItAll.canvasWorkbench.getSceneSnapshot(host).nodes.find(node => node.id === key);
                if (!node) return false;
                const rect = host.getBoundingClientRect();
                const x = rect.left + node.left + node.width / 2;
                const y = rect.top + node.top + node.height / 2;
                return document.elementFromPoint(x,y)?.closest('.cw-canvas-host') === host && { x, y };
            }
            """, key);
        var position = await point.JsonValueAsync<NodePoint>();
        await page.Mouse.DblClickAsync(position.X, position.Y);
        await Assertions.Expect(page.GetByTestId($"processes-node-window-{key}")).ToBeVisibleAsync();
    }

    internal static async Task<NodePoint> ReadNodePointAsync(IPage page, string nodeId) {
        await page.WaitForFunctionAsync("id => document.querySelector('.cw-canvas-host')?.__canvasWorkbenchState?.layoutPositions?.has(id)", nodeId);
        var point = await page.EvaluateAsync<NodePoint>("""
            id => {
                const host = document.querySelector('.cw-canvas-host');
                const state = host.__canvasWorkbenchState;
                const position = state.layoutPositions.get(id);
                const rect = host.getBoundingClientRect();
                return {
                    x: rect.left + (position.x + 80) * state.ui.zoom + state.ui.panX,
                    y: rect.top + (position.y + 48) * state.ui.zoom + state.ui.panY
                };
            }
            """, nodeId);
        Assert.InRange(point.X, 1, page.ViewportSize!.Width - 1);
        Assert.InRange(point.Y, 1, page.ViewportSize.Height - 1);
        return point;
    }

    internal sealed class NodePoint {
        public float X { get; set; }
        public float Y { get; set; }
    }
}
