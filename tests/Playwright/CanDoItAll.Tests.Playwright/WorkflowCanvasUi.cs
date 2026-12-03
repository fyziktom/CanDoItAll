using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

internal static class WorkflowCanvasUi {
    internal static async Task SetGraphSettingsAsync(IPage page, bool open) {
        var toggle = page.GetByTestId("workflow-canvas-toggle-inspector");
        var pressed = open ? "true" : "false";
        if (await toggle.GetAttributeAsync("aria-pressed") != pressed) {
            await toggle.ClickAsync();
        }
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-pressed", pressed);
    }

    internal static async Task OpenDefinitionAsync(IPage page) {
        await SetGraphSettingsAsync(page, true);
        await page.GetByTestId("workflow-canvas-tab-definition").ClickAsync();
    }
}
