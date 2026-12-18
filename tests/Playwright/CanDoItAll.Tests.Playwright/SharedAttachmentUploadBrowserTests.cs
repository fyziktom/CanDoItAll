using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Playwright.Smoke;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static async Task<(Project Project, ApiUserDetails Manager)> StartFileProjectAsync(
        ApiAccessProductionHost host, string password, TransferScannerFixture scanner) {
        var settings = SharedServiceSettings(host);
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await host.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var login = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        host.ProtectSecrets(token);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var creation = await host.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("manager", "Owner", password, true,
            [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects]));
        creation.EnsureSuccessStatusCode();
        var manager = (await creation.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        host.Client.DefaultRequestHeaders.Authorization = null;
        var project = new Project { Name = "Document review", Slug = "review" };
        await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        db.Add(project);
        await db.SaveChangesAsync();
        db.Add(new ProjectMembership { AccountId = manager.Id, ProjectId = project.Id, LifetimeId = project.LifetimeId,
            Role = ProjectMemberRole.Manager, Features = ProjectWorkspaceAccess.ChangeFileContent });
        await db.SaveChangesAsync();
        return (project, manager);
    }

    [Fact]
    public async Task Manager_can_open_a_new_pdf_on_the_canvas_without_reloading() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        using var scanner = new TransferScannerFixture();
        var (project, manager) = await StartFileProjectAsync(host, password, scanner);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } });
        var page = await SignInAsync(context, host, manager.UserName, password);
        await page.GotoAsync(host.HttpsUrl + $"/projects/{project.Id:D}/structure");
        var canvas = page.GetByTestId("project-structure-canvas-loaded");
        await canvas.WaitForAsync();
        var toolbox = page.GetByTestId("project-structure-toolbox-window");
        var toggle = page.GetByTestId("project-structure-toolbox-toggle");
        await toggle.ClickAsync();
        await toolbox.GetByTestId("project-structure-toolbox-group-assets").ClickAsync();
        await toolbox.GetByTestId("project-structure-toolbox-add-file-pdf").ClickAsync();
        var composer = page.Locator(".cw-canvas-composer.is-dialog");
        await CanvasComposerUi.ShowFieldAsync(composer, composer.Locator(".cw-canvas-composer__dropzone"));
        var upload = AppSmokeTests.BuildValidPreviewPdf("minutes.pdf");
        await composer.Locator(".cw-canvas-composer__file-input").SetInputFilesAsync(upload);
        await Assertions.Expect(composer.Locator(".cw-canvas-composer__upload-summary")).ToContainTextAsync(upload.Name);
        var title = composer.Locator(".cw-canvas-composer__input").First;
        await CanvasComposerUi.ShowFieldAsync(composer, title);
        await title.FillAsync("Meeting minutes");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var scan = scanner.VerifyScanAsync(Convert.ToHexString(SHA256.HashData(upload.Buffer)), true, deadline.Token);
        await composer.Locator(".cw-canvas-composer__actions .cw-button[data-tone='accent']").ClickAsync();
        await scan;
        await Assertions.Expect(composer).ToHaveCountAsync(0);
        await Assertions.Expect(canvas).ToContainTextAsync("Nodes 2");
        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var file = await work.Set<ProjectObjectRecord>().AsNoTracking().SingleAsync(row => row.ProjectId == project.Id && row.ObjectType == ProjectObjectType.File);
        Assert.Equal("Meeting minutes", file.Title);
        if (await toolbox.IsVisibleAsync()) {
            await toggle.ClickAsync();
            await Assertions.Expect(toolbox).ToBeHiddenAsync();
        }
        var inspector = page.GetByTestId("project-structure-selection-window");
        await inspector.GetByRole(AriaRole.Button, new() { Name = "Hide window", Exact = true }).ClickAsync();
        await Assertions.Expect(inspector).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Fit canvas", Exact = true }).ClickAsync();
        await AppSmokeTests.PhysicalDoubleClickCanvasNodeAsync(page, $".cw-node[data-node-id='{file.NodeKey}']");
        var preview = page.GetByTestId("project-structure-direct-file-interaction");
        await Assertions.Expect(preview.GetByTestId("file-interaction")).ToHaveAttributeAsync("data-state", "loaded");
        await AppSmokeTests.WaitForRenderedPdfAsync(page, preview.GetByTestId("interaction-pdf-view"));
        Assert.Equal($"/projects/{project.Id:D}/structure", new Uri(page.Url).AbsolutePath);
        var link = $"{host.HttpsUrl}/team/attachments/{project.Id:D}/{project.LifetimeId:D}/{file.Id:D}";
        var download = await context.APIRequest.GetAsync(link);
        Assert.Equal(200, download.Status);
        Assert.Equal(upload.Buffer, await download.BodyAsync());

        var exclusion = new ProjectMemberFileGrant {
            ProjectId = project.Id, LifetimeId = project.LifetimeId, NodeId = file.Id, AccountId = manager.Id,
            Decision = ProjectFileDecision.Excluded, ContentHash = string.Empty, BindingHash = string.Empty
        };
        await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        db.Add(exclusion);
        await db.SaveChangesAsync();
        Assert.Equal(404, (await context.APIRequest.GetAsync(link)).Status);
        await Assertions.Expect(preview).ToHaveCountAsync(0, new() { Timeout = 20000 });
        await Assertions.Expect(canvas).ToContainTextAsync("Nodes 1");
        db.Remove(exclusion);
        await db.SaveChangesAsync();
        await Assertions.Expect(canvas).ToContainTextAsync("Nodes 2", new() { Timeout = 20000 });
        Assert.Equal(200, (await context.APIRequest.GetAsync(link)).Status);
    }

    [Fact]
    public async Task Canvas_files_can_preview_a_new_resources_upload_in_an_existing_tab_and_retire_after_revocation() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        using var scanner = new TransferScannerFixture();
        var (project, manager) = await StartFileProjectAsync(host, password, scanner);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } });
        var canvas = await SignInAsync(context, host, manager.UserName, password);
        await canvas.GotoAsync(host.HttpsUrl + $"/projects/{project.Id:D}/structure");
        var projected = canvas.GetByTestId("project-structure-canvas-loaded");
        await projected.WaitForAsync();
        await Assertions.Expect(projected).ToContainTextAsync("Nodes 1");
        var resources = await context.NewPageAsync();
        await resources.GotoAsync(host.HttpsUrl + $"/resources?project={project.Id:D}");
        await resources.GetByTestId("resources-add-file").ClickAsync();
        const string name = "review.txt";
        const string marker = "Notes added after opening the structure";
        var bytes = System.Text.Encoding.UTF8.GetBytes(marker);
        var chooser = await resources.RunAndWaitForFileChooserAsync(() => resources.GetByTestId("project-file-input").ClickAsync());
        await chooser.SetFilesAsync(new FilePayload { Name = name, MimeType = "text/plain", Buffer = bytes });
        await Assertions.Expect(resources.GetByTestId("project-file-dialog")).ToContainTextAsync(name);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var scan = scanner.VerifyScanAsync(Convert.ToHexString(SHA256.HashData(bytes)), true, deadline.Token);
        await resources.GetByTestId("attach-project-file").ClickAsync();
        await scan;
        await AssertReadablePreviewAsync(resources.GetByTestId("file-interaction"), marker);
        await canvas.BringToFrontAsync();
        await canvas.GetByTestId("project-structure-files-toggle").ClickAsync();
        var collection = canvas.GetByTestId("project-structure-file-browser-window");
        await collection.GetByText(name, new() { Exact = true }).First.DblClickAsync();
        await AssertReadablePreviewAsync(collection.GetByTestId("file-interaction"), marker);
        var downloadLink = collection.GetByTestId("project-structure-file-browser-download");
        var href = await downloadLink.GetAttributeAsync("href");
        Assert.NotNull(href);
        var downloaded = await canvas.RunAndWaitForDownloadAsync(() => downloadLink.ClickAsync());
        Assert.Equal(name, downloaded.SuggestedFilename);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(await downloaded.PathAsync()));

        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var file = await work.Set<ProjectObjectRecord>().AsNoTracking().SingleAsync(row => row.ProjectId == project.Id && row.ObjectType == ProjectObjectType.File);
        await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        db.Add(new ProjectMemberFileGrant {
            ProjectId = project.Id, LifetimeId = project.LifetimeId, NodeId = file.Id, AccountId = manager.Id,
            Decision = ProjectFileDecision.Excluded, ContentHash = string.Empty, BindingHash = string.Empty
        });
        await db.SaveChangesAsync();
        await Assertions.Expect(collection.GetByTestId("file-interaction")).ToHaveCountAsync(0, new() { Timeout = 20000 });
        await Assertions.Expect(downloadLink).ToHaveCountAsync(0);
        var revoked = await context.APIRequest.GetAsync(new Uri(new Uri(canvas.Url), href).AbsoluteUri);
        Assert.Equal(404, revoked.Status);
        await Assertions.Expect(resources.GetByTestId("file-interaction")).ToHaveCountAsync(0, new() { Timeout = 20000 });
    }
}
