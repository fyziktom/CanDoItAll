using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Application;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Shared_admin_opening_an_unpinned_process_editor_can_use_the_resolved_definition() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        await host.StartAsync(password, overrides: SharedServiceSettings(host), readinessPath: "/health");
        await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var project = new Project { Name = "Process test", Slug = "process-test", CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow };
        db.Add(project);
        await db.SaveChangesAsync();
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var admins = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var admin = await SignInAsync(admins, host, "admin", password);
        foreach (var path in new[] { $"/projects/{project.Id:D}/processes/workspace", "/processes/workspace" }) {
            await admin.GotoAsync(host.HttpsUrl + path);
            await admin.WaitForURLAsync("**/processes/workspace?definitionKey=*");
            await Assertions.Expect(admin.GetByTestId("processes-definition-canvas")).ToBeVisibleAsync(new() { Timeout = 30000 });
            await admin.GetByTestId("processes-detail-tab-roles").ClickAsync();
            await admin.GetByTestId("processes-detail-panel-roles").WaitForAsync();
            await Assertions.Expect(admin.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
        }
    }

    private static async Task RightClickCanvasNodeAsync(IPage page, string? nodeId = null) {
        const string findPoint = """
            probe => {
                const host = document.querySelector('.cw-canvas-host');
                const state = host?.__canvasWorkbenchState;
                if (!state?.surface?.nodes?.length) return null;
                const key = probe.id || state.surface.nodes[0].id;
                const point = key && window.CanDoItAll?.canvasWorkbenchModule?.findSceneHotZoneCenter(state, {nodeId: key, zone: 'node-body'});
                if (!point || !host.getClientRects().length) return null;
                const bounds = host.getBoundingClientRect();
                const last = probe.last;
                probe.last = { state, key, x: point.x, y: point.y, width: point.width, left: bounds.left, top: bounds.top };
                if (!last || Object.keys(last).some(k => last[k] !== probe.last[k])) return null;
                for (const fraction of [0, -0.25, 0.25]) {
                    const sceneX = point.x + fraction * point.width;
                    const x = bounds.left + sceneX, y = bounds.top + point.y;
                    const visible = document.elementFromPoint(x, y);
                    if (visible && host.contains(visible) && state.sceneHitRegistry?.find(sceneX, point.y)?.nodeId === key) return [x, y];
                }
                return null;
            }
            """;
        await using var probe = await page.EvaluateHandleAsync("id => ({ id })", nodeId);
        await using var position = await page.WaitForFunctionAsync(findPoint, probe);
        var point = await position.JsonValueAsync<float[]>();
        await page.Mouse.ClickAsync(point[0], point[1], new() { Button = MouseButton.Right });
    }

    [Fact]
    public async Task Workforce_manager_delegates_only_own_project_sections_and_approved_files() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedServiceSettings(host);
        await host.StartAsync(password, overrides: settings, readinessPath: "/health");
        await using var fixture = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.SharedFeatures", TestSchemaBootstrapModules.Full, settings);
        await using var scope = fixture.CreateAsyncScope();
        using var auth = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        auth.EnsureSuccessStatusCode();
        var token = (await auth.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        host.ProtectSecrets(token);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        foreach (var name in new[] { "lead", "contributor" }) {
            var scopes = new List<string> { ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects };
            if (name == "lead") { scopes.Add(ApiAccessScopeNames.DelegateWorkspaceAccess); }
            using var added = await host.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(name, name, password, true, scopes));
            added.EnsureSuccessStatusCode();
        }
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var admins = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await using var leads = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var admin = await SignInAsync(admins, host, "admin", password);
        await OpenPageAsync(admin, "Project access");
        foreach (var name in new[] { "Another department", "Shared engineering" }) {
            await CreateFromProjectAccessAsync(admin, name);
            await Assertions.Expect(admin.GetByRole(AriaRole.Button, new() { Name = name, Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(admin.GetByTestId("projects-editor-modal")).ToHaveCountAsync(0);
        }
        var (project, _) = await SeedTaskAsync(host);
        await SeedAttachmentAsync(host, project.Id, scope.ServiceProvider, "lead-view.txt");
        await SeedAttachmentAsync(host, project.Id, scope.ServiceProvider, "private-file.txt");
        await admin.GotoAsync(host.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").Filter(new() { HasText = "lead" }).GetByTestId("open-account-access").ClickAsync();
        var grant = admin.GetByTestId("account-access-dialog");
        await SelectGrantAsync(grant, project.Id);
        await grant.GetByLabel("Project role").SelectOptionAsync("Manager");
        await grant.GetByLabel("View Gantt schedule").CheckAsync();
        await GrantAndWaitAsync(grant);
        await grant.GetByRole(AriaRole.Button, new() { Name = "File permissions" }).ClickAsync();
        await grant.GetByLabel("lead-view.txt", new() { Exact = true }).CheckAsync();
        await Assertions.Expect(grant.GetByText("Access updated.")).ToBeVisibleAsync();
        var lead = await SignInAsync(leads, host, "lead", password);
        await lead.GotoAsync(host.HttpsUrl + "/crm-hr/workforce");
        await lead.GetByTestId("workforce-account-directory").GetByTestId("open-account-access").ClickAsync();
        var assignment = lead.GetByTestId("account-access-dialog");
        var projects = assignment.GetByTestId("access-choices-Project");
        await Assertions.Expect(projects.GetByText("Another department")).ToHaveCountAsync(0);
        await SelectGrantAsync(assignment, project.Id);
        await assignment.GetByLabel("Project role").SelectOptionAsync("Editor");
        await Assertions.Expect(assignment.GetByLabel("View manager summary")).ToBeDisabledAsync();
        await Assertions.Expect(assignment.GetByLabel("Edit Gantt schedule")).ToBeDisabledAsync();
        await assignment.GetByLabel("View Gantt schedule").CheckAsync();
        await GrantAndWaitAsync(assignment);
        await assignment.GetByRole(AriaRole.Button, new() { Name = "File permissions" }).ClickAsync();
        await Assertions.Expect(assignment.GetByLabel("private-file.txt", new() { Exact = true })).ToHaveCountAsync(0);
        await assignment.GetByLabel("lead-view.txt", new() { Exact = true }).CheckAsync();
        await Assertions.Expect(assignment.GetByText("Access updated.")).ToBeVisibleAsync();
        await grant.GetByLabel("Browse and download project files").UncheckAsync();
        await GrantAndWaitAsync(grant);
        await assignment.GetByRole(AriaRole.Button, new() { Name = "File permissions" }).ClickAsync();
        await Assertions.Expect(assignment.GetByText("Your permissions do not allow this assignment.")).ToBeVisibleAsync();

        var second = await admins.NewPageAsync();
        await second.GotoAsync(host.HttpsUrl + "/settings?tab=api-access");
        await second.GetByTestId("api-user-card").Filter(new() { HasText = "contributor" }).GetByTestId("open-account-access").ClickAsync();
        var concurrent = second.GetByTestId("account-access-dialog");
        await SelectGrantAsync(concurrent, project.Id);
        await concurrent.GetByLabel("View manager summary").CheckAsync();
        await GrantAndWaitAsync(concurrent);
        await assignment.GetByLabel("View Gantt schedule").UncheckAsync();
        await assignment.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(assignment.GetByText("Access changed. Reload the current permissions before saving.")).ToBeVisibleAsync();
        await Assertions.Expect(assignment.GetByTestId("save-account-access")).ToBeDisabledAsync();
        await assignment.GetByRole(AriaRole.Button, new() { Name = "Reload access" }).ClickAsync();
        await Assertions.Expect(projects.GetByTestId($"grant-choice-{project.Id:D}")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(assignment.GetByLabel("View Gantt schedule")).ToBeCheckedAsync();
        await Assertions.Expect(assignment.GetByLabel("View manager summary")).ToBeCheckedAsync();
    }

    private static async Task GrantAndWaitAsync(ILocator dialog) {
        await dialog.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(dialog.GetByText("Access updated.", new() { Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Project_features_control_real_context_actions_native_schedule_summary_and_attachment_access() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        using var scanner = new TransferScannerFixture();
        var settings = SharedServiceSettings(host);
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await host.StartAsync(password, overrides: settings, readinessPath: "/health");
        await using var fixture = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.SharedFeatures", TestSchemaBootstrapModules.Full, settings);
        await using var scope = fixture.CreateAsyncScope();
        using var login = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        host.ProtectSecrets(token);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var creation = await host.Client.PostAsJsonAsync("/api/access/users",
            new ApiUserCreateRequest("planner", "Project planner", password, true, [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects,
                ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.ReadProcesses]));
        creation.EnsureSuccessStatusCode();
        host.Client.DefaultRequestHeaders.Authorization = null;
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1680, Height = 1000 } };
        await using var admins = await browser.NewContextAsync(desktop);
        await using var authors = await browser.NewContextAsync(desktop);
        var admin = await SignInAsync(admins, host, "admin", password);
        await OpenPageAsync(admin, "Project access");
        await CreateFromProjectAccessAsync(admin, "Shared engineering");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Shared engineering", Exact = true }).ClickAsync();
        var (project, personId) = await SeedTaskAsync(host);
        var planner = (await creation.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        await using (var crm = new CrmHrDbContext(new DbContextOptionsBuilder<CrmHrDbContext>()
                .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options)) {
            crm.Add(new ProjectAssigneeNameGrant { ProjectId = project.Id, LifetimeId = project.LifetimeId, AccountId = planner.Id, PartyId = personId });
            await crm.SaveChangesAsync();
        }
        var sharedFlow = await SeedWorkflowAsync(host, WorkflowId.New(), "Visible procedure", "Available to the planner", WorkflowLifecycleStatus.Active);
        await SeedWorkflowAsync(host, WorkflowId.New(), "Hidden procedure", "Unassigned", WorkflowLifecycleStatus.Active);
        var processId = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new("architecture-decision-governance")).Value;
        var file = await SeedAttachmentAsync(host, project.Id, scope.ServiceProvider);
        var grant = admin.GetByTestId("account-access-dialog");
        await admin.GotoAsync(host.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").Filter(new() { HasText = "planner" }).GetByTestId("open-account-access").ClickAsync();
        foreach (var target in new[] { (Kind: "Workflow", Id: sharedFlow.WorkflowId), (Kind: "Process", Id: processId) }) {
            var tab = target.Kind == "Workflow" ? "Workflows" : "Processes";
            await grant.GetByRole(AriaRole.Tab, new() { Name = tab }).ClickAsync();
            await SelectGrantAsync(grant, target.Id, target.Kind);
            await grant.GetByLabel("Read", new() { Exact = true }).CheckAsync();
            await GrantAndWaitAsync(grant);
        }
        await grant.GetByRole(AriaRole.Tab, new() { Name = "Projects" }).ClickAsync();
        await SelectGrantAsync(grant, project.Id);
        await grant.GetByLabel("Project role").SelectOptionAsync("Editor");
        var scheduleRead = grant.GetByLabel("View Gantt schedule");
        var scheduleWrite = grant.GetByLabel("Edit Gantt schedule");
        var files = grant.GetByLabel("Browse and download project files");
        var summary = grant.GetByLabel("View manager summary");
        await summary.CheckAsync();
        await GrantAndWaitAsync(grant);

        var author = await SignInAsync(authors, host, "planner", password);
        Assert.Equal(404, (await authors.APIRequest.GetAsync(host.HttpsUrl + $"/projects/{project.Id:D}/processes/live")).Status);
        await author.GotoAsync(host.HttpsUrl + "/projects");
        var card = author.GetByTestId("project-card").Filter(new() { HasText = "Shared engineering" });
        await Assertions.Expect(card).ToBeVisibleAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Open Gantt tab" })).ToHaveCountAsync(0);
        await card.GetByTestId("project-card-structure-button").ClickAsync();
        await author.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        var ganttTab = author.GetByRole(AriaRole.Tab, new() { Name = "Gantt" });
        var summaryTab = author.GetByRole(AriaRole.Tab, new() { Name = "Manager Summary" });
        var canvasTab = author.GetByRole(AriaRole.Tab, new() { Name = "Canvas" });
        await Assertions.Expect(ganttTab).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByTestId("project-structure-files-toggle")).ToBeVisibleAsync();
        await author.GetByTestId("project-structure-object-index-toggle").ClickAsync();
        var editIndex = author.GetByTestId("project-structure-object-index-window");
        await editIndex.GetByRole(AriaRole.Searchbox).FillAsync("Review proposal");
        await Assertions.Expect(editIndex.GetByRole(AriaRole.Treeitem)).ToHaveCountAsync(1);
        await editIndex.GetByTestId("project-structure-outline-node-review").ClickAsync(new() { Button = MouseButton.Right });
        await Assertions.Expect(author.GetByTestId("project-structure-outline-context-action-edit")).ToBeVisibleAsync();
        await author.GetByTestId("project-structure-outline-context-action-edit").ClickAsync();
        var taskEditor = author.GetByTestId("project-structure-task-edit-dialog");
        await Assertions.Expect(author.GetByTestId("project-structure-task-create-title")).ToHaveValueAsync("Review proposal");
        await Assertions.Expect(taskEditor).ToBeVisibleAsync();
        await author.Keyboard.PressAsync("Escape");
        await Assertions.Expect(taskEditor).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await author.GetByTestId("project-structure-object-index-toggle").ClickAsync();
        await Assertions.Expect(editIndex).ToHaveCountAsync(0);
        await summaryTab.ClickAsync();
        var scopes = author.GetByTestId("manager-summary-project-scope");
        await Assertions.Expect(scopes.Locator("option")).ToHaveCountAsync(1);
        await author.GetByTestId("manager-summary-load").ClickAsync();
        await Assertions.Expect(author.GetByTestId("manager-summary-metrics")).ToBeVisibleAsync(new() { Timeout = 20000 });
        await canvasTab.ClickAsync();
        await RightClickCanvasNodeAsync(author, "review");
        var progressSummary = author.Locator(".cw-context-menu__action[data-action-id='summary']");
        await progressSummary.ClickAsync();
        var progressDialog = author.GetByTestId("content-progress-summary");
        await Assertions.Expect(progressDialog).ToContainTextAsync("Review proposal");
        await Assertions.Expect(progressDialog.GetByRole(AriaRole.Button, new() { Name = "Export XLSX" })).ToBeEnabledAsync();
        await Assertions.Expect(progressDialog.GetByRole(AriaRole.Button, new() { Name = "Export Gantt" })).ToBeDisabledAsync();
        var rowStatus = progressDialog.Locator("select").First;
        await rowStatus.SelectOptionAsync("Review");
        await Assertions.Expect(progressDialog).ToContainTextAsync("The original summary status was saved.", new() { Timeout = 15000 });
        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var updated = await work.Set<ProjectObjectRecord>().AsNoTracking().SingleAsync(row => row.ProjectId == project.Id && row.NodeKey == "review");
        Assert.Equal("Review", updated.Status);
        Assert.Equal("PRIVATE node notes", updated.Notes);
        await progressDialog.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync();
        await author.ReloadAsync();
        await RightClickCanvasNodeAsync(author, "review");
        await progressSummary.ClickAsync();
        await Assertions.Expect(rowStatus).ToHaveValueAsync("Review");
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25))) {
            var scan = scanner.ScanGeneratedFileAsync(deadline.Token);
            await progressDialog.GetByRole(AriaRole.Button, new() { Name = "Export XLSX" }).ClickAsync();
            await Assertions.Expect(progressDialog).ToContainTextAsync("Review proposal progress workbook was saved (", new() { Timeout = 20000 });
            var workbook = await work.Set<ProjectObjectRecord>().AsNoTracking().SingleAsync(row => row.ProjectId == project.Id &&
                row.Title == "Review proposal progress workbook" && row.ObjectType == ProjectObjectType.File);
            var download = await authors.APIRequest.GetAsync($"{host.HttpsUrl}/team/attachments/{project.Id:D}/{project.LifetimeId:D}/{workbook.Id:D}");
            Assert.Equal(200, download.Status);
            Assert.Equal(await scan, Convert.ToHexString(SHA256.HashData(await download.BodyAsync())));
        }
        await progressDialog.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync();
        await Assertions.Expect(progressDialog).ToHaveCountAsync(0);
        await RightClickCanvasNodeAsync(author, "review");
        await Assertions.Expect(author.GetByText("Selection 1", new() { Exact = true })).ToBeVisibleAsync();
        await author.Locator(".cw-context-menu__action[data-action-id='priority']").HoverAsync();
        await Assertions.Expect(author.Locator(".cw-context-menu__action[data-action-id='priority:1']")).ToBeVisibleAsync();
        await author.Locator(".cw-context-menu__action[data-action-id='edit']").ClickAsync();
        await author.GetByTestId("project-structure-task-create-title").FillAsync("Reviewed task");
        await author.GetByTestId("project-structure-task-create-submit").ClickAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-task-create-title")).ToBeHiddenAsync();
        await author.ReloadAsync();
        await RightClickCanvasNodeAsync(author, "review");
        await author.Locator(".cw-context-menu__action[data-action-id='edit']").ClickAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-task-create-title")).ToHaveValueAsync("Reviewed task");
        await Assertions.Expect(taskEditor).ToBeVisibleAsync();
        await author.Keyboard.PressAsync("Escape");
        await Assertions.Expect(taskEditor).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);

        await author.GetByTestId("project-structure-toolbox-toggle").ClickAsync();
        await author.GetByTestId("project-structure-toolbox-group-work").ClickAsync();
        await author.GetByTestId("project-structure-toolbox-add-work-task").ClickAsync();
        await author.GetByTestId("project-structure-task-create-title").FillAsync("Review attachment list");
        await author.GetByTestId("project-structure-task-steps").GetByRole(AriaRole.Button, new() { Name = "Assignment" }).ClickAsync();
        var picker = author.GetByTestId("project-structure-task-create-assignee-picker");
        await Assertions.Expect(picker).ToContainTextAsync("Pat Assigned");
        await Assertions.Expect(picker).Not.ToContainTextAsync("PRIVATE");
        await author.GetByTestId($"project-structure-task-create-assignee-person-{personId:N}").ClickAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-task-create-resource-cost").GetByRole(AriaRole.Button)).ToBeDisabledAsync();
        await author.GetByTestId("project-structure-task-create-submit").ClickAsync();
        var createDialog = author.GetByTestId("project-structure-task-create-dialog");
        try {
            await Assertions.Expect(createDialog).ToBeHiddenAsync(new() { Timeout = 15000 });
        } catch (PlaywrightException error) {
            throw new InvalidOperationException(await createDialog.InnerTextAsync() + Environment.NewLine + host.RedactedLogs(), error);
        }
        var child = await work.Set<ProjectObjectRecord>().AsNoTracking().SingleAsync(row => row.ProjectId == project.Id && row.Title == "Review attachment list");
        await author.GetByTestId("project-structure-toolbox-toggle").ClickAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-toolbox-window")).ToBeHiddenAsync();
        await author.WaitForFunctionAsync("""
            id => {
                const state = document.querySelector('.cw-canvas-host')?.__canvasWorkbenchState;
                return state?.ui?.windowStates?.['project-structure.toolbox']?.isVisible === false &&
                    state.surface.nodes.some(n => n.id === id);
            }
            """, child.NodeKey);
        await RightClickCanvasNodeAsync(author, "review");
        await author.Locator(".cw-context-menu__action[data-action-id='priority']").HoverAsync();
        await author.Locator(".cw-context-menu__action[data-action-id='priority:1']").ClickAsync();
        await author.WaitForFunctionAsync("() => document.querySelector('.cw-canvas-host')?.__canvasWorkbenchState?.surface?.nodes?.find(n => n.id === 'review')?.priority === 1");
        Assert.Equal(1, await work.Set<ProjectObjectRecord>().Where(row => row.ProjectId == project.Id && row.NodeKey == "review").Select(row => row.Priority).SingleAsync());

        Assert.True(await work.Set<ProjectWorkAssignmentRecord>().AsNoTracking().AnyAsync(row => row.ProjectId == project.Id &&
            row.NodeKey == child.NodeKey && row.PartyId == personId && row.ProjectLifetimeId == project.LifetimeId));
        await VerifyAutomationLinksAsync(author, host, project.Id, sharedFlow.WorkflowId, processId);
        await scheduleRead.CheckAsync();
        await GrantAndWaitAsync(grant);
        await ganttTab.ClickAsync(new() { Timeout = 20000 });
        var addTask = author.GetByTestId("project-structure-gantt-add-task");
        await Assertions.Expect(addTask).ToBeDisabledAsync();
        var calendar = await authors.NewPageAsync();
        await calendar.GotoAsync(host.HttpsUrl + "/projects");
        await calendar.GetByTestId("project-card").GetByRole(AriaRole.Button, new() { Name = "Open calendar" }).ClickAsync();
        await Assertions.Expect(calendar.GetByText("Selected event", new() { Exact = true })).ToBeVisibleAsync();
        await scheduleWrite.CheckAsync();
        await GrantAndWaitAsync(grant);
        await Assertions.Expect(addTask).ToBeEnabledAsync(new() { Timeout = 20000 });
        await addTask.ClickAsync();
        await author.GetByTestId("project-structure-gantt-task-title").FillAsync("Scheduled from the project");
        var ganttPicker = author.GetByTestId("project-structure-gantt-task-resource-picker");
        await Assertions.Expect(ganttPicker).ToContainTextAsync("Pat Assigned");
        await Assertions.Expect(ganttPicker).Not.ToContainTextAsync("PRIVATE");
        await author.GetByTestId($"project-structure-gantt-task-resource-person-{personId:N}").ClickAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-gantt-task-resource-cost").GetByRole(AriaRole.Button)).ToBeDisabledAsync();
        await author.GetByTestId("project-structure-gantt-task-submit").ClickAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-gantt-task-title")).ToBeHiddenAsync(new() { Timeout = 20000 });
        var scheduledTask = await work.Set<ProjectObjectRecord>().AsNoTracking().SingleAsync(row =>
            row.ProjectId == project.Id && row.Title == "Scheduled from the project");
        Assert.True(await work.Set<ProjectWorkAssignmentRecord>().AsNoTracking().AnyAsync(row => row.ProjectId == project.Id &&
            row.NodeKey == scheduledTask.NodeKey && row.PartyId == personId && row.ProjectLifetimeId == project.LifetimeId));
        var chart = author.GetByTestId("project-structure-gantt-chart");
        await chart.GetByRole(AriaRole.Button, new() { Name = "Scheduled from the project", Exact = true }).ClickAsync();
        var title = chart.GetByLabel("Edit title for Scheduled from the project");
        await title.FillAsync("Ready for scheduling");
        await title.PressAsync("Enter");
        await Assertions.Expect(chart.GetByRole(AriaRole.Button, new() { Name = "Ready for scheduling", Exact = true })).ToBeVisibleAsync();
        Assert.True(await work.Set<ProjectObjectRecord>().AnyAsync(row => row.ProjectId == project.Id && row.Title == "Ready for scheduling"));

        await addTask.ClickAsync();
        await author.GetByTestId("project-structure-gantt-task-title").FillAsync("Uncommitted after downgrade");
        await scheduleWrite.UncheckAsync();
        await GrantAndWaitAsync(grant);
        await Assertions.Expect(author.GetByTestId("project-structure-gantt-task-dialog")).ToBeHiddenAsync(new() { Timeout = 20000 });
        await Assertions.Expect(addTask).ToBeDisabledAsync();
        Assert.False(await work.Set<ProjectObjectRecord>().AnyAsync(row => row.ProjectId == project.Id && row.Title == "Uncommitted after downgrade"));

        var link = host.HttpsUrl + $"/team/attachments/{project.Id:D}/{project.LifetimeId:D}/{file.Id:D}";
        await grant.GetByRole(AriaRole.Button, new() { Name = "File permissions" }).ClickAsync();
        var attachment = grant.GetByLabel("budget.txt", new() { Exact = true });
        await attachment.CheckAsync();
        await Assertions.Expect(grant.GetByText("Access updated.")).ToBeVisibleAsync();
        Assert.Equal(200, (await authors.APIRequest.GetAsync(link)).Status);
        await files.UncheckAsync();
        await summary.UncheckAsync();
        await scheduleRead.UncheckAsync();
        await grant.GetByLabel("Edit project structure").UncheckAsync();
        await GrantAndWaitAsync(grant);
        Assert.Equal(404, (await authors.APIRequest.GetAsync(link)).Status);
        await Assertions.Expect(calendar.GetByText("Project unavailable", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Assertions.Expect(ganttTab).ToHaveCountAsync(0, new() { Timeout = 20000 });
        await Assertions.Expect(summaryTab).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByTestId("project-structure-files-toggle")).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByTestId("project-structure-object-index-toggle")).ToBeVisibleAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-toolbox-toggle")).ToHaveCountAsync(0);
        await RightClickCanvasNodeAsync(author, "review");
        await Assertions.Expect(author.Locator(".cw-context-menu__action[data-action-id='edit']")).ToHaveCountAsync(0);
        await Assertions.Expect(progressSummary).ToHaveCountAsync(0);
        await author.Keyboard.PressAsync("Escape");
        await Assertions.Expect(author.GetByTestId("project-structure-task-create-submit")).ToHaveCountAsync(0);
        await author.GetByTestId("project-structure-object-index-toggle").ClickAsync();
        var index = author.GetByTestId("project-structure-object-index-window");
        await index.GetByRole(AriaRole.Searchbox).FillAsync("budget");
        await Assertions.Expect(index.GetByTestId("project-structure-object-index-empty")).ToBeVisibleAsync();
        await index.GetByRole(AriaRole.Searchbox).FillAsync("Reviewed task");
        var item = index.GetByTestId("project-structure-outline-node-review");
        await item.ClickAsync(new() { Button = MouseButton.Right });
        await Assertions.Expect(author.GetByTestId("project-structure-outline-context-action-edit")).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByTestId("project-structure-task-create-submit")).ToHaveCountAsync(0);
    }

    private static async Task VerifyAutomationLinksAsync(IPage page, ApiAccessProductionHost host, Guid projectId, Guid workflow, Guid process) {
        await RightClickCanvasNodeAsync(page, "review");
        await page.Locator(".cw-context-menu__action[data-action-id='add-workflow']").ClickAsync();
        var add = page.GetByTestId("project-structure-workflow-add-dialog");
        await Assertions.Expect(add).ToContainTextAsync("Visible procedure");
        await Assertions.Expect(add).Not.ToContainTextAsync("Hidden procedure");
        var beforeLink = await page.EvaluateAsync<int>("() => document.querySelector('.cw-canvas-host').__canvasWorkbenchState.surface.nodes.length");
        await add.GetByTestId("project-structure-workflow-add-submit").ClickAsync();
        await Assertions.Expect(add).ToHaveCountAsync(0);
        await page.WaitForFunctionAsync("""
            previous => {
                const state = document.querySelector('.cw-canvas-host')?.__canvasWorkbenchState;
                return state?.surface?.nodes?.length > previous && state.surface.nodes.some(n => n.id === 'review');
            }
            """, beforeLink);
        await RightClickCanvasNodeAsync(page, "review");
        await page.Locator(".cw-context-menu__action[data-action-id='add-process']").ClickAsync();
        var link = page.GetByTestId("project-structure-process-link-dialog");
        await Assertions.Expect(link.GetByTestId($"project-structure-process-link-option-{process:N}")).ToBeVisibleAsync();
        await link.GetByTestId("project-structure-process-link-submit").ClickAsync();
        await Assertions.Expect(link).ToHaveCountAsync(0);
        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        Assert.True(await work.Set<ProjectNodeBindingRecord>().AnyAsync(binding => binding.ExternalArtifactId == workflow));
        var definitions = await page.Context.NewPageAsync();
        await definitions.GotoAsync(host.HttpsUrl + $"/projects/{projectId:D}/structure");
        await definitions.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        await definitions.GetByTestId("project-structure-object-index-toggle").ClickAsync();
        var index = definitions.GetByTestId("project-structure-object-index-window");
        await index.GetByTestId($"project-structure-outline-node-process-definition-{process:D}").ClickAsync(new() { Button = MouseButton.Right });
        await definitions.GetByTestId("project-structure-outline-context-action-command-open").ClickAsync();
        await definitions.WaitForURLAsync(host.HttpsUrl + $"/projects/{projectId:D}/processes/workspace?definitionId={process:D}");
        await Assertions.Expect(definitions.GetByTestId("processes-definition-canvas")).ToBeVisibleAsync();
        await Assertions.Expect(definitions.GetByTestId("process-current-definition")).ToBeVisibleAsync();
        await definitions.GotoAsync(host.HttpsUrl + $"/projects/{projectId:D}/processes");
        var cards = definitions.GetByTestId("processes-definition-cards");
        await Assertions.Expect(cards.GetByRole(AriaRole.Button, new() { Name = "Open workspace" })).ToHaveCountAsync(1);
        await cards.GetByRole(AriaRole.Button, new() { Name = "Open workspace" }).ClickAsync();
        await Assertions.Expect(definitions.GetByTestId("processes-definition-canvas")).ToBeVisibleAsync();
        await Assertions.Expect(definitions.GetByTestId("shared-process-run")).ToHaveCountAsync(0);
        await definitions.GetByTestId("process-current-definition").ClickAsync();
        await definitions.WaitForURLAsync(host.HttpsUrl + "/processes/workspace?definitionKey=*");
        await Assertions.Expect(definitions.GetByTestId("processes-definition-canvas")).ToBeVisibleAsync();
        await Assertions.Expect(definitions.GetByTestId("process-current-definition")).ToHaveCountAsync(0);
        await Assertions.Expect(definitions.GetByTestId("shared-process-run")).ToHaveCountAsync(0);
        await definitions.CloseAsync();
    }
}
