using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ProviderKind = CanDoItAll.AgentFramework.Models.ProviderKind;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.SharedProviders.Abstractions;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reviewed_project_rekeys_tasks_and_counts_only_verified_provider_charges_once(bool separateTickets) {
        await using var local = new ApiAccessProductionHost();
        await using var shared = new ApiAccessProductionHost();
        using var scanner = new TransferScannerFixture();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedSettings(shared);
        settings[SharedTransferOptions.SectionName + ":Enabled"] = "true";
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await local.StartAsync(password, overrides: new Dictionary<string, string?> {
            [SharedTransferOptions.SectionName + ":Enabled"] = "true",
            [SharedTransferOptions.SectionName + ":DestinationOrigin"] = shared.HttpsUrl
        });
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        var memberPassword = ApiAccessProductionHost.Secret();
        shared.ProtectSecrets(memberPassword);
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var adminToken = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(adminToken);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("author", "Project author", memberPassword,
            true, [ApiAccessScopeNames.SubmitTransfer]));
        created.EnsureSuccessStatusCode();
        shared.Client.DefaultRequestHeaders.Authorization = null;
        using var memberLogin = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("author", memberPassword));
        memberLogin.EnsureSuccessStatusCode();
        var memberToken = (await memberLogin.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(memberToken);
        var source = await SeedTransferSourceAsync(local);
        await SeedProviderChargesAsync(shared, source.Id, memberToken, adminToken);

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var context = await browser.NewContextAsync(desktop);
        await using var manager = await browser.NewContextAsync(desktop);
        var (admin, author, bytes, digest) = await StageCostTransferAsync(context, manager, local, shared, scanner,
            source, password, memberPassword);
        var review = admin.GetByRole(AriaRole.Button, new() { Name = "Review " + source.Name });
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var target = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        Assert.False(await target.Set<Project>().AnyAsync(item => item.Name == source.Name));
        await review.ClickAsync();
        await Assertions.Expect(admin.GetByText("2 eligible requests", new() { Exact = false })).ToContainTextAsync("1 unpriced");
        await Assertions.Expect(admin.GetByLabel("Include the reviewed charges")).Not.ToBeCheckedAsync();
        await admin.GetByLabel("Include the reviewed charges").CheckAsync();
        await using var provider = new ProvidersDbContext(new DbContextOptionsBuilder<ProvidersDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var charges = provider.Set<SharedProviderInvocationRecord>();
        Assert.Equal(1, await charges.Where(row => row.Price == 0.350m)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Price, 0.375m)));
        await admin.GetByRole(AriaRole.Button, new() { Name = "Create draft with reviewed charges" }).ClickAsync();
        await Assertions.Expect(admin.GetByText("The matched charges changed.", new() { Exact = false })).ToBeVisibleAsync(new() { Timeout = 15000 });
        Assert.False(await target.Set<Project>().AnyAsync(item => item.Name == source.Name));
        await review.ClickAsync();
        await Assertions.Expect(admin.GetByLabel("Include the reviewed charges")).Not.ToBeCheckedAsync();
        await admin.GetByLabel("Include the reviewed charges").CheckAsync();
        var other = await manager.NewPageAsync();
        await other.GotoAsync(admin.Url);
        var openOther = other.GetByRole(AriaRole.Button, new() { Name = "Review " + source.Name });
        if (separateTickets) {
            await IssueTicketAsync(other, "author", source.Name, SharedSubmissionKind.Project, digest);
            await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
            await ChooseArchiveAsync(author.GetByLabel("Upload ZIP for " + source.Name),
                new FilePayload { Name = "again.zip", MimeType = "application/zip", Buffer = bytes });
            await Assertions.Expect(author.GetByText("Received for review by the ticket issuer.")).ToBeVisibleAsync();
            await other.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
            var pending = other.GetByTestId("transfer-request").Filter(new() { HasText = "Awaiting review" });
            await pending.GetByRole(AriaRole.Button, new() { Name = "Review " + source.Name }).ClickAsync();
            var secondScan = scanner.VerifyScanAsync(digest, true, deadline.Token);
            await other.GetByRole(AriaRole.Button, new() { Name = "Scan and approve for staging" }).ClickAsync();
            await secondScan;
            await Assertions.Expect(other.GetByText("Decision recorded: Approved.")).ToBeVisibleAsync();
            await Assertions.Expect(openOther).ToHaveCountAsync(2);
        }
        await openOther.First.ClickAsync();
        await other.GetByLabel("Include the reviewed charges").CheckAsync();
        const string confirm = "Create draft with reviewed charges";
        await Task.WhenAll(admin.GetByRole(AriaRole.Button, new() { Name = confirm }).ClickAsync(),
            other.GetByRole(AriaRole.Button, new() { Name = confirm }).ClickAsync());
        var saved = admin.GetByText("Project draft created", new() { Exact = false });
        var otherSaved = other.GetByText("Project draft created", new() { Exact = false });
        foreach (var tab in new[] { admin, other }) {
            await tab.Locator("div[role='status']").Filter(new() {
                HasTextRegex = new("project|ticket|draft|charges|review", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            }).First.WaitForAsync();
        }
        Assert.True(await saved.IsVisibleAsync() || await otherSaved.IsVisibleAsync());
        if (separateTickets) {
            Assert.NotEqual(await saved.IsVisibleAsync(), await otherSaved.IsVisibleAsync());
        }
        foreach (var tab in new[] { admin, other }) {
            await tab.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
            await Assertions.Expect(tab.Locator("div[role='status']").Filter(new() {
                HasTextRegex = new("project|ticket|draft|charges|review", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            })).ToHaveCountAsync(0);
            await Assertions.Expect(tab.GetByText("Draft created", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 15000 });
        }
        ILocator CreatedTicket(IPage tab) => tab.GetByTestId("transfer-request").Filter(new() { HasText = "Draft created" })
            .GetByRole(AriaRole.Button, new() { Name = "Review " + source.Name });
        await CreatedTicket(other).ClickAsync();
        await Assertions.Expect(other.GetByText("Earlier shared-provider requests included · 2")).ToBeVisibleAsync(new() { Timeout = 15000 });
        await CreatedTicket(admin).ClickAsync();
        await Assertions.Expect(admin.GetByRole(AriaRole.Link, new() { Name = "Open project" })).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByRole(AriaRole.Button, new() { Name = "Create draft with reviewed charges" })).ToHaveCountAsync(0);
        var project = await target.Set<Project>().SingleAsync(item => item.Name == source.Name);
        Assert.NotEqual(source.Id, project.Id);
        Assert.NotEqual(source.LifetimeId, project.LifetimeId);
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var tasks = await db.Set<ProjectObjectRecord>().Where(item => item.ProjectId == project.Id).OrderBy(item => item.Title.StartsWith("Review")).ToListAsync();
        Assert.Equal(2, tasks.Count);
        Assert.All(tasks, task => {
            Assert.Equal($"project:{project.Id:D}", task.ParentNodeKey);
            Assert.Equal($"custom:{task.Id:N}", task.NodeKey);
            Assert.Equal(28800, task.DurationSeconds);
        });
        var link = await db.Set<ProjectObjectLinkRecord>().SingleAsync(item => item.ProjectId == project.Id);
        Assert.Equal(tasks[1].NodeKey, link.SourceNodeKey);
        Assert.Equal(tasks[0].NodeKey, link.TargetNodeKey);
        var bindings = await db.Set<ProjectNodeBindingRecord>().Where(binding => db.Set<ProjectObjectRecord>()
            .Any(node => node.ProjectId == project.Id && node.Id == binding.ProjectObjectId)).ToArrayAsync();
        Assert.Equal(tasks.Count, bindings.Length);
        Assert.All(bindings, binding => Assert.Equal($"/projects/{project.Id:D}/structure", binding.Route));
        var imported = await db.Set<TransferredProjectCharge>().Where(row => row.ProjectId == project.Id).Select(row => row.InvocationId).ToArrayAsync();
        Assert.Equal(2, await charges.CountAsync(row => imported.Contains(row.Id)));
        Assert.Equal(2, await db.Set<TransferredProjectCharge>().CountAsync());
        Assert.Equal(1, await db.Set<SharedTransferRequest>().CountAsync(row => row.State == SharedTransferState.DraftCreated));
        Assert.Equal(separateTickets ? 2 : 1, await db.Set<SharedTransferRequest>().CountAsync());
        await charges.ExecuteDeleteAsync();
        Assert.False(await charges.AnyAsync());
        await using var services = new ServiceCollection().AddDbContextFactory<WorkbenchDbContext>(settings =>
            settings.UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString)).BuildServiceProvider();
        var history = new TransferredProjectHistory(services.GetRequiredService<IDbContextFactory<WorkbenchDbContext>>());
        var selection = new HashSet<ProjectCostScope> { new(project.Id, project.LifetimeId) };
        var totals = Assert.Single(await history.ReadAsync(selection, null, DateTimeOffset.UtcNow, deadline.Token));
        Assert.Equal((2, 70L, 0.375m, 1), (totals.Requests, totals.Tokens, totals.KnownUsd, totals.Unpriced));
        Assert.Empty(await history.ReadAsync(new HashSet<ProjectCostScope> { new(project.Id, source.LifetimeId) }, null, DateTimeOffset.UtcNow, deadline.Token));
        Assert.Empty(await history.ReadAsync(selection, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1), deadline.Token));
        await Assertions.Expect(admin.GetByText("Earlier shared-provider requests included · 2")).ToBeVisibleAsync();
        await using var recent = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        recent.Add(new AccountAgentUsage {
            InstanceId = Guid.Parse(settings[WorkspaceHostingOptions.SectionName + ":InstanceId"]!),
            ProfileId = Guid.Parse(settings[WorkspaceHostingOptions.SectionName + ":ProfileId"]!),
            AgentId = Guid.NewGuid(), AccountId = Guid.NewGuid(), Activity = AccountAgentActivity.Project,
            ResourceId = project.Id, LifetimeOrRunId = project.LifetimeId, ProviderId = Guid.NewGuid(),
            ProviderKind = ProviderKind.OpenAi, ProviderName = "Team", Model = "fixture-model", InputTokens = 11, CachedInputTokens = 0,
            OutputTokens = 4, CostUsd = 0.125m, CompletedAtUtc = DateTimeOffset.UtcNow
        });
        await recent.SaveChangesAsync();
        await admin.GetByRole(AriaRole.Link, new() { Name = "Open project", Exact = true }).ClickAsync();
        await admin.GetByTestId("project-structure-canvas-loaded").WaitForAsync(new() { Timeout = 45000 });
        await admin.GetByRole(AriaRole.Tab, new() { Name = "Gantt" }).ClickAsync();
        await Assertions.Expect(admin.GetByText("2 tasks", new() { Exact = false }).First).ToBeVisibleAsync(new() { Timeout = 45000 });
        await admin.GetByRole(AriaRole.Tab, new() { Name = "Manager Summary" }).ClickAsync();
        await admin.GetByTestId("manager-summary-load").ClickAsync();
        var expenses = admin.GetByTestId("manager-summary-account-usage");
        await Assertions.Expect(expenses).ToBeVisibleAsync(new() { Timeout = 45000 });
        var previous = expenses.GetByTestId("project-account-usage-TransferredUsage");
        await Assertions.Expect(previous).ToContainTextAsync("70 tokens");
        await Assertions.Expect(previous).ToContainTextAsync("1 unpriced");
        await Assertions.Expect(previous).ToContainTextAsync("$0.3750");
        await Assertions.Expect(expenses.GetByTestId("project-account-usage-ChatsAndAgents")).ToContainTextAsync("$0.1250");
        await Assertions.Expect(admin.GetByTestId("manager-summary-metrics")).ToContainTextAsync("$0.5000");
        Assert.Equal(1, await recent.Set<AccountAgentUsage>().CountAsync());
        Assert.Equal(1, await target.Set<Project>().CountAsync(item => item.Name == source.Name));
    }

    private static async Task<(IPage Admin, IPage Author, byte[] Bytes, string Digest)> StageCostTransferAsync(
        IBrowserContext context, IBrowserContext manager, ApiAccessProductionHost local, ApiAccessProductionHost shared,
        TransferScannerFixture scanner, Project source, string password, string memberPassword) {
        var page = await context.NewPageAsync();
        var personal = new UriBuilder(local.HttpsUrl) { Host = "localhost" }.Uri;
        await page.GotoAsync(new Uri(personal, "/team").ToString());
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByLabel("Request matching of my earlier shared-provider charges", new() { Exact = false }).CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Check " + source.Name }).ClickAsync();
        await Assertions.Expect(page.GetByText("Eligible for a separate draft", new() { Exact = false })).ToBeVisibleAsync(new() { Timeout = 20000 });
        var export = page.GetByRole(AriaRole.Link, new() { Name = "Download " + source.Name });
        await Assertions.Expect(export).ToHaveAttributeAsync("href", $"/team/proposals/{source.Id:D}?includeAssignees=False&requestCosts=True");
        var download = await DownloadAsync(page, export);
        await using var stream = await download.CreateReadStreamAsync();
        using var output = new MemoryStream();
        await stream.CopyToAsync(output);
        var bytes = output.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var author = await SignInAsync(context, shared, "author", memberPassword);
        var admin = await SignInAsync(manager, shared, "admin", password);
        await OpenPageAsync(author, "Transfer requests");
        await OpenPageAsync(admin, "Transfer requests");
        await IssueTicketAsync(admin, "author", source.Name, SharedSubmissionKind.Project, digest);
        await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        await ChooseArchiveAsync(author.GetByLabel("Upload ZIP for " + source.Name), new FilePayload { Name = "work.zip", MimeType = "application/zip", Buffer = bytes });
        await Assertions.Expect(author.GetByText("Received for review by the ticket issuer.")).ToBeVisibleAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        var review = admin.GetByRole(AriaRole.Button, new() { Name = "Review " + source.Name });
        await review.ClickAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var scan = scanner.VerifyScanAsync(digest, true, deadline.Token);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Scan and approve for staging" }).ClickAsync();
        await scan;
        await Assertions.Expect(admin.GetByText("Decision recorded: Approved.")).ToBeVisibleAsync();
        return (admin, author, bytes, digest);
    }

    private static async Task<Project> SeedTransferSourceAsync(ApiAccessProductionHost local) {
        var start = DateTimeOffset.UtcNow;
        await using var projects = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>()
            .UseNpgsql(local.OwnedDatabaseProfile.ConnectionString).Options);
        var project = new Project { Name = "Regional contracts", Slug = "regional-contracts", Description = "Inspection draft",
            CreatedAtUtc = start.AddDays(-1), UpdatedAtUtc = start };
        projects.Add(project);
        await projects.SaveChangesAsync();
        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(local.OwnedDatabaseProfile.ConnectionString).Options);
        foreach (var (name, offset) in new[] { ("Prepare", 0), ("Review", 8) }) {
            var node = new ProjectObjectRecord { ProjectId = project.Id, NodeKey = name,
                ParentNodeKey = $"project:{project.Id:D}",
                ObjectType = ProjectObjectType.WorkItem, ObjectSubtype = ProjectObjectSubtypePolicy.Task, Title = name,
                StartUtc = start.AddHours(offset), EndUtc = start.AddHours(offset + 8), DurationSeconds = 28800 };
            work.Add(node);
            work.Add(new ProjectNodeBindingRecord { ProjectObjectId = node.Id, ExternalArtifactKind = nameof(ProjectObjectType.WorkItem),
                Route = $"/projects/{project.Id:D}/structure", CreatedAtUtc = start, UpdatedAtUtc = start });
        }
        work.Add(new ProjectObjectLinkRecord { ProjectId = project.Id, SourceNodeKey = "Review", TargetNodeKey = "Prepare", LinkKind = ProjectObjectLinkKind.DependsOn });
        await work.SaveChangesAsync();
        return project;
    }

    private static async Task SeedProviderChargesAsync(ApiAccessProductionHost host, Guid project, string member, string admin) {
        await using var db = new ProvidersDbContext(new DbContextOptionsBuilder<ProvidersDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var time = DateTimeOffset.UtcNow;
        var provider = new ProviderProfile { Id = Guid.NewGuid(), Name = "Internal publication", ConnectorPluginKey = "provider.openai",
            ConfigSchemaVersion = "1.0", BaseUrl = "https://provider.example.test", DefaultModel = "fixture-model", ConcurrencyToken = Guid.NewGuid() };
        var publication = new ProviderSharePublication { Id = Guid.NewGuid(), ProviderProfileId = provider.Id,
            PublicId = new SharedProviderPublicationId(Guid.NewGuid()), CreatedAtUtc = time, UpdatedAtUtc = time, ConcurrencyToken = Guid.NewGuid() };
        db.Add(provider);
        db.Add(publication);
        Add(member, project, 0.350m);
        Add(member, project, null);
        Add(admin, project, 3m);
        Add(member, Guid.NewGuid(), 4m);
        Add(member, project, 5m, true);
        await db.SaveChangesAsync();

        void Add(string credential, Guid source, decimal? price, bool expired = false) {
            using var payload = JsonDocument.Parse(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(credential.Split('.')[1]));
            var key = Guid.Parse(payload.RootElement.GetProperty("jti").GetString()!);
            db.Add(new SharedProviderInvocationRecord {
                RequestId = Guid.NewGuid().ToString("N"), ProviderProfileId = provider.Id, PublicationId = publication.PublicId,
                AuthenticatedSubject = payload.RootElement.GetProperty("sub").GetString()!,
                CallerIdentity = new SharedProviderCallerIdentity(SharedProviderCallerKind.ManagedCredential, key),
                AccessContextReference = new AccessContextReference(source.ToString("D")),
                AccessContextReferenceType = AccessContextReferenceTypes.Project, Operation = SharedProviderRelayOperation.ChatCompletions,
                PublicModelId = SharedProviderRoutingModelIdCodec.Create(publication.PublicId, "fixture-model"),
                UpstreamModelId = "fixture-model", StartedAtUtc = time, CompletedAtUtc = time,
                InputTokenCount = 10, OutputTokenCount = 25, Outcome = SharedProviderInvocationOutcome.Succeeded, DurationMilliseconds = 0,
                UsageCompleteness = SharedProviderMetadataCompleteness.Complete,
                Price = price, PricingCompleteness = price.HasValue ? SharedProviderMetadataCompleteness.Complete : SharedProviderMetadataCompleteness.Unavailable,
                DeleteAfterUtc = expired ? time : time.AddDays(4), ConcurrencyToken = Guid.NewGuid()
            });
        }
    }
}
