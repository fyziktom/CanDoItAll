using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.RemoteInstances;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Npgsql;

namespace CanDoItAll.Tests.Playwright;

[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed partial class SharedWorkspaceBrowserTests {
    [SharedWorkspaceFixtureFact(SharedWorkspaceFixtureFactAttribute.PlaywrightMcp)]
    public async Task Playwright_MCP_measures_the_native_header_and_compact_account_cards() {
        var cli = Environment.GetEnvironmentVariable(SharedWorkspaceFixtureFactAttribute.PlaywrightMcp)
            ?? throw new InvalidOperationException("The configured Playwright MCP CLI path is missing.");
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        await shared.StartAsync(password, overrides: SharedSettings(shared), readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var credential = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(credential);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        foreach (var name in new[] { "reviewer", "author" }) {
            using var add = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(name, $"MCP {name}", password, true, []));
            add.EnsureSuccessStatusCode();
        }
        var directory = Directory.CreateDirectory(Path.Combine(shared.RootPath, "mcp-ui"));
        var script = Path.Combine(directory.FullName, "acceptance.cjs");
        var assembly = typeof(SharedWorkspaceBrowserTests).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(name => name.EndsWith("workspace-mcp.cjs", StringComparison.Ordinal));
        await using (var input = assembly.GetManifestResourceStream(resource)!)
        await using (var output = File.Create(script)) {
            await input.CopyToAsync(output);
        }
        var start = new System.Diagnostics.ProcessStartInfo("node") { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, ArgumentList = { script } };
        using var driver = System.Diagnostics.Process.Start(start)!;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try {
            var stdout = driver.StandardOutput.ReadToEndAsync(limit.Token);
            var stderr = driver.StandardError.ReadToEndAsync(limit.Token);
            await driver.StandardInput.WriteAsync(System.Text.Json.JsonSerializer.Serialize(new { cli, output = directory.FullName, url = shared.HttpsUrl, password }));
            driver.StandardInput.Close();
            await driver.WaitForExitAsync(limit.Token);
            Assert.True(driver.ExitCode == 0, await stderr);
            Assert.Contains("PASS", await stdout, StringComparison.Ordinal);
        } finally {
            if (!driver.HasExited) { driver.Kill(entireProcessTree: true); }
        }
    }

    [Fact]
    public async Task Accounts_see_only_their_projects_and_revocation_reaches_an_open_editor() {
        await using var local = new ApiAccessProductionHost();
        await using var shared = new ApiAccessProductionHost();
        var adminPassword = ApiAccessProductionHost.Secret();
        var memberPassword = ApiAccessProductionHost.Secret();
        shared.ProtectSecrets(memberPassword);
        await local.StartAsync(adminPassword, overrides: new Dictionary<string, string?> { [SharedTransferOptions.SectionName + ":Enabled"] = "true" });
        using var scanner = new TransferScannerFixture();
        var settings = SharedServiceSettings(shared);
        settings[SharedTransferOptions.SectionName + ":Enabled"] = "true";
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await shared.StartAsync(adminPassword, overrides: settings, readinessPath: "/health");
        using var anonymous = await shared.Client.GetAsync("/team");
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        using var personal = await local.Client.GetAsync("/projects");
        Assert.Equal(HttpStatusCode.OK, personal.StatusCode);
        using var hidden = await shared.Client.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.Redirect, hidden.StatusCode);
        using var protectedProjects = await shared.Client.GetAsync("/projects");
        Assert.Equal(HttpStatusCode.Redirect, protectedProjects.StatusCode);
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", adminPassword));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(token);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("member", "Project member", memberPassword,
            true, [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects, ApiAccessScopeNames.SubmitTransfer]));
        created.EnsureSuccessStatusCode();
        var member = (await created.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        shared.Client.DefaultRequestHeaders.Authorization = null;

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var adminContext = await browser.NewContextAsync(options);
        await using var memberContext = await browser.NewContextAsync(options);
        var admin = await SignInAsync(adminContext, shared, "admin", adminPassword);
        await OpenPageAsync(admin, "Project access");
        await CreateFromProjectAccessAsync(admin, "Shared engineering");
        try {
            await admin.GetByRole(AriaRole.Button, new() { Name = "Shared engineering" }).ClickAsync(new() { Timeout = 12000 });
        } catch (TimeoutException error) {
            throw new InvalidOperationException(await admin.Locator("main").InnerTextAsync() + Environment.NewLine + shared.RedactedLogs(), error);
        }
        var reader = await SignInAsync(memberContext, shared, "member", memberPassword);
        await OpenPageAsync(reader, "Projects");
        await Assertions.Expect(reader.GetByRole(AriaRole.Heading, new() { Name = "No projects match the current filters", Exact = true })).ToBeVisibleAsync();
        var (project, assignee) = await SeedTaskAsync(shared);
        await using var assetHost = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.SharedOwnedFiles", TestSchemaBootstrapModules.Full, settings);
        await using var assetScope = assetHost.CreateAsyncScope();
        var files = ActivatorUtilities.CreateInstance<SharedProjectAttachments>(assetScope.ServiceProvider);
        var attachment = await SeedAttachmentAsync(shared, project.Id, assetScope.ServiceProvider);
        var privateAttachment = await SeedAttachmentAsync(shared, project.Id, assetScope.ServiceProvider, "PRIVATE-budget.txt");
        var unbound = await WriteAttachmentAsync(shared, project.Id, null, "unbound.txt");
        Assert.Empty((await files.ListAsync(project.Id, [unbound.Id], 0, CancellationToken.None)).Items);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => files.ReadAsync(project.Id, unbound.Id, CancellationToken.None));
        var workspace = assetScope.ServiceProvider.GetRequiredService<ProjectWorkbenchService>();
        var savedAsset = await workspace.CreateObjectAsync(project.Id, new(ProjectObjectType.File, "Project brief", "", "", null,
            Media: new("project-brief.txt", "text/plain", Convert.ToBase64String("Shared project brief"u8.ToArray()))));
        await using var assets = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var ownedFile = await assets.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == project.Id && row.NodeKey == savedAsset.Id)
            .Select(row => row.Id).SingleAsync();
        var legacyBinding = await assets.Set<ProjectNodeBindingRecord>().SingleAsync(row => row.ProjectObjectId == ownedFile);
        legacyBinding.MediaRelativePath = legacyBinding.MediaRelativePath.Replace('/', '\\');
        await assets.SaveChangesAsync();
        var projectPath = $"/api/team/projects/{project.Id:D}/{project.LifetimeId:D}";
        using var memberLogin = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("member", memberPassword));
        memberLogin.EnsureSuccessStatusCode();
        var memberToken = (await memberLogin.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(memberToken);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
        using var beforeGrant = await shared.Client.GetAsync(projectPath + "/tasks");
        Assert.Equal(HttpStatusCode.NotFound, beforeGrant.StatusCode);
        await AssignAsync(admin, member.Id, ProjectMemberRole.Reader);
        await reader.ReloadAsync();
        await reader.GetByTestId("project-card").Filter(new() { HasText = "Shared engineering" }).GetByTestId("project-card-details-button").ClickAsync();
        await Assertions.Expect(reader.GetByLabel("Project description")).ToHaveCountAsync(0);
        await reader.GetByRole(AriaRole.Button, new() { Name = "Show linked workflows and processes" }).ClickAsync();
        await Assertions.Expect(reader.GetByText("Workflow · Review approvals")).ToBeVisibleAsync();
        await Assertions.Expect(reader.GetByText("Process · Onboarding checklist")).ToBeVisibleAsync();
        using var references = await shared.Client.GetAsync(projectPath + "/automations");
        references.EnsureSuccessStatusCode();
        var projection = await references.Content.ReadAsStringAsync();
        Assert.Contains("Review approvals", projection, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE", projection, StringComparison.Ordinal);
        var fileUrl = $"{shared.HttpsUrl}/team/attachments/{project.Id:D}/{project.LifetimeId:D}/{attachment.Id:D}";
        Assert.Equal(404, (await memberContext.APIRequest.GetAsync(fileUrl)).Status);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Shared engineering" }).ClickAsync();
        await admin.GetByLabel("Attachment recipient").SelectOptionAsync(member.Id.ToString("D"));
        await admin.GetByLabel("Project attachment", new() { Exact = true }).SelectOptionAsync(attachment.Id.ToString("D"));
        await admin.GetByRole(AriaRole.Button, new() { Name = "Allow attachment download" }).ClickAsync();
        await Assertions.Expect(admin.GetByText("Attachment access granted.")).ToBeVisibleAsync();
        var attachmentLink = reader.GetByRole(AriaRole.Link, new() { Name = "Download budget.txt" });
        await Assertions.Expect(attachmentLink).ToBeVisibleAsync(new() { Timeout = 20000 });
        var content = await memberContext.APIRequest.GetAsync(fileUrl);
        Assert.Equal(200, content.Status);
        Assert.Equal("Project budget", await content.TextAsync());
        var resources = await memberContext.NewPageAsync();
        await resources.GotoAsync(shared.HttpsUrl + "/resources");
        var fileBrowser = resources.GetByTestId("resources-project-files");
        var searchFiles = fileBrowser.GetByRole(AriaRole.Searchbox, new() { Name = "Search files and folders" });
        var rows = fileBrowser.Locator("tr[data-item-key]");
        var deniedFileUrl = $"{shared.HttpsUrl}/team/attachments/{project.Id:D}/{project.LifetimeId:D}/{privateAttachment.Id:D}";
        Assert.Equal(404, (await memberContext.APIRequest.GetAsync(deniedFileUrl)).Status);
        await searchFiles.FillAsync("project-brief");
        var brief = fileBrowser.GetByText("project-brief.txt", new() { Exact = true });
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(brief).ToBeVisibleAsync();
        await brief.DblClickAsync();
        await Assertions.Expect(resources.GetByTestId("file-interaction")).ToContainTextAsync("Shared project brief", new() { Timeout = 30000 });
        await resources.GetByRole(AriaRole.Button, new() { Name = "Back to source", Exact = true }).ClickAsync();
        var ownedUrl = $"{shared.HttpsUrl}/team/attachments/{project.Id:D}/{project.LifetimeId:D}/{ownedFile:D}";
        Assert.Equal(200, (await memberContext.APIRequest.GetAsync(ownedUrl)).Status);
        await searchFiles.FillAsync("budget");
        var budgetFile = fileBrowser.GetByText("budget.txt", new() { Exact = true });
        await Assertions.Expect(budgetFile).ToBeVisibleAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await searchFiles.FillAsync("PRIVATE");
        var emptySearch = fileBrowser.GetByText("No matching items", new() { Exact = true });
        await Assertions.Expect(fileBrowser).ToContainTextAsync("No matching items");
        await Assertions.Expect(budgetFile).ToHaveCountAsync(0);
        await Assertions.Expect(rows).ToHaveCountAsync(0);
        await admin.GetByLabel("Project attachment", new() { Exact = true }).SelectOptionAsync(privateAttachment.Id.ToString("D"));
        await admin.GetByRole(AriaRole.Button, new() { Name = "Allow attachment download" }).ClickAsync();
        await resources.GetByRole(AriaRole.Button, new() { Name = "Refresh", Exact = true }).First.ClickAsync();
        await Assertions.Expect(fileBrowser.GetByText("PRIVATE-budget.txt", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Assertions.Expect(searchFiles).ToHaveValueAsync("PRIVATE");
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Withdraw attachment download" }).ClickAsync();
        await Assertions.Expect(emptySearch).ToBeVisibleAsync(new() { Timeout = 20000 });
        Assert.Equal(404, (await memberContext.APIRequest.GetAsync(deniedFileUrl)).Status);
        await SeedPagedAttachmentsAsync(assets, project.Id, legacyBinding);
        await searchFiles.FillAsync("last-page-annex");
        await Assertions.Expect(fileBrowser.GetByText("last-page-annex.txt", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await searchFiles.FillAsync("budget");
        await budgetFile.DblClickAsync();
        await Assertions.Expect(resources.GetByTestId("file-interaction")).ToContainTextAsync("Project budget");
        await File.WriteAllTextAsync(attachment.Path, "Changed after approval");
        Assert.Equal(404, (await memberContext.APIRequest.GetAsync(fileUrl)).Status);
        await File.WriteAllTextAsync(attachment.Path, "Project budget");
        await Assertions.Expect(reader.GetByText("Review proposal · Assigned", new() { Exact = true })).ToBeVisibleAsync();
        await admin.GetByLabel("Member account ID").FillAsync(member.Id.ToString("D"));
        await admin.GetByLabel("Assigned CRM party ID").FillAsync(assignee.ToString("D"));
        await admin.GetByRole(AriaRole.Button, new() { Name = "Allow display name" }).ClickAsync();
        await Assertions.Expect(admin.GetByText("Assignee name disclosure granted.")).ToBeVisibleAsync();
        var displayedName = reader.GetByText("Review proposal · Pat Assigned", new() { Exact = true });
        await Assertions.Expect(displayedName).ToBeVisibleAsync(new() { Timeout = 20000 });
        await CaptureAsync(reader, "project-reader.png");
        using var tasks = await shared.Client.GetAsync(projectPath + "/tasks");
        tasks.EnsureSuccessStatusCode();
        var taskJson = await tasks.Content.ReadAsStringAsync();
        Assert.Contains("Pat Assigned", taskJson, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE", taskJson, StringComparison.Ordinal);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Withdraw display name" }).ClickAsync();
        await Assertions.Expect(admin.GetByText("Assignee name disclosure withdrawn.")).ToBeVisibleAsync();
        Assert.DoesNotContain("Pat Assigned", await shared.Client.GetStringAsync(projectPath + "/tasks"), StringComparison.Ordinal);
        await Assertions.Expect(displayedName).ToHaveCountAsync(0, new() { Timeout = 20000 });
        var definition = (await shared.Client.GetFromJsonAsync<ProjectDefinitionSnapshot>(projectPath))!;
        var edit = new { OperationId = Guid.NewGuid(), Expected = definition.Expectation, Scalars = definition.Scalars with { Description = "Reader write" } };
        using var readerWrite = await shared.Client.PutAsJsonAsync(projectPath + "/definition", edit);
        Assert.Equal(HttpStatusCode.NotFound, readerWrite.StatusCode);
        await AssignAsync(admin, member.Id, ProjectMemberRole.Editor);
        await reader.ReloadAsync();
        await reader.GetByTestId("project-card").Filter(new() { HasText = "Shared engineering" }).GetByTestId("project-card-details-button").ClickAsync();
        await admin.GetByLabel("Project description").FillAsync("Stale manager change");
        await reader.GetByLabel("Project description").FillAsync("Checked from the member account");
        await reader.GetByRole(AriaRole.Button, new() { Name = "Save description" }).ClickAsync();
        await Assertions.Expect(reader.GetByText("Changes saved.")).ToBeVisibleAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save description" }).ClickAsync();
        await Assertions.Expect(admin.GetByText("Changes were not confirmed.", new() { Exact = false })).ToBeVisibleAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Shared engineering" }).ClickAsync();
        await Assertions.Expect(admin.GetByLabel("Project description")).ToHaveValueAsync("Checked from the member account");
        await RaceRevocationAsync(admin, shared, project, member.Id, projectPath);
        await Assertions.Expect(resources.GetByTestId("file-interaction")).ToHaveCountAsync(0, new() { Timeout = 20000 });
        await Assertions.Expect(admin.GetByText("Project membership removed.")).ToBeVisibleAsync();
        using var afterRevoke = await shared.Client.GetAsync(projectPath + "/tasks");
        Assert.Equal(HttpStatusCode.NotFound, afterRevoke.StatusCode);
        using var revokedDefinitions = await shared.Client.GetAsync(projectPath + "/automations");
        Assert.Equal(HttpStatusCode.NotFound, revokedDefinitions.StatusCode);
        Assert.Equal(404, (await memberContext.APIRequest.GetAsync(fileUrl)).Status);
        await Assertions.Expect(reader.GetByRole(AriaRole.Heading, new() { Name = "No projects match the current filters", Exact = true })).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Assertions.Expect(reader.GetByLabel("Project description")).ToHaveCountAsync(0);
        var mappedParty = await SeedProposedPersonAsync(shared, "Destination company");
        var proposal = await DownloadPersonalProposalAsync(local, memberContext);
        await OpenPageAsync(reader, "Transfer requests");
        await OpenPageAsync(admin, "Transfer requests");
        await ReviewSubmissionAsync(reader, admin, scanner, proposal);
        await VerifyResourceDraftAsync(shared, admin, reader, scanner, mappedParty);
        await reader.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await reader.GotoAsync(shared.HttpsUrl + "/team");
        await Assertions.Expect(reader.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync();
        await SharedAssigneeDisclosureScenarios.VerifyAsync(shared, member.Id, memberToken);
    }

    [Fact]
    public async Task Two_members_resolve_a_stale_edit_and_a_downgrade_removes_the_open_editor() {
        await using var shared = new ApiAccessProductionHost();
        var adminPassword = ApiAccessProductionHost.Secret();
        var settings = SharedSettings(shared);
        settings[SharedTransferOptions.SectionName + ":Enabled"] = "true";
        await shared.StartAsync(adminPassword, overrides: settings, readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", adminPassword));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(token);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var lead = await CreateMemberAsync("lead");
        var peer = await CreateMemberAsync("peer");
        shared.Client.DefaultRequestHeaders.Authorization = null;

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var administration = await browser.NewContextAsync(desktop);
        await using var first = await browser.NewContextAsync(desktop);
        await using var second = await browser.NewContextAsync(desktop);
        var admin = await SignInAsync(administration, shared, "admin", adminPassword);
        await OpenPageAsync(admin, "Project access");
        const string project = "Joint review";
        foreach (var name in new[] { project, "Management only", "Hidden 2", "Hidden 3", "Hidden 4", "Hidden 5", "Hidden 6" }) {
            await CreateFromProjectAccessAsync(admin, name);
            await Assertions.Expect(admin.GetByRole(AriaRole.Button, new() { Name = name, Exact = true })).ToBeVisibleAsync();
        }
        await admin.GetByRole(AriaRole.Button, new() { Name = project, Exact = true }).ClickAsync();
        await AssignAsync(admin, lead.Id, ProjectMemberRole.Manager);

        var manager = await SignInAsync(first, shared, "lead", lead.Password);
        await CaptureAsync(manager, "shared-dashboard.png");
        await Assertions.Expect(manager.GetByTestId("dashboard-project-grid")).ToContainTextAsync(project);
        await Assertions.Expect(manager.GetByTestId("dashboard-project-grid")).Not.ToContainTextAsync("Management only");
        await manager.GetByRole(AriaRole.Link, new() { Name = project, Exact = true }).ClickAsync();
        await Assertions.Expect(manager.GetByTestId("projects-detail-modal")).ToBeVisibleAsync();
        await Assertions.Expect(manager.GetByTestId("projects-detail-modal")).ToContainTextAsync("Delivery sequence");
        await AssignAsync(manager, peer.Id, ProjectMemberRole.Editor, "Peer");
        var editor = await SignInAsync(second, shared, "peer", peer.Password);
        await OpenPageAsync(editor, "Projects");
        var open = editor.GetByTestId("project-card").Filter(new() { HasText = project }).GetByTestId("project-card-details-button");
        await open.ClickAsync();
        foreach (var member in new[] { manager, editor }) {
            await Assertions.Expect(member.GetByRole(AriaRole.Navigation, new() { Name = "Primary navigation" })
                .GetByRole(AriaRole.Button, new() { Name = "User accounts" })).ToHaveCountAsync(0);
            await Assertions.Expect(member.GetByRole(AriaRole.Navigation, new() { Name = "Primary navigation" })
                .GetByRole(AriaRole.Button, new() { Name = "Transfer requests" })).ToHaveCountAsync(0);
            Assert.Equal(404, (await member.Context.APIRequest.GetAsync(shared.HttpsUrl + "/team/requests")).Status);
            Assert.Equal(404, (await member.Context.APIRequest.GetAsync(shared.HttpsUrl + "/team/accounts")).Status);
            await Assertions.Expect(member.GetByRole(AriaRole.Button, new() { Name = "Management only" })).ToHaveCountAsync(0);
            await Assertions.Expect(member.GetByRole(AriaRole.Button, new() { Name = "New transfer ticket" })).ToHaveCountAsync(0);
        }
        await Assertions.Expect(editor.GetByRole(AriaRole.Button, new() { Name = "Assign role" })).ToHaveCountAsync(0);

        var graphPage = await second.NewPageAsync();
        await graphPage.GotoAsync(shared.HttpsUrl + "/projects");
        await graphPage.GetByTestId("project-card").Filter(new() { HasText = project }).GetByTestId("project-card-structure-button").ClickAsync();
        await Assertions.Expect(graphPage.GetByTestId("project-structure-canvas-loaded")).ToBeVisibleAsync();
        var toolbox = graphPage.GetByTestId("project-structure-toolbox-window");
        var toggle = graphPage.GetByTestId("project-structure-toolbox-toggle");
        await Assertions.Expect(toolbox).ToHaveCountAsync(0);
        await toggle.ClickAsync();
        await Assertions.Expect(toolbox.GetByTestId("project-structure-toolbox-add-note")).ToBeVisibleAsync();
        await toolbox.GetByTestId("project-structure-toolbox-group-work").ClickAsync();
        await Assertions.Expect(toolbox.GetByTestId("project-structure-toolbox-add-work-task")).ToBeVisibleAsync();
        await toolbox.GetByPlaceholder("Search blocks, files, runtime, or infrastructure").FillAsync("decision");
        await toolbox.GetByTestId("project-structure-toolbox-add-decision").ClickAsync();
        var composer = graphPage.Locator(".cw-canvas-composer.is-dialog");
        var title = composer.GetByPlaceholder("Name the decision");
        await CanvasComposerUi.ShowFieldAsync(composer, title);
        await title.FillAsync("Joint review decision");
        var notes = composer.GetByPlaceholder("Why this decision exists");
        await CanvasComposerUi.ShowFieldAsync(composer, notes);
        await notes.FillAsync("Approved in the shared canvas");
        await composer.GetByRole(AriaRole.Button, new() { Name = "Create", Exact = true }).ClickAsync();
        await Assertions.Expect(composer).ToHaveCountAsync(0);
        var graphUri = graphPage.Url;
        var otherGraph = await first.NewPageAsync();
        await otherGraph.GotoAsync(graphUri);
        await Assertions.Expect(otherGraph.GetByTestId("project-structure-canvas-loaded")).ToContainTextAsync("Nodes 2");
        await using (var workbench = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
                .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options)) {
            Assert.True(await workbench.Set<ProjectObjectRecord>().AnyAsync(row => row.ObjectType == ProjectObjectType.Decision &&
                row.Title == "Joint review decision" && row.Notes == "Approved in the shared canvas"));
        }

        var peerText = editor.GetByLabel("Project description");
        var leadText = manager.GetByLabel("Project description");
        await peerText.FillAsync("Uncommitted peer notes");
        await leadText.FillAsync("First revision");
        await manager.GetByRole(AriaRole.Button, new() { Name = "Save description" }).ClickAsync();
        await Assertions.Expect(manager.GetByText("Changes saved.")).ToBeVisibleAsync();
        await Assertions.Expect(editor.GetByText("Another editor saved changes.", new() { Exact = false })).ToBeVisibleAsync(new() { Timeout = 35000 });
        await Assertions.Expect(peerText).ToHaveValueAsync("Uncommitted peer notes");
        await editor.GetByRole(AriaRole.Button, new() { Name = "Save description" }).ClickAsync();
        await Assertions.Expect(editor.GetByText("Changes were not confirmed.", new() { Exact = false })).ToBeVisibleAsync();
        await editor.GetByRole(AriaRole.Button, new() { Name = "Discard draft and load saved version" }).ClickAsync();
        await Assertions.Expect(peerText).ToHaveValueAsync("First revision");
        await peerText.FillAsync("Agreed second revision");
        await editor.GetByRole(AriaRole.Button, new() { Name = "Save description" }).ClickAsync();
        await Assertions.Expect(editor.GetByText("Changes saved.")).ToBeVisibleAsync();
        await Assertions.Expect(leadText).ToHaveValueAsync("Agreed second revision", new() { Timeout = 35000 });

        await peerText.FillAsync("Unsaved after downgrade");
        await toolbox.GetByTestId("project-structure-toolbox-add-decision").ClickAsync();
        await Assertions.Expect(composer).ToBeVisibleAsync();
        await AssignAsync(manager, peer.Id, ProjectMemberRole.Reader);
        await Assertions.Expect(toggle).ToHaveCountAsync(0, new() { Timeout = 15000 });
        await Assertions.Expect(toolbox).ToHaveCountAsync(0);
        await Assertions.Expect(composer).ToHaveCountAsync(0);
        await graphPage.ReloadAsync();
        await Assertions.Expect(graphPage.GetByTestId("project-structure-canvas-loaded")).ToContainTextAsync("Nodes 2");
        await Assertions.Expect(toggle).ToHaveCountAsync(0);
        await Assertions.Expect(peerText).ToHaveCountAsync(0, new() { Timeout = 35000 });
        await open.ClickAsync();
        await Assertions.Expect(editor.GetByRole(AriaRole.Region, new() { Name = "Project overview" }).GetByText("Agreed second revision", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(editor.GetByRole(AriaRole.Button, new() { Name = "Save description" })).ToHaveCountAsync(0);

        var dashboard = await second.NewPageAsync();
        await dashboard.GotoAsync(shared.HttpsUrl + "/dashboard");
        var visibleProjects = dashboard.GetByTestId("dashboard-project-grid");
        await Assertions.Expect(visibleProjects).ToContainTextAsync(project);
        await manager.GetByTestId($"project-member-{peer.Id:D}").GetByRole(AriaRole.Button, new() { Name = "Remove member" }).ClickAsync();
        await Assertions.Expect(manager.GetByText("Project membership removed.")).ToBeVisibleAsync();
        await Assertions.Expect(dashboard.GetByText("Projects appear here when you are added as a member.")).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Assertions.Expect(dashboard.GetByRole(AriaRole.Link, new() { Name = project, Exact = true })).ToHaveCountAsync(0);

        async Task<(Guid Id, string Password)> CreateMemberAsync(string name) {
            var password = ApiAccessProductionHost.Secret();
            shared.ProtectSecrets(password);
            using var response = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(name, name, password, true,
                name == "lead" ? [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects, ApiAccessScopeNames.DelegateWorkspaceAccess] :
                    [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects]));
            response.EnsureSuccessStatusCode();
            return ((await response.Content.ReadFromJsonAsync<ApiUserDetails>())!.Id, password);
        }
    }

    [Fact]
    public async Task Administrator_provisions_a_member_in_Blazor_and_the_member_cannot_open_account_management() {
        await using var shared = new ApiAccessProductionHost();
        var adminPassword = ApiAccessProductionHost.Secret();
        var memberPassword = ApiAccessProductionHost.Secret();
        await shared.StartAsync(adminPassword, overrides: SharedSettings(shared), readinessPath: "/health");
        shared.ProtectSecrets(memberPassword);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var operatorContext = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await using var memberContext = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var admin = await SignInAsync(operatorContext, shared, "admin", adminPassword, captureLogin: true);
        await admin.GotoAsync(shared.HttpsUrl + "/team");
        await ExpectDashboardAsync(admin);
        var theme = admin.GetByRole(AriaRole.Button, new() { Name = "Toggle color theme" });
        await Assertions.Expect(theme).ToBeEnabledAsync();
        await theme.ClickAsync();
        await Assertions.Expect(admin.Locator("html")).ToHaveAttributeAsync("data-ui-theme", "dark");
        await admin.ReloadAsync();
        await Assertions.Expect(admin.Locator("html")).ToHaveAttributeAsync("data-ui-theme", "dark");
        await ExpectDashboardAsync(admin);
        Assert.Equal(404, (await operatorContext.APIRequest.GetAsync(shared.HttpsUrl + "/team/requests")).Status);
        await OpenPageAsync(admin, "User accounts");
        await admin.GetByTestId("api-user-create").ClickAsync();
        await admin.GetByTestId("api-user-name").FillAsync("team-author");
        await admin.GetByTestId("api-user-display-name").FillAsync("Team author");
        await admin.GetByTestId("api-user-password").FillAsync(memberPassword);
        await admin.GetByTestId("api-user-save").ClickAsync();
        await Assertions.Expect(admin.GetByTestId("api-users-table")).ToContainTextAsync("team-author");
        var member = await SignInAsync(memberContext, shared, "team-author", memberPassword);
        await Assertions.Expect(member.GetByTestId("dashboard-top-grid")).ToContainTextAsync("No projects yet");
        await Assertions.Expect(member.Locator("html")).ToHaveAttributeAsync("data-ui-theme", "light");
        await Assertions.Expect(member.GetByRole(AriaRole.Button, new() { Name = "User accounts" })).ToHaveCountAsync(0);
        Assert.Equal(401, (await memberContext.APIRequest.GetAsync(shared.HttpsUrl + "/api/access/users")).Status);
        foreach (var path in new[] { "/team/accounts", "/team/requests", "/settings" }) {
            Assert.Equal(404, (await memberContext.APIRequest.GetAsync(shared.HttpsUrl + path)).Status);
            await member.EvaluateAsync("route => Blazor.navigateTo(route)", path);
            await Assertions.Expect(member.GetByTestId("shared-workspace").GetByRole(AriaRole.Heading, new() { Name = "Page unavailable" }).Last).ToBeVisibleAsync();
            await Assertions.Expect(member.GetByTestId("api-users-table")).ToHaveCountAsync(0);
            await Assertions.Expect(member.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" })).ToHaveCountAsync(0);
            await member.GoBackAsync();
            await ExpectDashboardAsync(member);
        }
    }

    [Fact]
    public async Task Local_password_request_is_private_repeatable_and_reset_expires_the_old_browser_session() {
        await using var shared = new ApiAccessProductionHost();
        var adminPassword = ApiAccessProductionHost.Secret();
        var original = ApiAccessProductionHost.Secret();
        var replacement = ApiAccessProductionHost.Secret();
        shared.ProtectSecrets(original);
        shared.ProtectSecrets(replacement);
        await shared.StartAsync(adminPassword, overrides: SharedSettings(shared), readinessPath: "/health");
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var administration = await browser.NewContextAsync(desktop);
        await using var employee = await browser.NewContextAsync(desktop);
        await using var visitor = await browser.NewContextAsync(desktop);
        var admin = await SignInAsync(administration, shared, "admin", adminPassword);
        await OpenPageAsync(admin, "User accounts");
        await admin.GetByTestId("api-user-create").ClickAsync();
        await admin.GetByTestId("api-user-name").FillAsync("recovery-user");
        await admin.GetByTestId("api-user-display-name").FillAsync("Recovery employee");
        await admin.GetByTestId("api-user-password").FillAsync(original);
        await admin.GetByTestId("api-user-save").ClickAsync();
        await Assertions.Expect(admin.GetByTestId("api-user-card")).ToContainTextAsync("Recovery employee");
        var oldSession = await SignInAsync(employee, shared, "recovery-user", original);
        var page = await visitor.NewPageAsync();
        await page.GotoAsync(shared.HttpsUrl + "/");
        var password = page.GetByLabel("Password", new() { Exact = true });
        await page.GetByRole(AriaRole.Button, new() { Name = "Show password" }).ClickAsync();
        await Assertions.Expect(password).ToHaveAttributeAsync("type", "text");
        await page.GetByRole(AriaRole.Button, new() { Name = "Hide password" }).ClickAsync();
        await Assertions.Expect(password).ToHaveAttributeAsync("type", "password");

        string? publicReceipt = null;
        foreach (var account in new[] { "missing-user", "recovery-user", "recovery-user" }) {
            await page.GetByRole(AriaRole.Link, new() { Name = "Forgot password?" }).ClickAsync();
            await page.GetByLabel("Account", new() { Exact = true }).FillAsync(account);
            await page.GetByRole(AriaRole.Button, new() { Name = "Request password reset" }).ClickAsync();
            var receipt = page.GetByText("If this account uses a local password", new() { Exact = false });
            await Assertions.Expect(receipt).ToBeVisibleAsync();
            publicReceipt ??= await receipt.InnerTextAsync();
            Assert.Equal(publicReceipt, await receipt.InnerTextAsync());
            await page.GetByRole(AriaRole.Link, new() { Name = "Back to sign in" }).ClickAsync();
        }
        await admin.GetByTestId("api-users-filter").SelectOptionAsync("PasswordRequests");
        await admin.GetByTestId("api-users-search-submit").ClickAsync();
        var card = admin.GetByTestId("api-user-card");
        await Assertions.Expect(card).ToHaveCountAsync(1);
        await Assertions.Expect(card).ToContainTextAsync("Password reset requested");
        await card.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).ClickAsync();
        await admin.GetByTestId("api-user-password").FillAsync(replacement);
        await admin.GetByTestId("api-user-save").ClickAsync();
        await Assertions.Expect(card).ToHaveCountAsync(0);
        await oldSession.ReloadAsync();
        await Assertions.Expect(oldSession.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync();
        await SignInAsync(visitor, shared, "recovery-user", replacement, page);
    }

    [Fact]
    public async Task Standard_modules_follow_the_signed_in_account_across_navigation_direct_links_and_revocation() {
        await using var personal = new ApiAccessProductionHost();
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        await personal.StartAsync(password);
        await shared.StartAsync(password, overrides: SharedSettings(shared), readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(token);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await CreateAsync("directory", [ApiAccessScopeNames.ReadCrmHr]);
        var author = await CreateAsync("author", [ApiAccessScopeNames.ReadPrompts, ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.ReadProcesses, ApiAccessScopeNames.BrowsePublishedDefinitions]);
        var managerAccount = await CreateAsync("manager", [ApiAccessScopeNames.OperateSharedWorkspace, ApiAccessScopeNames.OperateAcrossProjects, ApiAccessScopeNames.ReadProjects,
            ApiAccessScopeNames.WriteProjects, ApiAccessScopeNames.ReadWorkflows,
            ApiAccessScopeNames.WriteWorkflows, ApiAccessScopeNames.ExecuteWorkflows, ApiAccessScopeNames.ReadProcesses,
            ApiAccessScopeNames.WriteProcesses, ApiAccessScopeNames.ExecuteProcesses, ApiAccessScopeNames.ReadAgents,
            ApiAccessScopeNames.WriteAgents, ApiAccessScopeNames.ExecuteAgents, ApiAccessScopeNames.ReadCrmHr, ApiAccessScopeNames.WriteCrmHr]);
        var visible = await SeedWorkflowAsync(shared, WorkflowId.New(), "Published review", "Ready for the team", WorkflowLifecycleStatus.Active);
        var draft = await SeedWorkflowAsync(shared, WorkflowId.New(), "Unpublished review", "Private draft");

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var localContext = await browser.NewContextAsync(desktop);
        await using var adminContext = await browser.NewContextAsync(desktop);
        await using var managerContext = await browser.NewContextAsync(desktop);
        await using var authorContext = await browser.NewContextAsync(desktop);
        var local = await localContext.NewPageAsync();
        await local.GotoAsync(personal.HttpsUrl);
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(local);
        await Assertions.Expect(local.GetByTestId("dashboard-top-grid")).ToBeVisibleAsync();
        var admin = await SignInAsync(adminContext, shared, "admin", password);
        var localMenu = await MenuAsync(local);
        var adminMenu = await MenuAsync(admin);
        Assert.Contains("Workflows", localMenu);
        Assert.Contains("Processes", localMenu);
        Assert.Contains("Settings", localMenu);
        Assert.Contains("Conversations", localMenu);
        Assert.DoesNotContain("Conversations", adminMenu);
        Assert.Equal(["Conversations"], localMenu.Except(adminMenu));
        await OpenPageAsync(admin, "Projects");
        await Assertions.Expect(admin.GetByTestId("projects-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await Assertions.Expect(admin.GetByTestId("projects-access-unavailable")).ToHaveCountAsync(0);
        await NativeAutomationPagesAsync(admin, "Administrator workflow draft");
        await admin.GotoAsync(shared.HttpsUrl + "/settings");
        await Assertions.Expect(admin.GetByTestId("shell-settings-action")).ToBeVisibleAsync();
        Assert.Equal(401, (await adminContext.APIRequest.GetAsync(shared.HttpsUrl + "/authorized-files/download")).Status);

        var manager = await SignInAsync(managerContext, shared, "manager", password);
        await Assertions.Expect(manager.GetByTestId("dashboard-top-grid")).ToBeVisibleAsync();
        var managerMenu = await MenuAsync(manager);
        Assert.Contains("Scheduler", managerMenu);
        Assert.Contains("Conversations", managerMenu);
        Assert.DoesNotContain("Settings", managerMenu);
        await NativeAutomationPagesAsync(manager, "Manager workflow draft");
        var liveProject = new Project { Name = "Live operations", Slug = "live-operations" };
        await using (var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options)) {
            db.Add(liveProject);
            await db.SaveChangesAsync();
        }
        foreach (var account in new[] { admin, manager }) {
            await account.GotoAsync(shared.HttpsUrl + $"/projects/{liveProject.Id:D}/processes/live");
            await Assertions.Expect(account.GetByTestId("live-processes-refresh-button")).ToBeVisibleAsync(new() { Timeout = 15000 });
            await Assertions.Expect(account.GetByTestId("live-processes-error")).ToHaveCountAsync(0);
        }
        var thread = await CreateThreadAsync(manager, managerAccount.DisplayName);
        await admin.GotoAsync(shared.HttpsUrl + $"/collaboration?threadId={thread:D}");
        await Assertions.Expect(admin.GetByTestId("collaboration-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await Assertions.Expect(admin.GetByTestId("collaboration-thread-message-item")).ToContainTextAsync(managerAccount.DisplayName);
        await admin.GetByTestId("collaboration-reply-message").FillAsync("Reviewed by the administrator.");
        await admin.GetByTestId("collaboration-reply-submit").ClickAsync();
        await Assertions.Expect(admin.GetByTestId("collaboration-thread-message-item")).ToHaveCountAsync(2);
        await using (var messages = new CollaborationDbContext(new DbContextOptionsBuilder<CollaborationDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options)) {
            var stored = await messages.Set<CollaborationMessageRecord>().Where(item => item.ThreadId == thread).ToListAsync();
            Assert.Equal(2, stored.Count);
            Assert.All(stored, row => Assert.Equal(CollaborationMessageAuthorKind.User, row.AuthorKind));
            Assert.Contains(stored, row => row.AuthorKey == $"account:{managerAccount.Id:D}" && row.AuthorName == managerAccount.DisplayName);
            Assert.Contains(stored, row => row.AuthorKey == "configured-administrator" && row.Body == "Reviewed by the administrator.");
        }
        await manager.ReloadAsync();
        await Assertions.Expect(manager.GetByTestId("collaboration-thread-message-item").Last).ToContainTextAsync("Reviewed by the administrator.");
        await CreateThreadAsync(local, "Local operator");
        foreach (var page in new[] { local, admin, manager }) {
            await VerifyBusinessAreasAsync(page, page == manager, page == local);
        }
        foreach (var page in new[] { local, admin }) {
            await page.EvaluateAsync("() => Blazor.navigateTo('/memory')");
            await Assertions.Expect(page.GetByTestId("memory-ui-page")).ToBeVisibleAsync();
            await page.EvaluateAsync("() => Blazor.navigateTo('/plugins')");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Available plugins", Exact = true })).ToBeVisibleAsync();
            await page.EvaluateAsync("() => Blazor.navigateTo('/settings/runtime-capabilities')");
            await Assertions.Expect(page.GetByTestId("runtime-readiness-summary")).ToContainTextAsync("Mandatory runtime capabilities are ready.");
            await page.EvaluateAsync("() => Blazor.navigateTo('/not-found')");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Not Found" })).ToBeVisibleAsync();
            await page.EvaluateAsync("() => Blazor.navigateTo('/Error')");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Error.", Exact = true })).ToBeVisibleAsync();
            await page.EvaluateAsync("() => Blazor.navigateTo('/dashboard')");
            await Assertions.Expect(page.GetByTestId("dashboard-top-grid")).ToBeVisibleAsync();
        }
        Assert.Equal(404, (await managerContext.APIRequest.GetAsync(shared.HttpsUrl + "/team/accounts")).Status);
        Assert.Equal(404, (await managerContext.APIRequest.GetAsync(shared.HttpsUrl + "/authorized-files/download")).Status);

        await using (var directoryContext = await browser.NewContextAsync(desktop)) {
            var directory = await SignInAsync(directoryContext, shared, "directory", password);
            await OpenPageAsync(directory, "CRM / HR");
            await directory.GetByTestId("crmhr-directory-item").First.ClickAsync();
            await Assertions.Expect(directory.GetByTestId("crmhr-directory-preview")).ToBeVisibleAsync();
            await directory.GotoAsync(shared.HttpsUrl + "/crm-hr/directory?dialog=new");
            await Assertions.Expect(directory.GetByTestId("crmhr-directory-catalog")).ToBeVisibleAsync();
            await Assertions.Expect(directory.GetByTestId("crmhr-directory-import-export-button")).ToHaveCountAsync(0);
            await Assertions.Expect(directory.GetByTestId("crmhr-directory-new-button")).ToHaveCountAsync(0);
            await Assertions.Expect(directory.GetByTestId("crmhr-directory-tabs")).ToHaveCountAsync(0);
            Assert.Equal(404, (await directoryContext.APIRequest.GetAsync(shared.HttpsUrl + "/crm-hr/recruiting")).Status);
        }

        var member = await SignInAsync(authorContext, shared, "author", password);
        await member.GotoAsync(shared.HttpsUrl + $"/prompt-gallery?promptId={Guid.NewGuid():D}");
        await Assertions.Expect(member.GetByTestId("prompt-gallery-search")).ToBeVisibleAsync();
        await Assertions.Expect(member.GetByTestId("prompt-gallery-editor-dialog")).ToHaveCountAsync(0);
        await Assertions.Expect(member.GetByTestId("prompt-gallery-favorite")).ToHaveCountAsync(0);
        await Assertions.Expect(member.GetByRole(AriaRole.Button, new() { Name = "New item" })).ToHaveCountAsync(0);
        await OpenPageAsync(member, "Workflows");
        var catalog = member.GetByTestId("shared-automation-catalog");
        await Assertions.Expect(catalog).ToContainTextAsync(visible.Name);
        await Assertions.Expect(catalog).Not.ToContainTextAsync(draft.Name);
        await Assertions.Expect(member.GetByTestId("workflows-new")).ToHaveCountAsync(0);
        var published = member.GetByTestId($"workflows-catalog-card-{visible.WorkflowId:D}");
        await published.GetByTestId("workflows-catalog-card-details").ClickAsync();
        var details = member.GetByTestId("workflows-detail");
        await Assertions.Expect(details).ToContainTextAsync(visible.VersionId.ToString("D"));
        await Assertions.Expect(details).ToContainTextAsync("Validation has not been run");
        await details.GetByTestId("workflows-open-editor").ClickAsync();
        await member.WaitForURLAsync(shared.HttpsUrl + $"/agents/workflows/{visible.WorkflowId:D}?version={visible.VersionId:D}");
        await Assertions.Expect(catalog).ToContainTextAsync("Ready for the team");
        await Assertions.Expect(catalog.Locator(".cw-workbench").First).ToBeVisibleAsync();
        await catalog.GetByTestId("shared-workflow-node-details").ClickAsync();
        var inspector = member.GetByTestId("shared-workflow-node-inspector");
        await Assertions.Expect(inspector).ToContainTextAsync("Connections");
        await Assertions.Expect(inspector).ToContainTextAsync("→");
        await Assertions.Expect(inspector.GetByRole(AriaRole.Button, new() { Name = "Save" })).ToHaveCountAsync(0);
        await inspector.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).Last.ClickAsync();
        await member.GotoAsync(shared.HttpsUrl + $"/agents/workflows/{draft.WorkflowId:D}");
        await Assertions.Expect(catalog.GetByText("No available definitions")).ToBeVisibleAsync();
        await OpenPageAsync(member, "Processes");
        await Assertions.Expect(catalog.GetByTestId("processes-definition-browser")).ToBeVisibleAsync();
        var processCard = catalog.GetByTestId("processes-definition-cards").GetByRole(AriaRole.Button, new() { Name = "Open workspace" }).First;
        await processCard.ClickAsync();
        await Assertions.Expect(member.GetByTestId("processes-definition-canvas")).ToBeVisibleAsync();
        foreach (var path in new[] {
            "/team/unavailable", "/settings", "/settings/runtime-capabilities", "/plugins", "/memory", "/team/projects", "/team/accounts",
            "/crm-hr", "/crm-hr/workforce", "/crm-hr/agents", "/crm-hr/assignments", "/crm-hr/crm", "/crm-hr/recruiting",
            "/agents/workflows/new", "/processes/live", $"/projects/{liveProject.Id:D}/processes/live", "/scheduler", "/test-lab", "/collaboration"
        }) {
            Assert.Equal(404, (await authorContext.APIRequest.GetAsync(shared.HttpsUrl + path)).Status);
            await member.EvaluateAsync("route => Blazor.navigateTo(route)", path);
            await member.WaitForURLAsync(shared.HttpsUrl + path);
            await Assertions.Expect(member.GetByText("This page is unavailable in your workspace.")).ToBeVisibleAsync();
            await OpenPageAsync(member, "Workflows");
            await Assertions.Expect(catalog).ToContainTextAsync(visible.Name);
            await Assertions.Expect(catalog).Not.ToContainTextAsync(draft.Name);
        }
        using var revoke = await shared.Client.PutAsJsonAsync($"/api/access/users/{author.Id:D}",
            new ApiUserUpdateRequest(author.UserName, author.DisplayName, true, [], author.Version));
        revoke.EnsureSuccessStatusCode();
        await Assertions.Expect(member.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 25000 });
        await Assertions.Expect(catalog).ToHaveCountAsync(0);

        async Task<ApiUserDetails> CreateAsync(string name, string[] scopes) {
            using var response = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(name, name, password, true, scopes));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        }

        static Task<string[]> MenuAsync(IPage page) => page.GetByRole(AriaRole.Navigation, new() { Name = "Primary navigation" })
            .Locator("button[aria-label]:not([aria-haspopup])").EvaluateAllAsync<string[]>("buttons => buttons.map(button => button.getAttribute('aria-label'))");

        static async Task<Guid> CreateThreadAsync(IPage page, string authorName) {
            await page.GotoAsync(new Uri(new Uri(page.Url), "/collaboration").AbsoluteUri);
            await Assertions.Expect(page.GetByTestId("collaboration-workspace")).ToHaveAttributeAsync("data-interactive", "true");
            await page.GetByTestId("collaboration-create-toggle").ClickAsync();
            var subject = $"Schedule review {Guid.NewGuid():N}";
            await page.GetByTestId("collaboration-thread-subject").FillAsync(subject);
            await page.GetByTestId("collaboration-thread-message").FillAsync("Please review our schedule.");
            await page.GetByTestId("collaboration-thread-review").ClickAsync();
            await page.GetByTestId("collaboration-thread-context-label").FillAsync("Planning");
            await page.GetByTestId("collaboration-thread-create").ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync(subject);
            await Assertions.Expect(page.GetByTestId("collaboration-thread-message-item")).ToContainTextAsync(authorName);
            return Guid.Parse((await page.GetByTestId("collaboration-workspace").GetAttributeAsync("data-selected-thread-id"))!);
        }

        async Task VerifyBusinessAreasAsync(IPage page, bool verifyGrant, bool personalHost) {
            var home = page.GetByTestId("crmhr-home");
            await OpenAsync("/crm-hr", "crmhr-home");
            await Assertions.Expect(home).ToHaveAttributeAsync("data-interactive", "true");
            await Assertions.Expect(home).ToHaveAttributeAsync("data-phase", "ready");
            await OpenAsync("/crm-hr/directory", "crmhr-directory-search");
            await OpenAsync("/crm-hr/crm", "crmhr-account-search");
            await OpenAsync("/crm-hr/recruiting", "crmhr-recruiting-applications-search");
            await OpenAsync("/crm-hr/workforce", "crmhr-workforce-search");
            await OpenAsync("/crm-hr/agents", "crmhr-agent-search");
            await OpenAsync("/crm-hr/assignments", "crmhr-assignments-workspace-tabs");
            if (!personalHost) {
                await page.WaitForURLAsync(shared.HttpsUrl + $"/crm-hr/assignments?projectId={liveProject.Id:D}");
            }
            await OpenAsync("/collaboration", "collaboration-create-toggle");
            await Assertions.Expect(page.GetByTestId("collaboration-thread-message-item").First).ToBeVisibleAsync();
            await page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("[?&]threadId="));
            await OpenAsync("/scheduler", "scheduler-tab-new");
            var newTab = page.GetByTestId("scheduler-tab-new");
            await newTab.ClickAsync();
            await Assertions.Expect(newTab).ToHaveAttributeAsync("aria-selected", "true");
            await Assertions.Expect(page.GetByTestId("scheduler-target-open")).ToBeVisibleAsync();
            await page.WaitForURLAsync("**/scheduler?tab=new*");
            await Assertions.Expect(page.GetByText("Enabled after save")).ToHaveCountAsync(personalHost ? 1 : 0);
            if (verifyGrant) {
                await page.GetByTestId("scheduler-target-open").ClickAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Select Published review", Exact = true }).ClickAsync();
                await Assertions.Expect(page.GetByTestId("scheduler-target-dialog")).ToHaveCountAsync(0);
                const string name = "Explicit background authorization";
                await page.GetByTestId("scheduler-name").FillAsync(name);
                await page.GetByTestId("scheduler-save").ClickAsync();
                await Assertions.Expect(page.GetByTestId("scheduler-draft-receipt")).ToContainTextAsync("Committed");
                await page.GetByTestId("scheduler-tab-schedules").ClickAsync();
                var schedule = page.GetByTestId("scheduler-plan-card").Filter(new() { HasText = name });
                var authorize = schedule.GetByRole(AriaRole.Button, new() { Name = "Authorize runs after sign-out" });
                var revoke = schedule.GetByRole(AriaRole.Button, new() { Name = "Revoke background runs" });
                await using var schedules = new SchedulerPlannerDbContext(new DbContextOptionsBuilder<SchedulerPlannerDbContext>()
                    .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
                var saved = schedules.Set<SchedulerPlan>().AsNoTracking().Where(item => item.Name == name);
                var paused = await saved.SingleAsync();
                Assert.False(paused.IsEnabled);
                Assert.Null(paused.Mandate);
                await authorize.ClickAsync(new() { Timeout = 10000 });
                await Assertions.Expect(revoke).ToBeVisibleAsync();
                var approved = await saved.SingleAsync();
                Assert.True(approved.IsEnabled);
                Assert.Equal(managerAccount.Id, approved.Mandate?.AccountId);
                Assert.Equal(approved.DefinitionRevision, approved.Mandate?.DefinitionRevision);
                await page.ReloadAsync();
                await page.GetByTestId("scheduler-tab-schedules").ClickAsync();
                await revoke.ClickAsync(new() { Timeout = 10000 });
                await Assertions.Expect(authorize).ToBeVisibleAsync();
                var revoked = await saved.SingleAsync();
                Assert.False(revoked.IsEnabled);
                Assert.Null(revoked.Mandate);
                Assert.NotEqual(approved.DefinitionRevision, revoked.DefinitionRevision);
            }
            await OpenAsync("/test-lab", "testlab-search");
            await OpenAsync("/processes/live", "live-processes-refresh-button");
            await Assertions.Expect(page.GetByTestId("live-processes-error")).ToHaveCountAsync(0);

            async Task OpenAsync(string path, string testId) {
                await page.EvaluateAsync("path => Blazor.navigateTo(path)", path);
                await Assertions.Expect(page.GetByTestId(testId)).ToBeVisibleAsync(new() { Timeout = 15000 });
                await Assertions.Expect(page.GetByTestId(testId)).ToBeEnabledAsync();
                await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Retry", Exact = true })).ToHaveCountAsync(0);
            }
        }

        async Task NativeAutomationPagesAsync(IPage page, string draftName) {
            await OpenPageAsync(page, "Workflows");
            await Assertions.Expect(page.GetByTestId("workflows-new")).ToBeEnabledAsync();
            await page.GotoAsync(shared.HttpsUrl + "/agents/workflows/new");
            await Assertions.Expect(page.GetByTestId("workflows-tab-editor")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("workflows-editor-unavailable")).ToHaveCountAsync(0);
            await WorkflowCanvasUi.OpenDefinitionAsync(page);
            await page.GetByTestId("workflow-canvas-name").FillAsync(draftName);
            await WorkflowCanvasUi.SetGraphSettingsAsync(page, false);
            await page.GetByTestId("workflow-canvas-save").ClickAsync();
            await Assertions.Expect(page.GetByText("Workflow saved", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 15000 });
            await using var db = new WorkflowDbContext(new DbContextOptionsBuilder<WorkflowDbContext>()
                .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
            Assert.True(await db.Set<WorkflowDefinitionRecord>().AnyAsync(row => row.Name == draftName));
            await page.GotoAsync(shared.HttpsUrl + "/processes");
            await Assertions.Expect(page.GetByTestId("processes-catalog-tabs")).ToBeVisibleAsync();
        }
    }

    [Fact]
    public async Task Reviewed_workflow_creates_a_separate_private_draft_and_preserves_the_company_template() {
        await using var local = new ApiAccessProductionHost();
        await using var shared = new ApiAccessProductionHost();
        var adminPassword = ApiAccessProductionHost.Secret();
        var authorPassword = ApiAccessProductionHost.Secret();
        using var scanner = new TransferScannerFixture();
        var settings = SharedSettings(shared);
        settings[SharedTransferOptions.SectionName + ":Enabled"] = "true";
        settings[SharedTransferOptions.SectionName + ":EnableWorkflowDrafts"] = "true";
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await local.StartAsync(adminPassword, overrides: new Dictionary<string, string?> {
            [SharedTransferOptions.SectionName + ":Enabled"] = "true",
            [$"{SharedTransferOptions.SectionName}:{nameof(SharedTransferOptions.DestinationOrigin)}"] = shared.HttpsUrl
        });
        await shared.StartAsync(adminPassword, overrides: settings, readinessPath: "/health");
        shared.ProtectSecrets(authorPassword);
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", adminPassword));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(token);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("author", "Workflow author", authorPassword,
            true, [ApiAccessScopeNames.SubmitTransfer]));
        created.EnsureSuccessStatusCode();
        var authorAccount = (await created.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        var managerPassword = ApiAccessProductionHost.Secret();
        shared.ProtectSecrets(managerPassword);
        using var addedManager = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("reviewer", "Transfer manager", managerPassword,
            true, [ApiAccessScopeNames.ManageTransfers, ApiAccessScopeNames.SubmitTransfer, ApiAccessScopeNames.OperateSharedWorkspace,
                ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.WriteWorkflows, ApiAccessScopeNames.ExecuteWorkflows]));
        addedManager.EnsureSuccessStatusCode();
        var managerAccount = (await addedManager.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var context = await browser.NewContextAsync(desktop);
        await using var manager = await browser.NewContextAsync(desktop);
        var admin = await SignInAsync(manager, shared, "reviewer", managerPassword);
        await Assertions.Expect(admin.GetByRole(AriaRole.Button, new() { Name = "User accounts" })).ToHaveCountAsync(0);
        await OpenPageAsync(admin, "Transfer requests");
        const string name = "Budget signoff";
        var origin = WorkflowId.New();
        var original = await SeedWorkflowAsync(shared, origin, name, "Company template");
        await SeedWorkflowAsync(local, origin, name, "Locally revised template");
        var page = await context.NewPageAsync();
        await page.GotoAsync(new Uri(new UriBuilder(local.HttpsUrl) { Host = "localhost" }.Uri, "/team").ToString());
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await Assertions.Expect(page.GetByRole(AriaRole.Navigation, new() { Name = "Breadcrumb" })
            .GetByRole(AriaRole.Heading, new() { Name = "Prepare transfer" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign out" })).ToHaveCountAsync(0);
        var export = page.GetByRole(AriaRole.Link, new() { Name = "Download workflow " + name });
        await Assertions.Expect(export).ToBeVisibleAsync();
        var href = await export.GetAttributeAsync("href");
        var check = await context.APIRequest.GetAsync(new Uri(new Uri(page.Url), href!).ToString());
        Assert.True(check.Ok, $"Workflow export returned {check.Status}. {local.RedactedLogs()}");
        await check.DisposeAsync();
        var download = await DownloadAsync(page, export);
        await using var stream = await download.CreateReadStreamAsync();
        using var output = new MemoryStream();
        await stream.CopyToAsync(output);
        var bytes = output.ToArray();
        var payload = new FilePayload { Name = "workflow.zip", MimeType = "application/zip", Buffer = bytes };
        var expectedHash = Convert.ToHexString(SHA256.HashData(bytes));
        await ChooseArchiveAsync(page.GetByLabel("Calculate SHA-256 of the downloaded ZIP"), payload);
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new() { HasText = expectedHash })).ToBeVisibleAsync();
        var paired = await page.RunAndWaitForPopupAsync(() => page.GetByRole(AriaRole.Link, new() { Name = "Open shared workspace" }).ClickAsync());
        await Assertions.Expect(paired.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync();
        Assert.Equal(new Uri(shared.HttpsUrl).Authority, new Uri(paired.Url).Authority);
        var author = await SignInAsync(context, shared, "author", authorPassword, paired);
        await OpenPageAsync(author, "Transfer requests");
        await Assertions.Expect(author.Locator("input[type=file]")).ToHaveCountAsync(0);
        await page.CloseAsync();
        await IssueTicketAsync(admin, "author", name, SharedSubmissionKind.Workflow, expectedHash);
        await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        var upload = author.GetByLabel("Upload ZIP for " + name);
        await Assertions.Expect(upload).ToBeVisibleAsync();
        await CaptureAsync(author, "workflow-ticket.png");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Withdraw " + name }).ClickAsync();
        await Assertions.Expect(admin.GetByText("Ticket withdrawn.")).ToBeVisibleAsync();
        await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        await Assertions.Expect(upload).ToHaveCountAsync(0);
        await IssueTicketAsync(admin, "author", name, SharedSubmissionKind.Workflow, expectedHash);
        await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        await ChooseArchiveAsync(upload, new FilePayload { Name = "other.zip", MimeType = "application/zip", Buffer = "another proposal"u8.ToArray() });
        await Assertions.Expect(author.GetByTestId("transfer-request").Filter(new() { HasText = "Upload failed" })).ToContainTextAsync(name);
        await Assertions.Expect(author.GetByText("The ZIP fingerprint does not match", new() { Exact = false })).ToContainTextAsync("new ticket");
        await Assertions.Expect(upload).ToHaveCountAsync(0);
        await IssueTicketAsync(admin, "author", name, SharedSubmissionKind.Workflow, expectedHash);
        await Assertions.Expect(admin.Locator("input[type=file]")).ToHaveCountAsync(0);
        await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        await Assertions.Expect(author.GetByText("Workflow · From reviewer to author", new() { Exact = false }).First).ToBeVisibleAsync();
        await ChooseArchiveAsync(upload, payload);
        await Assertions.Expect(author.GetByTestId("transfer-request").Filter(new() { HasText = "Awaiting review" })).ToContainTextAsync(name);
        await Assertions.Expect(author.Locator("input[type=file]")).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByRole(AriaRole.Button, new() { Name = "Review " + name })).ToHaveCountAsync(0);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        var review = admin.GetByRole(AriaRole.Button, new() { Name = "Review " + name });
        await review.ClickAsync();
        await Assertions.Expect(admin.GetByText("Different native definition content")).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByText("Existing destination records")).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByRole(AriaRole.Button, new() { Name = "Scan and approve for staging" })).ToBeDisabledAsync();
        await admin.GetByLabel("Keep the submission as a separate candidate").CheckAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var scan = scanner.VerifyScanAsync(Convert.ToHexString(SHA256.HashData(bytes)), true, deadline.Token);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Scan and approve for staging" }).ClickAsync();
        await scan;
        await Assertions.Expect(admin.GetByText("Decision recorded: Approved.")).ToBeVisibleAsync();
        await review.ClickAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Create private workflow draft" }).ClickAsync();
        await Assertions.Expect(admin.GetByText("Private workflow draft created:", new() { Exact = false })).ToBeVisibleAsync();
        await using var target = new WorkflowDbContext(new DbContextOptionsBuilder<WorkflowDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var rows = await target.Set<WorkflowDefinitionRecord>().AsNoTracking().Where(row => row.Name == name).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(original.VersionId, rows.Single(row => row.WorkflowId == origin.Value).VersionId);
        var draft = rows.Single(row => row.WorkflowId != origin.Value);
        Assert.Equal(WorkflowLifecycleStatus.Draft, draft.Status);
        Assert.Equal("Locally revised template", draft.Description);
        var sharing = new RemoteTemplatePublicationStore(new Microsoft.EntityFrameworkCore.Infrastructure.PooledDbContextFactory<WorkflowDbContext>(
            new DbContextOptionsBuilder<WorkflowDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options));
        async Task AssertPrivateAsync(WorkflowDefinitionRecord version) {
            var settings = await sharing.GetSharingAsync(RemoteTemplateKind.Workflow, version.WorkflowId, CancellationToken.None, version.CreatedAtUtc);
            Assert.False(settings.ApiAvailable);
            Assert.False(settings.SharedTemplate);
        }
        await AssertPrivateAsync(draft);
        await using var inbox = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var receipt = await inbox.Set<SharedTransferRequest>().SingleAsync(row => row.Name == name && row.State == SharedTransferState.DraftCreated);
        var evidence = System.Text.Json.JsonSerializer.Deserialize<SharedTransferApproval>(receipt.ReviewEvidence!)!;
        Assert.Equal(draft.WorkflowId, evidence.DraftId);
        Assert.Equal(managerAccount.Id, receipt.IssuerId);
        Assert.Equal(authorAccount.Id, receipt.SubmitterId);
        Assert.Equal(managerAccount.Id.ToString("D"), evidence.Reviewer);
        Assert.Equal(expectedHash, evidence.ReviewedDigest);
        Assert.True(receipt.IssuedUtc <= receipt.ReceivedUtc && receipt.ReceivedUtc <= receipt.ReviewedUtc);
        // Restore the durable state that precedes acknowledgement of the committed draft.
        receipt.State = SharedTransferState.CreatingDraft;
        receipt.Revision = Guid.NewGuid();
        receipt.ReviewEvidence = System.Text.Json.JsonSerializer.Serialize(evidence with { DraftId = null });
        await inbox.SaveChangesAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        var recovering = admin.GetByTestId("transfer-request").Filter(new() { Has = admin.GetByText("Creating draft", new() { Exact = true }) });
        await Assertions.Expect(recovering).ToContainTextAsync(name);
        await recovering.GetByRole(AriaRole.Button, new() { Name = "Review " + name, Exact = true }).ClickAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Create private workflow draft" }).ClickAsync();
        await Assertions.Expect(admin.GetByText($"Private workflow draft created: {draft.WorkflowId}.")).ToBeVisibleAsync();
        Assert.Equal(2, await target.Set<WorkflowDefinitionRecord>().CountAsync(row => row.Name == name));

        await using var owners = await browser.NewContextAsync(desktop);
        var owner = await SignInAsync(owners, shared, "admin", adminPassword);
        var run = await manager.NewPageAsync();
        var path = shared.HttpsUrl + $"/agents/workflows/{draft.WorkflowId:D}";
        await run.GotoAsync(path);
        await Assertions.Expect(run.GetByText("No available definitions")).ToBeVisibleAsync();
        await owner.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        await owner.GetByTestId("api-user-card").Filter(new() { HasText = "reviewer" }).GetByTestId("open-account-access").ClickAsync();
        var grants = owner.GetByTestId("account-access-dialog");
        await grants.GetByRole(AriaRole.Tab, new() { Name = "Workflows" }).ClickAsync();
        await SelectGrantAsync(grants, draft.WorkflowId, "Workflow");
        await grants.GetByLabel("Edit", new() { Exact = true }).CheckAsync();
        await grants.GetByLabel("Execute", new() { Exact = true }).CheckAsync();
        await grants.GetByTestId("save-account-access").ClickAsync();
        await Assertions.Expect(grants.GetByText("Access updated.")).ToBeVisibleAsync();
        await run.ReloadAsync();
        await Assertions.Expect(run.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync();
        run = await SignInAsync(manager, shared, "reviewer", managerPassword);
        await run.GotoAsync(path);
        await Assertions.Expect(run.GetByTestId("shared-workflow-inactive")).ToContainTextAsync("Save changes before reviewing");
        await Assertions.Expect(run.GetByTestId("shared-workflow-run")).ToHaveCountAsync(0);
        await CaptureAsync(run, "transfer-workflow-draft.png");
        var preview = run.GetByRole(AriaRole.Button, new() { Name = "Review saved draft" }).Or(
            run.GetByRole(AriaRole.Link, new() { Name = "Review saved draft" }));
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await preview.ClickAsync();
        await run.WaitForURLAsync(path + $"?version={draft.VersionId:D}");
        await run.GetByRole(AriaRole.Button, new() { Name = "Activate reviewed version" }).ClickAsync();
        await run.WaitForURLAsync(path);
        await run.GetByTestId("shared-workflow-run").ClickAsync();
        await run.GetByLabel("Workflow input").FillAsync("Synthetic review");
        await run.GetByRole(AriaRole.Button, new() { Name = "Start run" }).ClickAsync();
        await Assertions.Expect(run.GetByTestId("shared-workflow-result")).ToContainTextAsync("Completed", new() { Timeout = 30000 });
        await run.GetByTestId("workflows-tab-history").ClickAsync();
        await Assertions.Expect(run.GetByTestId("run-activity")).ToContainTextAsync("Completed");
        await CaptureAsync(run, "transfer-workflow-run.png");
        var active = await target.Set<WorkflowDefinitionRecord>().SingleAsync(row => row.WorkflowId == draft.WorkflowId &&
            row.Status == WorkflowLifecycleStatus.Active);
        Assert.NotEqual(draft.VersionId, active.VersionId);
        await AssertPrivateAsync(active);
        Assert.Equal(original.VersionId, (await target.Set<WorkflowDefinitionRecord>().SingleAsync(row => row.WorkflowId == origin.Value)).VersionId);

        var signOutTab = await manager.NewPageAsync();
        await signOutTab.GotoAsync(shared.HttpsUrl + "/team/requests");
        await signOutTab.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await Assertions.Expect(signOutTab.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Assertions.Expect(admin.GetByTestId("transfer-request")).ToHaveCountAsync(0);

    }

    private static async Task<WorkflowDefinitionRecord> SeedWorkflowAsync(ApiAccessProductionHost host, WorkflowId origin, string name,
        string description, WorkflowLifecycleStatus status = WorkflowLifecycleStatus.Draft, LlmCallComponent? modelCall = null) {
        var now = DateTimeOffset.UtcNow;
        var component = modelCall ?? new LlmCallComponent(WorkflowComponentId.New(), "Fixture", Guid.NewGuid(), "fixture-model", WorkflowModality.Text,
            new(0.2, 120, false, string.Empty), "Review a budget", WorkflowValueShape.Text, WorkflowValueShape.Text, AgentPermissionsPolicy.Default, now, now);
        var seed = WorkflowDefinitionValidator.CreateComponentValidationDefinition(component);
        var graph = modelCall is not null ? seed.Graph : seed.Graph with { Nodes = [seed.Graph.Nodes[0], seed.Graph.Nodes[^1]],
            Edges = [seed.Graph.Edges[0] with { TargetNodeId = seed.Graph.Nodes[^1].Id }] };
        var definition = seed with { Id = origin, VersionId = WorkflowVersionId.New(), Name = name, Description = description,
            Status = status, Graph = graph, CreatedAtUtc = now, UpdatedAtUtc = now };
        await using var db = new WorkflowDbContext(new DbContextOptionsBuilder<WorkflowDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var row = WorkflowDefinitionRecord.FromDefinition(definition, 1);
        db.Add(row);
        db.Add(new WorkflowDefinitionHeadRecord { WorkflowId = row.WorkflowId, VersionId = row.VersionId });
        await db.SaveChangesAsync();
        return row;
    }

    private static async Task RaceRevocationAsync(IPage admin, ApiAccessProductionHost host, Project project, Guid memberId, string path) {
        var definition = (await host.Client.GetFromJsonAsync<ProjectDefinitionSnapshot>(path))!;
        await using var gate = new NpgsqlConnection(host.OwnedDatabaseProfile.ConnectionString);
        await gate.OpenAsync();
        await using var transaction = await gate.BeginTransactionAsync();
        await using var holdMembership = new NpgsqlCommand("""
            SELECT 1 FROM "Projects_Memberships"
            WHERE "ProjectId" = @project AND "LifetimeId" = @lifetime AND "AccountId" = @member FOR UPDATE
            """, gate, transaction);
        holdMembership.Parameters.AddWithValue("project", project.Id);
        holdMembership.Parameters.AddWithValue("lifetime", project.LifetimeId);
        holdMembership.Parameters.AddWithValue("member", memberId);
        Assert.Equal(1, await holdMembership.ExecuteScalarAsync());
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await admin.GetByRole(AriaRole.Button, new() { Name = "Remove member" }).ClickAsync();
        var revoker = await WaitForBlockedPidAsync("""
            SELECT waiting.pid FROM pg_locks waiting JOIN pg_locks held USING (transactionid)
            WHERE held.pid = @blocker AND held.granted AND waiting.locktype = 'transactionid' AND NOT waiting.granted
            """, gate.ProcessID);
        var staleWrite = host.Client.PutAsJsonAsync(path + "/definition", new {
            OperationId = Guid.NewGuid(), Expected = definition.Expectation, Scalars = definition.Scalars with { Description = "Late stale write" }
        }, deadline.Token);
        // The writer already holds its operation lock. Periodic attachment reads also wait here but hold no operation lock.
        await WaitForBlockedPidAsync("""
            SELECT waiting.pid FROM pg_locks waiting JOIN pg_locks held USING (locktype, database, classid, objid, objsubid)
            WHERE held.pid = @blocker AND held.granted AND waiting.locktype = 'advisory' AND NOT waiting.granted
              AND EXISTS (SELECT 1 FROM pg_locks operation WHERE operation.pid = waiting.pid AND operation.locktype = 'advisory' AND operation.granted)
            """, revoker);
        await transaction.CommitAsync(deadline.Token);
        using var refused = await staleWrite;
        Assert.True(refused.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.Forbidden,
            $"The queued definition write returned HTTP {(int)refused.StatusCode} after membership was withdrawn.");
        await using var read = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        Assert.Equal("Checked from the member account", await read.Set<Project>().Where(row => row.Id == project.Id)
            .Select(row => row.Description).SingleAsync(deadline.Token));

        async Task<int> WaitForBlockedPidAsync(string sql, int blocker) {
            await using var wait = new NpgsqlCommand(sql, gate, transaction);
            wait.Parameters.AddWithValue("blocker", blocker);
            while (true) {
                if (await wait.ExecuteScalarAsync(deadline.Token) is int pid) {
                    return pid;
                }
                await Task.Delay(30, deadline.Token);
            }
        }
    }

    [Fact]
    public async Task Registered_workspace_cannot_reopen_as_personal_or_as_a_different_shared_identity() {
        await using var host = new ApiAccessProductionHost();
        var admin = ApiAccessProductionHost.Secret();
        var settings = SharedSettings(host);
        await host.StartAsync(admin, overrides: settings, readinessPath: "/health");
        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(admin));
        Assert.Contains("registered workspace mode", rejected.Message, StringComparison.OrdinalIgnoreCase);
        var other = new Dictionary<string, string?>(settings) { [WorkspaceHostingOptions.SectionName + ":InstanceId"] = Guid.NewGuid().ToString("D") };
        rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(admin, overrides: other, readinessPath: "/health"));
        Assert.Contains("registered workspace mode", rejected.Message, StringComparison.OrdinalIgnoreCase);
        await host.StartAsync(admin, overrides: settings, readinessPath: "/health");
        using var page = await host.Client.GetAsync("/team");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
    }

    private static async Task<byte[]> DownloadPersonalProposalAsync(ApiAccessProductionHost local, IBrowserContext context) {
        await using var projects = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>()
            .UseNpgsql(local.OwnedDatabaseProfile.ConnectionString).Options);
        var project = new Project { Name = "Shared engineering", Slug = "local-engineering", Description = "Local proposal",
            CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow };
        projects.Add(project);
        await projects.SaveChangesAsync();
        await using var localServices = await TestApplicationBootstrap.BuildServiceProviderAsync(local.OwnedDatabaseProfile,
            "CanDoItAll.Tests.PersonalTransfer", TestSchemaBootstrapModules.Full, HostServiceSettings(local, []));
        await using var localScope = localServices.CreateAsyncScope();
        var file = await SeedAttachmentAsync(local, project.Id, localScope.ServiceProvider);
        var person = await SeedProposedPersonAsync(local, "Origin company");
        await using (var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(local.OwnedDatabaseProfile.ConnectionString).Options)) {
            work.Add(new ProjectObjectRecord { ProjectId = project.Id, NodeKey = "prepare", ObjectType = ProjectObjectType.WorkItem,
                ObjectSubtype = ProjectObjectSubtypePolicy.Task, Title = "Prepare budget" });
            work.Add(new ProjectWorkAssignmentRecord { ProjectId = project.Id, ProjectLifetimeId = project.LifetimeId, NodeKey = "prepare", PartyId = person,
                IsPrimary = true, AllocationPercent = 60, Source = "crm-hr-ui" });
            await work.SaveChangesAsync();
        }
        var personal = new UriBuilder(local.HttpsUrl) { Host = "localhost" }.Uri;
        Assert.DoesNotContain(await context.CookiesAsync([personal.ToString()]), cookie => cookie.Name.StartsWith("__Host-CanDoItAll-", StringComparison.Ordinal));
        var page = await context.NewPageAsync();
        await page.GotoAsync(new Uri(personal, "/team").ToString());
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        var include = page.GetByLabel("Include assigned people", new() { Exact = false });
        var withoutConsent = await context.APIRequest.GetAsync(new Uri(personal, $"/team/proposals/{project.Id:D}").ToString());
        Assert.Equal(409, withoutConsent.Status);
        await include.CheckAsync();
        var export = page.GetByRole(AriaRole.Link, new() { Name = "Download Shared engineering" });
        await Assertions.Expect(export).ToHaveAttributeAsync("href", $"/team/proposals/{project.Id:D}?includeAssignees=True&requestCosts=False");
        var download = await DownloadAsync(page, export);
        await using var stream = await download.CreateReadStreamAsync();
        using var output = new MemoryStream();
        await stream.CopyToAsync(output);
        var bytes = output.ToArray();
        var inventory = await SharedSubmissionArchive.InspectAsync(bytes, CancellationToken.None);
        Assert.Equal(project.Id, inventory.Manifest.SourceId);
        Assert.Equal(2, inventory.Files.Count);
        var proposed = Assert.Single(inventory.Manifest.People!);
        Assert.Equal("Origin company", proposed.PrimaryOrganization);
        Assert.Equal("casey@example.test", proposed.PublicEmail);
        Assert.Contains(inventory.Files, item => item.Path == PersonalProjectSubmission.DefinitionPath);
        var asset = Assert.Single(inventory.Files, item => item.Path == $"assets/{file.Id:N}/budget.txt");
        Assert.Equal(Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(file.Path))), asset.Sha256);
        await page.CloseAsync();
        return bytes;
    }

    private static async Task ChooseArchiveAsync(ILocator input, FilePayload archive) {
        var chooser = await input.Page.RunAndWaitForFileChooserAsync(() => input.ClickAsync());
        await chooser.SetFilesAsync(archive);
    }

    private static async Task<IDownload> DownloadAsync(IPage page, ILocator link) {
        var path = new Uri(new Uri(page.Url), (await link.GetAttributeAsync("href"))!).AbsolutePath;
        var responses = new List<string>();
        void Observe(object? sender, IResponse response) {
            if (new Uri(response.Url).AbsolutePath == path) {
                responses.Add($"{response.Status} {response.Request.ResourceType}");
            }
        }
        page.Response += Observe;
        try {
            return await page.RunAndWaitForDownloadAsync(() => link.ClickAsync());
        } catch (TimeoutException error) {
            throw new InvalidOperationException($"Download {path} from {new Uri(page.Url).AbsolutePath}. Responses [{string.Join(", ", responses)}]. " +
                $"Visible links [{string.Join(", ", await page.GetByRole(AriaRole.Link).AllTextContentsAsync())}].", error);
        } finally {
            page.Response -= Observe;
        }
    }

    private static async Task<Guid> SeedProposedPersonAsync(ApiAccessProductionHost host, string company) {
        await using var db = new CrmHrDbContext(new DbContextOptionsBuilder<CrmHrDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var person = new Party { DisplayName = "Casey Approver", PartyType = PartyType.Person };
        var organization = new Party { DisplayName = company, PartyType = PartyType.Organization };
        db.AddRange(person, organization);
        db.Add(new PartyContactPoint { PartyId = person.Id, ContactType = PartyContactType.Email, Value = "casey@example.test",
            NormalizedValue = "casey@example.test", IsPrimary = true, IsPublic = true });
        db.Add(new PartyContactPoint { PartyId = person.Id, ContactType = PartyContactType.Email, Value = "private@example.test",
            NormalizedValue = "private@example.test", IsPrimary = false, IsPublic = false });
        db.Add(new PartyOrganizationAffiliation { PersonPartyId = person.Id, OrganizationPartyId = organization.Id, IsPrimary = true });
        await db.SaveChangesAsync();
        return person.Id;
    }

    private static async Task SeedPagedAttachmentsAsync(WorkbenchDbContext db, Guid project, ProjectNodeBindingRecord binding) {
        var ids = Enumerable.Range(0, SharedAttachmentPage.Size + 1).Select(_ => Guid.NewGuid()).Order().ToArray();
        foreach (var id in ids) {
            var name = id == ids[^1] ? "last-page-annex.txt" : $"annex-{id:N}.txt";
            db.Add(new ProjectObjectRecord { Id = id, ProjectId = project, NodeKey = id.ToString("N"), Title = name, ObjectType = ProjectObjectType.File });
            db.Add(new ProjectNodeBindingRecord { ProjectObjectId = id, MediaOriginalFileName = name,
                MediaRelativePath = binding.MediaRelativePath, StorageObjectReferenceJson = binding.StorageObjectReferenceJson });
        }
        await db.SaveChangesAsync();
    }

    private static async Task<(Guid Id, string Path)> SeedAttachmentAsync(ApiAccessProductionHost host, Guid project, IServiceProvider services,
        string name = "budget.txt") {
        var storage = await services.GetRequiredService<IStorageCatalogService>().EnsureBootstrapFileSystemStorageAsync();
        return await WriteAttachmentAsync(host, project, storage.Id, name);
    }

    private static async Task<(Guid Id, string Path)> WriteAttachmentAsync(ApiAccessProductionHost host, Guid project, Guid? storageId, string name) {
        var folder = Directory.CreateDirectory(host.OwnedDatabaseProfile.ManagedFilesRootPath);
        var path = Path.Combine(folder.FullName, name);
        await File.WriteAllTextAsync(path, "Project budget");
        var reference = new StorageObjectReference(storageId, StorageProviderKind.FileSystem, StorageLocatorKind.RelativePath, "managed-files/" + name, name);
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var node = new ProjectObjectRecord { ProjectId = project, NodeKey = Path.GetFileNameWithoutExtension(name), Title = "Budget", ObjectType = ProjectObjectType.File };
        db.Add(node);
        db.Add(new ProjectNodeBindingRecord { ProjectObjectId = node.Id, MediaOriginalFileName = name,
            MediaRelativePath = reference.Locator, StorageObjectReferenceJson = StorageJson.SerializeReference(reference) });
        await db.SaveChangesAsync();
        return (node.Id, path);
    }

    private static async Task IssueTicketAsync(IPage issuer, string userName, string name, SharedSubmissionKind kind, string digest) {
        await issuer.GetByRole(AriaRole.Button, new() { Name = "New transfer ticket" }).ClickAsync();
        await issuer.GetByLabel("Recipient username").FillAsync(userName);
        await issuer.GetByLabel("Proposal type").SelectOptionAsync(kind.ToString());
        await issuer.GetByLabel("Proposal name").FillAsync(name);
        await issuer.GetByLabel("Agreed ZIP SHA-256").FillAsync(digest);
        var send = issuer.GetByRole(AriaRole.Button, new() { Name = "Send ticket" });
        await send.ClickAsync();
        await Assertions.Expect(issuer.GetByRole(AriaRole.Status).Filter(new() { HasText = "Ticket delivered to the recipient’s transfer requests." })).ToBeVisibleAsync(new() { Timeout = 15000 });
        await Assertions.Expect(send).ToHaveCountAsync(0);
    }

    private static async Task ReviewSubmissionAsync(IPage author, IPage admin, TransferScannerFixture scanner, byte[] clean) {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var bytes = await SharedSubmissionArchive.CreateAsync(SharedSubmissionKind.Project, Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "Field inspection", [new("attachments/notes.txt", "CanDoItAllFixtureMarkerForScanner"u8.ToArray()),
                new("attachments/example.ps1", "# fixture only"u8.ToArray())], deadline.Token);
        await Assertions.Expect(author.Locator("input[type=file]")).ToHaveCountAsync(0);
        await IssueTicketAsync(admin, "member", "Field inspection", SharedSubmissionKind.Project, Convert.ToHexString(SHA256.HashData(bytes)));
        await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        await ChooseArchiveAsync(author.GetByLabel("Upload ZIP for Field inspection"), new FilePayload { Name = "proposal.zip", MimeType = "application/zip", Buffer = bytes });
        await Assertions.Expect(author.GetByText("Received for review by the ticket issuer.")).ToBeVisibleAsync();
        await Assertions.Expect(author.GetByRole(AriaRole.Button, new() { Name = "Review Field inspection" })).ToHaveCountAsync(0);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        var review = admin.GetByRole(AriaRole.Button, new() { Name = "Review Field inspection" });
        await review.ClickAsync();
        await Assertions.Expect(admin.GetByText("attachments/example.ps1", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByText("Executable or script", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByText("attachments/notes.txt", new() { Exact = false })).ToBeVisibleAsync();
        await CaptureAsync(admin, "transfer-review.png");
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var scan = scanner.VerifyScanAsync(digest, false, deadline.Token);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Scan and approve for staging" }).ClickAsync();
        await scan;
        await Assertions.Expect(admin.GetByText("Decision recorded: Rejected.")).ToBeVisibleAsync();
        await review.ClickAsync();
        await Assertions.Expect(admin.GetByRole(AriaRole.Button, new() { Name = "Scan and approve for staging" })).ToHaveCountAsync(0);
        await IssueTicketAsync(admin, "member", "Shared engineering", SharedSubmissionKind.Project, Convert.ToHexString(SHA256.HashData(clean)));
        await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        await ChooseArchiveAsync(author.GetByLabel("Upload ZIP for Shared engineering"), new FilePayload { Name = "revised.zip", MimeType = "application/zip", Buffer = clean });
        await Assertions.Expect(author.GetByTestId("transfer-request").Filter(new() { HasText = "Awaiting review" })).ToContainTextAsync("Shared engineering");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Review Shared engineering" }).ClickAsync();
        await Assertions.Expect(admin.GetByText("Existing destination records")).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByText("Different company from the proposal")).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByText("Nodes 2 · Links 0 · Attachments 1 · Assignments 1")).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByText("private@example.test", new() { Exact = false })).ToHaveCountAsync(0);
        await admin.GetByLabel("Keep the submission as a separate candidate").CheckAsync();
        scan = scanner.VerifyScanAsync(Convert.ToHexString(SHA256.HashData(clean)), true, deadline.Token);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Scan and approve for staging" }).ClickAsync();
        await scan;
        await Assertions.Expect(admin.GetByText("Decision recorded: Approved.")).ToBeVisibleAsync();
        await Assertions.Expect(admin.GetByRole(AriaRole.Button, new() { Name = "Field inspection", Exact = true })).ToHaveCountAsync(0);
    }

    private static async Task VerifyResourceDraftAsync(ApiAccessProductionHost shared, IPage admin, IPage author,
        TransferScannerFixture scanner, Guid mappedParty) {
        var review = admin.GetByRole(AriaRole.Button, new() { Name = "Review Shared engineering" });
        await review.ClickAsync();
        var submit = admin.GetByRole(AriaRole.Button, new() { Name = "Create project draft without earlier charges" });
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await admin.GetByLabel("Copy reviewed files").CheckAsync();
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await admin.GetByLabel("Destination for Casey Approver").SelectOptionAsync(mappedParty.ToString("D"));
        await Assertions.Expect(submit).ToBeEnabledAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var hash = Convert.ToHexString(SHA256.HashData("Project budget"u8));
        var scan = scanner.VerifyScanAsync(hash, false, deadline.Token);
        await submit.ClickAsync();
        await scan;
        await Assertions.Expect(admin.GetByText("The scanner rejected this file.")).ToBeVisibleAsync();
        var connection = shared.OwnedDatabaseProfile.ConnectionString;
        await using var projects = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(connection).Options);
        Assert.Single(await projects.Set<Project>().Where(row => row.Name == "Shared engineering").ToArrayAsync());
        scan = scanner.VerifyScanAsync(hash, true, deadline.Token);
        await submit.ClickAsync();
        await scan;
        await Assertions.Expect(admin.GetByText("Project draft created ·", new() { Exact = false })).ToBeVisibleAsync();
        await review.ClickAsync();
        await Assertions.Expect(admin.GetByText("Copied files · 1 · Mapped people · 1")).ToBeVisibleAsync();
        await CaptureAsync(admin, "transfer-project-resources.png");
        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(connection).Options);
        var assignment = await work.Set<ProjectWorkAssignmentRecord>().SingleAsync(row => row.PartyId == mappedParty);
        var draft = await projects.Set<Project>().SingleAsync(row => row.Id == assignment.ProjectId);
        Assert.Equal(draft.LifetimeId, assignment.ProjectLifetimeId);
        Assert.True(assignment.IsPrimary);
        Assert.Equal(60, assignment.AllocationPercent);
        Assert.NotEqual("prepare", assignment.NodeKey);
        var nodes = await work.Set<ProjectObjectRecord>().Where(row => row.ProjectId == draft.Id).ToListAsync();
        Assert.Equal("Prepare budget", nodes.Single(node => node.NodeKey == assignment.NodeKey).Title);
        var file = nodes.Single(node => node.ObjectType == ProjectObjectType.File);
        var url = $"{shared.HttpsUrl}/team/attachments/{draft.Id:D}/{draft.LifetimeId:D}/{file.Id:D}";
        var content = await admin.Context.APIRequest.GetAsync(url);
        Assert.Equal(200, content.Status);
        Assert.Equal("Project budget", await content.TextAsync());
        Assert.Equal(404, (await author.Context.APIRequest.GetAsync(url)).Status);
    }

    private static async Task<(Project Project, Guid Party)> SeedTaskAsync(ApiAccessProductionHost host) {
        var connection = host.OwnedDatabaseProfile.ConnectionString;
        await using var projects = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(connection).Options);
        var project = await projects.Set<Project>().AsNoTracking().SingleAsync(row => row.Name == "Shared engineering");
        await using var crm = new CrmHrDbContext(new DbContextOptionsBuilder<CrmHrDbContext>().UseNpgsql(connection).Options);
        var assigned = new Party { DisplayName = "Pat Assigned", PartyType = PartyType.Person, Notes = "PRIVATE party note" };
        var unrelated = new Party { DisplayName = "PRIVATE unrelated", PartyType = PartyType.Person };
        crm.AddRange(assigned, unrelated);
        await crm.SaveChangesAsync();
        await using var workbench = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(connection).Options);
        var node = new ProjectObjectRecord { ProjectId = project.Id, NodeKey = "review", ObjectType = ProjectObjectType.WorkItem,
            ObjectSubtype = ProjectObjectSubtypePolicy.Task, Title = "Review proposal", Notes = "PRIVATE node notes" };
        workbench.AddRange(node,
            new ProjectObjectRecord { ProjectId = project.Id, NodeKey = "workflow", ObjectType = ProjectObjectType.WorkflowDefinition,
                Title = "Review approvals", Notes = "PRIVATE workflow settings" },
            new ProjectObjectRecord { ProjectId = project.Id, NodeKey = "process", ObjectType = ProjectObjectType.ProcessDefinition,
                Title = "Onboarding checklist", Notes = "PRIVATE process steps" });
        workbench.AddRange(
            new ProjectWorkAssignmentRecord { ProjectId = project.Id, ProjectLifetimeId = project.LifetimeId, NodeKey = node.NodeKey, PartyId = assigned.Id, Notes = "PRIVATE assignment" },
            new ProjectWorkAssignmentRecord { ProjectId = project.Id, ProjectLifetimeId = Guid.NewGuid(), NodeKey = node.NodeKey, PartyId = unrelated.Id });
        await workbench.SaveChangesAsync();
        return (project, assigned.Id);
    }

    [Fact]
    public async Task Entra_v2_code_flow_maps_the_registered_subject_and_denies_a_different_subject_with_the_same_login_name() {
        await using var shared = new ApiAccessProductionHost();
        await using var issuer = new EntraOidcTestIssuer(shared.RootPath, shared.HttpsUrl + "/team/oidc-callback");
        await issuer.StartAsync();
        await ConfigureFederationAsync(shared, issuer.Authority, EntraOidcTestIssuer.ClientId, issuer.ClientSecret,
            issuer.RootCertificatePath, EntraOidcTestIssuer.MappedSubject);

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var allowed = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await allowed.NewPageAsync();
        await page.GotoAsync(shared.HttpsUrl + "/team");
        await page.GetByRole(AriaRole.Link, new() { Name = "Sign in with your organization" }).ClickAsync();
        await ExpectFederatedWorkspaceAsync(page, shared);
        issuer.Subject = "another-subject";
        await using var unmapped = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var denied = await unmapped.NewPageAsync();
        await denied.GotoAsync(shared.HttpsUrl + "/team");
        var response = await denied.RunAndWaitForResponseAsync(
            () => denied.GetByRole(AriaRole.Link, new() { Name = "Sign in with your organization" }).ClickAsync(),
            candidate => new Uri(candidate.Url).AbsolutePath == "/team/oidc-callback");
        Assert.Equal((int)HttpStatusCode.Forbidden, response.Status);
        var newTab = await unmapped.NewPageAsync();
        await newTab.GotoAsync(shared.HttpsUrl + "/team");
        await Assertions.Expect(newTab.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync();
        Assert.Equal(2, issuer.RedeemedCodes);
    }

    [SharedWorkspaceFixtureFact(SharedWorkspaceFixtureFactAttribute.Keycloak, "1")]
    public async Task Keycloak_realm_authenticates_a_project_member_through_the_production_callback() {
        await using var shared = new ApiAccessProductionHost();
        await using var issuer = new KeycloakOidcFixture(shared.RootPath);
        await issuer.StartAsync(shared.HttpsUrl + "/team/oidc-callback");
        shared.ProtectSecrets(issuer.Password);
        await ConfigureFederationAsync(shared, issuer.Authority, KeycloakOidcFixture.ClientId, issuer.ClientSecret,
            issuer.RootCertificatePath, issuer.Subject);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(shared.HttpsUrl + "/team");
        await page.GetByRole(AriaRole.Link, new() { Name = "Sign in with your organization" }).ClickAsync();
        await page.Locator("input[name=username]").FillAsync(KeycloakOidcFixture.UserName);
        await page.Locator("input[name=password]").FillAsync(issuer.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true }).ClickAsync();
        await ExpectFederatedWorkspaceAsync(page, shared);
    }

    [SharedWorkspaceFixtureFact(SharedWorkspaceFixtureFactAttribute.Keycloak, "1")]
    public async Task Keycloak_recovers_a_company_password_through_the_real_mailbox_and_returns_to_the_shared_workspace() {
        await using var shared = new ApiAccessProductionHost();
        await using var issuer = new KeycloakOidcFixture(shared.RootPath);
        await issuer.StartAsync(shared.HttpsUrl + "/team/oidc-callback");
        await ConfigureFederationAsync(shared, issuer.Authority, KeycloakOidcFixture.ClientId, issuer.ClientSecret,
            issuer.RootCertificatePath, issuer.Subject);
        var replacement = ApiAccessProductionHost.Secret();
        shared.ProtectSecrets(replacement);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(shared.HttpsUrl + "/team/password-recovery");
        await page.GetByRole(AriaRole.Link, new() { Name = "Recover company login" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Forgot Password?" }).ClickAsync();
        await page.Locator("input[name=username]").FillAsync(KeycloakOidcFixture.UserName);
        await page.Locator("input[type=submit],button[type=submit]").First.ClickAsync();
        var link = await issuer.ReadResetLinkAsync();
        shared.ProtectSecrets(link.AbsoluteUri);
        await page.GotoAsync(link.AbsoluteUri);
        await page.Locator("input[name=password-new]").FillAsync(replacement);
        await page.Locator("input[name=password-confirm]").FillAsync(replacement);
        await page.Locator("input[type=submit],button[type=submit]").First.ClickAsync();
        if (new Uri(page.Url).GetLeftPart(UriPartial.Authority) == new Uri(issuer.Authority).GetLeftPart(UriPartial.Authority)) {
            await page.GotoAsync(shared.HttpsUrl + "/");
            await page.GetByRole(AriaRole.Link, new() { Name = "Sign in with your organization" }).ClickAsync();
            if (await page.Locator("input[name=username]").IsVisibleAsync()) {
                await page.Locator("input[name=username]").FillAsync(KeycloakOidcFixture.UserName);
                await page.Locator("input[name=password]").FillAsync(replacement);
                await page.Locator("input[type=submit],button[type=submit]").First.ClickAsync();
            }
        }
        await ExpectFederatedWorkspaceAsync(page, shared);
    }

    private static async Task ConfigureFederationAsync(ApiAccessProductionHost shared, string authority, string clientId, string secret,
        string certificate, string subject) {
        var admin = ApiAccessProductionHost.Secret();
        var memberPassword = ApiAccessProductionHost.Secret();
        shared.ProtectSecrets(memberPassword, secret);
        var settings = SharedSettings(shared);
        await shared.StartAsync(admin, overrides: settings, readinessPath: "/health");
        using var signIn = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", admin));
        signIn.EnsureSuccessStatusCode();
        var token = (await signIn.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(token);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("federated", "Federated member",
            memberPassword, true, [ApiAccessScopeNames.ReadProjects]));
        created.EnsureSuccessStatusCode();
        var member = (await created.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        shared.Client.DefaultRequestHeaders.Authorization = null;
        var oidc = WorkspaceHostingOptions.SectionName + ":OpenIdConnect";
        settings[oidc + ":Authority"] = authority;
        settings[oidc + ":ClientId"] = clientId;
        settings[oidc + ":ClientSecret"] = secret;
        settings[oidc + ":TrustedRootCertificatePath"] = certificate;
        settings[oidc + ":Accounts:" + subject] = member.Id.ToString("D");
        await shared.StartAsync(admin, overrides: settings, readinessPath: "/health");
    }

    private static async Task ExpectFederatedWorkspaceAsync(IPage page, ApiAccessProductionHost shared) {
        try {
            await page.WaitForURLAsync(shared.HttpsUrl + "/");
            await ExpectDashboardAsync(page);
            var dashboard = page.GetByTestId("dashboard-top-grid");
            await dashboard.GetByRole(AriaRole.Heading, new() { Name = "Recently updated projects" }).WaitForAsync();
            await Assertions.Expect(dashboard).ToContainTextAsync("No projects yet");
        } catch (PlaywrightException error) {
            throw new InvalidOperationException(shared.RedactedLogs(), error);
        }
        await Assertions.Expect(page.GetByLabel("New project")).ToHaveCountAsync(0);
    }

    private static Dictionary<string, string?> SharedSettings(ApiAccessProductionHost host) {
        var profile = DatabaseProfileControlPlaneService.GetConfiguredPostgreSqlProfileId(new NpgsqlConnectionStringBuilder(host.OwnedDatabaseProfile.ConnectionString));
        return new() {
            [$"{WorkspaceHostingOptions.SectionName}:Mode"] = nameof(WorkspaceHostingMode.Shared),
            [$"{WorkspaceHostingOptions.SectionName}:InstanceId"] = Guid.NewGuid().ToString("D"),
            [$"{WorkspaceHostingOptions.SectionName}:ProfileId"] = profile.ToString("D")
        };
    }

    private static async Task<IPage> SignInAsync(IBrowserContext context, ApiAccessProductionHost host, string user, string password,
        IPage? opened = null, bool captureLogin = false) {
        var page = opened ?? await context.NewPageAsync();
        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.Response += (_, response) => {
            if (response.Status >= 400) {
                failures.Enqueue($"{new Uri(response.Url).AbsolutePath} {response.Status}");
            }
        };
        page.PageError += (_, error) => failures.Enqueue(error);
        if (opened is null) {
            await page.GotoAsync(host.HttpsUrl + "/");
        }
        if (captureLogin) {
            await Assertions.Expect(page.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync();
            await CaptureAsync(page, "sign-in.png");
        }
        await page.GetByLabel("Account", new() { Exact = true }).FillAsync(user);
        var passwordField = page.GetByLabel("Password", new() { Exact = true });
        await page.GetByLabel("Account", new() { Exact = true }).PressAsync("Enter");
        await Assertions.Expect(passwordField).ToBeFocusedAsync();
        await passwordField.FillAsync(password);
        await passwordField.PressAsync("Enter");
        try {
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign out" })).ToBeVisibleAsync(new() { Timeout = 20000 });
            await Assertions.Expect(page.GetByTestId("dashboard-top-grid")).ToBeVisibleAsync(new() { Timeout = 20000 });
            await ExpectDashboardAsync(page);
        } catch (PlaywrightException error) {
            throw new InvalidOperationException(new Uri(page.Url).AbsolutePath + Environment.NewLine + await page.Locator("body").InnerTextAsync()
                + Environment.NewLine + string.Join(Environment.NewLine, failures) + Environment.NewLine + host.RedactedLogs(), error);
        }
        return page;
    }

    private static async Task ExpectDashboardAsync(IPage page) {
        Assert.Equal("/", new Uri(page.Url).AbsolutePath);
        await Assertions.Expect(page.Locator("[data-testid='app-shell-sidebar'][data-navigation-rows]:not([inert])")).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Navigation, new() { Name = "Breadcrumb" })
            .GetByRole(AriaRole.Heading, new() { Name = "Dashboard" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Quick actions" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" })).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("database-startup-modal")).ToHaveCountAsync(0);
    }

    private static async Task OpenPageAsync(IPage page, string name) {
        var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Primary navigation" });
        var button = nav.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
        if (await button.IsVisibleAsync()) {
            await button.ClickAsync();
        } else {
            await nav.GetByRole(AriaRole.Button, new() { Name = "More pages" }).ClickAsync();
            await nav.GetByRole(AriaRole.Menuitem, new() { Name = name, Exact = true }).ClickAsync();
        }
        await Assertions.Expect(page.GetByRole(AriaRole.Navigation, new() { Name = "Breadcrumb" })
            .GetByRole(AriaRole.Heading, new() { Name = name, Exact = true })).ToBeVisibleAsync(new() { Timeout = 20000 });
    }

    private static async Task CaptureAsync(IPage page, string name) {
        var directory = Directory.CreateDirectory(Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "users-logins"));
        await page.ScreenshotAsync(new() { Path = Path.Combine(directory.FullName, name) });
    }

    private static async Task AssignAsync(IPage admin, Guid account, ProjectMemberRole role, string? userName = null) {
        await admin.GetByLabel("Username or account ID", new() { Exact = true }).FillAsync(userName ?? account.ToString("D"));
        await admin.GetByLabel("Project role").SelectOptionAsync(role.ToString());
        await admin.GetByRole(AriaRole.Button, new() { Name = "Assign role" }).ClickAsync();
        await Assertions.Expect(admin.GetByTestId($"project-member-{account:D}")).ToContainTextAsync(role.ToString());
    }
}
