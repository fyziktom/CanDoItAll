using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using ClosedXML.Excel;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Live_private_group_evidence_survives_paging_and_reaches_only_the_reviewed_agents() {
        using var scanner = new TransferScannerFixture();
        using var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var listening = ObserveFilesAsync();
        try {
            await ReviewTransferredFilesAsync(scanner.Port);
        } finally {
            await lifetime.CancelAsync();
            await listening;
        }

        async Task ObserveFilesAsync() {
            try {
                while (!lifetime.IsCancellationRequested) {
                    await scanner.ScanGeneratedFileAsync(lifetime.Token);
                }
            } catch (OperationCanceledException) when (lifetime.IsCancellationRequested) {
            }
        }
    }

    private static async Task ReviewTransferredFilesAsync(int scannerPort) {
        const string auditor = "Inventory auditor";
        const string withheldDraft = "Unsent estimate TOPAZ86";
        const string groupTitle = "North depot reconciliation";
        const string lateNote = "Hold the truck until both counts have been independently checked.";
        const string question = "Compare the shipment dashboard image with the dispatch ledger worksheet. " +
            "Return only the dashboard unit count, ledger unit count, and their absolute difference as three integers.";
        const string followUp = "Read the dispatch ledger worksheet. What is the exact batch identifier? Return only that identifier. /no_think";
        const string replies = "[data-testid='private-message'][data-author-kind='agent']";
        var key = Environment.GetEnvironmentVariable(SharedConversationScenario.KeyVariable);
        Assert.False(string.IsNullOrWhiteSpace(key));
        await using var host = new ApiAccessProductionHost();
        host.ProtectSecrets(key!);
        var password = ApiAccessProductionHost.Secret();
        var (settings, writer) = await CreatePrivatePairAsync(host, password, projectDiscussion: true, scannerPort: scannerPort, apiHistory: true);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.LiveGroupEvidence", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var scenario = await SharedConversationScenario.CreateAsync(scope.ServiceProvider, [writer]);
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var auditorId = await catalog.SaveAgentAsync(new AgentEditorModel {
            Name = auditor, Instructions = "Independently check the figures using the provided evidence. Follow the requested response format.",
            ProviderProfileId = scenario.CloudProvider, Model = SharedConversationScenario.CloudModel, Status = AgentLifecycleStatus.Active
        });
        await using var usage = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var charges = usage.Set<AccountAgentUsage>().AsNoTracking();
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await GrantPrivateAgentsAsync(host, password, browser, options, [scenario.CloudAgent, auditorId, scenario.LocalAgent]);
        await using var writers = await browser.NewContextAsync(options);
        await using var readers = await browser.NewContextAsync(options);
        var author = await OpenPrivatePairAsync(writers, host, password);
        var peer = await SignInAsync(readers, host, "peer", password);
        var direct = author.Url;
        await peer.GotoAsync(direct);
        await WaitForDiscussionAsync(peer);
        await Assertions.Expect(peer.GetByTestId("private-title")).ToHaveTextAsync("Private writer");
        var (image, sheet) = await DispatchEvidenceAsync(readers);
        var excluded = new FilePayload { Name = "private.txt", MimeType = "text/plain", Buffer = "Confidential budget ONYX39"u8.ToArray() };
        var teamOnly = new FilePayload { Name = "team-only.txt", MimeType = "text/plain", Buffer = "Staff roster JADE98"u8.ToArray() };
        var discussion = DepotHandover();
        await SendDiscussionLineAsync(author, discussion[0]);
        await SendDiscussionFileAsync(peer, image);
        await Assertions.Expect(author.GetByTestId("private-attachment")).ToHaveCountAsync(1, new() { Timeout = 30000 });
        await SendDiscussionFileAsync(author, sheet);
        await SendDiscussionFileAsync(author, excluded);
        await SendDiscussionFileAsync(author, teamOnly);
        for (var i = 1; i < discussion.Length; i++) {
            await SendDiscussionLineAsync(i % 2 == 0 ? author : peer, discussion[i]);
        }
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(discussion[^1], new() { Timeout = 30000 });
        await author.ReloadAsync();
        await WaitForDiscussionAsync(author);
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(50);
        await Assertions.Expect(author.GetByTestId("private-attachment")).ToHaveCountAsync(0);
        var compose = author.GetByTestId("private-compose");
        await compose.FillAsync(withheldDraft);
        await author.GetByTestId("private-share-thread").ClickAsync();
        await author.GetByTestId("share-mode-agent").ClickAsync();
        await author.GetByTestId("share-agent").SelectOptionAsync(scenario.CloudAgent.ToString());
        await author.GetByTestId("share-group-title").FillAsync(groupTitle);
        await Assertions.Expect(author.GetByTestId("share-include-file")).ToHaveCountAsync(4);
        await author.GetByRole(AriaRole.Checkbox, new() { Name = excluded.Name }).UncheckAsync();
        await Assertions.Expect(author.GetByTestId("share-group-scope")).ToContainTextAsync("3 of 4 selected");
        await CaptureConversationAsync(author, "group-evidence-invitation");
        await author.GetByTestId("share-add-agent").ClickAsync();
        await author.GetByTestId("share-open-group").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync(groupTitle);
        await Assertions.Expect(compose).ToHaveValueAsync("");
        var group = author.Url;
        Assert.NotEqual(direct, group);
        await peer.GotoAsync(group);
        await WaitForDiscussionAsync(peer);
        await Assertions.Expect(peer.GetByTestId("private-accept")).ToBeVisibleAsync();
        await Assertions.Expect(peer.GetByTestId("private-message")).ToHaveCountAsync(0);
        await peer.GetByTestId("private-accept").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-compose")).ToBeVisibleAsync();
        await peer.ReloadAsync();
        await WaitForDiscussionAsync(peer);
        foreach (var page in new[] { peer, author }) {
            await page.GetByTestId("private-older").ClickAsync();
            await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(discussion.Length + 4);
            await Assertions.Expect(page.GetByTestId("private-attachment")).ToHaveCountAsync(3);
            await Assertions.Expect(page.GetByTestId("private-transcript")).Not.ToContainTextAsync(excluded.Name);
            await Assertions.Expect(page.GetByTestId("private-transcript")).Not.ToContainTextAsync(withheldDraft);
        }
        await VerifyDiscussionFileAsync(peer, 1, image);
        await VerifyDiscussionFileAsync(peer, 2, sheet, "group-evidence-ledger", worksheetValue: "364");
        await VerifyDiscussionFileAsync(peer, 4, teamOnly);
        await Assertions.Expect(peer.GetByTestId("private-ask")).ToHaveCountAsync(0);
        await author.GetByTestId("private-share-thread").ClickAsync();
        await author.GetByTestId("share-mode-agent").ClickAsync();
        await author.GetByTestId("share-private-purpose").ClickAsync();
        await Assertions.Expect(author.GetByTestId("share-add-agent")).ToHaveCountAsync(0);
        var first = author.GetByTestId("share-agent-first");
        await first.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await author.GetByTestId("share-agent-last").SelectOptionAsync(new SelectOptionValue { Index = 2 });
        await author.GetByTestId("share-agent-preview").ClickAsync();
        await Assertions.Expect(author.GetByTestId("share-private-file")).ToHaveCountAsync(2);
        await Assertions.Expect(author.GetByTestId("share-agent-send")).ToBeDisabledAsync();
        await author.GetByTestId("share-private-file").Last.CheckAsync();
        await Assertions.Expect(author.GetByTestId("share-private-extract")).ToHaveValueAsync(new Regex("KITE57"), new() { Timeout = 30000 });
        await Assertions.Expect(author.GetByTestId("share-private-image")).ToHaveCountAsync(0);
        Assert.DoesNotContain(image.Name, await author.GetByTestId("share-agent-source").InputValueAsync());
        await Assertions.Expect(author.GetByTestId("share-agent-send")).ToBeEnabledAsync();
        await CaptureConversationAsync(author, "group-evidence-private-preview");
        await author.Keyboard.PressAsync("Escape");
        await Assertions.Expect(author.GetByTestId("private-share-dialog")).ToBeHiddenAsync();
        Assert.False(await charges.AnyAsync());
        await AddParticipantAsync(auditor);
        await compose.FillAsync(question);
        var picker = author.GetByTestId("private-picker");
        var preview = picker.GetByTestId("private-ask-preview");
        var confirm = picker.GetByTestId("private-ask-confirm");
        var extract = picker.GetByTestId("private-ask-extract");
        var picture = picker.GetByTestId("private-ask-image");
        await OpenReviewAsync(question);
        await ChooseAsync(sheet);
        await SendDiscussionLineAsync(peer, lateNote);
        await confirm.ClickAsync();
        await Assertions.Expect(picker).ToContainTextAsync("This conversation changed", new() { Timeout = 30000 });
        await picker.GetByTestId("private-ask-cancel").ClickAsync();
        await Assertions.Expect(compose).ToHaveValueAsync(question);
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(lateNote, new() { Timeout = 30000 });
        await Assertions.Expect(author.GetByTestId("private-message").Filter(new() { HasText = question })).ToHaveCountAsync(0);
        await OpenReviewAsync(question);
        await Assertions.Expect(preview).ToContainTextAsync(lateNote);
        await ChooseAsync(image);
        await Assertions.Expect(picture).ToBeVisibleAsync();
        await ChooseAsync(sheet);
        await Assertions.Expect(preview).ToContainTextAsync(image.Name);
        await Assertions.Expect(preview).ToContainTextAsync(sheet.Name);
        await Assertions.Expect(preview).Not.ToContainTextAsync(teamOnly.Name);
        await Assertions.Expect(preview).Not.ToContainTextAsync(excluded.Name);
        await Assertions.Expect(confirm).ToContainTextAsync("(2)");
        Assert.False(await charges.AnyAsync());
        await AskAsync(2, "cloud");
        foreach (var page in new[] { author, peer }) {
            foreach (var id in new[] { scenario.CloudAgent, auditorId }) {
                var reply = page.Locator($"{replies}[data-agent-id='{id:D}']");
                foreach (var value in new[] { "815", "364", "451" }) {
                    await Assertions.Expect(reply).ToContainTextAsync(value);
                }
                await Assertions.Expect(reply).Not.ToContainTextAsync("JADE98");
            }
        }
        await AddParticipantAsync(SharedConversationScenario.LocalName);
        await author.ReloadAsync();
        await WaitForDiscussionAsync(author);
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(50);
        await Assertions.Expect(author.GetByTestId("private-attachment")).ToHaveCountAsync(0);
        await compose.FillAsync(followUp);
        await OpenReviewAsync(followUp, earlier: true);
        foreach (var name in new[] { SharedConversationScenario.CloudName, auditor }) {
            var participant = picker.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
            await participant.ClickAsync();
            await Assertions.Expect(participant).ToHaveAttributeAsync("aria-pressed", "false");
        }
        await ChooseAsync(sheet);
        await picker.GetByTestId("private-ask-count").SelectOptionAsync("0");
        await Assertions.Expect(preview).Not.ToContainTextAsync(question);
        await Assertions.Expect(preview).Not.ToContainTextAsync(lateNote);
        await Assertions.Expect(preview).Not.ToContainTextAsync(image.Name);
        await Assertions.Expect(preview).ToContainTextAsync(sheet.Name);
        await Assertions.Expect(extract).ToHaveValueAsync(new Regex("KITE57"));
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(50);
        await Assertions.Expect(picture).ToHaveCountAsync(0);
        await Assertions.Expect(confirm).ToContainTextAsync("(1)");
        await AskAsync(3, "local");
        await peer.ReloadAsync();
        await WaitForDiscussionAsync(peer);
        foreach (var page in new[] { author, peer }) {
            await Assertions.Expect(page.Locator(replies)).ToHaveCountAsync(3);
            await Assertions.Expect(page.Locator($"{replies}[data-agent-id='{scenario.LocalAgent:D}']")).ToContainTextAsync("KITE57");
            await Assertions.Expect(page.GetByTestId("private-message").Filter(new() { HasText = question })).ToHaveCountAsync(1);
            await Assertions.Expect(page.GetByTestId("private-message").Filter(new() { HasText = followUp })).ToHaveCountAsync(1);
        }
        var conversationId = Guid.Parse(QueryHelpers.ParseQuery(new Uri(group).Query)["conversationId"].ToString());
        using var login = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("writer", password));
        login.EnsureSuccessStatusCode();
        var bearer = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        host.ProtectSecrets(bearer);
        using var history = new HttpRequestMessage(HttpMethod.Get, $"{InboxUrl}/{conversationId:D}/messages");
        history.Headers.Authorization = new("Bearer", bearer);
        using var response = await host.Client.SendAsync(history);
        response.EnsureSuccessStatusCode();
        var messages = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items");
        var agentMessages = messages.EnumerateArray().Where(row => row.GetProperty("fromAgent").GetBoolean()).ToArray();
        Assert.Equal(3, agentMessages.Length);
        Assert.All(agentMessages, row => Assert.False(row.GetProperty("hasAttachment").GetBoolean()));
        Assert.Contains(agentMessages, row => row.GetProperty("text").GetString()!.Contains("KITE57", StringComparison.Ordinal));
        var receipts = await charges.ToArrayAsync();
        Assert.Equal(3, receipts.Length);
        foreach (var id in new[] { scenario.CloudAgent, auditorId, scenario.LocalAgent }) {
            var row = Assert.Single(receipts, item => item.AgentId == id);
            Assert.Equal(writer, row.AccountId);
            Assert.Equal(id == scenario.LocalAgent ? ProviderKind.Ollama : ProviderKind.OpenAi, row.ProviderKind);
            Assert.True(row.InputTokens > 0 && row.OutputTokens > 0);
        }
        await peer.GotoAsync(direct);
        await WaitForDiscussionAsync(peer);
        await Assertions.Expect(peer.GetByTestId("private-message").Last).ToContainTextAsync(discussion[^1]);
        await Assertions.Expect(peer.Locator(replies)).ToHaveCountAsync(0);
        var proof = new {
            CompletedUtc = DateTimeOffset.UtcNow,
            TransferredMessages = discussion.Length + 4,
            ReviewedAgents = receipts.Select(row => new { Provider = row.ProviderKind.ToString(), row.Model, row.InputTokens, row.OutputTokens }),
            IndependentReviews = 2, TransferredFiles = 3, RejectedStaleRequest = true
        };
        await File.WriteAllTextAsync(Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright",
            "collaboration-review", "private-group-evidence.json"), JsonSerializer.Serialize(proof));

        async Task AddParticipantAsync(string name) {
            await author.GetByTestId("private-members").ClickAsync();
            await author.GetByTestId("private-manage-agents").ClickAsync();
            var agent = author.GetByTestId("private-agent-choice").Filter(new() { HasText = name });
            await agent.ClickAsync();
            await Assertions.Expect(agent).ToHaveAttributeAsync("aria-pressed", "true");
            await author.GetByTestId("private-save-agents").ClickAsync();
            await Assertions.Expect(author.GetByTestId("private-picker")).ToBeHiddenAsync(new() { Timeout = 20000 });
            await Assertions.Expect(author.GetByTestId("private-workspace")).ToContainTextAsync(name);
        }

        async Task OpenReviewAsync(string prompt, bool earlier = false) {
            await author.GetByTestId("private-ask").ClickAsync();
            await Assertions.Expect(preview).ToContainTextAsync(prompt);
            await Assertions.Expect(preview).Not.ToContainTextAsync(discussion[0]);
            await Assertions.Expect(preview).Not.ToContainTextAsync(withheldDraft);
            await Assertions.Expect(preview).Not.ToContainTextAsync(teamOnly.Name);
            if (earlier) {
                await Assertions.Expect(preview).ToContainTextAsync(question);
                await Assertions.Expect(picker.GetByTestId("private-ask-file")).ToHaveCountAsync(0);
                await picker.GetByTestId("private-ask-earlier").ClickAsync();
            }
            await Assertions.Expect(picker.GetByTestId("private-ask-file")).ToHaveCountAsync(3);
            await Assertions.Expect(picker.Locator("[data-testid='private-ask-file']:checked")).ToHaveCountAsync(0);
            await Assertions.Expect(extract).ToHaveCountAsync(0);
            await Assertions.Expect(picture).ToHaveCountAsync(0);
        }

        async Task ChooseAsync(FilePayload file) {
            await picker.GetByRole(AriaRole.Checkbox, new() { Name = file.Name }).CheckAsync();
            if (file == sheet) {
                await Assertions.Expect(extract).ToHaveValueAsync(new Regex("KITE57"), new() { Timeout = 30000 });
            }
            await Assertions.Expect(confirm).ToBeEnabledAsync(new() { Timeout = 30000 });
        }

        async Task AskAsync(int count, string label) {
            await CaptureConversationAsync(author, $"group-evidence-{label}-preview");
            await confirm.ClickAsync();
            try {
                await Assertions.Expect(author.Locator(replies)).ToHaveCountAsync(count, new() { Timeout = 180000 });
                await Assertions.Expect(peer.Locator(replies)).ToHaveCountAsync(count, new() { Timeout = 30000 });
                await Assertions.Expect(compose).ToHaveValueAsync("");
                await ExpectDiscussionViewportAsync(author);
            } finally {
                await CaptureConversationAsync(author, $"group-evidence-{label}-replies");
            }
        }
    }

    private static async Task<(FilePayload Image, FilePayload Sheet)> DispatchEvidenceAsync(IBrowserContext context) {
        var diagram = await context.NewPageAsync();
        await diagram.SetContentAsync("<article style='width:500px;padding:24px;font:36px sans-serif;background:#dfedff'>North depot<br>Units shipped: 815</article>");
        var dashboard = await diagram.Locator("article").ScreenshotAsync();
        await diagram.CloseAsync();
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Dispatch");
        sheet.Cell(1, 1).Value = "Batch identifier";
        sheet.Cell(1, 2).Value = "Units shipped";
        sheet.Cell(2, 1).Value = "KITE57";
        sheet.Cell(2, 2).Value = 364;
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var image = new FilePayload { Name = "dashboard.png", MimeType = "image/png", Buffer = dashboard };
        var file = new FilePayload { Name = "dispatch.xlsx", MimeType = SharedProjectUploads.ContentType("dispatch.xlsx"), Buffer = stream.ToArray() };
        return (image, file);
    }
}
