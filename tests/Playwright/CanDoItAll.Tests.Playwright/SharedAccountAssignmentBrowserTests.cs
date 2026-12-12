using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Core;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Templates;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static Dictionary<string, string?> SharedServiceSettings(ApiAccessProductionHost shared) {
        var settings = SharedSettings(shared);
        settings["DataProtection:KeyProtection:Provider"] = "Certificate";
        settings["DataProtection:KeyProtection:CertificatePath"] = shared.CertificatePath;
        settings["SecretVault:Provider"] = "Auto";
        settings["SecretVault:AllowInsecureDevelopmentProviders"] = "false";
        settings["ControlPlane:StateRootPath"] = Path.Combine(shared.RootPath, "state");
        return settings;
    }

    private static async Task SelectGrantAsync(ILocator dialog, Guid id, string kind = "Project") {
        var choice = dialog.GetByTestId($"grant-choice-{id:D}");
        var next = dialog.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true });
        await dialog.GetByTestId($"access-choices-{kind}").WaitForAsync();
        while (await choice.CountAsync() == 0 && await next.CountAsync() > 0 && await next.IsEnabledAsync()) {
            var first = dialog.Locator("[data-testid^='grant-choice-']").First;
            var key = await first.GetAttributeAsync("data-testid");
            await next.ClickAsync();
            await Assertions.Expect(first).Not.ToHaveAttributeAsync("data-testid", key!);
        }
        await choice.ClickAsync(new() { Timeout = 10000 });
        await Assertions.Expect(choice).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Fact]
    public async Task Project_creation_requires_a_separate_grant_and_assigns_only_the_creator() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        await shared.StartAsync(password, overrides: SharedSettings(shared), readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var bearer = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(bearer);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        async Task<ApiUserDetails> CreateAccountAsync(string name, params string[] permissions) {
            using var response = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(name, name, password, true, permissions));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        }
        var founder = await CreateAccountAsync("founder", ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.CreateProjects);
        var editor = await CreateAccountAsync("editor", ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var first = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await using var second = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var owner = await SignInAsync(first, shared, founder.UserName, password);
        var peer = await SignInAsync(second, shared, editor.UserName, password);
        await owner.GotoAsync(shared.HttpsUrl + "/projects");
        await peer.GotoAsync(shared.HttpsUrl + "/projects");
        await Assertions.Expect(peer.GetByTestId("shared-projects")).ToBeVisibleAsync();
        await Assertions.Expect(peer.GetByRole(AriaRole.Button, new() { Name = "Create project" })).ToHaveCountAsync(0);
        await owner.GetByRole(AriaRole.Button, new() { Name = "Create project", Exact = true }).First.ClickAsync();
        var dialog = owner.GetByTestId("shared-create-project");
        await dialog.GetByLabel("Project name").FillAsync("Member-owned initiative");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Create project" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("project-card")).ToContainTextAsync("Member-owned initiative");
        await peer.ReloadAsync();
        await Assertions.Expect(peer.GetByTestId("shared-projects")).Not.ToContainTextAsync("Member-owned initiative");
        await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var project = await db.Set<Project>().SingleAsync(row => row.Name == "Member-owned initiative");
        var membership = await db.Set<ProjectMembership>().SingleAsync(row => row.ProjectId == project.Id);
        Assert.Equal((founder.Id, project.LifetimeId, ProjectMemberRole.Manager), (membership.AccountId, membership.LifetimeId, membership.Role));
        await using var administration = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var admin = await SignInAsync(administration, shared, "admin", password);
        await admin.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        var cards = admin.GetByTestId("api-user-card");
        await Assertions.Expect(cards).ToHaveCountAsync(2);
        var filter = admin.GetByTestId("api-users-project");
        await filter.FillAsync(project.Name);
        await admin.GetByTestId("api-users-search-submit").ClickAsync();
        await Assertions.Expect(cards).ToHaveCountAsync(1);
        await Assertions.Expect(cards).ToContainTextAsync(founder.UserName);
        await filter.FillAsync(project.Id.ToString("D"));
        await admin.GetByTestId("api-users-filter").SelectOptionAsync("ProjectEditors");
        await admin.GetByTestId("api-users-search-submit").ClickAsync();
        await Assertions.Expect(cards).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Delegated_manager_assigns_one_workflow_from_CRM_and_the_author_can_run_and_edit_only_that_definition() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        await shared.StartAsync(password, overrides: SharedSettings(shared), readinessPath: "/health");
        using var auth = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        auth.EnsureSuccessStatusCode();
        var credential = (await auth.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(credential);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        var scopes = new[] { ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.WriteWorkflows, ApiAccessScopeNames.ExecuteWorkflows };
        async Task<ApiUserDetails> CreateAsync(string login, bool external, IReadOnlyList<string> allowed) {
            using var result = await shared.Client.PostAsJsonAsync("/api/access/users",
                new ApiUserCreateRequest(login, "Alex Morgan", password, true, allowed) { ExternalWorkforce = external });
            result.EnsureSuccessStatusCode();
            return (await result.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        }
        var manager = await CreateAsync("lead", false, [..scopes, ApiAccessScopeNames.DelegateWorkspaceAccess]);
        var author = await CreateAsync("contributor", true, scopes);
        await using var crm = new CrmHrDbContext(new DbContextOptionsBuilder<CrmHrDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var personnel = await crm.Set<WorkforceProfile>().Where(row => row.PartyId == manager.WorkforcePartyId || row.PartyId == author.WorkforcePartyId)
            .ToDictionaryAsync(row => row.PartyId, row => row.WorkforceKind);
        Assert.Equal(WorkforceKind.Employee, personnel[manager.WorkforcePartyId!.Value]);
        Assert.Equal(WorkforceKind.Contractor, personnel[author.WorkforcePartyId!.Value]);
        var own = await SeedWorkflowAsync(shared, WorkflowId.New(), "Review intake", "Authorized department", WorkflowLifecycleStatus.Active);
        var other = await SeedWorkflowAsync(shared, WorkflowId.New(), "Review intake", "Another department", WorkflowLifecycleStatus.Active);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var admins = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await using var leads = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await using var authors = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var admin = await SignInAsync(admins, shared, "admin", password);
        await admin.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        var filter = admin.GetByTestId("api-users-filter");
        var cards = admin.GetByTestId("api-user-card");
        await filter.SelectOptionAsync("WorkflowEditors");
        await admin.GetByTestId("api-users-search-submit").ClickAsync();
        await Assertions.Expect(cards).ToHaveCountAsync(0);
        await filter.SelectOptionAsync("All");
        await admin.GetByTestId("api-users-search-submit").ClickAsync();
        await cards.Filter(new() { HasText = "lead" }).GetByTestId("open-account-access").ClickAsync();
        async Task AssignWorkflowAsync(IPage page, bool delegateAccess) {
            var dialog = page.GetByTestId("account-access-dialog");
            await dialog.GetByRole(AriaRole.Tab, new() { Name = "Workflows" }).ClickAsync();
            await SelectGrantAsync(dialog, own.WorkflowId, "Workflow");
            if (!delegateAccess) {
                await Assertions.Expect(dialog.GetByTestId($"grant-choice-{other.WorkflowId:D}")).ToHaveCountAsync(0);
                await Assertions.Expect(dialog.GetByLabel("Delegate", new() { Exact = true })).ToBeDisabledAsync();
            } else {
                await dialog.GetByLabel("Delegate", new() { Exact = true }).CheckAsync();
            }
            await dialog.GetByLabel("Edit", new() { Exact = true }).CheckAsync();
            await dialog.GetByLabel("Execute", new() { Exact = true }).CheckAsync();
            await dialog.GetByTestId("save-account-access").ClickAsync();
            await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();
        }
        await AssignWorkflowAsync(admin, true);
        var lead = await SignInAsync(leads, shared, manager.UserName, password);
        Assert.Equal(404, (await leads.APIRequest.GetAsync(shared.HttpsUrl + "/settings")).Status);
        await lead.GotoAsync(shared.HttpsUrl + "/crm-hr/workforce");
        var directory = lead.GetByTestId("workforce-account-directory");
        await Assertions.Expect(directory).ToContainTextAsync(author.UserName);
        await directory.GetByTestId("open-account-access").ClickAsync();
        await AssignWorkflowAsync(lead, false);
        await admin.ReloadAsync();
        await admin.GetByTestId("api-users-filter").SelectOptionAsync("WorkflowEditors");
        await admin.GetByTestId("api-users-search-submit").ClickAsync();
        await Assertions.Expect(cards).ToHaveCountAsync(2);
        var person = await SignInAsync(authors, shared, author.UserName, password);
        await person.GotoAsync(shared.HttpsUrl + "/agents/workflows");
        var catalog = person.GetByTestId("shared-automation-catalog");
        await Assertions.Expect(catalog).ToContainTextAsync("Authorized department");
        await Assertions.Expect(catalog).Not.ToContainTextAsync("Another department");
        await person.GotoAsync(shared.HttpsUrl + $"/agents/workflows/{other.WorkflowId:D}");
        await Assertions.Expect(catalog.GetByText("No available definitions")).ToBeVisibleAsync();
        await person.GotoAsync(shared.HttpsUrl + $"/agents/workflows/{own.WorkflowId:D}");
        await person.GetByTestId("shared-workflow-run").ClickAsync();
        await person.GetByLabel("Workflow input").FillAsync("Synthetic review");
        await person.GetByRole(AriaRole.Button, new() { Name = "Start run" }).ClickAsync();
        await Assertions.Expect(person.GetByTestId("shared-workflow-result")).ToContainTextAsync("Completed", new() { Timeout = 30000 });
        await Assertions.Expect(person.GetByTestId("workflows-tab-editor")).ToBeVisibleAsync();
        await Assertions.Expect(person.GetByTestId("workflow-canvas-editor")).ToBeVisibleAsync();
        await Assertions.Expect(person.GetByTestId("workflows-tab-history")).ToHaveCountAsync(0);
        await RightClickCanvasNodeAsync(person);
        await Assertions.Expect(person.Locator(".cw-context-menu__action").First).ToBeVisibleAsync();
        await person.Keyboard.PressAsync("Escape");
        var inspector = person.GetByTestId("workflow-canvas-toggle-inspector");
        if (await inspector.GetAttributeAsync("aria-pressed") != "true") { await inspector.ClickAsync(); }
        var field = person.GetByTestId("workflow-canvas-name");
        await field.FillAsync("Department review draft");
        await field.PressAsync("Tab");
        await person.GetByTestId("workflow-canvas-save").ClickAsync();
        await Assertions.Expect(person.GetByTestId("shared-workflow-run")).ToHaveCountAsync(0, new() { Timeout = 20000 });
        await Assertions.Expect(person.GetByTestId("workflow-canvas-editor")).ToBeVisibleAsync();
        await person.ReloadAsync();
        await Assertions.Expect(person.GetByTestId("workflow-canvas-editor")).ToBeVisibleAsync();
        if (await inspector.GetAttributeAsync("aria-pressed") != "true") {
            await inspector.ClickAsync();
        }
        await Assertions.Expect(field).ToHaveValueAsync("Department review draft");
        await Assertions.Expect(person.GetByTestId("shared-workflow-run")).ToHaveCountAsync(0);
        await using var db = new WorkflowDbContext(new DbContextOptionsBuilder<WorkflowDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var heads = await db.Set<WorkflowDefinitionHeadRecord>().AsNoTracking().ToDictionaryAsync(row => row.WorkflowId, row => row.VersionId);
        Assert.NotEqual(own.VersionId, heads[own.WorkflowId]);
        Assert.Equal(other.VersionId, heads[other.WorkflowId]);
    }

    [Fact]
    public async Task Scoped_process_opens_the_native_canvas_and_launches_an_assigned_publication() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedServiceSettings(shared);
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var credential = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(credential);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("process-owner", "Process owner", password, true,
            [ApiAccessScopeNames.ReadProcesses, ApiAccessScopeNames.WriteProcesses, ApiAccessScopeNames.ExecuteProcesses, ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.ExecuteWorkflows]));
        created.EnsureSuccessStatusCode();
        await using var host = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.SharedProcess", TestSchemaBootstrapModules.Full, settings);
        await using var scope = host.CreateAsyncScope();
        var child = await SeedWorkflowAsync(shared, WorkflowId.New(), "Assigned intake step", "Account-scoped child", WorkflowLifecycleStatus.Active);
        var work = scope.ServiceProvider.GetRequiredService<ProcessAuthoringWorkspace>();
        const string key = "architecture-decision-governance";
        var baseline = await work.ReadAsync(ProcessWorkspaceShellScope.Global, new(key), CancellationToken.None);
        var content = baseline.Content with {
            Definition = new ProcessTemplateDefinitionDocument {
                Key = key, DisplayName = "Intake authorization", Summary = "A manual review", Criticality = "Low", OperatingMode = "Workflow",
                RoleUsages = [new() { Key = "review", RoleResourceKey = "review", DisplayName = "Review", PreferredExecutorKind = ProcessLaunchExecutorKinds.Workflow,
                    WorkflowBinding = new(new(child.WorkflowId), new CanDoItAll.Processes.Contracts.ProcessWorkflowVersionId(child.VersionId)), IsRequired = true }],
                Steps = [new() { Key = "intake", Title = "Intake", StepKind = nameof(ProcessStepKind.Start),
                        RoleAssignments = [new() { RoleKey = "review", ResponsibilityKind = "Responsible", IsRequired = true }] },
                    new() { Key = "finish", Order = 1, Title = "Complete intake", StepKind = nameof(ProcessStepKind.End), DependsOnStepKey = "intake",
                        RoleAssignments = [new() { RoleKey = "review", ResponsibilityKind = "Responsible", IsRequired = true }] }]
            }
        };
        var saved = await work.CommitAsync(baseline, Guid.NewGuid(), ProcessAuthoringCodec.Hash(ProcessAuthoringCodec.Write(content)),
            content, ProcessAuthoringLifecycle.Published, true, null, CancellationToken.None);
        Assert.Equal(ProcessAuthoringOutcome.Accepted, saved.Outcome);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var admins = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await using var members = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var admin = await SignInAsync(admins, shared, "admin", password);
        await admin.GotoAsync(shared.HttpsUrl + "/processes/workspace?definitionKey=" + key);
        try {
            await admin.GetByTestId("processes-definition-canvas").WaitForAsync(new() { Timeout = 12000 });
        } catch (TimeoutException error) {
            throw new InvalidOperationException(await admin.Locator("main").InnerTextAsync() + Environment.NewLine + shared.RedactedLogs(), error);
        }
        await admin.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").GetByTestId("open-account-access").ClickAsync();
        var dialog = admin.GetByTestId("account-access-dialog");
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Processes" }).ClickAsync();
        var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new(key));
        await SelectGrantAsync(dialog, id.Value, "Process");
        await dialog.GetByLabel("Edit", new() { Exact = true }).CheckAsync();
        await dialog.GetByLabel("Execute", new() { Exact = true }).CheckAsync();
        await dialog.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();
        var initial = await SignInAsync(members, shared, "process-owner", password);
        await initial.GotoAsync(shared.HttpsUrl + $"/processes/workspace?definitionId={id.Value:D}");
        await RightClickCanvasNodeAsync(initial);
        await initial.Locator(".cw-context-menu__action[data-action-id^='process-canvas:select:']").ClickAsync();
        await Assertions.Expect(initial.GetByTestId("processes-canvas-selection-window")).ToBeVisibleAsync();
        await initial.GetByTestId("shared-process-run").ClickAsync();
        await Assertions.Expect(initial.GetByTestId("shared-automation-catalog")).ToContainTextAsync("This operation requires current access");
        await Assertions.Expect(initial.GetByTestId("shared-process-result")).ToHaveCountAsync(0);
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Workflows" }).ClickAsync();
        await SelectGrantAsync(dialog, child.WorkflowId, "Workflow");
        await dialog.GetByLabel("Execute", new() { Exact = true }).CheckAsync();
        await dialog.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();
        await using var qualified = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var actor = await SignInAsync(qualified, shared, "process-owner", password);
        await actor.GotoAsync(shared.HttpsUrl + "/processes");
        var catalog = actor.GetByTestId("processes-definition-cards");
        await Assertions.Expect(catalog.GetByRole(AriaRole.Button, new() { Name = "Open editor for" })).ToHaveCountAsync(1);
        await catalog.GetByRole(AriaRole.Button, new() { Name = "Open editor for" }).ClickAsync();
        await actor.GetByTestId("shared-process-run").ClickAsync();
        await Assertions.Expect(actor.GetByTestId("shared-process-result")).ToContainTextAsync("Run ", new() { Timeout = 30000 });
        await actor.GetByTestId("processes-canvas-recompose").ClickAsync();
        await Assertions.Expect(actor.GetByTestId("processes-definition-canvas")).ToContainTextAsync("recomposed and committed", new() { Timeout = 15000 });
        await RightClickCanvasNodeAsync(actor);
        await actor.Locator(".cw-context-menu__action[data-action-id='process-canvas:settings']").ClickAsync();
        await Assertions.Expect(actor.GetByTestId("processes-node-settings")).ToBeVisibleAsync();
        var retained = await work.CatalogAsync(ProcessWorkspaceShellScope.Global, CancellationToken.None);
        Assert.Equal(ProcessAuthoringLifecycle.Draft, retained.Single(row => row.Address.DefinitionKey == key).Lifecycle);
        Assert.Equal(saved.Snapshot!.PublishedId, retained.Single(row => row.Address.DefinitionKey == key).PublishedId);
    }

    [Fact]
    public Task Assigned_agent_observes_only_the_callers_selected_project() => VerifyAssignedAgentAsync(false);

    [SharedWorkspaceFixtureFact(SharedWorkspaceFixtureFactAttribute.LiveModel, "1")]
    public Task Assigned_agent_observes_only_the_callers_selected_project_with_live_OpenAI() => VerifyAssignedAgentAsync(true);

    private static async Task VerifyAssignedAgentAsync(bool live) {
        var key = live ? Environment.GetEnvironmentVariable("OPENAI_API_KEY") : "synthetic-provider-credential";
        if (string.IsNullOrWhiteSpace(key)) {
            throw new InvalidOperationException("The requested live provider check requires a configured OpenAI key.");
        }
        var permitted = "Cedar-" + Guid.NewGuid().ToString("N")[..8];
        var withheld = "Birch-" + Guid.NewGuid().ToString("N")[..8];
        var requests = 0;
        var observedOnlyAuthorizedContent = false;
        var server = WebApplication.CreateBuilder();
        server.Logging.ClearProviders();
        server.WebHost.UseUrls("http://127.0.0.1:0");
        await using var probe = server.Build();
        probe.MapPost("/v1/chat/completions", async (HttpRequest request) => {
            Interlocked.Increment(ref requests);
            using var body = new StreamReader(request.Body);
            var content = await body.ReadToEndAsync();
            observedOnlyAuthorizedContent = content.Contains(permitted, StringComparison.Ordinal) && !content.Contains(withheld, StringComparison.Ordinal);
            return Results.Json(new { id = "chatcmpl-fixture", @object = "chat.completion", created = 1000, model = "gpt-4.1-mini",
                choices = new[] { new { index = 0, message = new { role = "assistant", content = permitted }, finish_reason = "stop" } },
                usage = new { prompt_tokens = 10, completion_tokens = 2, total_tokens = 12 } });
        });
        await probe.StartAsync();
        var address = probe.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedServiceSettings(shared);
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var adminToken = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(adminToken);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        using var create = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("operator", "Project analyst", password, true,
            [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.WriteAgents, ApiAccessScopeNames.ExecuteAgents]));
        create.EnsureSuccessStatusCode();
        var user = (await create.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        var mine = new Project { Name = permitted, Slug = "assigned" };
        var other = new Project { Name = withheld, Slug = "unassigned" };
        await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        db.AddRange(mine, other);
        await db.SaveChangesAsync();
        db.Add(new ProjectMembership { ProjectId = mine.Id, LifetimeId = mine.LifetimeId, AccountId = user.Id, Role = ProjectMemberRole.Reader });
        await db.SaveChangesAsync();
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.SharedProjectAssistant", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var secret = await scope.ServiceProvider.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Shared assistant test credential", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var provider = await catalog.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = "Shared assistant", Kind = ProviderKind.OpenAi, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = live ? "https://api.openai.com/v1" : address + "/v1", ApiKeyEnvironmentVariable = $"secret:{secret.Value:D}",
            DefaultModel = "gpt-4.1-mini", SuggestedModels = ["gpt-4.1-mini"], IsEnabled = true,
            ModelPrices = [new() { Model = "gpt-4.1-mini", TariffKind = ProviderTariffKind.Unspecified }]
        });
        var agent = await catalog.SaveAgentAsync(new AgentEditorModel {
            Name = "Portfolio assistant", Instructions = "Answer questions about the selected project from supplied data.",
            Status = AgentLifecycleStatus.Active, ProviderProfileId = provider, Model = "gpt-4.1-mini",
            ProjectStructureAccess = new() { CanRead = true, AllowAllProjects = true }
        });
        var reviewer = await catalog.SaveAgentAsync(new AgentEditorModel {
            Name = "Review assistant", Instructions = "Review the supplied task.", ProviderProfileId = provider, Model = "gpt-4.1-mini",
            Status = AgentLifecycleStatus.Active, ProjectStructureAccess = new() { CanRead = false }
        });
        var team = await catalog.SaveAgentTeamAsync(new AgentTeamEditorModel { Name = "Review desk", AgentIds = [agent, reviewer] });
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var adminContext = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var admin = await SignInAsync(adminContext, shared, "admin", password);
        await admin.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").Filter(new() { HasText = "Project analyst" }).GetByTestId("open-account-access").ClickAsync();
        var dialog = admin.GetByTestId("account-access-dialog");
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Agents" }).ClickAsync();
        await dialog.GetByTestId($"grant-team-{team:D}").ClickAsync();
        var all = dialog.GetByTestId("select-all-resources");
        await Assertions.Expect(all).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"Select all \(2\)"));
        await all.ClickAsync();
        await Assertions.Expect(dialog.GetByText("Add access to 2 resources")).ToBeVisibleAsync();
        await Assertions.Expect(dialog.GetByText("Review assistant · This agent cannot read project structure.", new() { Exact = false })).ToBeVisibleAsync();
        var read = dialog.GetByLabel("Read", new() { Exact = true });
        await read.CheckAsync();
        if (!live) {
            var changedTeam = await catalog.GetAgentTeamEditorAsync(team);
            changedTeam.AgentIds = [reviewer];
            await catalog.SaveAgentTeamAsync(changedTeam);
            await dialog.GetByTestId("save-account-access").ClickAsync();
            await Assertions.Expect(dialog.GetByText("Access changed. Reload the current permissions before saving.")).ToBeVisibleAsync();
            await Assertions.Expect(dialog.GetByTestId("save-account-access")).ToBeDisabledAsync();
            var restored = await catalog.GetAgentTeamEditorAsync(team);
            restored.AgentIds = [agent, reviewer];
            await catalog.SaveAgentTeamAsync(restored);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Reload access" }).ClickAsync();
            await dialog.GetByTestId($"grant-team-{team:D}").ClickAsync();
            await Assertions.Expect(all).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"Select all \(2\)"));
            await dialog.GetByLabel("Include Portfolio assistant").CheckAsync();
            await Assertions.Expect(read).Not.ToBeCheckedAsync();
            await dialog.GetByLabel("Include Review assistant").CheckAsync();
            await Assertions.Expect(dialog.GetByText("Add access to 2 resources")).ToBeVisibleAsync();
            await read.CheckAsync();
        }
        await dialog.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();
        await SelectGrantAsync(dialog, agent, "Agent");
        await Assertions.Expect(dialog.GetByLabel("Read", new() { Exact = true })).ToBeCheckedAsync();
        await dialog.GetByLabel("Edit", new() { Exact = true }).CheckAsync();
        await dialog.GetByLabel("Execute", new() { Exact = true }).CheckAsync();
        await dialog.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();
        using var userLogin = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest(user.UserName, password));
        userLogin.EnsureSuccessStatusCode();
        var token = (await userLogin.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(token);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        string Route(Project project) => $"/api/team/projects/{project.Id:D}/{project.LifetimeId:D}/assistants/{agent:D}";
        using var denied = await shared.Client.PostAsJsonAsync(Route(other), new { Question = "What is this project's name?" });
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal(0, Volatile.Read(ref requests));
        await using var memberContext = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await SignInAsync(memberContext, shared, user.UserName, password);
        await page.GotoAsync(shared.HttpsUrl + "/agents");
        await Assertions.Expect(page.GetByTestId("agents-catalog-card")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("agents-catalog-new")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("agents-team-tree")).ToContainTextAsync("Review desk");
        var search = page.GetByTestId("agents-catalog-search");
        await search.FillAsync("Portfolio");
        await Assertions.Expect(page.GetByTestId("agents-catalog-card")).ToHaveCountAsync(1);
        await page.GetByTestId("assigned-agent-edit").ClickAsync();
        var identity = page.GetByTestId("assigned-agent-editor");
        await Assertions.Expect(identity).ToContainTextAsync(permitted);
        await Assertions.Expect(identity).Not.ToContainTextAsync(withheld);
        var before = await catalog.GetAgentEditorAsync(agent);
        await identity.GetByTestId("assigned-agent-summary").FillAsync("Updated shared summary");
        await identity.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(identity).ToHaveCountAsync(0);
        var edited = await catalog.GetAgentEditorAsync(agent);
        Assert.Equal("Updated shared summary", edited.Summary);
        Assert.Equal(before.Instructions, edited.Instructions);
        Assert.Equal(before.ConfigurationJson, edited.ConfigurationJson);
        await page.GetByRole(AriaRole.Button, new() { Name = "Ask about a project" }).ClickAsync();
        var projectSelector = page.GetByLabel("Agent project");
        await Assertions.Expect(projectSelector).Not.ToContainTextAsync(withheld);
        await projectSelector.SelectOptionAsync(mine.Id.ToString("D"));
        await page.GetByLabel("Project question").FillAsync("Return just the name of the selected project.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ask agent", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("shared-agent-answer")).ToContainTextAsync(permitted, new() { Timeout = 90000 });
        if (!live) {
            Assert.True(observedOnlyAuthorizedContent);
            Assert.Equal(1, Volatile.Read(ref requests));
        }
        db.Remove(await db.Set<ProjectMembership>().SingleAsync(member => member.ProjectId == mine.Id));
        await db.SaveChangesAsync();
        using var revoked = await shared.Client.PostAsJsonAsync(Route(mine), new { Question = "What is this project's name?" });
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        await Assertions.Expect(page.GetByTestId("shared-agent-answer")).ToHaveCountAsync(0, new() { Timeout = 20000 });
        if (!live) { Assert.Equal(1, Volatile.Read(ref requests)); }
    }
}
