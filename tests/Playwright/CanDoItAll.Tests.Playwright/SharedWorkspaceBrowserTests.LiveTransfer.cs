using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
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
    [SharedWorkspaceFixtureFact(SharedWorkspaceFixtureFactAttribute.LiveModel, "1")]
    public async Task Published_project_call_is_linked_once_after_review_and_combined_with_live_team_chat() {
        await using var local = new ApiAccessProductionHost();
        await using var shared = new ApiAccessProductionHost();
        using var scanner = new TransferScannerFixture();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedServiceSettings(shared);
        settings[$"{WorkspaceHostingOptions.SectionName}:{nameof(WorkspaceHostingOptions.EnableSharedProviderApi)}"] = "true";
        settings[SharedTransferOptions.SectionName + ":Enabled"] = "true";
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await local.StartAsync(password, overrides: new Dictionary<string, string?> { [SharedTransferOptions.SectionName + ":Enabled"] = "true" });
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        var project = await SeedTransferSourceAsync(local);
        var authorPassword = ApiAccessProductionHost.Secret();
        var admin = await ApiAccessSettingsBrowserTests.LoginAsync(shared.Client, "admin", password);
        shared.ProtectSecrets(admin.Token, authorPassword);
        shared.Client.DefaultRequestHeaders.Authorization = new("Bearer", admin.Token);
        using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("author", "Plan author",
            authorPassword, true, [ApiAccessScopeNames.SubmitTransfer, ApiAccessScopeNames.ReadSharedProviderCatalog,
                ApiAccessScopeNames.InvokeSharedProviders, ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.ReadAgents,
                ApiAccessScopeNames.ExecuteAgents]));
        created.EnsureSuccessStatusCode();
        var user = (await created.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        shared.Client.DefaultRequestHeaders.Authorization = null;
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.SharedProviderTransfer", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var provider = await AddLiveProviderAsync(shared, scope.ServiceProvider);
        var agent = await scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>().SaveAgentAsync(new AgentEditorModel {
            Name = "Inspection planner", Instructions = "Reply with the supplied project name only.",
            ProviderProfileId = provider, Model = SharedChatModel, Status = AgentLifecycleStatus.Active,
            ProjectStructureAccess = new() { CanRead = true, AllowAllProjects = true }
        });
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var manager = await browser.NewContextAsync(desktop);
        await using var member = await browser.NewContextAsync(desktop);
        var publisher = await SignInAsync(manager, shared, "admin", password);
        await publisher.GotoAsync(shared.HttpsUrl + "/agents?tab=providers");
        await publisher.GetByTestId("providers-tree-provider").Filter(new() { HasText = "Shared assistant" }).First.ClickAsync(new() { Timeout = 15000 });
        await Assertions.Expect(publisher.GetByTestId("providers-name-input")).ToHaveValueAsync("Shared assistant");
        await publisher.GetByTestId("provider-editor-tab-sharing").ClickAsync();
        await publisher.GetByTestId("shared-provider-publish").ClickAsync(new() { Timeout = 15000 });
        await Assertions.Expect(publisher.GetByTestId("shared-provider-publication-status")).ToContainTextAsync("Published");
        var token = await ApiAccessSettingsBrowserTests.LoginAsync(shared.Client, "author", authorPassword);
        shared.ProtectSecrets(token.Token);
        shared.Client.DefaultRequestHeaders.Authorization = new("Bearer", token.Token);
        var catalog = SharedProviderProtocolJson.DeserializeCatalog(await shared.Client.GetStringAsync(SharedProviderRoutes.Catalog));
        var publication = Assert.Single(catalog.Providers);
        using var call = new HttpRequestMessage(HttpMethod.Post, SharedProviderRoutes.ChatCompletions) {
            Content = JsonContent.Create(new {
                model = publication.DefaultModelId.Value,
                messages = new[] { new { role = "user", content = "Reply with just the word Reviewed." } }
            })
        };
        call.Headers.Add(SharedProviderHeaders.AccessContextReference, project.Id.ToString("D"));
        call.Headers.Add(SharedProviderHeaders.AccessContextReferenceType, AccessContextReferenceTypes.Project.Value);
        using var response = await shared.Client.SendAsync(call);
        response.EnsureSuccessStatusCode();
        var requestId = Assert.Single(response.Headers.GetValues(SharedProviderHeaders.RequestId));
        shared.Client.DefaultRequestHeaders.Authorization = null;
        await using var ledger = new ProvidersDbContext(new DbContextOptionsBuilder<ProvidersDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var earlier = await ledger.Set<SharedProviderInvocationRecord>().SingleAsync(row => row.RequestId == requestId);
        Assert.Equal(SharedProviderInvocationOutcome.Succeeded, earlier.Outcome);
        Assert.True(earlier.Price > 0);
        Assert.Equal(project.Id.ToString("D"), earlier.AccessContextReference?.Value);

        await using var reviewing = await browser.NewContextAsync(desktop);
        var (reviewer, _, _, _) = await StageCostTransferAsync(member, reviewing, local, shared, scanner, project, password, authorPassword);
        await reviewer.GetByRole(AriaRole.Button, new() { Name = "Review " + project.Name }).ClickAsync();
        await Assertions.Expect(reviewer.GetByText("1 eligible request", new() { Exact = false })).ToContainTextAsync("0 unpriced");
        await reviewer.GetByLabel("Include the reviewed charges").CheckAsync();
        await reviewer.GetByRole(AriaRole.Button, new() { Name = "Create draft with reviewed charges" }).ClickAsync();
        await Assertions.Expect(reviewer.GetByText("Project draft created", new() { Exact = false })).ToBeVisibleAsync(new() { Timeout = 15000 });
        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var copied = await work.Set<TransferredProjectCharge>().SingleAsync();
        Assert.Equal((earlier.Id, earlier.Price, project.Id), (copied.InvocationId, copied.Usd, copied.SourceProjectId));
        Assert.NotEqual(project.Id, copied.ProjectId);
        await using var projects = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        Assert.False(await projects.Set<ProjectMembership>().AnyAsync(m => m.AccountId == user.Id));
        projects.Add(new ProjectMembership { ProjectId = copied.ProjectId, LifetimeId = copied.LifetimeId,
            AccountId = user.Id, Role = ProjectMemberRole.Reader, Features = ProjectWorkspaceFeatures.ManagerSummary });
        await projects.SaveChangesAsync();
        await publisher.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        await publisher.GetByTestId("api-user-card").Filter(new() { HasText = "Plan author" }).GetByTestId("open-account-access").ClickAsync();
        var dialog = publisher.GetByTestId("account-access-dialog");
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Agents" }).ClickAsync();
        await SelectGrantAsync(dialog, agent, "Agent");
        await dialog.GetByLabel("Read", new() { Exact = true }).CheckAsync();
        await dialog.GetByLabel("Execute", new() { Exact = true }).CheckAsync();
        await dialog.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();

        await using var fresh = await browser.NewContextAsync(desktop);
        var page = await SignInAsync(fresh, shared, "author", authorPassword);
        var link = shared.HttpsUrl + $"/projects/{copied.ProjectId:D}/structure";
        await page.GotoAsync(link);
        await page.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        await page.GetByTestId("shell-agent-chats-action").ClickAsync();
        await page.GetByTestId("assigned-open-chat").ClickAsync();
        await page.GetByTestId("chat-prompt-input").FillAsync("What is the name of this project?");
        await page.GetByTestId("chat-send-button").ClickAsync();
        await Assertions.Expect(page.GetByTestId("assigned-agent-thread").GetByTestId("conversation-message").Last)
            .ToContainTextAsync(project.Name, new() { Timeout = 90000 });
        await using var recent = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var after = await recent.Set<AccountAgentUsage>().SingleAsync(row => row.ResourceId == copied.ProjectId);
        Assert.True(after.CostUsd > 0);
        Assert.Equal(copied.LifetimeId, after.LifetimeOrRunId);
        await page.GotoAsync(link + "?tab=manager-summary");
        await page.GetByTestId("manager-summary-load").ClickAsync();
        static string Amount(decimal usd) => "$" + usd.ToString(decimal.Round(usd, 4) == usd ? "0.0000" : "0.000000####",
            System.Globalization.CultureInfo.InvariantCulture);
        var total = copied.Usd!.Value + after.CostUsd!.Value;
        await Assertions.Expect(page.GetByTestId("manager-summary-metrics")).ToContainTextAsync(Amount(total));
        await Assertions.Expect(page.GetByTestId("project-account-usage-TransferredUsage")).ToContainTextAsync(Amount(copied.Usd.Value));
        await Assertions.Expect(page.GetByTestId("project-account-usage-ChatsAndAgents")).ToContainTextAsync(Amount(after.CostUsd.Value));
        await CaptureAsync(page, "live-transfer-prices.png");
    }
}
