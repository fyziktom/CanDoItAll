using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static async Task CheckConversationArchiveAsync(IPage page, string message, string tag) {
        var original = await page.GetByTestId("private-message").CountAsync();
        await page.GetByTestId("private-transfer").ClickAsync();
        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("private-export").ClickAsync());
        Assert.Equal("conversation-v1.json", download.SuggestedFilename);
        await using var source = await download.CreateReadStreamAsync();
        using var copy = new MemoryStream();
        await source.CopyToAsync(copy);
        var upload = new FilePayload { Name = download.SuggestedFilename, MimeType = "application/json", Buffer = copy.ToArray() };
        await Assertions.Expect(page.GetByTestId("private-import-file")).ToBeEnabledAsync();
        await page.GetByTestId("private-import-file").SetInputFilesAsync(upload);
        await Assertions.Expect(page.GetByTestId("private-import-review")).ToContainTextAsync($"{original} verified messages");
        await Assertions.Expect(page.GetByTestId("private-import-history")).ToHaveCountAsync(0);
        await page.GetByTestId("private-import-confirm").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-import-history")).ToContainTextAsync(message);
        await Assertions.Expect(page.GetByTestId("private-import-history")).ToContainTextAsync(tag);
        await Assertions.Expect(page.GetByTestId("private-import-entry")).ToHaveCountAsync(original);
        await page.GetByTestId("private-transfer-close").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-import-history")).ToHaveCountAsync(0);
        await page.GetByTestId("private-transfer").ClickAsync();
        await page.GetByTestId("private-copies").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-copy")).ToHaveCountAsync(1);
        await page.GetByTestId("private-copy-open").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-import-history")).ToContainTextAsync(message);
        await page.GetByTestId("private-transfer-home").ClickAsync();
        await page.GetByTestId("private-batch-select").ClickAsync();
        await page.GetByTestId("private-batch-input").First.ClickAsync();
        var batch = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("private-export-batch").ClickAsync());
        Assert.Equal("conversations-v2.json", batch.SuggestedFilename);
        await using var batchSource = await batch.CreateReadStreamAsync();
        using var batchContent = new MemoryStream();
        await batchSource.CopyToAsync(batchContent);
        await page.GetByTestId("private-import-file").SetInputFilesAsync(new FilePayload {
            Name = batch.SuggestedFilename, MimeType = "application/json", Buffer = batchContent.ToArray()
        });
        await Assertions.Expect(page.GetByTestId("private-import-review")).ToContainTextAsync("Unchanged");
        await page.GetByTestId("private-import-confirm").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-archive-result")).ToContainTextAsync("unchanged 1");
        await page.GetByTestId("private-copies").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-copy")).ToHaveCountAsync(1);
        foreach (var action in new[] { "remove", "restore", "remove", "purge" }) {
            await page.GetByTestId($"private-copy-{action}").ClickAsync();
            await page.GetByTestId("private-copy-confirm").ClickAsync();
        }
        await Assertions.Expect(page.GetByTestId("private-copy")).ToHaveCountAsync(0);
        await page.GetByTestId("private-archive-activity").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-archive-event").Filter(new() { HasText = "Purge" })).ToHaveCountAsync(1);
        await page.GetByTestId("private-transfer-close").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(original);
    }
}
