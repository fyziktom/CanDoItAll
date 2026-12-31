using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Live_private_task_draft_reviews_the_source_and_applies_gantt_details_before_creating_one_linked_task() {
        var key = Environment.GetEnvironmentVariable(SharedConversationScenario.KeyVariable);
        Assert.False(string.IsNullOrWhiteSpace(key));
        await using var host = new ApiAccessProductionHost();
        host.ProtectSecrets(key!);
        var password = ApiAccessProductionHost.Secret();
        var (settings, writer) = await CreatePrivatePairAsync(host, password, projectDiscussion: true);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.LiveConversationTask", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var scenario = await SharedConversationScenario.CreateAsync(scope.ServiceProvider, [writer]);
        await using var usage = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var work = db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == scenario.Project.Id &&
            row.ObjectType == ProjectObjectType.WorkItem);
        var charges = usage.Set<AccountAgentUsage>().AsNoTracking();

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await GrantPrivateAgentsAsync(host, password, browser, options, [scenario.CloudAgent, scenario.LocalAgent]);
        await using var authorSession = await browser.NewContextAsync(options);
        var page = await SignInAsync(authorSession, host, "writer", password);
        await OpenPageAsync(page, "Conversations");
        await WaitForDiscussionAsync(page);
        await StartAgentDiscussionAsync(page, "Plan seal checks", includePeer: false);
        await SendDiscussionLineAsync(page, "Do not include the earlier budget code TOPAZ86.");
        await SendDiscussionLineAsync(page, "Inspect dispatch seal SEAL84. Start on 2030-02-12 at 09:00 UTC. Duration is 2 hours. Done when the signed inspection is attached.");
        const string unsent = "Private note QUARTZ71";
        var compose = page.GetByTestId("private-compose");
        await compose.FillAsync(unsent);
        await page.GetByTestId("private-task").ClickAsync();
        await page.GetByTestId("private-task-ai").ClickAsync();
        await page.GetByTestId("private-task-project").SelectOptionAsync(scenario.Project.Id.ToString("D"));
        await page.GetByTestId("private-task-agent").SelectOptionAsync(scenario.CloudAgent.ToString("D"));
        await page.GetByTestId("private-task-count").SelectOptionAsync("1");
        var preview = page.GetByTestId("private-task-source");
        await Assertions.Expect(preview).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("SEAL84"));
        await Assertions.Expect(preview).Not.ToHaveValueAsync(new System.Text.RegularExpressions.Regex("TOPAZ86"));
        Assert.DoesNotContain(unsent, await preview.InputValueAsync());
        await page.GetByTestId("private-task-include-draft").ClickAsync();
        await Assertions.Expect(preview).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("QUARTZ71"));
        await page.GetByTestId("private-task-include-draft").ClickAsync();
        await Assertions.Expect(preview).Not.ToHaveValueAsync(new System.Text.RegularExpressions.Regex("QUARTZ71"));
        await CaptureConversationAsync(page, "live-task-sources");
        Assert.False(await charges.AnyAsync());
        Assert.False(await work.AnyAsync());
        await page.GetByTestId("private-task-generate").ClickAsync();
        try {
            await Assertions.Expect(page.GetByTestId("private-task-proposal")).ToContainTextAsync("tokens", new() { Timeout = 180000 });
        } finally {
            await CaptureConversationAsync(page, "live-task-draft");
        }
        var charge = await charges.SingleAsync();
        Assert.Equal(writer, charge.AccountId);
        Assert.Equal(scenario.CloudAgent, charge.AgentId);
        Assert.True(charge.InputTokens > 0 && charge.OutputTokens > 0);
        var title = await page.GetByTestId("private-task-title").InputValueAsync();
        var notes = await page.GetByTestId("private-task-notes").InputValueAsync();
        Assert.Contains("SEAL84", $"{title} {notes}");
        Assert.DoesNotContain("QUARTZ71", $"{title} {notes}");
        Assert.DoesNotContain("TOPAZ86", $"{title} {notes}");
        Assert.False(string.IsNullOrWhiteSpace(notes));
        await Assertions.Expect(page.GetByTestId("private-task-hours")).ToHaveValueAsync("2");
        await page.GetByTestId("private-task-details").ClickAsync();
        await Assertions.Expect(page.GetByTestId("project-structure-gantt-task-resource-picker")).ToBeVisibleAsync(new() { Timeout = 30000 });
        var editorTitle = page.GetByTestId("project-structure-gantt-task-title");
        await Assertions.Expect(editorTitle).ToHaveValueAsync(title);
        const string revised = "Verify SEAL84 before loading";
        await editorTitle.FillAsync(revised);
        await CaptureConversationAsync(page, "live-task-assignment");
        await page.GetByTestId("project-structure-gantt-task-submit").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-task-title")).ToHaveValueAsync(revised);
        await Assertions.Expect(compose).ToHaveValueAsync(unsent);
        Assert.False(await work.AnyAsync());
        await page.GetByTestId("private-task-confirm").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-tools-status")).ToHaveTextAsync("Task created and linked.", new() { Timeout = 30000 });
        var task = await work.SingleAsync();
        Assert.Equal(revised, task.Title);
        Assert.Equal(notes, task.Notes);
        Assert.Equal(new DateTimeOffset(2030, 2, 12, 9, 0, 0, TimeSpan.Zero), task.StartUtc);
        Assert.Equal(TimeSpan.FromHours(2), task.EndUtc - task.StartUtc);
        await Assertions.Expect(compose).ToHaveValueAsync(unsent);
        await Assertions.Expect(page.GetByTestId("private-message").Last.GetByTestId("private-open-link")).ToContainTextAsync("Open Task");
        await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(3);
        Assert.Equal(1, await charges.CountAsync());
        await CaptureConversationAsync(page, "live-task-linked");
    }
}
