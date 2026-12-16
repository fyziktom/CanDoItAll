using System.Globalization;
using System.Text.RegularExpressions;
using CanDoItAll.Modules.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static async Task<(Project First, Project Other)> CreateCostProjectsAsync(ApiAccessProductionHost shared, Guid account) {
        await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var atlas = new Project { Name = "Atlas", Slug = "atlas", CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow };
        var boreal = new Project { Name = "Boreal", Slug = "boreal", CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow };
        db.AddRange(atlas, boreal);
        await db.SaveChangesAsync();
        foreach (var project in new[] { atlas, boreal }) {
            db.Add(new ProjectMembership {
                ProjectId = project.Id, LifetimeId = project.LifetimeId, AccountId = account, Role = ProjectMemberRole.Editor,
                Features = ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.ManagerSummary
            });
        }
        await db.SaveChangesAsync();
        return (atlas, boreal);
    }

    private static async Task CheckCostSummaryAsync(IPage actor, ApiAccessProductionHost shared, Project target, string category,
        long tokens = 0, decimal? expected = null) {
        var page = await actor.Context.NewPageAsync();
        try {
            await page.GotoAsync($"{shared.HttpsUrl}/projects/{target.Id:D}/structure");
            await page.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Manager Summary" }).ClickAsync();
            await page.GetByTestId("manager-summary-load").ClickAsync();
            var metrics = page.GetByTestId("manager-summary-metrics");
            await Assertions.Expect(metrics).ToBeVisibleAsync(new() { Timeout = 30000 });
            var expenses = page.GetByTestId("manager-summary-account-usage");
            if (expected is { } cost) {
                var amount = cost.ToString(decimal.Round(cost, 4) == cost ? "C4" : "C6", CultureInfo.GetCultureInfo("en-US"));
                var row = expenses.GetByTestId($"project-account-usage-{category}");
                await Assertions.Expect(row).ToContainTextAsync(amount);
                var count = string.Join(@"[\s,.]?", tokens.ToString(CultureInfo.InvariantCulture).ToCharArray());
                await Assertions.Expect(row).ToContainTextAsync(new Regex($@"\b{count} tokens"));
                await Assertions.Expect(metrics).ToContainTextAsync(amount);
                await Assertions.Expect(page.GetByTestId("manager-summary-single-day")).ToContainTextAsync(amount);
                await Assertions.Expect(expenses.Locator("[data-testid^='project-account-usage-']")).ToHaveCountAsync(1);
            } else {
                await Assertions.Expect(expenses).ToHaveCountAsync(0);
            }
            await CaptureChatAsync(page, $"manager-{category}-{target.Slug}{(expected is null ? "-empty" : string.Empty)}");
        } finally {
            await page.CloseAsync();
        }
    }
}
