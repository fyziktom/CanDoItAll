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
            "Return the requested JSON object. Use exactly the two existing labels matching the messages, with their original spelling.",
            provider, SharedChatModel,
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
        const string kept = "Rozpočet";
        const string removed = "Přílohy";
        const string unrelated = "Nábor";
        const string manual = "Pro vedení";
        var bodies = new[] {
            "Dřívější neveřejný detail TOPAZ86.",
            "Rozpočet v tabulce nesouhlasí s částkou na obrázku.",
            "Přílohy si projdu, než pošleme rozpočet ke schválení.",
            "Pozdější neveřejný detail RUBY56."
        };
        foreach (var text in bodies) {
            await page.GetByTestId("private-compose").FillAsync(text);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(messages.Last).ToContainTextAsync(text, new() { Timeout = 20000 });
        }
        var name = page.GetByTestId("private-tag-name");
        var chips = page.GetByTestId("private-tag-name-editor").Locator(".cad-tag-textedit__chip");
        var save = page.GetByTestId("private-tag-save");
        await messages.First.GetByTestId("private-tag").ClickAsync();
        await Assertions.Expect(name).ToHaveAttributeAsync("role", "combobox");
        await name.FillAsync(kept);
        await name.PressAsync("Enter");
        await Assertions.Expect(chips).ToHaveCountAsync(1);
        await name.FillAsync(removed);
        await name.PressAsync(",");
        await Assertions.Expect(chips).ToHaveCountAsync(2);
        await name.FillAsync(unrelated);
        await save.ClickAsync();
        await Assertions.Expect(messages.First.GetByTestId("private-topic")).ToHaveCountAsync(3);

        await messages.Nth(2).GetByTestId("private-tag").ClickAsync();
        await page.GetByTestId("private-tag-last-2").ClickAsync();
        await name.FillAsync("pří");
        var option = page.GetByTestId("private-tag-option");
        await Assertions.Expect(option).ToHaveAttributeAsync("data-tag", removed);
        await Assertions.Expect(option).ToBeVisibleAsync();
        await CaptureConversationAsync(page, "tag-modal-autocomplete");
        await option.ClickAsync();
        await Assertions.Expect(chips).ToContainTextAsync(removed);
        await name.PressAsync("Backspace");
        await Assertions.Expect(chips).ToHaveCountAsync(0);
        await name.PressSequentiallyAsync("C#,ASP.NET,");
        await Assertions.Expect(chips).ToHaveCountAsync(2);
        await Assertions.Expect(chips.First).ToContainTextAsync("C#");
        await Assertions.Expect(chips.Last).ToContainTextAsync("ASP.NET");
        await name.PressAsync("Backspace");
        await Assertions.Expect(chips).ToHaveCountAsync(1);
        await name.PressAsync("Backspace");
        await Assertions.Expect(chips).ToHaveCountAsync(0);
        await name.FillAsync(manual);
        await name.PressAsync("Enter");
        await Assertions.Expect(chips).ToContainTextAsync(manual);
        await page.GetByTestId("private-tag-preview").ClickAsync();
        var preview = await page.GetByTestId("private-tag-prompt").InputValueAsync();
        Assert.Contains(bodies[1], preview);
        Assert.Contains(bodies[2], preview);
        Assert.DoesNotContain("TOPAZ86", preview);
        Assert.DoesNotContain("RUBY56", preview);
        Assert.DoesNotContain(unrelated, preview);
        Assert.DoesNotContain(manual, preview);
        var labels = Assert.Single(preview.Split('\n'), line => line.Contains("Existing labels", StringComparison.Ordinal));
        Assert.Contains(kept, labels);
        Assert.Contains(removed, labels);
        await page.GetByTestId("private-tag-last-1").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-tag-prompt")).ToHaveCountAsync(0);
        await page.GetByTestId("private-tag-last-2").ClickAsync();
        await page.GetByTestId("private-tag-preview").ClickAsync();
        await page.GetByTestId("private-tag-chat").SelectOptionAsync(definition.Id.Value.ToString("D"));
        await CaptureConversationAsync(page, "tag-preview");
        await page.GetByTestId("private-tag-generate").ClickAsync();
        var usage = page.GetByTestId("private-tag-usage");
        await Assertions.Expect(usage).ToContainTextAsync(SharedChatModel, new() { Timeout = 90000 });
        Assert.Matches(@"[1-9]\d* tokens", await usage.InnerTextAsync());
        await Assertions.Expect(chips).ToHaveCountAsync(3);
        foreach (var tag in new[] { manual, kept, removed }) {
            await Assertions.Expect(chips.Filter(new() { HasText = tag }).Locator("span").First).ToHaveTextAsync(tag);
        }
        await Assertions.Expect(name).ToHaveValueAsync("");
        await Assertions.Expect(page.GetByTestId("private-topic")).ToHaveCountAsync(3);
        await CaptureConversationAsync(page, "tag-suggestions");
        await chips.Filter(new() { HasText = removed }).ClickAsync();
        await Assertions.Expect(chips).ToHaveCountAsync(2);
        await CaptureConversationAsync(page, "tag-edit");
        await save.ClickAsync();
        foreach (var index in new[] { 1, 2 }) {
            var topics = messages.Nth(index).GetByTestId("private-topic");
            await Assertions.Expect(topics).ToHaveCountAsync(2);
            await Assertions.Expect(topics.Filter(new() { HasText = kept })).ToHaveTextAsync($"#{kept}");
            await Assertions.Expect(topics.Filter(new() { HasText = manual })).ToHaveTextAsync($"#{manual}");
        }
        await Assertions.Expect(messages.Last.GetByTestId("private-topic")).ToHaveCountAsync(0);
        await CheckMultipleTagFiltersAsync(page, kept, manual, bodies);
        await CheckReviewTagsAsync(page, chats, provider);
    }

    private static async Task CheckReviewTagsAsync(IPage page, ILlmChatDefinitionApplicationService chats, Guid provider) {
        await page.GetByTestId("private-close").ClickAsync();
        var created = await chats.CreateAsync(new("Review topics", "Identify topics", "",
            "Follow the requested format and language.", provider, SharedChatModel, new(), null, null, "Topic discovery"));
        Assert.True(created.IsSuccess);
        var definition = created.Value!.Definition;
        if (definition.Status != LlmChatDefinitionStatus.Active) {
            Assert.True((await chats.ChangeStatusAsync(new(definition.Id, LlmChatDefinitionStatus.Active, definition.ConcurrencyToken))).IsSuccess);
        }
        var messages = page.GetByTestId("private-message");
        foreach (var body in new[] { "V exportu faktur se liší sazba DPH od hodnoty v Excelu.", "Zkontroluji výpočet daně a pošlu opravenou tabulku." }) {
            await page.GetByTestId("private-compose").FillAsync(body);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(messages.Last).ToContainTextAsync(body, new() { Timeout = 20000 });
        }
        await page.GetByTestId("private-review").ClickAsync();
        await page.GetByTestId("private-review-first").SelectOptionAsync(new SelectOptionValue { Index = 4 });
        await page.GetByTestId("private-review-last").SelectOptionAsync(new SelectOptionValue { Index = 5 });
        await page.GetByTestId("private-review-kind").SelectOptionAsync(nameof(CanDoItAll.Modules.Collaboration.ConversationReviewKind.Tags));
        await page.GetByTestId("private-review-preview").ClickAsync();
        await page.GetByTestId("private-review-chat").SelectOptionAsync(definition.Id.Value.ToString("D"));
        await page.GetByTestId("private-review-send").ClickAsync();
        var chips = page.GetByTestId("private-review-tags-editor").Locator(".cad-tag-textedit__chip > span:first-child");
        await Assertions.Expect(chips.First).ToBeVisibleAsync(new() { Timeout = 90000 });
        var labels = await chips.AllTextContentsAsync();
        Assert.InRange(labels.Count, 2, 5);
        Assert.Contains(labels, label => !label.Contains(' '));
        Assert.All(labels, label => Assert.InRange(label.Split(' ').Length, 1, 2));
        await CaptureConversationAsync(page, "tag-review");
        await page.GetByTestId("private-review-tag").ClickAsync();
        await Assertions.Expect(messages.Last.GetByTestId("private-topic")).ToHaveCountAsync(labels.Count);
        await Assertions.Expect(messages.Nth(4).GetByTestId("private-topic")).ToHaveCountAsync(labels.Count);
        await Assertions.Expect(messages.Nth(3).GetByTestId("private-topic")).ToHaveCountAsync(0);
    }

    private static async Task CheckMultipleTagFiltersAsync(IPage page, string kept, string manual, string[] bodies) {
        await page.GetByTestId("private-search").ClickAsync();
        var input = page.GetByTestId("private-search-query");
        var chips = page.GetByTestId("private-search-query-editor").Locator(".cad-tag-textedit__chip");
        var option = page.GetByTestId("private-tag-option");
        await Assertions.Expect(input).ToHaveAttributeAsync("role", "combobox");
        await input.FillAsync("roz");
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-expanded", "true");
        await input.PressAsync("Escape");
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(input).ToHaveValueAsync("roz");
        await input.FillAsync("rozp");
        await Assertions.Expect(option).ToHaveAttributeAsync("data-tag", kept);
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-expanded", "true");
        await input.PressAsync("ArrowDown");
        await Assertions.Expect(option).ToHaveAttributeAsync("aria-selected", "true");
        await input.PressAsync("Enter");
        await Assertions.Expect(chips).ToContainTextAsync(kept);
        await input.FillAsync("pro v");
        await Assertions.Expect(option).ToHaveAttributeAsync("data-tag", manual);
        await Assertions.Expect(option).ToBeVisibleAsync();
        await CaptureConversationAsync(page, "tag-autocomplete");
        await option.ClickAsync();
        await Assertions.Expect(chips).ToHaveCountAsync(2);
        var submit = page.GetByTestId("private-search-submit");
        var hits = page.GetByTestId("private-hit");
        await Assertions.Expect(page.GetByTestId("private-match-All")).ToHaveAttributeAsync("aria-pressed", "true");
        await submit.ClickAsync();
        await Assertions.Expect(hits).ToHaveCountAsync(2);
        await Assertions.Expect(hits.Filter(new() { HasText = bodies[1] })).ToHaveCountAsync(1);
        await Assertions.Expect(hits.Filter(new() { HasText = bodies[2] })).ToHaveCountAsync(1);
        await CaptureConversationAsync(page, "tag-match-all");
        await page.GetByTestId("private-match-Any").ClickAsync();
        await submit.ClickAsync();
        await Assertions.Expect(hits).ToHaveCountAsync(3);
        await Assertions.Expect(hits.Filter(new() { HasText = bodies[0] })).ToHaveCountAsync(1);
        await Assertions.Expect(hits.Filter(new() { HasText = bodies[3] })).ToHaveCountAsync(0);
        await CaptureConversationAsync(page, "tag-match-any");
        await page.GoBackAsync();
        await Assertions.Expect(page.GetByTestId("private-match-All")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(hits).ToHaveCountAsync(2);
        await Assertions.Expect(chips).ToHaveCountAsync(2);
        await page.GoForwardAsync();
        await Assertions.Expect(page.GetByTestId("private-match-Any")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(hits).ToHaveCountAsync(3);
        await hits.Filter(new() { HasText = bodies[0] }).ClickAsync();
        await Assertions.Expect(page.Locator("[aria-current='true'][data-message-id]")).ToContainTextAsync(bodies[0]);
        await Assertions.Expect(hits).ToHaveCountAsync(3);
        await chips.Filter(new() { HasText = kept }).ClickAsync();
        await Assertions.Expect(chips).ToHaveCountAsync(1);
        await Assertions.Expect(chips).ToContainTextAsync(manual);
        await submit.ClickAsync();
        await Assertions.Expect(hits).ToHaveCountAsync(2);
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
