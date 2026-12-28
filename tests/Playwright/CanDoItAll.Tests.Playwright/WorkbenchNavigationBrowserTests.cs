using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

[Collection(PlaywrightCollection.Name)]
public sealed class WorkbenchNavigationBrowserTests(PlaywrightAppFixture fixture) {
    [Fact]
    public async Task Keeping_an_edited_setting_preserves_the_active_tab_until_the_close_is_confirmed() {
        await using var context = await fixture.Browser.NewContextAsync(new() {
            ViewportSize = new() { Width = 1920, Height = 1080 }
        });
        var page = await context.NewPageAsync();
        var folder = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "workbench-navigation", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Task<byte[]> ShotAsync(string name) => page.ScreenshotAsync(new() { Path = Path.Combine(folder, name + ".png") });
        var voice = fixture.BaseUrl + "/agents?tab=voice";
        await page.GotoAsync(voice);
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        var tabs = page.GetByTestId("app-tab-strip-main-row");
        var agents = tabs.Locator("[data-tab-id='route:agents']");
        var dashboard = tabs.Locator("[data-tab-id='route:dashboard'] [role=tab]");
        var close = agents.GetByRole(AriaRole.Button, new() { Name = "Close Agents", Exact = true });
        var guard = page.GetByTestId("draft-navigation-guard");
        var autoSend = page.GetByTestId("agents-voice-auto-send");
        await autoSend.CheckAsync();
        try {
            foreach (var action in new[] { dashboard, close }) {
                await action.ClickAsync();
                await guard.GetByRole(AriaRole.Button, new() { Name = "Keep editing" }).ClickAsync();
                await Assertions.Expect(guard).ToHaveCountAsync(0);
                await Assertions.Expect(page).ToHaveURLAsync(voice);
                await Assertions.Expect(autoSend).ToBeCheckedAsync();
                await Assertions.Expect(agents.GetByRole(AriaRole.Tab)).ToHaveAttributeAsync("aria-selected", "true");
            }
            await ShotAsync("kept");
            await close.ClickAsync();
            await guard.GetByRole(AriaRole.Button, new() { Name = "Discard draft and continue" }).ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(fixture.BaseUrl + "/");
            await Assertions.Expect(dashboard).ToHaveAttributeAsync("aria-selected", "true");
            await Assertions.Expect(agents).ToHaveCountAsync(0);
            await ShotAsync("closed");
        } catch {
            await ShotAsync("failure");
            throw;
        }
    }
}
