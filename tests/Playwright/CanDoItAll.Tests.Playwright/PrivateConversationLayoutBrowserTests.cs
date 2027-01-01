using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    internal static async Task ChooseConversationProjectAsync(IPage page, string trigger, Guid id) {
        var pick = page.GetByTestId(trigger);
        await pick.ClickAsync();
        var dialog = page.GetByTestId("conversation-project-picker");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        var card = dialog.Locator($"[data-testid='conversation-project-card'][data-project='{id:D}']");
        await Assertions.Expect(card).ToBeEnabledAsync(new() { Timeout = 20000 });
        await CaptureConversationAsync(page, trigger + "-cards");
        await card.ClickAsync();
        await Assertions.Expect(dialog).ToBeHiddenAsync(new() { Timeout = 30000 });
        await Assertions.Expect(pick).ToHaveAttributeAsync("data-project", id.ToString("D"));
    }

    private static async Task CaptureConversationAsync(IPage page, string state) {
        var directory = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(directory);
        await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"private-{state}.png"), Animations = ScreenshotAnimations.Disabled });
    }

    private static async Task VerifyConversationLayoutAsync(IPage page, string state, bool pane = false) {
        await Assertions.Expect(page.GetByTestId("private-floating-history")).ToHaveCountAsync(0);
        var tools = page.GetByTestId("private-tools");
        var panels = tools.GetByTestId("private-tool-pane");
        await Assertions.Expect(panels).ToHaveCountAsync(pane ? 1 : 0);
        await Assertions.Expect(page.GetByTestId("private-transcript")).ToBeVisibleAsync();
        await CaptureConversationAsync(page, state);
        var viewport = page.ViewportSize!;
        var transcript = (await page.GetByTestId("private-transcript").BoundingBoxAsync())!;
        var input = (await page.GetByTestId("private-compose").BoundingBoxAsync())!;
        var send = (await page.GetByTestId("private-send").BoundingBoxAsync())!;
        var rail = (await tools.BoundingBoxAsync())!;
        Assert.True(transcript.Height >= viewport.Height * .6, $"{state} transcript {transcript.Height} of {viewport.Height}");
        Assert.InRange(input.Y, transcript.Y + transcript.Height - 1, viewport.Height - input.Height);
        Assert.InRange(send.Y + send.Height / 2, input.Y, input.Y + input.Height);
        Assert.InRange(rail.X, transcript.X + transcript.Width - 1, viewport.Width - rail.Width);
        Assert.True(input.Width >= 200);
        Assert.True(await tools.EvaluateAsync<bool>("rail => rail.scrollWidth <= rail.clientWidth + 1"));
        if (pane) {
            Assert.True(await panels.EvaluateAsync<bool>("panel => panel.scrollWidth <= panel.clientWidth + 1"));
        }
    }
}
