using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Live_private_tag_previews_only_the_chosen_range_and_saves_only_the_edited_suggestion() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var (settings, _) = await CreatePrivatePairAsync(host, password, simpleChat: true);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.PrivateConversationTags", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var provider = await AddLiveProviderAsync(host, scope.ServiceProvider);
        var chats = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>();
        var created = await chats.CreateAsync(new("Delivery tags", "Review selected messages", "",
            "Return the exact existing matching tag when supplied. Only return the tag text.", provider, SharedChatModel,
            new(), null, null, "Topic selection"));
        Assert.True(created.IsSuccess);
        var definition = created.Value!.Definition;
        if (definition.Status != LlmChatDefinitionStatus.Active) {
            Assert.True((await chats.ChangeStatusAsync(new(definition.Id, LlmChatDefinitionStatus.Active, definition.ConcurrencyToken))).IsSuccess);
        }
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1680, Height = 1000 } });
        var page = await OpenPrivatePairAsync(context, host, password);
        var messages = page.GetByTestId("private-message");
        var bodies = new[] { "Earlier detail TOPAZ86", "MCU firmware is ready.", "MCU tests passed.", "Later detail RUBY56" };
        foreach (var text in bodies) {
            await page.GetByTestId("private-compose").FillAsync(text);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(messages.Last).ToContainTextAsync(text, new() { Timeout = 20000 });
        }
        var name = page.GetByTestId("private-tag-name");
        await messages.First.GetByTestId("private-tag").ClickAsync();
        await name.FillAsync("MCU");
        await page.GetByTestId("private-tag-save").ClickAsync();
        await Assertions.Expect(messages.First.GetByTestId("private-topic")).ToHaveTextAsync("#MCU");

        await messages.Nth(2).GetByTestId("private-tag").ClickAsync();
        await page.GetByTestId("private-tag-last-2").ClickAsync();
        await page.GetByTestId("private-tag-preview").ClickAsync();
        var preview = await page.GetByTestId("private-tag-prompt").InputValueAsync();
        Assert.Contains(bodies[1], preview);
        Assert.Contains(bodies[2], preview);
        Assert.DoesNotContain(bodies[0], preview);
        Assert.DoesNotContain(bodies[3], preview);
        Assert.Contains("Existing labels", preview);
        await page.GetByTestId("private-tag-last-1").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-tag-prompt")).ToHaveCountAsync(0);
        await page.GetByTestId("private-tag-last-2").ClickAsync();
        await page.GetByTestId("private-tag-preview").ClickAsync();
        await page.GetByTestId("private-tag-chat").SelectOptionAsync(definition.Id.Value.ToString("D"));
        await CaptureConversationAsync(page, "tag-preview");
        await page.GetByTestId("private-tag-generate").ClickAsync();
        var use = page.GetByTestId("private-tag-use");
        await Assertions.Expect(use).ToContainTextAsync("#MCU", new() { Timeout = 90000 });
        await Assertions.Expect(name).ToHaveValueAsync("");
        await use.ClickAsync();
        await Assertions.Expect(name).ToHaveValueAsync("MCU");
        await Assertions.Expect(page.GetByTestId("private-topic")).ToHaveCountAsync(1);
        await name.FillAsync("MCU delivery");
        await CaptureConversationAsync(page, "tag-edit");
        await page.GetByTestId("private-tag-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-topic")).ToHaveCountAsync(3);
        await Assertions.Expect(messages.Nth(1).GetByTestId("private-topic")).ToHaveTextAsync("#MCU delivery");
        await Assertions.Expect(messages.Nth(2).GetByTestId("private-topic")).ToHaveTextAsync("#MCU delivery");
        await Assertions.Expect(messages.Last.GetByTestId("private-topic")).ToHaveCountAsync(0);
    }

    private static async Task SelectReviewRangeAsync(IPage page, int first, int last) {
        await page.GetByTestId("private-review").ClickAsync();
        await page.GetByTestId("private-review-first").SelectOptionAsync(new SelectOptionValue { Index = first });
        await page.GetByTestId("private-review-last").SelectOptionAsync(new SelectOptionValue { Index = last });
        await page.GetByTestId("private-review-preview").ClickAsync();
    }

    private static async Task CheckReviewedBlockAsync(IPage page, ApiAccessProductionHost host, Project project, string message) {
        const string title = "Schedule decision";
        const string approved = "Confirm delivery on Monday.";
        const int before = 4;
        await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(before, new() { Timeout = 20000 });
        await SelectReviewRangeAsync(page, 0, 1);
        await Assertions.Expect(page.GetByTestId("private-review-source")).ToHaveValueAsync(
            new System.Text.RegularExpressions.Regex(System.Text.RegularExpressions.Regex.Escape(message)));
        await Assertions.Expect(page.GetByTestId("private-review-chat")).ToHaveCountAsync(0);
        await page.GetByTestId("private-review-draft").FillAsync(approved);
        await VerifyConversationLayoutAsync(page, "summary", pane: true);
        await page.GetByTestId("private-review-publish").ClickAsync();
        await ChooseConversationProjectAsync(page, "private-review-project", project.Id);
        await page.GetByTestId("private-review-parent").ClickAsync();
        await Assertions.Expect(page.GetByTestId("conversation-mindmap")).ToBeVisibleAsync();
        await page.GetByTestId("conversation-root").ClickAsync();
        await Assertions.Expect(page.GetByTestId("conversation-parent-picker")).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByTestId("private-review-parent")).ToHaveAttributeAsync("data-parent", Guid.Empty.ToString("D"));
        await page.GetByTestId("private-review-title").FillAsync(title);
        await Assertions.Expect(page.GetByTestId("private-review-confirm")).ToHaveAccessibleNameAsync($"Publish new block · {title}");
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var blocks = db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == project.Id &&
            row.ObjectType == ProjectObjectType.ProjectBlock && row.Title == title);
        Assert.False(await blocks.AnyAsync());
        await page.GetByTestId("private-review-confirm").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-review-saved")).ToContainTextAsync(title, new() { Timeout = 30000 });
        var block = await blocks.SingleAsync();
        Assert.Equal(approved, block.Notes);
        Assert.DoesNotContain(message, block.MetadataJson);
        await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(before);
        await Assertions.Expect(page.GetByTestId("private-compose")).ToHaveValueAsync("");
        await page.GetByTestId("private-review").ClickAsync();
    }

    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Live_private_summary_uses_only_the_reviewed_range_in_a_new_OpenAI_Simple_Chat() {
        const string approved = "The delivery code is COBALT73.";
        const string withheld = "Do not repeat TOPAZ86.";
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var (settings, _) = await CreatePrivatePairAsync(host, password, simpleChat: true);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.PrivateConversationSummary", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var provider = await AddLiveProviderAsync(host, scope.ServiceProvider);
        var chats = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>();
        var created = await chats.CreateAsync(new("Private delivery summary", "Synthetic review", "",
            "Summarize the supplied delivery code by repeating only the exact code.", provider, SharedChatModel,
            new(), null, null, "Delivery summary"));
        Assert.True(created.IsSuccess);
        var definition = created.Value!.Definition;
        if (definition.Status != LlmChatDefinitionStatus.Active) {
            var active = await chats.ChangeStatusAsync(new(definition.Id, LlmChatDefinitionStatus.Active, definition.ConcurrencyToken));
            Assert.True(active.IsSuccess);
        }
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1680, Height = 1000 } });
        await using var other = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1680, Height = 1000 } });
        var page = await OpenPrivatePairAsync(context, host, password);
        var peer = await SignInAsync(other, host, "peer", password);
        await peer.GotoAsync(page.Url);
        await Assertions.Expect(peer.GetByTestId("private-title")).ToHaveTextAsync("Private writer");
        foreach (var body in new[] { withheld, approved, "Skip this reviewer remark." }) {
            await page.GetByTestId("private-compose").FillAsync(body);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(page.GetByTestId("private-message").Last).ToContainTextAsync(body, new() { Timeout = 15000 });
        }
        var output = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(output);
        await SelectReviewRangeAsync(page, 1, 1);
        var source = await page.GetByTestId("private-review-source").InputValueAsync();
        Assert.Contains(approved, source);
        Assert.DoesNotContain(withheld, source);
        Assert.DoesNotContain("reviewer", source);
        await page.GetByTestId("private-review-chat").SelectOptionAsync(definition.Id.Value.ToString("D"));
        await page.GetByTestId("private-review-send").ClickAsync();
        try {
            await Assertions.Expect(page.GetByTestId("private-review-draft")).ToHaveValueAsync("COBALT73", new() { Timeout = 90000 });
            var usage = await page.GetByTestId("private-review-usage").InnerTextAsync();
            Assert.Contains(SharedChatModel, usage);
            Assert.Matches(@"[1-9]\d* tokens", usage);
            await Assertions.Expect(page.GetByTestId("private-review-send")).ToBeDisabledAsync();
            await Assertions.Expect(page.GetByTestId("private-compose")).ToHaveValueAsync("");
            await Assertions.Expect(peer.GetByTestId("private-message")).ToHaveCountAsync(3);
            await File.WriteAllTextAsync(Path.Combine(output, "private-live-summary.txt"), usage);
        } finally {
            await page.ScreenshotAsync(new() { Path = Path.Combine(output, "private-live-summary.png"), FullPage = true });
        }
    }
}
