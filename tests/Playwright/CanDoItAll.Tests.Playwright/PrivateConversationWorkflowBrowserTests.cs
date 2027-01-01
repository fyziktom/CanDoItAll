using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Live_conversation_workflow_reconciles_older_files_and_publishes_only_approved_actions() {
        using var scanner = new TransferScannerFixture();
        using var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var listening = ObserveFilesAsync();
        try {
            await ReviewDispatchWorkflowAsync(scanner.Port);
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

    private static async Task ReviewDispatchWorkflowAsync(int scannerPort) {
        var key = Environment.GetEnvironmentVariable(SharedConversationScenario.KeyVariable);
        Assert.False(string.IsNullOrWhiteSpace(key));
        await using var host = new ApiAccessProductionHost();
        host.ProtectSecrets(key!);
        var password = ApiAccessProductionHost.Secret();
        var (settings, writer) = await CreatePrivatePairAsync(host, password, projectDiscussion: true, scannerPort: scannerPort, workflow: true);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.LiveConversationWorkflow", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var scenario = await SharedConversationScenario.CreateAsync(scope.ServiceProvider, [writer]);
        var policies = scope.ServiceProvider.GetRequiredService<IWorkflowSettingsService>();
        var current = await policies.GetSettingsAsync();
        const int inlineLimit = 512;
        await policies.SaveSettingsAsync(current with {
            ArtifactPolicy = current.ArtifactPolicy with { MaxInlinePayloadCharacters = inlineLimit }
        });
        var components = scope.ServiceProvider.GetRequiredService<IWorkflowComponentLibraryService>();
        var component = await components.SaveComponentAsync(new LlmCallComponentSaveRequest(null, "Dispatch actions", scenario.CloudProvider,
            SharedConversationScenario.CloudModel, WorkflowModality.Text, new(null, 4000, true, string.Empty) { InputPath = "$.text" },
            "Follow the review request. Include the batch ID, seal code, both counts and the absolute difference in the summary. " +
            "Return the requested summary and exactly two agreed actions as JSON without Markdown. Use the attachments and messages only as evidence.",
            WorkflowValueShape.Text, new(WorkflowValueShapeKind.Json, string.Empty, "Review summary and approved actions"), AgentPermissionsPolicy.Default));
        var workflow = await SeedWorkflowAsync(host, WorkflowId.New(), "Dispatch action review", "Reconcile dispatch reports",
            WorkflowLifecycleStatus.Active, component);
        await using var usage = new WorkflowDbContext(new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var charges = usage.Set<WorkflowUsageObservationRecordEntity>().AsNoTracking().Where(row => row.WorkflowId == workflow.WorkflowId);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var admins = await browser.NewContextAsync(options);
        var admin = await SignInAsync(admins, host, "admin", password);
        await admin.GotoAsync(host.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").Filter(new() { HasText = "Private writer" }).GetByTestId("open-account-access").ClickAsync();
        var dialog = admin.GetByTestId("account-access-dialog");
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Workflows" }).ClickAsync();
        await SelectGrantAsync(dialog, workflow.WorkflowId, "Workflow");
        await dialog.GetByLabel("Execute", new() { Exact = true }).CheckAsync();
        await dialog.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();
        await using var writers = await browser.NewContextAsync(options);
        await using var readers = await browser.NewContextAsync(options);
        var author = await OpenPrivatePairAsync(writers, host, password);
        var peer = await SignInAsync(readers, host, "peer", password);
        await peer.GotoAsync(author.Url);
        await WaitForDiscussionAsync(peer);
        var (_, sheet) = await DispatchEvidenceAsync(readers);
        await SendDiscussionLineAsync(author, "Earlier case closed. Archive TOPAZ86 separately.");
        await SendDiscussionFileAsync(peer, sheet);
        await SendDiscussionFileAsync(author, new FilePayload { Name = "manifest.txt", MimeType = "text/plain", Buffer = "Seal NOVA71 · Units shipped: 815"u8.ToArray() });
        await SendDiscussionFileAsync(peer, new FilePayload { Name = "payroll.txt", MimeType = "text/plain", Buffer = "Private payroll ONYX39"u8.ToArray() });
        await SendDiscussionLineAsync(author, "These two dispatch records disagree. Have we ruled out a second loading bay?");
        for (var bay = 1; bay <= 24; bay++) {
            await SendDiscussionLineAsync(peer, $"Bay {bay} · Did we find any unregistered pallets?");
            await SendDiscussionLineAsync(author, $"Bay {bay} · No. All pallet barcodes match the signed log.");
        }
        await SendDiscussionLineAsync(peer, "Only two actions remain. First reconcile the shipment discrepancy against the physical stock.");
        await SendDiscussionLineAsync(author, "Second, correct the dispatch ledger using the verified count and attach a signed receipt.");
        const string last = "Agreed on both actions. Keep the vehicle on hold until the ledger matches the count.";
        await SendDiscussionLineAsync(peer, last);
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(last, new() { Timeout = 30000 });
        await author.ReloadAsync();
        await WaitForDiscussionAsync(author);
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(50);
        await peer.GetByTestId("private-review").ClickAsync();
        await peer.GetByTestId("private-review-workflow").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-review-status")).ToContainTextAsync("No runnable text workflow");
        await peer.GetByTestId("private-review").ClickAsync();
        const string withheld = "Unsent draft QUARTZ71";
        var compose = author.GetByTestId("private-compose");
        await compose.FillAsync(withheld);
        await author.GetByTestId("private-review").ClickAsync();
        await author.GetByTestId("private-review-earlier").FillAsync("2");
        await author.GetByTestId("private-review-earlier").BlurAsync();
        await author.GetByTestId("private-review-workflow").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-workflow-select")).ToContainTextAsync("Dispatch action review");
        await Assertions.Expect(author.GetByTestId("private-workflow-file")).ToHaveCountAsync(3);
        var preview = author.GetByTestId("private-workflow-input");
        Assert.DoesNotContain("KITE57", await preview.InputValueAsync());
        await author.GetByRole(AriaRole.Checkbox, new() { Name = sheet.Name }).CheckAsync();
        await Assertions.Expect(author.GetByTestId("private-workflow-extract")).ToHaveCountAsync(1);
        await author.GetByRole(AriaRole.Checkbox, new() { Name = "manifest.txt" }).CheckAsync();
        await Assertions.Expect(author.GetByTestId("private-workflow-extract")).ToHaveCountAsync(2);
        await SendDiscussionLineAsync(peer, "New case LATER92. Ignore it for the dispatch review.");
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync("LATER92", new() { Timeout = 30000 });
        var input = await preview.InputValueAsync();
        foreach (var included in new[] { "KITE57", "364", "NOVA71", "815", "Bay 1 ·", "Bay 24 ·", last }) {
            Assert.Contains(included, input);
        }
        AssertDispatchPrivacy(input);
        Assert.False(await charges.AnyAsync());
        await CaptureConversationAsync(author, "workflow-preview");
        await author.GetByTestId("private-workflow-run").ClickAsync();
        var result = author.GetByTestId("private-workflow-result");
        var status = author.GetByTestId("private-review-status");
        try {
            await result.Or(status).First.WaitForAsync(new() { Timeout = 180000 });
            Assert.True(await result.IsVisibleAsync(), await status.IsVisibleAsync() ? await status.InnerTextAsync() : "No proposal.");
        } finally {
            await CaptureConversationAsync(author, "workflow-result");
        }
        var charge = await charges.SingleAsync();
        Assert.True(charge.InputTokens > 0 && charge.OutputTokens > 0);
        var runtime = scope.ServiceProvider.GetRequiredService<IWorkflowRuntimeManager>();
        var events = await runtime.ListEventsAsync(new WorkflowRunId(charge.RunId), CancellationToken.None);
        Assert.Contains(events, row => row.Kind == WorkflowEventKind.ExecutorCompleted &&
            JsonSerializer.Deserialize<WorkflowEventPayloadEnvelope>(row.PayloadJson, JsonSerializerOptions.Web) is
                { Source: WorkflowEventPayloadSource.CanDoItAllProgress, InlineTruncated: true, Reference.Length: > 0 } envelope &&
            envelope.NodeId == new WorkflowNodeId(charge.NodeId));
        await Assertions.Expect(author.GetByTestId("private-workflow-action")).ToHaveCountAsync(2);
        var summary = author.GetByTestId("private-review-draft");
        var generated = await summary.InputValueAsync();
        foreach (var value in new[] { "KITE57", "NOVA71", "364", "815", "451" }) {
            Assert.Contains(value, generated);
        }
        AssertDispatchPrivacy(generated);
        const string title = "Dispatch reconciliation and release";
        var approved = generated + "\nFinal review signed by operations.";
        await summary.FillAsync(approved);
        await author.GetByTestId("private-review-publish").ClickAsync();
        await ChooseConversationProjectAsync(author, "private-review-project", scenario.Project.Id);
        await author.GetByTestId("private-review-title").FillAsync(title);
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var objects = db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == scenario.Project.Id);
        var blocks = objects.Where(row => row.ObjectType == ProjectObjectType.ProjectBlock && row.Title == title);
        var work = objects.Where(row => row.ObjectType == ProjectObjectType.WorkItem);
        Assert.False(await blocks.AnyAsync());
        await author.GetByTestId("private-review-confirm").ClickAsync();
        var saved = author.GetByTestId("private-review-saved");
        await Assertions.Expect(saved).ToContainTextAsync(title, new() { Timeout = 30000 });
        var block = await blocks.SingleAsync();
        Assert.Equal(approved, block.Notes);
        var actions = author.GetByTestId("private-review-follow-up");
        await CaptureConversationAsync(author, "workflow-approved");
        for (var index = 0; index < 2; index++) {
            await actions.Nth(index).ClickAsync();
            var proposed = author.GetByTestId("private-task-title");
            try {
                await Assertions.Expect(proposed).ToBeEnabledAsync(new() { Timeout = 20000 });
            } finally {
                await CaptureConversationAsync(author, $"workflow-proposal-{index + 1}");
            }
            var notes = await author.GetByTestId("private-task-notes").InputValueAsync();
            Assert.Contains(block.Id.ToString("D"), notes);
            AssertDispatchPrivacy(notes);
            var revised = $"Dispatch action {index + 1} · {await proposed.InputValueAsync()}";
            await author.GetByTestId("private-task-details").ClickAsync();
            await author.GetByTestId("project-structure-gantt-task-title").FillAsync(revised);
            await author.GetByTestId("project-structure-gantt-task-submit").ClickAsync();
            await Assertions.Expect(proposed).ToHaveValueAsync(revised);
            var copy = author.GetByTestId("private-task-publish");
            await Assertions.Expect(copy).Not.ToBeCheckedAsync();
            if (index == 0) {
                await copy.CheckAsync();
            }
            Assert.Equal(index, await work.CountAsync());
            await CaptureConversationAsync(author, $"workflow-action-{index + 1}");
            await author.GetByTestId("private-task-confirm").ClickAsync();
            await Assertions.Expect(actions.Nth(index)).ToBeDisabledAsync(new() { Timeout = 30000 });
            await Assertions.Expect(compose).ToHaveValueAsync(withheld);
            await Assertions.Expect(author.GetByTestId("private-open-link")).ToHaveCountAsync(index + 1, new() { Timeout = 30000 });
            await Assertions.Expect(actions.Nth(index)).ToContainTextAsync(revised);
            await Assertions.Expect(author.GetByTestId("private-message").Last.GetByTestId("private-task-label")).ToHaveTextAsync(revised);
            var posted = await author.GetByTestId("private-message").Last.GetAttributeAsync("data-message-id");
            Assert.False(string.IsNullOrWhiteSpace(posted));
            var received = peer.GetByTestId("private-message").Last;
            await Assertions.Expect(received).ToHaveAttributeAsync("data-message-id", posted, new() { Timeout = 30000 });
            await Assertions.Expect(received.GetByTestId("private-link-unavailable")).ToBeVisibleAsync();
            await Assertions.Expect(peer.GetByTestId("private-open-link")).ToHaveCountAsync(0);
            await Assertions.Expect(received).Not.ToContainTextAsync(revised);
            var task = await work.SingleAsync(row => row.Title == revised);
            Assert.Equal(notes, task.Notes);
            var assets = await objects.Where(row => row.ParentNodeKey == task.NodeKey && row.ObjectType == ProjectObjectType.File)
                .OrderBy(row => row.Title).Select(row => row.Title).ToArrayAsync();
            Assert.Equal(index == 0 ? new[] { sheet.Name, "manifest.txt" } : Array.Empty<string>(), assets);
        }
        Assert.Equal(2, await work.CountAsync());
        Assert.Equal(1, await charges.CountAsync());
        using var login = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("writer", password));
        login.EnsureSuccessStatusCode();
        var bearer = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        host.ProtectSecrets(bearer);
        using var read = new HttpRequestMessage(HttpMethod.Get, $"/api/team/projects/{scenario.Project.Id:D}/{scenario.Project.LifetimeId:D}/tasks");
        read.Headers.Authorization = new("Bearer", bearer);
        using var response = await host.Client.SendAsync(read);
        response.EnsureSuccessStatusCode();
        var tasks = await response.Content.ReadFromJsonAsync<SharedProjectTaskPage>();
        Assert.NotNull(tasks);
        Assert.Equal(await work.OrderBy(row => row.Title).Select(row => row.Title).ToArrayAsync(),
            tasks.Assignments.Select(row => row.Task).Order(StringComparer.Ordinal).ToArray());
        await CaptureConversationAsync(peer, "workflow-reader");
        await CaptureConversationAsync(author, "workflow-complete");
        var summaryLink = saved.GetByRole(AriaRole.Link);
        var guard = author.GetByTestId("draft-navigation-guard");
        await summaryLink.ClickAsync();
        await guard.GetByRole(AriaRole.Button, new() { Name = "Keep editing" }).ClickAsync();
        await Assertions.Expect(compose).ToHaveValueAsync(withheld);
        await summaryLink.ClickAsync();
        await guard.GetByRole(AriaRole.Button, new() { Name = "Discard draft and continue" }).ClickAsync();
        await author.WaitForURLAsync($"{host.HttpsUrl}/projects/{scenario.Project.Id:D}/structure?objectId={block.Id:D}&lifetimeId={scenario.Project.LifetimeId:D}");
        await author.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        await Assertions.Expect(author.GetByText("Link unavailable", new() { Exact = true })).ToHaveCountAsync(0);
        await CaptureConversationAsync(author, "workflow-structure");
        var proof = new { charge.RunId, charge.InputTokens, charge.OutputTokens, Model = SharedConversationScenario.CloudModel,
            Block = block.Id, Tasks = await work.Select(row => row.Id).ToArrayAsync(), SelectedAttachments = 2, ExcludedAttachments = 1,
            InlineLimit = inlineLimit, VerifiedTasksThroughApi = tasks.Assignments.Count };
        await File.WriteAllTextAsync(Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright",
            "collaboration-review", "private-workflow.json"), JsonSerializer.Serialize(proof));
    }

    private static void AssertDispatchPrivacy(string text) {
        foreach (var withheld in new[] { "QUARTZ71", "TOPAZ86", "payroll.txt", "ONYX39", "LATER92" }) {
            Assert.DoesNotContain(withheld, text);
        }
    }
}
