using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Approved_templates_create_unpublished_copies_without_copying_runtime_access() {
        await using var local = new ApiAccessProductionHost();
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var submitPassword = ApiAccessProductionHost.Secret();
        using var scanner = new TransferScannerFixture();
        var settings = SharedSettings(shared);
        settings[SharedTransferOptions.SectionName + ":Enabled"] = "true";
        settings[SharedTransferOptions.SectionName + ":EnableTemplateDrafts"] = "true";
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await local.StartAsync(password, overrides: new Dictionary<string, string?> {
            [SharedTransferOptions.SectionName + ":Enabled"] = "true"
        });
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        shared.ProtectSecrets(submitPassword);
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(token);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("author", "Template author",
            submitPassword, true, [ApiAccessScopeNames.SubmitTransfer]));
        created.EnsureSuccessStatusCode();
        const string agentName = "Regional analyst";
        const string prompt = "Compare delivery risks against the project brief.";
        const string processName = "Business plan development";
        await using var services = await TestApplicationBootstrap.BuildServiceProviderAsync(local.OwnedDatabaseProfile,
            "CanDoItAll.Tests.TemplateSource", TestSchemaBootstrapModules.Full, HostServiceSettings(local, []));
        await using var scope = services.CreateAsyncScope();
        const string nestedName = ".NET implementation slice with atomic validation";
        var client = scope.ServiceProvider.GetRequiredService<IProcessWorkspaceProjectionClient>();
        ProcessDefinitionCatalogItemKey key = new("dotnet-development-slice");
        ProcessWorkspaceShellRequest request = new(ProcessWorkspaceShellScope.Global, new(null, null, null),
            new(null, key, ProcessDefinitionCatalogScopeKind.All, 50),
            new(null, ProcessTemplateCatalogCategoryKind.Roles, null, ProcessTemplateCatalogPreviewTabKind.Overview, 150), false);
        var processEditor = (await client.GetShellAsync(request)).DefinitionCatalog.SelectedEditor!;
        var catalog = processEditor.TemplateCatalog!;
        var role = catalog.Items.First(item => item.Kind == ProcessTemplateCatalogItemKind.Role);
        var import = await client.ExecuteTemplateImportCommandAsync(new(ProcessWorkspaceShellScope.Global, key,
            ProcessTemplateImportCommandKind.ImportRole, role.Key, catalog.VersionToken, catalog.Query, processEditor.StepEditor!.SelectedStepKey));
        Assert.Equal(ProcessTemplateImportCommandStatus.Accepted, import.Receipt.Status);
        var origin = scope.ServiceProvider.GetRequiredService<IProcessAuthoringContext>().DatabaseProfileId;
        var original = await scope.ServiceProvider.GetRequiredService<IProcessAuthoringStore>().ReadAsync(new(origin, Guid.Empty, Guid.Empty, key.Value));
        var expected = await scope.ServiceProvider.GetRequiredService<ProcessExecutableDefinitionResolver>()
            .ReviewGlobalDependenciesAsync(original!.Content, default);
        var source = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var sourceAgent = await source.SaveAgentAsync(new AgentEditorModel {
            Name = agentName, Instructions = prompt, Status = AgentLifecycleStatus.Draft, SharedTemplate = true,
            ProjectStructureAccess = new() { AllowAllProjects = true, CanRead = true, CanWriteTasks = true },
            WorkspaceToolAccess = new() { CanReadFiles = true }
        });

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var authorContext = await browser.NewContextAsync(desktop);
        await using var adminContext = await browser.NewContextAsync(desktop);
        var page = await authorContext.NewPageAsync();
        var personal = new UriBuilder(local.HttpsUrl) { Host = "localhost" }.Uri;
        await page.GotoAsync(new Uri(personal, "/team").ToString());
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.GetByRole(AriaRole.Button, new() { Name = "List templates" }).ClickAsync();
        var admin = await SignInAsync(adminContext, shared, "admin", password);
        var author = await SignInAsync(authorContext, shared, "author", submitPassword);
        await OpenPageAsync(admin, "Transfer requests");
        await OpenPageAsync(author, "Transfer requests");
        await SubmitAsync(SharedSubmissionKind.Process, processName);
        await SubmitAsync(SharedSubmissionKind.Process, nestedName);
        const string conflictName = "Mismatched subprocess version";
        await SubmitAsync(SharedSubmissionKind.Process, nestedName, changeDependency: true);
        await SubmitAsync(SharedSubmissionKind.AgentTemplate, agentName);

        await using var destination = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.TemplateTarget", TestSchemaBootstrapModules.Full, HostServiceSettings(shared, settings));
        await using var current = destination.CreateAsyncScope();
        var agents = current.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var copied = Assert.Single((await agents.LoadCatalogSnapshotAsync(CancellationToken.None)).Snapshot.Catalog.Agents, agent => agent.Name == agentName);
        Assert.NotEqual(sourceAgent, copied.Id);
        Assert.Equal(AgentLifecycleStatus.Draft, copied.Status);
        Assert.Equal(prompt, copied.Instructions);
        Assert.Null(copied.ProviderProfileId);
        Assert.Empty(copied.Capabilities);
        var editor = await agents.GetAgentEditorAsync(copied.Id);
        Assert.False(editor.WorkspaceToolAccess.CanReadFiles);
        Assert.False(editor.Permissions.CanUseTools);
        Assert.False(editor.Permissions.CanAskOtherAgents);
        Assert.True(editor.Permissions.RequiresApprovalForExternalCalls);
        Assert.False(editor.ProjectStructureAccess.CanRead);
        Assert.False(editor.ProjectStructureAccess.CanWriteTasks);
        var store = current.ServiceProvider.GetRequiredService<IProcessAuthoringStore>();
        var profile = current.ServiceProvider.GetRequiredService<IProcessAuthoringContext>().DatabaseProfileId;
        var process = Assert.Single(await store.ListAsync(profile, Guid.Empty, Guid.Empty), item => item.Name == processName);
        Assert.StartsWith("transfer-", process.Address.DefinitionKey);
        Assert.Equal(ProcessAuthoringLifecycle.Draft, process.Lifecycle);
        Assert.Null(process.PublishedId);
        Assert.NotEmpty((await store.ReadAsync(process.Address))!.Content.Definition.Steps);

        var drafts = await store.ListAsync(profile, Guid.Empty, Guid.Empty);
        Assert.DoesNotContain(drafts, item => item.Name == conflictName);
        var nested = Assert.Single(drafts, item => item.Name == nestedName);
        var saved = (await store.ReadAsync(nested.Address))!;
        Assert.Equal(ProcessAuthoringLifecycle.Draft, saved.Lifecycle);
        Assert.Null(saved.PublishedId);
        Assert.Single(saved.Content.Imports);
        Assert.Empty(saved.Content.Dependencies);
        Assert.Equal("dotnet.product-baseline", Assert.Single(saved.Content.Definition.LaunchDriverActivations).DriverKey);
        var resolver = current.ServiceProvider.GetRequiredService<ProcessExecutableDefinitionResolver>();
        var dependencies = await resolver.ReviewGlobalDependenciesAsync(saved.Content, default);
        Assert.Equal(expected.OrderBy(pair => pair.Key), dependencies.OrderBy(pair => pair.Key));
        Assert.Contains("dotnet-solution-setup", dependencies.Keys);
        Assert.Contains("dotnet-quality-repair", dependencies.Keys);

        async Task SubmitAsync(SharedSubmissionKind kind, string name, bool changeDependency = false) {
            var download = await DownloadAsync(page, page.GetByRole(AriaRole.Link, new() { Name = $"Download {kind} {name}", Exact = true }));
            await using var input = await download.CreateReadStreamAsync();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            var bytes = buffer.ToArray();
            if (changeDependency) {
                var manifest = (await SharedSubmissionArchive.InspectAsync(bytes, default)).Manifest;
                using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
                var path = Assert.Single(manifest.Files).Path;
                await using var stream = archive.GetEntry(path)!.Open();
                var package = (await JsonNode.ParseAsync(stream))!.AsObject();
                var content = ProcessAuthoringCodec.Read(package["content"]!.GetValue<string>());
                name = conflictName;
                content.Definition.DisplayName = name;
                package["content"] = ProcessAuthoringCodec.Write(content);
                package["subprocesses"]!["dotnet-solution-setup"] = new string('0', 64);
                var data = JsonSerializer.SerializeToUtf8Bytes(package);
                Guid revision = new(SHA256.HashData(data).AsSpan(0, 16));
                bytes = await SharedSubmissionArchive.CreateAsync(kind, manifest.SourceProfileId, manifest.SourceId, revision, name, [new(path, data)], default);
            }
            var digest = Convert.ToHexString(SHA256.HashData(bytes));
            await IssueTicketAsync(admin, "author", name, kind, digest);
            await author.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
            await ChooseArchiveAsync(author.GetByLabel("Upload ZIP for " + name), new FilePayload { Name = "draft.zip", MimeType = "application/zip", Buffer = bytes });
            await Assertions.Expect(author.GetByText("Received for review by the ticket issuer.")).ToBeVisibleAsync(new() { Timeout = 15000 });
            await admin.GetByRole(AriaRole.Button, new() { Name = "Refresh requests" }).ClickAsync();
            var review = admin.GetByRole(AriaRole.Button, new() { Name = "Review " + name });
            await review.ClickAsync();
            if (kind == SharedSubmissionKind.Process && !changeDependency) {
                await admin.GetByLabel("Keep the submission as a separate candidate").CheckAsync();
            }
            var create = admin.GetByRole(AriaRole.Button, new() { Name = "Create separate template draft" });
            await Assertions.Expect(create).ToHaveCountAsync(0);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var scan = scanner.VerifyScanAsync(digest, true, deadline.Token);
            await admin.GetByRole(AriaRole.Button, new() { Name = "Scan and approve for staging" }).ClickAsync();
            await scan;
            await Assertions.Expect(admin.GetByText("Decision recorded: Approved.")).ToBeVisibleAsync(new() { Timeout = 15000 });
            await review.ClickAsync();
            if (changeDependency) {
                await Assertions.Expect(admin.GetByText("The subprocess versions differ.", new() { Exact = false })).ToBeVisibleAsync();
                await Assertions.Expect(create).ToHaveCountAsync(0);
                return;
            }
            await admin.GetByText("Review instructions and scope").ClickAsync();
            if (kind == SharedSubmissionKind.AgentTemplate) {
                await Assertions.Expect(admin.GetByText(prompt, new() { Exact = false })).ToBeVisibleAsync();
            }
            if (name == nestedName) {
                await Assertions.Expect(admin.GetByText("Matched subprocess · dotnet-solution-setup", new() { Exact = false })).ToBeVisibleAsync();
                await Assertions.Expect(admin.GetByText("Installed launch settings · dotnet.product-baseline", new() { Exact = false })).ToBeVisibleAsync();
                await Assertions.Expect(admin.GetByText("Embedded component ·", new() { Exact = false })).ToBeVisibleAsync();
            }
            await create.ClickAsync();
            await Assertions.Expect(admin.GetByText("Separate template draft created", new() { Exact = false })).ToBeVisibleAsync(new() { Timeout = 30000 });
            await review.ClickAsync();
            await Assertions.Expect(admin.GetByText("Saved draft ·", new() { Exact = false })).ToBeVisibleAsync();
            await Assertions.Expect(create).ToHaveCountAsync(0);
        }
    }
}
