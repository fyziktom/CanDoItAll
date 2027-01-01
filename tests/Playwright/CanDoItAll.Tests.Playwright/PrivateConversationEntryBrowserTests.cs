using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static async Task CheckConversationParentAsync(IPage page, ApiAccessProductionHost host, Project project, string privateUrl) {
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var parent = await db.Set<ProjectObjectRecord>().Where(row => row.ProjectId == project.Id &&
            row.ObjectType == ProjectObjectType.ProjectBlock && row.Title == "Schedule decision").Select(row => row.Id).SingleAsync();
        await CheckConversationEntryAsync(page, host, project, privateUrl, parent);
    }

    private static async Task CheckConversationEntryAsync(IPage page, ApiAccessProductionHost host, Project project,
        string privateUrl, Guid? parentId = null) {
        var target = $"summaryProject={project.Id:D}&summaryLifetime={project.LifetimeId:D}";
        var structure = $"{host.HttpsUrl}/projects/{project.Id:D}/structure";
        if (parentId is { } selected) {
            target += $"&summaryParent={selected:D}";
            structure += $"?objectId={selected:D}&lifetimeId={project.LifetimeId:D}";
        }
        await page.GotoAsync(structure);
        await page.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        await page.GetByTestId("project-structure-from-conversation").ClickAsync();
        await page.WaitForURLAsync($"{host.HttpsUrl}/conversations?{target}");
        await ReadyAsync();
        await page.GetByTestId("private-conversation").GetByRole(AriaRole.Button).ClickAsync();
        await page.WaitForURLAsync($"{privateUrl}&{target}");
        await ReviewAsync();
        var destination = page.GetByTestId("private-review-project");
        var parent = page.GetByTestId("private-review-parent");
        await Assertions.Expect(destination).ToHaveAttributeAsync("data-project", project.Id.ToString("D"));
        await Assertions.Expect(destination).ToBeDisabledAsync();
        await Assertions.Expect(parent).ToHaveAttributeAsync("data-parent", (parentId ?? Guid.Empty).ToString("D"));
        await Assertions.Expect(parent).ToBeDisabledAsync();
        await page.GetByTestId("private-review").ClickAsync();

        if (parentId is null) {
            await page.GotoAsync($"{privateUrl}&summaryProject={project.Id:D}&summaryLifetime={Guid.NewGuid():D}");
            await ReadyAsync();
            await ReviewAsync();
            await Assertions.Expect(page.GetByTestId("private-review-status")).ToContainTextAsync("Access changed.");
            await Assertions.Expect(page.GetByTestId("private-review-confirm")).ToHaveCountAsync(0);
        }
        await page.GotoAsync(privateUrl);
        await ReadyAsync();

        Task ReadyAsync() => Assertions.Expect(page.GetByTestId("private-workspace"))
            .ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 20000 });

        async Task ReviewAsync() {
            await Assertions.Expect(page.GetByTestId("private-message").Nth(1)).ToBeVisibleAsync();
            await SelectReviewRangeAsync(page, 0, 1);
            await page.GetByTestId("private-review-draft").FillAsync("Review the destination before publishing.");
            await page.GetByTestId("private-review-publish").ClickAsync();
        }
    }
}
