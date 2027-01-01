using System.Text.Json;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed class PersonalAgentSummaryLiveBrowserTests {
    private const string Excluded = "QUARTZ71";
    private const string Milestone = "LARCH83";
    private const string Question = "Summarize the confirmed dispatch plan in one sentence. Include the exact milestone ID, day and owner.";
    private static readonly string Evidence = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");

    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Personal_agent_summarizes_only_reviewed_context_and_publishes_the_exact_answer_to_a_project_block() {
        var key = Environment.GetEnvironmentVariable(SharedConversationScenario.KeyVariable);
        Assert.False(string.IsNullOrWhiteSpace(key));
        await using var host = new ApiAccessProductionHost();
        host.ProtectSecrets(key!);
        await host.StartAsync(ApiAccessProductionHost.Secret());
        await using var services = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.PersonalAgentSummary", TestSchemaBootstrapModules.Full, SharedWorkspaceBrowserTests.HostServiceSettings(host, []));
        await using var scope = services.CreateAsyncScope();
        var scenario = await SharedConversationScenario.CreateAsync(scope.ServiceProvider, []);
        Directory.CreateDirectory(Evidence);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() {
            IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1600, Height = 1000 }
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{host.HttpsUrl}/collaboration");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByTestId("collaboration-new-chat").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await page.GetByTestId("private-agent-choice").Filter(new() { HasText = SharedConversationScenario.CloudName }).ClickAsync();
        await page.GetByTestId("private-next").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-directory-query")).ToHaveCountAsync(0);
        await page.GetByTestId("private-subject").FillAsync("North depot dispatch");
        await page.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync("North depot dispatch");
        var answer = await AskForSummaryAsync(page, scenario.CloudAgent);
        await page.ReloadAsync();
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        var receipt = await VerifySingleRequestAsync(page);
        var block = await PublishAsync(page, host, scenario, answer);
        await File.WriteAllTextAsync(Path.Combine(Evidence, "personal-live-summary.json"), JsonSerializer.Serialize(new {
            CompletedUtc = DateTimeOffset.UtcNow, SharedConversationScenario.CloudModel, Usage = receipt,
            BlockId = block.Id, ExactAnswerReadBack = true, ExcludedContextAbsent = true
        }));
    }

    private static async Task<string> AskForSummaryAsync(IPage page, Guid agent) {
        string[] notes = [
            $"Unrelated finance review {Excluded} is confidential.",
            "North depot has completed the loading bay inspection.",
            "The two pilot bays are ready.",
            "The dispatch team has approved the route.",
            "The carrier has received our manifest.",
            "The crew will scan all pallets at the gate.",
            "The shift manager has checked the safety forms.",
            "The loading window is reserved.",
            "The team will report completion in this thread.",
            "All launch checks are complete.",
            $"Confirmed dispatch milestone {Milestone} is on Thursday. Jana owns dispatch."
        ];
        var composer = page.GetByTestId("private-compose");
        foreach (var note in notes) {
            await composer.FillAsync(note);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(page.GetByTestId("private-message").Last).ToContainTextAsync(note);
        }
        await composer.FillAsync(Question);
        await page.GetByTestId("private-ask").ClickAsync();
        var preview = page.GetByTestId("private-ask-preview");
        await Assertions.Expect(preview).ToContainTextAsync(Question);
        await Assertions.Expect(preview).ToContainTextAsync(notes[1]);
        await Assertions.Expect(preview).ToContainTextAsync(notes[^1]);
        await Assertions.Expect(preview).Not.ToContainTextAsync(Excluded);
        var recipient = page.GetByTestId("private-picker").Locator("button[aria-pressed=true]");
        await Assertions.Expect(recipient).ToHaveCountAsync(1);
        await Assertions.Expect(recipient).ToContainTextAsync(SharedConversationScenario.CloudName);
        await CaptureAsync(page, "preview");
        await page.GetByTestId("private-ask-confirm").ClickAsync();
        var response = page.Locator("[data-testid=private-message][data-author-kind=agent]");
        await Assertions.Expect(response).ToHaveCountAsync(1, new() { Timeout = 195000 });
        await Assertions.Expect(response).ToHaveAttributeAsync("data-agent-id", agent.ToString("D"));
        var answer = await response.Locator("p").TextContentAsync();
        Assert.NotNull(answer);
        Assert.Contains(Milestone, answer);
        Assert.Contains("Thursday", answer, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Jana", answer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Excluded, answer, StringComparison.OrdinalIgnoreCase);
        await CaptureAsync(page, "answer");
        return answer;
    }

    private static async Task<string> VerifySingleRequestAsync(IPage page) {
        await page.GetByTestId("private-tools-toggle").ClickAsync();
        await page.GetByTestId("private-agent-recover").ClickAsync();
        var panel = page.GetByTestId("private-tool-pane");
        var usage = panel.GetByRole(AriaRole.Status).Filter(new() { HasText = "tokens" });
        await Assertions.Expect(usage).ToHaveCountAsync(1);
        var receipt = await usage.InnerTextAsync();
        Assert.Contains(SharedConversationScenario.CloudName, receipt);
        Assert.Matches(@"[1-9]\d* tokens", receipt);
        await Assertions.Expect(panel).ToContainTextAsync(Milestone);
        await CaptureAsync(page, "usage");
        await page.GetByTestId("private-tools-toggle").ClickAsync();
        return receipt;
    }

    private static async Task<ProjectObjectRecord> PublishAsync(IPage page, ApiAccessProductionHost host, SharedConversationScenario scenario, string answer) {
        var response = page.Locator("[data-testid=private-message][data-author-kind=agent]");
        var messageId = await response.GetAttributeAsync("data-message-id");
        Assert.True(Guid.TryParse(messageId, out _));
        await page.GetByTestId("private-review").ClickAsync();
        await page.GetByTestId("private-review-single").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-review-first")).ToHaveValueAsync(messageId!);
        await Assertions.Expect(page.GetByTestId("private-review-last")).ToHaveValueAsync(messageId!);
        await page.GetByTestId("private-review-preview").ClickAsync();
        var selection = await page.GetByTestId("private-review-source").InputValueAsync();
        Assert.Contains(answer, selection);
        Assert.DoesNotContain(Question, selection);
        Assert.DoesNotContain(Excluded, selection);
        await page.GetByTestId("private-review-draft").FillAsync(answer);
        await page.GetByTestId("private-review-publish").ClickAsync();
        await SharedWorkspaceBrowserTests.ChooseConversationProjectAsync(page, "private-review-project", scenario.Project.Id);
        const string title = "Dispatch handover";
        await page.GetByTestId("private-review-title").FillAsync(title);
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var blocks = db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == scenario.Project.Id &&
            row.ObjectType == ProjectObjectType.ProjectBlock && row.Title == title);
        Assert.False(await blocks.AnyAsync());
        await page.GetByTestId("private-review-confirm").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-review-saved")).ToContainTextAsync(title, new() { Timeout = 30000 });
        var block = await blocks.SingleAsync();
        Assert.Equal(answer, block.Notes);
        Assert.DoesNotContain(Excluded, block.MetadataJson);
        await CaptureAsync(page, "published");
        return block;
    }

    private static Task CaptureAsync(IPage page, string name) =>
        page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, $"personal-live-{name}.png") });
}
