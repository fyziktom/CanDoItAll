using System.Security.Cryptography;
using CanDoItAll.Modules.AgentFramework;
using ClosedXML.Excel;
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
        using var scanner = new TransferScannerFixture();
        using var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var scanned = new List<string>();
        var listening = ObserveFilesAsync();
        (byte[] Dashboard, byte[] Ledger) files;
        try {
            files = await DraftFromFilesAsync(scanner.Port);
        } finally {
            await lifetime.CancelAsync();
            await listening;
        }
        foreach (var bytes in new[] { files.Dashboard, files.Ledger }) {
            Assert.True(scanned.Count(digest => digest == Convert.ToHexString(SHA256.HashData(bytes))) >= 4);
        }

        async Task ObserveFilesAsync() {
            try {
                while (!lifetime.IsCancellationRequested) {
                    scanned.Add(await scanner.ScanGeneratedFileAsync(lifetime.Token));
                }
            } catch (OperationCanceledException) when (lifetime.IsCancellationRequested) {
            }
        }
    }

    private static async Task<(byte[] Dashboard, byte[] Ledger)> DraftFromFilesAsync(int scannerPort) {
        var key = Environment.GetEnvironmentVariable(SharedConversationScenario.KeyVariable);
        Assert.False(string.IsNullOrWhiteSpace(key));
        await using var host = new ApiAccessProductionHost();
        host.ProtectSecrets(key!);
        var password = ApiAccessProductionHost.Secret();
        var (settings, writer) = await CreatePrivatePairAsync(host, password, projectDiscussion: true, scannerPort: scannerPort);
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
        await using var peerSession = await browser.NewContextAsync(options);
        await using var editorSession = await browser.NewContextAsync(options);
        var author = await SignInAsync(authorSession, host, "observer", password);
        var peer = await SignInAsync(peerSession, host, "peer", password);
        var page = await SignInAsync(editorSession, host, "writer", password);
        await StartFileDiscussionAsync(author, "Private peer");
        await peer.GotoAsync(author.Url);
        await WaitForDiscussionAsync(peer);
        await Assertions.Expect(peer.GetByTestId("private-compose")).ToBeVisibleAsync();
        await SendDiscussionLineAsync(author, "Do not include the earlier budget code TOPAZ86.");
        var diagram = await authorSession.NewPageAsync();
        await diagram.SetContentAsync("<article style='width:500px;padding:24px;font:36px sans-serif;background:#dfedff'>Dispatch · SEAL84<br>Units shipped: 842</article>");
        var dashboard = await diagram.Locator("article").ScreenshotAsync();
        await diagram.CloseAsync();
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Dispatch");
        sheet.Cell(1, 1).Value = "Seal";
        sheet.Cell(1, 2).Value = "Units shipped";
        sheet.Cell(2, 1).Value = "SEAL84";
        sheet.Cell(2, 2).Value = 317;
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var ledger = stream.ToArray();
        var image = new FilePayload { Name = "dashboard.png", MimeType = "image/png", Buffer = dashboard };
        var sheetFile = new FilePayload { Name = "ledger.xlsx", MimeType = SharedProjectUploads.ContentType("ledger.xlsx"), Buffer = ledger };
        await SendDiscussionFileAsync(peer, image);
        await Assertions.Expect(author.GetByTestId("private-attachment")).ToContainTextAsync(image.Name, new() { Timeout = 30000 });
        await SendDiscussionFileAsync(author, sheetFile);
        await SendDiscussionLineAsync(author, "Fix dispatch seal SEAL84. The screenshot and ledger disagree on units shipped. Include both counts. Start on 2030-02-12 at 09:00 UTC. Duration is 2 hours. Done when the counts match.");
        await InviteIntoFileGroupAsync(author, page, "Private writer", "Dispatch reconciliation", fileCount: 2, includeFiles: true);
        await VerifyDiscussionFileAsync(page, 1, image);
        await VerifyDiscussionFileAsync(page, 2, sheetFile, "live-group-workbook", worksheetValue: "317");
        await CaptureConversationAsync(page, "live-group-files");
        const string unsent = "Private note QUARTZ71";
        var compose = page.GetByTestId("private-compose");
        await compose.FillAsync(unsent);
        await page.GetByTestId("private-task").ClickAsync();
        await page.GetByTestId("private-task-ai").ClickAsync();
        await ChooseConversationProjectAsync(page, "private-task-project", scenario.Project.Id);
        await page.GetByTestId("private-task-agent").SelectOptionAsync(scenario.CloudAgent.ToString("D"));
        var textCount = page.GetByTestId("private-task-count");
        await textCount.SelectOptionAsync("1");
        var evidence = page.GetByTestId("private-task-file");
        await Assertions.Expect(evidence).ToHaveCountAsync(2);
        await evidence.First.ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-task-image")).ToBeVisibleAsync(new() { Timeout = 30000 });
        await evidence.Last.ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-task-extract")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("317"), new() { Timeout = 30000 });
        var preview = page.GetByTestId("private-task-source");
        await textCount.SelectOptionAsync("0");
        await Assertions.Expect(preview).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(page.GetByTestId("private-task-generate")).ToBeEnabledAsync();
        await textCount.SelectOptionAsync("1");
        await Assertions.Expect(preview).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("SEAL84"));
        var through = page.GetByTestId("private-task-through");
        await through.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await Assertions.Expect(preview).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(evidence.Last).ToBeCheckedAsync();
        await Assertions.Expect(page.GetByTestId("private-task-extract")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("317"));
        await evidence.Last.UncheckAsync();
        await Assertions.Expect(page.GetByTestId("private-task-extract")).ToHaveCountAsync(0);
        await evidence.First.UncheckAsync();
        await Assertions.Expect(page.GetByTestId("private-task-image")).ToHaveCountAsync(0);
        await Assertions.Expect(preview).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(page.GetByTestId("private-task-generate")).ToBeDisabledAsync();
        await evidence.First.CheckAsync();
        await Assertions.Expect(page.GetByTestId("private-task-image")).ToBeVisibleAsync(new() { Timeout = 30000 });
        await evidence.Last.CheckAsync();
        await Assertions.Expect(page.GetByTestId("private-task-extract")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("317"), new() { Timeout = 30000 });
        await Assertions.Expect(page.GetByTestId("private-task-generate")).ToBeEnabledAsync();
        await through.SelectOptionAsync(new SelectOptionValue { Index = 0 });
        await Assertions.Expect(preview).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("SEAL84"));
        await Assertions.Expect(page.GetByTestId("private-task-image")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("private-task-extract")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("317"));
        Assert.DoesNotContain(image.Name, await preview.InputValueAsync());
        Assert.DoesNotContain(sheetFile.Name, await preview.InputValueAsync());
        await Assertions.Expect(preview).Not.ToHaveValueAsync(new System.Text.RegularExpressions.Regex("TOPAZ86"));
        Assert.DoesNotContain(unsent, await preview.InputValueAsync());
        Assert.DoesNotContain("842", await preview.InputValueAsync());
        Assert.DoesNotContain("317", await preview.InputValueAsync());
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
        Assert.Contains("842", notes);
        Assert.Contains("317", notes);
        await Assertions.Expect(page.GetByTestId("private-task-assets")).ToContainTextAsync("ledger.xlsx");
        await Assertions.Expect(page.GetByTestId("private-task-assets")).ToContainTextAsync("dashboard.png");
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
        var assetNames = await db.Set<ProjectObjectRecord>().AsNoTracking()
            .Where(row => row.ProjectId == scenario.Project.Id && row.ParentNodeKey == task.NodeKey && row.ObjectType == ProjectObjectType.File)
            .OrderBy(row => row.Title).Select(row => row.Title).ToArrayAsync();
        Assert.Equal(new[] { "dashboard.png", "ledger.xlsx" }, assetNames);
        Assert.Equal(revised, task.Title);
        Assert.Equal(notes, task.Notes);
        Assert.Equal(new DateTimeOffset(2030, 2, 12, 9, 0, 0, TimeSpan.Zero), task.StartUtc);
        Assert.Equal(TimeSpan.FromHours(2), task.EndUtc - task.StartUtc);
        await Assertions.Expect(compose).ToHaveValueAsync(unsent);
        await Assertions.Expect(page.GetByTestId("private-message").Last.GetByTestId("private-open-link")).ToContainTextAsync("Open Task");
        await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(5);
        Assert.Equal(1, await charges.CountAsync());
        await CaptureConversationAsync(page, "live-task-linked");
        return (dashboard, ledger);
    }
}
