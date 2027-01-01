using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private const string ContinueOriginalQuestion = "Continue the schedule review with the same deadline.";

    private static async Task VerifyAgentSharesAsync(IPage page, ApiAccessProductionHost shared, string password, IBrowser browser,
        BrowserNewContextOptions options, Guid agent, IServiceProvider owner, Guid writer, IReadOnlyDictionary<string, string?> settings) {
        var instance = Guid.Parse(settings[$"{WorkspaceHostingOptions.SectionName}:InstanceId"]!);
        var profile = Guid.Parse(settings[$"{WorkspaceHostingOptions.SectionName}:ProfileId"]!);
        var session = Guid.NewGuid();
        const string history = """
            [{"Question":"Earlier confidential question","Answer":"Earlier confidential answer"},
             {"Question":"What is the public deadline?","Answer":"Shareable deadline is Thursday."}]
            """;
        var store = owner.GetRequiredService<AccountAgentConversationStore>();
        await store.SaveAsync(new(instance, profile, writer, agent), session, null, new(null, null, null, null, null),
            "Private schedule review", history, 2, DateTimeOffset.UtcNow, default);
        var stored = await store.ListAsync(new(instance, profile, writer, agent), default);
        Assert.Equal(session, Assert.Single(stored).SessionId);

        var conversation = page.Url;
        var draft = await page.GetByTestId("private-compose").InputValueAsync();
        await using var guestContext = await browser.NewContextAsync(options);
        var guest = await SignInAsync(guestContext, shared, "peer", password);
        await guest.GotoAsync(conversation);
        await Assertions.Expect(guest.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        const string topic = "A writer should review this delivery.";
        await guest.GetByTestId("private-compose").FillAsync(topic);
        await guest.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-message").Last).ToContainTextAsync(topic, new() { Timeout = 20000 });
        await VerifyConversationLayoutAsync(page, "incoming", pane: true);
        await page.GetByTestId("private-tools-toggle").ClickAsync();
        await page.GetByTestId("private-agent").SelectOptionAsync(agent.ToString());
        await page.GetByTestId("private-agent-participate").ClickAsync();
        var proposal = page.GetByTestId("private-agent-proposal");
        await Assertions.Expect(proposal).ToContainTextAsync("Alpha writer", new() { Timeout = 15000 });
        var vote = proposal.GetByTestId("private-agent-vote").First;
        await vote.ClickAsync();
        await Assertions.Expect(vote).ToHaveAttributeAsync("aria-pressed", "true");
        await proposal.GetByRole(AriaRole.Button, new() { Name = "Clear feedback" }).ClickAsync();
        await Assertions.Expect(vote).ToHaveAttributeAsync("aria-pressed", "false");
        await proposal.GetByRole(AriaRole.Button, new() { Name = "Dismiss" }).ClickAsync();
        await Assertions.Expect(proposal).ToHaveCountAsync(0);
        await page.GetByTestId("private-agent-participate").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-agent-participate")).ToHaveTextAsync("Suggest this agent here");
        await SelectHistoryAsync();
        await page.GetByTestId("private-agent-share").First.ClickAsync();
        await page.GetByTestId("private-share-recipient").SelectOptionAsync(new SelectOptionValue { Label = "Private peer" });
        await Assertions.Expect(page.GetByTestId("private-open-link")).ToHaveCountAsync(0);
        await page.GetByTestId("private-share-confirm").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-open-link")).ToBeVisibleAsync(new() { Timeout = 15000 });
        await Assertions.Expect(page.GetByTestId("private-compose")).ToHaveValueAsync(draft);

        var preview = await page.Context.NewPageAsync();
        await preview.GotoAsync(conversation);
        await Assertions.Expect(preview.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await preview.GetByTestId("private-open-link").ClickAsync();
        await Assertions.Expect(preview.GetByTestId("private-transcript-readonly")).ToBeVisibleAsync();
        var url = preview.Url;
        Assert.Contains("/conversations/transcript/", url);
        Assert.DoesNotContain(session.ToString("D"), url);
        await preview.GetByTestId("private-transcript-resume").ClickAsync();
        var original = preview.GetByTestId("assigned-agent-thread");
        await Assertions.Expect(original).ToContainTextAsync("Earlier confidential answer", new() { Timeout = 15000 });
        await Assertions.Expect(original.GetByTestId("chat-prompt-input")).ToBeEditableAsync();
        await guest.GotoAsync(url);
        await Assertions.Expect(guest.GetByTestId("private-transcript-unavailable")).ToBeVisibleAsync();
        Assert.DoesNotContain("Shareable deadline", await guest.ContentAsync());
        await using var adminContext = await browser.NewContextAsync(options);
        var admin = await SignInAsync(adminContext, shared, "admin", password);
        await admin.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").Filter(new() { HasText = "Private peer" }).GetByTestId("open-account-access").ClickAsync();
        var dialog = admin.GetByTestId("account-access-dialog");
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Agents" }).ClickAsync();
        await SelectGrantAsync(dialog, agent, "Agent");
        var read = dialog.GetByLabel("Read", new() { Exact = true });
        if (!await read.IsCheckedAsync()) {
            await read.CheckAsync();
        }
        await dialog.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();
        await using var approvedContext = await browser.NewContextAsync(options);
        var peer = await SignInAsync(approvedContext, shared, "peer", password);
        await peer.GotoAsync(conversation);
        await Assertions.Expect(peer.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await peer.GetByTestId("private-tools-toggle").ClickAsync();
        await Assertions.Expect(peer.GetByText("No assigned agents are available for this account.")).ToBeVisibleAsync();
        await Assertions.Expect(peer.GetByTestId("private-agent-confirm")).ToHaveCountAsync(0);
        await peer.GetByTestId("private-open-link").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-transcript-question")).ToHaveTextAsync("What is the public deadline?");
        await Assertions.Expect(peer.GetByTestId("private-transcript-answer")).ToHaveTextAsync("Shareable deadline is Thursday.");
        await Assertions.Expect(peer.GetByTestId("private-transcript-resume")).ToHaveCountAsync(0);
        await Assertions.Expect(peer.GetByTestId("assigned-agent-thread")).ToHaveCountAsync(0);
        Assert.DoesNotContain("Earlier confidential", await peer.ContentAsync());
        await page.GetByTestId("private-shares").ClickAsync();
        await page.GetByTestId("private-share-revoke").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-transcript-unavailable")).ToBeVisibleAsync(new() { Timeout = 25000 });
        await Assertions.Expect(peer.GetByTestId("private-transcript-answer")).ToHaveCountAsync(0);
        await peer.GotoAsync(url);
        await Assertions.Expect(peer.GetByTestId("private-transcript-unavailable")).ToBeVisibleAsync();
        Assert.DoesNotContain("Shareable deadline", await peer.ContentAsync());
        await using var db = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var usage = await db.Set<AccountAgentUsage>().AsNoTracking().ToArrayAsync();
        Assert.Equal(2, usage.Length);
        Assert.All(usage, item => Assert.Equal(writer, item.AccountId));
        Assert.Single(usage, item => item.AgentId == agent);

        await page.GetByTestId("private-tools-toggle").ClickAsync();
        await page.GetByTestId("private-agent").SelectOptionAsync(agent.ToString());
        await SelectHistoryAsync();
        await page.GetByTestId("private-agent-original").ClickAsync();
        var chat = page.GetByTestId("assigned-agent-thread");
        await Assertions.Expect(chat).ToContainTextAsync("Shareable deadline is Thursday.", new() { Timeout = 15000 });
        await chat.GetByTestId("chat-prompt-input").FillAsync(ContinueOriginalQuestion);
        await chat.GetByTestId("chat-send-button").ClickAsync();
        await Assertions.Expect(chat.GetByTestId("conversation-message").Last).ToContainTextAsync("Original chat continued.", new() { Timeout = 20000 });
        var saved = await store.ReadAsync(new(instance, profile, writer, agent), session, default);
        Assert.Equal(3, saved.TurnCount);
        Assert.Contains(ContinueOriginalQuestion, saved.TurnsJson);
        Assert.Contains("Earlier confidential answer", saved.TurnsJson);
        await Assertions.Expect(page.GetByTestId("private-compose")).ToHaveValueAsync(draft);

        async Task SelectHistoryAsync() {
            await Assertions.Expect(page.GetByTestId("private-agent")).ToHaveValueAsync(agent.ToString());
            await page.GetByTestId("private-agent-my-history").ClickAsync();
            var sessions = page.GetByTestId("private-agent-sessions");
            await Assertions.Expect(sessions.Or(page.GetByTestId("private-tools-status")).First).ToBeVisibleAsync(new() { Timeout = 15000 });
            if (!await sessions.IsVisibleAsync()) {
                throw new InvalidOperationException(await page.GetByTestId("private-tools-status").InnerTextAsync());
            }
            await sessions.SelectOptionAsync(session.ToString());
        }
    }
}
