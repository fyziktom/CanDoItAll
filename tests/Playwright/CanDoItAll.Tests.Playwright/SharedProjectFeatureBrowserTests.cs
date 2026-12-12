using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static async Task RightClickCanvasNodeAsync(IPage page, string? nodeId = null) {
        const string findPoint = """
            id => {
                const host = document.querySelector('.cw-canvas-host');
                const state = host?.__canvasWorkbenchState;
                if (!state?.surface?.nodes?.length) return null;
                const key = id || state.surface.nodes[0].id;
                const point = key && window.CanDoItAll?.canvasWorkbenchModule?.findSceneHotZoneCenter(state, {nodeId: key, zone: 'node-body'});
                if (!point || !host.getClientRects().length) return null;
                const bounds = host.getBoundingClientRect();
                for (const fraction of [0, -0.25, 0.25]) {
                    const sceneX = point.x + fraction * point.width;
                    const x = bounds.left + sceneX, y = bounds.top + point.y;
                    const visible = document.elementFromPoint(x, y);
                    if (visible && host.contains(visible) && state.sceneHitRegistry?.find(sceneX, point.y)?.nodeId === key) return [x, y];
                }
                return null;
            }
            """;
        await using var position = await page.WaitForFunctionAsync(findPoint, nodeId);
        var point = await position.JsonValueAsync<float[]>();
        await page.Mouse.ClickAsync(point[0], point[1], new() { Button = MouseButton.Right });
    }

    [Fact]
    public async Task Workforce_manager_delegates_only_own_project_sections_and_approved_files() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        await host.StartAsync(password, overrides: SharedSettings(host), readinessPath: "/health");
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
            await admin.GetByLabel("New project").FillAsync(name);
            await admin.GetByRole(AriaRole.Button, new() { Name = "Create project" }).ClickAsync();
            await Assertions.Expect(admin.GetByRole(AriaRole.Button, new() { Name = name, Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(admin.GetByLabel("New project")).ToHaveValueAsync(string.Empty);
        }
        var (project, _) = await SeedTaskAsync(host);
        await SeedAttachmentAsync(host, project.Id, "lead-view.txt");
        await SeedAttachmentAsync(host, project.Id, "private-file.txt");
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
        await host.StartAsync(password, overrides: SharedSettings(host), readinessPath: "/health");
        using var login = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        host.ProtectSecrets(token);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var creation = await host.Client.PostAsJsonAsync("/api/access/users",
            new ApiUserCreateRequest("planner", "Project planner", password, true, [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects]));
        creation.EnsureSuccessStatusCode();
        host.Client.DefaultRequestHeaders.Authorization = null;
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1680, Height = 1000 } };
        await using var admins = await browser.NewContextAsync(desktop);
        await using var authors = await browser.NewContextAsync(desktop);
        var admin = await SignInAsync(admins, host, "admin", password);
        await OpenPageAsync(admin, "Project access");
        await admin.GetByLabel("New project").FillAsync("Shared engineering");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Create project" }).ClickAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Shared engineering", Exact = true }).ClickAsync();
        var (project, _) = await SeedTaskAsync(host);
        var file = await SeedAttachmentAsync(host, project.Id);
        var grant = admin.GetByTestId("account-access-dialog");
        await admin.GotoAsync(host.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").Filter(new() { HasText = "planner" }).GetByTestId("open-account-access").ClickAsync();
        await SelectGrantAsync(grant, project.Id);
        await grant.GetByLabel("Project role").SelectOptionAsync("Editor");
        var scheduleRead = grant.GetByLabel("View Gantt schedule");
        var scheduleWrite = grant.GetByLabel("Edit Gantt schedule");
        var files = grant.GetByLabel("Browse and download project files");
        var summary = grant.GetByLabel("View manager summary");
        await summary.CheckAsync();
        await GrantAndWaitAsync(grant);

        var author = await SignInAsync(authors, host, "planner", password);
        await author.GotoAsync(host.HttpsUrl + $"/projects/{project.Id:D}/structure");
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

        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        await author.GetByTestId("project-structure-toolbox-toggle").ClickAsync();
        await author.GetByTestId("project-structure-toolbox-group-work").ClickAsync();
        await author.GetByTestId("project-structure-toolbox-add-work-task").ClickAsync();
        await author.GetByTestId("project-structure-task-create-title").FillAsync("Review attachment list");
        await author.GetByTestId("project-structure-task-create-submit").ClickAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-task-create-dialog")).ToBeHiddenAsync(new() { Timeout = 15000 });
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

        await scheduleRead.CheckAsync();
        await GrantAndWaitAsync(grant);
        await ganttTab.ClickAsync(new() { Timeout = 20000 });
        var addTask = author.GetByTestId("project-structure-gantt-add-task");
        await Assertions.Expect(addTask).ToBeDisabledAsync();
        await scheduleWrite.CheckAsync();
        await GrantAndWaitAsync(grant);
        await Assertions.Expect(addTask).ToBeEnabledAsync(new() { Timeout = 20000 });
        await addTask.ClickAsync();
        await author.GetByTestId("project-structure-gantt-task-title").FillAsync("Scheduled from the project");
        await author.GetByTestId("project-structure-gantt-task-submit").ClickAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-gantt-task-title")).ToBeHiddenAsync(new() { Timeout = 20000 });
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
        await Assertions.Expect(ganttTab).ToHaveCountAsync(0, new() { Timeout = 20000 });
        await Assertions.Expect(summaryTab).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByTestId("project-structure-files-toggle")).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByTestId("project-structure-object-index-toggle")).ToBeVisibleAsync();
        await Assertions.Expect(author.GetByTestId("project-structure-toolbox-toggle")).ToHaveCountAsync(0);
        await RightClickCanvasNodeAsync(author, "review");
        await Assertions.Expect(author.Locator(".cw-context-menu__action[data-action-id='edit']")).ToHaveCountAsync(0);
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
}
