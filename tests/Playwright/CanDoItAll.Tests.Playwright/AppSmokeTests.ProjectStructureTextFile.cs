using System.Text.Json;
using CanDoItAll.SharedKernel;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright.Smoke;

public sealed partial class AppSmokeTests {
    [Fact]
    [Trait("Surface", "ProjectStructure")]
    public async Task Generic_text_attachment_opens_the_same_file_interaction_by_double_click_and_context_menu() {
        await using var context = await fixture.Browser.NewContextAsync(new() {
            IgnoreHTTPSErrors = true,
            ViewportSize = new() { Width = 1900, Height = 1200 }
        });
        var page = await context.NewPageAsync();
        var project = await CreateProjectAsync(page, "Local file interaction", "Validation");
        await page.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        const string name = "project-brief.txt";
        const string marker = "Local project attachment 2718";
        await using var response = await context.APIRequest.PostAsync(
            $"{fixture.BaseUrl}/api/project-structure/projects/{project:D}/assets", new() {
                DataObject = new {
                    objectType = ProjectObjectType.File,
                    title = name,
                    parentNodeKey = $"project:{project:D}",
                    media = new {
                        fileName = name,
                        contentType = "text/plain",
                        base64Data = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(marker))
                    }
                }
            });
        Assert.True(response.Ok, $"Creating a text attachment returned HTTP {response.Status}.");
        using var asset = JsonDocument.Parse(await response.TextAsync());
        var nodeId = asset.RootElement.GetProperty("id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(nodeId));
        var selector = $".cw-node[data-node-id='{nodeId}']";
        await page.ReloadAsync();
        await page.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        await WaitForInitializedCanvasHostAsync(page);
        await WaitForSceneNodeTitleAsync(page, name);
        await page.GetByRole(AriaRole.Button, new() { Name = "Fit canvas", Exact = true }).ClickAsync();

        var route = page.Url;
        var interaction = page.GetByTestId("project-structure-direct-file-interaction");
        var dialog = page.GetByRole(AriaRole.Dialog).Filter(new() { Has = interaction });
        await PhysicalDoubleClickCanvasNodeAsync(page, selector);
        await AssertFileInteractionAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).First.ClickAsync();
        await Assertions.Expect(interaction).ToHaveCountAsync(0);
        await OpenCanvasContextMenuAsync(page, selector);
        await ClickContextMenuActionAsync(page, "open");
        await AssertFileInteractionAsync();

        async Task AssertFileInteractionAsync() {
            await Assertions.Expect(dialog).ToHaveCountAsync(1);
            await Assertions.Expect(interaction.GetByTestId("file-interaction")).ToContainTextAsync(marker);
            Assert.Equal(route, page.Url);
        }
    }
}
