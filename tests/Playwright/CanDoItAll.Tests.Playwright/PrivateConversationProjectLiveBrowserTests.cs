using System.Globalization;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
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
    public async Task Live_private_project_discussion_reviews_two_agents_and_publishes_a_long_handover() {
        const string withheld = "Unapproved finance discussion. Keep TOPAZ86 private.";
        const string title = "North depot acceptance";
        var key = Environment.GetEnvironmentVariable(SharedConversationScenario.KeyVariable);
        Assert.False(string.IsNullOrWhiteSpace(key));
        await using var host = new ApiAccessProductionHost();
        host.ProtectSecrets(key!);
        var password = ApiAccessProductionHost.Secret();
        var (settings, writer) = await CreatePrivatePairAsync(host, password, projectDiscussion: true);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.LiveProjectDiscussion", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var scenario = await SharedConversationScenario.CreateAsync(scope.ServiceProvider, [writer]);

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await GrantPrivateAgentsAsync(host, password, browser, options, [scenario.CloudAgent, scenario.LocalAgent]);
        await using var authorSession = await browser.NewContextAsync(options);
        await using var reviewerSession = await browser.NewContextAsync(options);
        await using var observerSession = await browser.NewContextAsync(options);
        var author = await SignInAsync(authorSession, host, "writer", password);
        var reviewer = await SignInAsync(reviewerSession, host, "peer", password);
        var observer = await SignInAsync(observerSession, host, "observer", password);
        await OpenPageAsync(author, "Conversations");
        await WaitForDiscussionAsync(author);

        await StartAgentDiscussionAsync(author, "Personal planning notes", includePeer: false);
        var personal = author.Url;
        await SendDiscussionLineAsync(author, "Hold this note for my review. No model should start.");
        await StartAgentDiscussionAsync(author, title, includePeer: true);
        var conversation = author.Url;
        Assert.NotEqual(personal, conversation);
        await SendDiscussionLineAsync(author, withheld);
        await reviewer.GotoAsync(conversation);
        await WaitForDiscussionAsync(reviewer);
        await Assertions.Expect(reviewer.GetByTestId("private-message")).ToHaveCountAsync(0);
        await reviewer.GetByTestId("private-accept").ClickAsync();
        await Assertions.Expect(reviewer.GetByTestId("private-compose")).ToBeVisibleAsync();
        await Assertions.Expect(reviewer.GetByTestId("private-message")).ToHaveCountAsync(0);
        await Assertions.Expect(reviewer.GetByTestId("private-ask")).ToHaveCountAsync(0);

        var discussion = DepotHandover();
        var firstSequence = await SendDiscussionLineAsync(author, discussion[0]);
        for (var i = 1; i < discussion.Length; i++) {
            var source = i % 2 == 0 ? author : reviewer;
            await SendDiscussionLineAsync(source, discussion[i]);
        }
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(discussion[^1], new() { Timeout = 20000 });
        await Assertions.Expect(reviewer.GetByTestId("private-workspace")).Not.ToContainTextAsync(withheld);
        await CheckDiscussionTagAsync(author, reviewer);
        await observer.GotoAsync(conversation);
        await WaitForDiscussionAsync(observer);
        await Assertions.Expect(observer.GetByTestId("private-error")).ToContainTextAsync("unavailable");
        await Assertions.Expect(observer.GetByTestId("private-message")).ToHaveCountAsync(0);
        await Assertions.Expect(observer.GetByTestId("private-workspace")).Not.ToContainTextAsync(title);
        await using var usage = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var charges = usage.Set<AccountAgentUsage>().AsNoTracking();
        Assert.False(await charges.AnyAsync());

        await author.GotoAsync(conversation);
        await WaitForDiscussionAsync(author);
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(50, new() { Timeout = 20000 });
        await ExpectDiscussionViewportAsync(author);
        await author.GetByTestId("private-older").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-message").First).ToContainTextAsync(withheld);
        await CaptureConversationAsync(author, "live-history");
        await author.ReloadAsync();
        await WaitForDiscussionAsync(author);
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(discussion[^1], new() { Timeout = 20000 });
        await ExpectDiscussionViewportAsync(author);
        const string question = "What is the final dispatch milestone ID? Begin with the exact ID and propose one safeguard.";
        await author.GetByTestId("private-compose").FillAsync(question);
        await author.GetByTestId("private-ask").ClickAsync();
        var preview = author.GetByTestId("private-ask-preview");
        await Assertions.Expect(preview).ToBeVisibleAsync();
        var approved = await preview.EvaluateAsync<string>("element => element.value ?? element.innerText");
        Assert.Contains(question, approved);
        Assert.Contains(discussion[^1], approved);
        Assert.Contains(discussion[^10], approved);
        Assert.DoesNotContain(discussion[^11], approved);
        Assert.DoesNotContain("TOPAZ86", approved);
        Assert.DoesNotContain(discussion[0], approved);
        Assert.False(await charges.AnyAsync());
        await CaptureConversationAsync(author, "live-dispatch-preview");
        await author.GetByTestId("private-ask-confirm").ClickAsync();
        const string agentSelector = "[data-testid='private-message'][data-author-kind='agent']";
        try {
            await Assertions.Expect(author.Locator(agentSelector)).ToHaveCountAsync(2, new() { Timeout = 180000 });
            await Assertions.Expect(reviewer.Locator(agentSelector)).ToHaveCountAsync(2, new() { Timeout = 30000 });
            await ExpectDiscussionViewportAsync(author);
            await Assertions.Expect(author.Locator(agentSelector).Last).ToBeInViewportAsync();
            await ExpectDiscussionViewportAsync(reviewer);
        } finally {
            await CaptureConversationAsync(author, "live-project-agents");
        }
        var receipts = await charges.ToArrayAsync();
        Assert.Equal(2, receipts.Length);
        foreach (var (id, name, provider, kind) in new[] {
            (scenario.CloudAgent, SharedConversationScenario.CloudName, scenario.CloudProvider, ProviderKind.OpenAi),
            (scenario.LocalAgent, SharedConversationScenario.LocalName, scenario.LocalProvider, ProviderKind.Ollama)
        }) {
            var receipt = Assert.Single(receipts, row => row.AgentId == id);
            Assert.Equal(writer, receipt.AccountId);
            Assert.Equal(provider, receipt.ProviderId);
            Assert.Equal(kind, receipt.ProviderKind);
            Assert.True(receipt.InputTokens > 0 && receipt.OutputTokens > 0);
            foreach (var page in new[] { author, reviewer }) {
                var response = page.Locator($"{agentSelector}[data-agent-id='{id:D}']");
                await Assertions.Expect(response).ToContainTextAsync(name);
                await Assertions.Expect(response).ToContainTextAsync("NOVA42");
                await Assertions.Expect(response).Not.ToContainTextAsync("TOPAZ86");
            }
        }
        await Assertions.Expect(author.GetByTestId("private-compose")).ToHaveValueAsync("");
        await Assertions.Expect(reviewer.GetByTestId("private-message").Filter(new() { HasText = question })).ToHaveCountAsync(1);
        await CaptureConversationAsync(reviewer, "live-peer-agents");
        await reviewer.ReloadAsync();
        await WaitForDiscussionAsync(reviewer);
        await Assertions.Expect(reviewer.Locator(agentSelector)).ToHaveCountAsync(2, new() { Timeout = 20000 });
        var summaries = await PublishHandoverAsync(author, host, scenario, firstSequence, discussion);
        Assert.Equal(2, await charges.CountAsync());
        var evidence = new {
            CompletedUtc = DateTimeOffset.UtcNow,
            HumanMessages = discussion.Length + 2,
            ReviewedAgents = receipts.Select(row => new {
                Provider = row.ProviderKind.ToString(), row.Model, row.InputTokens, row.OutputTokens, row.CompletedAtUtc
            }),
            Sections = summaries,
            PublishedBlockReadBack = true
        };
        await File.WriteAllTextAsync(Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright",
            "collaboration-review", "private-live-project.json"), JsonSerializer.Serialize(evidence));
    }

    private static Task WaitForDiscussionAsync(IPage page) => Assertions.Expect(page.GetByTestId("private-workspace"))
        .ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 20000 });

    private static async Task ExpectDiscussionViewportAsync(IPage page, ILocator? publishedLink = null) {
        try {
            foreach (var name in new[] { "private-title", "private-transcript", "private-compose" }) {
                await Assertions.Expect(page.GetByTestId(name)).ToBeInViewportAsync(new() { Ratio = .95f, Timeout = 10000 });
            }
            if (publishedLink is not null) {
                await Assertions.Expect(publishedLink).ToBeInViewportAsync(new() { Ratio = .95f, Timeout = 10000 });
            }
        } catch (PlaywrightException failure) {
            var metrics = await page.EvaluateAsync<string>("""
                () => {
                    const describe = element => {
                        const rect = element.getBoundingClientRect();
                        const style = getComputedStyle(element);
                        return {
                            tag: element.tagName,
                            box: [rect.left, rect.top, rect.width, rect.height].map(Math.round),
                            client: [element.clientWidth, element.clientHeight],
                            scroll: [element.scrollLeft, element.scrollTop, element.scrollWidth, element.scrollHeight],
                            overflow: [style.overflowX, style.overflowY, style.overflowAnchor]
                        };
                    };
                    const geometry = { viewport: [innerWidth, innerHeight] };
                    for (const key of ['title', 'transcript', 'compose', 'tools', 'tool-pane', 'review-saved']) {
                        const node = document.querySelector('[data-testid="private-' + key + '"]');
                        if (!node) {
                            continue;
                        }
                        geometry[key] = describe(node);
                        if (key === 'review-saved' && node.querySelector('a')) {
                            geometry.link = describe(node.querySelector('a'));
                        }
                        if (key === 'transcript' || key === 'tool-pane') {
                            const parents = [];
                            for (let parent = node.parentElement; parent && parents.length < 10; parent = parent.parentElement) {
                                parents.push(describe(parent));
                            }
                            geometry[key].parents = parents;
                        }
                    }
                    return JSON.stringify(geometry);
                }
                """);
            throw new InvalidOperationException("Conversation viewport geometry " + metrics, failure);
        }
    }

    private static async Task StartAgentDiscussionAsync(IPage page, string subject, bool includePeer) {
        await page.GetByTestId("private-new").ClickAsync();
        await page.GetByTestId("private-kind-agents").ClickAsync();
        var available = page.GetByTestId("private-agent-choice");
        await SelectAgentAsync(SharedConversationScenario.CloudName);
        if (includePeer) {
            await SelectAgentAsync(SharedConversationScenario.LocalName);
        }
        var next = page.GetByTestId("private-next");
        await Assertions.Expect(next).ToContainTextAsync(includePeer ? "(2)" : "(1)");
        await Assertions.Expect(next).ToBeEnabledAsync();
        await next.HoverAsync();
        await CaptureConversationAsync(page, includePeer ? "live-multiple-agents" : "live-one-agent");
        await next.ClickAsync();
        await page.GetByTestId("private-subject").FillAsync(subject);
        if (includePeer) {
            await page.GetByTestId("private-directory-query").FillAsync("Private peer");
            await page.GetByTestId("private-directory-search").ClickAsync();
            var person = page.GetByTestId("private-directory-user").Filter(new() { HasText = "Private peer" });
            await person.ClickAsync();
            await Assertions.Expect(person).ToHaveAttributeAsync("aria-pressed", "true");
        }
        await page.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync(subject);
        await Assertions.Expect(page.GetByTestId("private-ask")).ToBeVisibleAsync();

        async Task SelectAgentAsync(string name) {
            var choice = available.Filter(new() { HasText = name });
            await choice.ClickAsync();
            await Assertions.Expect(choice).ToHaveAttributeAsync("aria-pressed", "true");
        }
    }

    private static async Task<long> SendDiscussionLineAsync(IPage page, string text) {
        await page.GetByTestId("private-compose").FillAsync(text);
        await page.GetByTestId("private-send").ClickAsync();
        var last = page.GetByTestId("private-message").Last;
        await Assertions.Expect(last).ToContainTextAsync(text, new() { Timeout = 20000 });
        return long.Parse((await last.GetAttributeAsync("data-sequence"))!, CultureInfo.InvariantCulture);
    }

    private static async Task CheckDiscussionTagAsync(IPage author, IPage reviewer) {
        const string tag = "Dispatch approval";
        await author.GetByTestId("private-message").Last.GetByTestId("private-tag").ClickAsync();
        await author.GetByTestId("private-tag-name").FillAsync(tag);
        await author.GetByTestId("private-tag-count").FillAsync("2");
        await author.GetByTestId("private-tag-save").ClickAsync();
        var topics = reviewer.GetByTestId("private-topic").Filter(new() { HasText = tag });
        await Assertions.Expect(topics).ToHaveCountAsync(2, new() { Timeout = 25000 });
        await topics.Last.ClickAsync();
        await Assertions.Expect(reviewer.GetByTestId("private-hit")).ToHaveCountAsync(2);
        await reviewer.GetByTestId("private-close").ClickAsync();
    }

    private static async Task<string[]> PublishHandoverAsync(IPage author, ApiAccessProductionHost host, SharedConversationScenario scenario,
        long firstSequence, IReadOnlyList<string> discussion) {
        await author.ReloadAsync();
        await WaitForDiscussionAsync(author);
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(50, new() { Timeout = 20000 });
        await ExpectDiscussionViewportAsync(author);
        await author.GetByTestId("private-review").ClickAsync();
        await author.GetByTestId("private-review-earlier").FillAsync(firstSequence.ToString(CultureInfo.InvariantCulture));
        await author.GetByTestId("private-review-earlier").BlurAsync();
        await author.GetByTestId("private-review-preview").ClickAsync();
        var sections = new List<string>();
        var usage = new List<string>();
        for (var index = 0; index < 2; index++) {
            await Assertions.Expect(author.GetByTestId("private-review-coverage")).ToContainTextAsync($"Section {index + 1} of 2");
            var text = await author.GetByTestId("private-review-source").InputValueAsync();
            Assert.DoesNotContain("TOPAZ86", text);
            foreach (var expected in discussion.Skip(index * 50).Take(50)) {
                Assert.Contains(expected, text);
            }
            Assert.DoesNotContain(index == 0 ? discussion[^1] : discussion[0], text);
            await author.GetByTestId("private-review-chat").SelectOptionAsync(scenario.SummaryDefinition.ToString("D"));
            await author.GetByTestId("private-review-send").ClickAsync();
            var receipt = author.GetByTestId("private-review-usage");
            try {
                await Assertions.Expect(receipt).ToContainTextAsync(SharedConversationScenario.CloudModel, new() { Timeout = 190000 });
                await ExpectDiscussionViewportAsync(author);
            } finally {
                await CaptureConversationAsync(author, $"live-handover-part-{index + 1}");
            }
            var evidence = await receipt.InnerTextAsync();
            Assert.Matches(@"[1-9]\d* tokens", evidence);
            usage.Add(evidence);
            var draft = await author.GetByTestId("private-review-draft").InputValueAsync();
            Assert.Contains(index == 0 ? "ORBIT72" : "NOVA42", draft);
            Assert.DoesNotContain("TOPAZ86", draft);
            sections.Add(draft);
            await author.GetByTestId("private-review-advance").ClickAsync();
        }
        var approved = string.Join("\n\n", sections);
        await Assertions.Expect(author.GetByTestId("private-review-draft")).ToHaveValueAsync(approved);
        const string title = "North depot operational handover";
        await author.GetByTestId("private-review-publish").ClickAsync();
        await author.GetByTestId("private-review-project").SelectOptionAsync(scenario.Project.Id.ToString("D"));
        await author.GetByTestId("private-review-title").FillAsync(title);
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var blocks = db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == scenario.Project.Id &&
            row.ObjectType == ProjectObjectType.ProjectBlock && row.Title == title);
        Assert.False(await blocks.AnyAsync());
        await author.GetByTestId("private-review-confirm").ClickAsync();
        var saved = author.GetByTestId("private-review-saved");
        await Assertions.Expect(saved).ToContainTextAsync(title, new() { Timeout = 30000 });
        var block = await blocks.SingleAsync();
        Assert.Equal(approved.Trim(), block.Notes);
        Assert.DoesNotContain("TOPAZ86", block.MetadataJson);
        var publishedLink = saved.GetByRole(AriaRole.Link);
        try {
            await ExpectDiscussionViewportAsync(author, publishedLink);
        } finally {
            await CaptureConversationAsync(author, "live-published-summary");
        }
        await publishedLink.ClickAsync();
        await author.WaitForURLAsync($"{host.HttpsUrl}/projects/{scenario.Project.Id:D}/structure?objectId={block.Id:D}&lifetimeId={scenario.Project.LifetimeId:D}");
        await author.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        await Assertions.Expect(author.GetByText("Link unavailable", new() { Exact = true })).ToHaveCountAsync(0);
        await CaptureConversationAsync(author, "live-published-block");
        return usage.ToArray();
    }

    private static string[] DepotHandover() => [
        "The first milestone is ORBIT72. We need a safe pilot at North depot.",
        "The pilot will cover two loading bays. Keep the third open for returns.",
        "Can the returns desk keep operating during conversion?",
        "Yes. The desk has a separate power supply and network switch.",
        "We still need a signed inventory before any stock is moved.",
        "Jana will export the opening inventory on Friday at noon.",
        "The receiving team requested an extra barcode reader.",
        "I reserved two spares and marked their serial numbers on the issue sheet.",
        "Should the receiving team stop dispatch during the count?",
        "Pause only the two pilot bays. Other dispatch routes stay open.",
        "The old labels use a short check digit. Do we need to relabel stock?",
        "Keep both label layouts readable until the end of the pilot.",
        "I tested the old layout with the new reader this morning.",
        "Please include a damaged label in the acceptance sample.",
        "The damaged label triggered a warning instead of accepting a wrong item.",
        "Good. Log the warning frequency in the quality report.",
        "Should the report include shipment references?",
        "Only the daily totals and exception categories are needed.",
        "Network coverage drops near the outside staging area.",
        "We will mark that area as unavailable for electronic sign-off.",
        "Can a shift lead use the paper log when the network drops?",
        "Yes, provided the next shift reconciles the paper log before releasing freight.",
        "I added a handover line for unresolved paper entries.",
        "Please keep the exception list separate from routine dispatch.",
        "The night shift asked for a practice session.",
        "I scheduled a rehearsal with a dummy shipment before Friday.",
        "Will the route planners attend that rehearsal?",
        "One planner will observe, and a supervisor will record decisions.",
        "We need a clear rollback threshold for the pilot.",
        "More than two unmatched scans in a batch triggers rollback.",
        "What happens to the in-progress batch on rollback?",
        "Keep it in quarantine until a second person verifies every label.",
        "I can assign the second reviewer from receiving.",
        "Make that reviewer independent of whoever entered the batch.",
        "The first rehearsal produced one unmatched scan from a torn label.",
        "The threshold was respected. Can the shift still identify the torn label?",
        "Yes, the quality log records the exact storage position.",
        "Please add that case to the morning briefing.",
        "The training checklist is now complete.",
        "The remaining issue is whether the gate can handle two trucks at once.",
        "The gate test worked when appointments were five minutes apart.",
        "Keep a five-minute gap in the dispatch calendar.",
        "The backup reader battery passed the full-shift discharge test.",
        "I also checked the charging cabinet and spare keys.",
        "All paper reconciliation entries are cleared.",
        "I verified that both spare readers use the approved firmware.",
        "The warehouse lead has reviewed the exception procedure.",
        "Friday sign-off is complete for the two pilot bays.",
        "I have archived the rehearsal log for the handover.",
        "ORBIT72 is approved. Jana owns the inventory reconciliation and rollback procedure.",
        "The final dispatch milestone is NOVA42. Dispatch is scheduled for Monday at 09:00 UTC.",
        "Marek owns the final gate inspection. A damaged seal will block dispatch.",
        "We should check the seal before moving a truck to the departure lane.",
        "Agreed. Marek will verify seal integrity and log the result at 08:45 UTC.",
        "Decision confirmed for NOVA42. Monday dispatch depends on the signed gate inspection."
    ];
}
