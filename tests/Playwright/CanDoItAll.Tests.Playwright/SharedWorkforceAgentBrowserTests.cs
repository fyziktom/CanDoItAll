using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Workforce_with_a_navigation_lock_returns_to_sign_in_when_the_session_expires() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedServiceSettings(shared);
        settings["Api:UserAuthentication:TokenLifetimeMinutes"] = "1";
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(token);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var manager = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("manager", "Manager", password, true,
            [ApiAccessScopeNames.OperateSharedWorkspace, ApiAccessScopeNames.DelegateWorkspaceAccess,
                ApiAccessScopeNames.ReadCrmHr, ApiAccessScopeNames.WriteCrmHr, ApiAccessScopeNames.ReadAgents]));
        manager.EnsureSuccessStatusCode();
        using var recipient = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("worker", "Team member", password, true,
            [ApiAccessScopeNames.ReadProjects]) { ExternalWorkforce = true });
        recipient.EnsureSuccessStatusCode();
        var party = (await recipient.Content.ReadFromJsonAsync<ApiUserDetails>())!.WorkforcePartyId;
        Assert.NotNull(party);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await SignInAsync(context, shared, "manager", password);
        await page.GotoAsync(shared.HttpsUrl + $"/crm-hr/workforce?partyId={party:D}");
        await page.GetByTestId("crmhr-workforce-record-dialog").GetByTestId("open-account-access").ClickAsync();
        var dialog = page.GetByTestId("account-access-dialog");
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Agents" }).ClickAsync();
        await Assertions.Expect(dialog).ToContainTextAsync("Team member");
        await page.WaitForFunctionAsync("() => location.pathname === '/team/sign-in' || document.querySelector('#blazor-error-ui')?.offsetHeight > 0",
            null, new() { Timeout = 80000 });
        await Assertions.Expect(page.GetByLabel("Account", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Workforce_manager_grants_and_revokes_one_agent_without_expanding_the_authors_API_scopes() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedServiceSettings(shared);
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        async Task<ApiLoginResult> LoginAsync(string user) {
            using var result = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest(user, password));
            result.EnsureSuccessStatusCode();
            var identity = (await result.Content.ReadFromJsonAsync<ApiLoginResult>())!;
            shared.ProtectSecrets(identity.Token);
            return identity;
        }
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await LoginAsync("admin")).Token);
        async Task<ApiUserDetails> CreateAsync(string login, string name, bool external, params string[] scopes) {
            using var result = await shared.Client.PostAsJsonAsync("/api/access/users",
                new ApiUserCreateRequest(login, name, password, true, scopes) { ExternalWorkforce = external });
            result.EnsureSuccessStatusCode();
            return (await result.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        }
        await CreateAsync("manager", "Workforce manager", false, ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.WriteAgents,
            ApiAccessScopeNames.ExecuteAgents, ApiAccessScopeNames.DelegateWorkspaceAccess, ApiAccessScopeNames.OperateSharedWorkspace,
            ApiAccessScopeNames.ReadCrmHr, ApiAccessScopeNames.WriteCrmHr);
        var recipient = await CreateAsync("author", "Project author", true, ApiAccessScopeNames.ReadProjects);
        Assert.NotNull(recipient.WorkforcePartyId);
        shared.Client.DefaultRequestHeaders.Authorization = null;

        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.SharedWorkforceAgent", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var secret = await scope.ServiceProvider.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Workforce agent fixture", Kind = SecretKind.ApiKey, SecretValue = ApiAccessProductionHost.Secret(), Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var provider = await catalog.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = "Workforce model", Kind = ProviderKind.OpenAi, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = "http://127.0.0.1:1/v1", ApiKeyEnvironmentVariable = $"secret:{secret.Value:D}",
            DefaultModel = SharedChatModel, SuggestedModels = [SharedChatModel], IsEnabled = true,
            ModelPrices = [new() { Model = SharedChatModel, TariffKind = ProviderTariffKind.ExplicitFree }]
        });
        Task<Guid> AgentAsync(string name) => catalog.SaveAgentAsync(new AgentEditorModel {
            Name = name, Instructions = "Review the project brief.", Status = AgentLifecycleStatus.Active,
            ProviderProfileId = provider, Model = SharedChatModel, AvatarImageUrl = AgentAvatarImageCatalog.BundledAvatarUrls[4]
        });
        const string assignedName = "Brief reviewer";
        const string excludedName = "Contract reviewer";
        var assigned = await AgentAsync(assignedName);
        var excluded = await AgentAsync(excludedName);
        var team = await catalog.SaveAgentTeamAsync(new AgentTeamEditorModel { Name = "Review team", AgentIds = [assigned, excluded] });

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var admins = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await using var managers = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await using var authors = await browser.NewContextAsync(new() {
            IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 2560, Height = 1440 }
        });
        var admin = await SignInAsync(admins, shared, "admin", password);
        await admin.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").Filter(new() { HasText = "Workforce manager" }).GetByTestId("open-account-access").ClickAsync();
        var delegation = admin.GetByTestId("account-access-dialog");
        await delegation.GetByRole(AriaRole.Tab, new() { Name = "Agents" }).ClickAsync();
        await delegation.GetByTestId($"grant-team-{team:D}").ClickAsync();
        await delegation.GetByTestId("select-all-resources").ClickAsync();
        foreach (var permission in new[] { "Read", "Edit", "Execute", "Delegate" }) {
            await delegation.GetByLabel(permission, new() { Exact = true }).CheckAsync();
        }
        await GrantAndWaitAsync(delegation);

        var lead = await SignInAsync(managers, shared, "manager", password);
        await lead.GotoAsync(shared.HttpsUrl + $"/crm-hr/workforce?partyId={recipient.WorkforcePartyId:D}");
        var workforce = lead.GetByTestId("crmhr-workforce-record-dialog");
        await Assertions.Expect(workforce).ToContainTextAsync("Project author");
        await workforce.GetByTestId("open-account-access").ClickAsync();
        var dialog = lead.GetByTestId("account-access-dialog");
        var agents = dialog.GetByRole(AriaRole.Tab, new() { Name = "Agents" });
        await agents.ClickAsync();
        var card = dialog.GetByTestId($"grant-choice-{assigned:D}");
        await Assertions.Expect(dialog.GetByTestId($"grant-choice-{excluded:D}")).ToBeVisibleAsync();
        await Assertions.Expect(card.GetByAltText(assignedName)).ToBeVisibleAsync();
        var picker = dialog.GetByTestId("access-choices-Agent");
        var width = (await dialog.Locator(".cda-dialog__body").BoundingBoxAsync())!.Width;
        Assert.True((await picker.BoundingBoxAsync())!.Width > width * 0.9, "The empty editor must not reserve half of the dialog.");
        await SelectGrantAsync(dialog, assigned, "Agent");
        var read = dialog.GetByLabel("Read", new() { Exact = true });
        var execute = dialog.GetByLabel("Execute", new() { Exact = true });
        await Assertions.Expect(read).ToBeCheckedAsync();
        Assert.True((await picker.BoundingBoxAsync())!.Width > width * 0.55, "The cards should retain the majority of the dialog.");
        await Assertions.Expect(dialog).ToContainTextAsync("Read and Execute enable floating chat without project or storage access.");
        await Assertions.Expect(dialog.GetByLabel("Delegate", new() { Exact = true })).ToBeDisabledAsync();
        await dialog.GetByLabel("Edit", new() { Exact = true }).CheckAsync();
        await execute.CheckAsync();
        var save = dialog.GetByTestId("save-account-access");
        await Assertions.Expect(save).ToBeDisabledAsync();
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Workspace" }).ClickAsync();
        await Assertions.Expect(dialog).ToContainTextAsync("Account permissions for the Agents API · None");
        await dialog.GetByLabel("Enable selected agent permissions in this workspace").CheckAsync();
        await agents.ClickAsync();
        await Assertions.Expect(card).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(execute).ToBeCheckedAsync();
        await Assertions.Expect(save).ToBeEnabledAsync();
        await GrantAndWaitAsync(dialog);
        var identity = await LoginAsync("author");
        var authorScopes = identity.Scopes.Where(scope => scope != ApiAccessScopeNames.Session);
        Assert.Equal(ApiAccessScopeNames.ReadProjects, Assert.Single(authorScopes));
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", identity.Token);
        using var forbidden = await shared.Client.PostAsJsonAsync($"/api/team/projects/{Guid.NewGuid():D}/{Guid.NewGuid():D}/assistants/{assigned:D}",
            new { Question = "Does the browser permission grant API access?" });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var author = await SignInAsync(authors, shared, "author", password);
        await Assertions.Expect(author.GetByTestId("shell-agent-chats-action")).ToBeVisibleAsync();
        await author.GotoAsync(shared.HttpsUrl + "/chats");
        await author.WaitForURLAsync(shared.HttpsUrl + "/agents");
        await Assertions.Expect(author.GetByRole(AriaRole.Tab, new() { Name = "Dashboard" })).ToHaveCountAsync(1);
        var allowed = author.GetByTestId("agents-catalog-card");
        await Assertions.Expect(allowed).ToHaveCountAsync(1);
        await Assertions.Expect(allowed).ToContainTextAsync(assignedName);
        await Assertions.Expect(author.GetByTestId("assigned-agent-edit")).ToBeVisibleAsync();
        await Assertions.Expect(author.GetByTestId("agents-catalog-new")).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByText("Capabilities", new() { Exact = true })).ToHaveCountAsync(0);
        await allowed.DblClickAsync();
        var editor = author.GetByTestId("agents-details-dialog");
        await Assertions.Expect(editor.GetByRole(AriaRole.Tab)).ToHaveCountAsync(1);
        await Assertions.Expect(editor.GetByRole(AriaRole.Tab, new() { Name = "Identity", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(editor.GetByTestId("agents-catalog-voice-enabled")).ToHaveCountAsync(0);
        await editor.GetByTestId("agents-catalog-summary").FillAsync("Revised brief");
        await editor.GetByTestId("agents-catalog-save").ClickAsync();
        await Assertions.Expect(editor).ToHaveCountAsync(0);
        Assert.Equal("Revised brief", (await catalog.GetAgentEditorAsync(assigned)).Summary);
        await author.GetByTestId("shell-agent-chats-action").ClickAsync();
        var window = author.GetByTestId("floating-agent-catalog-window");
        await Assertions.Expect(window.GetByTestId("assigned-open-chat")).ToHaveCountAsync(1);
        await Assertions.Expect(window).ToContainTextAsync(assignedName);
        await Assertions.Expect(window).Not.ToContainTextAsync(excludedName);
        await window.GetByTestId("assigned-open-chat").ClickAsync();
        var allChats = author.GetByTestId("floating-agent-chat-window");
        var visibleChat = allChats.Filter(new() { Visible = true });
        var prompt = visibleChat.GetByTestId("chat-prompt-input");
        await Assertions.Expect(prompt).ToBeVisibleAsync();
        await Assertions.Expect(window).ToBeVisibleAsync();
        await Assertions.Expect(visibleChat.GetByTestId("chat-voice-mode-button")).ToBeDisabledAsync();
        var managerAgent = await managers.NewPageAsync();
        await managerAgent.GotoAsync(shared.HttpsUrl + "/agents");
        var managerCard = managerAgent.GetByTestId("agents-catalog-card").Filter(new() { HasText = assignedName });
        await Assertions.Expect(managerCard).ToBeVisibleAsync();
        await managerAgent.EvaluateAsync("""
            () => {
                window.sawCreationControls = false;
                const audit = new MutationObserver(() => {
                    if (document.querySelector('[data-testid^="agents-capability-new-"]')) {
                        window.sawCreationControls = true;
                    }
                });
                audit.observe(document.body, { childList: true, subtree: true });
                window.stopAudit = () => audit.disconnect();
            }
            """);
        await managerAgent.GetByText("Capabilities", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(managerAgent.GetByTestId("agents-capability-agent-tree")).ToContainTextAsync(assignedName);
        await managerAgent.EvaluateAsync("() => window.stopAudit()");
        Assert.False(await managerAgent.EvaluateAsync<bool>("() => window.sawCreationControls"));
        await Assertions.Expect(managerAgent.GetByTestId("agents-capability-assignment-filter")).ToHaveCountAsync(0);
        await managerAgent.GotoAsync(shared.HttpsUrl + "/agents");
        await managerCard.DblClickAsync();
        var managerEditor = managerAgent.GetByTestId("agents-details-dialog");
        await Assertions.Expect(managerEditor.GetByRole(AriaRole.Tab)).ToHaveCountAsync(2);
        await managerEditor.GetByRole(AriaRole.Tab, new() { Name = "Voice", Exact = true }).ClickAsync();
        await Assertions.Expect(managerEditor.GetByTestId("agents-catalog-voice-override")).ToHaveCountAsync(0);
        await managerEditor.GetByTestId("agents-catalog-voice-enabled").CheckAsync();
        await managerEditor.GetByTestId("agents-catalog-save").ClickAsync();
        await Assertions.Expect(managerEditor).ToHaveCountAsync(0);
        await managerAgent.GetByText("Capabilities", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(managerAgent.GetByTestId("agents-capability-agent-tree")).ToContainTextAsync(assignedName);
        await Assertions.Expect(visibleChat.GetByTestId("chat-voice-mode-button")).ToBeEnabledAsync(new() { Timeout = 15000 });
        await prompt.FillAsync("Private draft");
        const string fileName = "draft.md";
        await visibleChat.GetByTestId("chat-file-attachment-input").SetInputFilesAsync(new FilePayload {
            Name = fileName, MimeType = "text/markdown", Buffer = "Private attachment"u8.ToArray()
        });
        await Assertions.Expect(visibleChat.GetByTestId("assigned-images")).ToContainTextAsync(fileName);
        await visibleChat.GetByTestId("agents-chat-focused-new-thread").ClickAsync();
        await Assertions.Expect(allChats).ToHaveCountAsync(2);
        await Assertions.Expect(visibleChat).ToHaveCountAsync(2);
        var original = visibleChat.Filter(new() { HasText = fileName });
        var separate = visibleChat.Filter(new() { HasNotText = fileName });
        var otherPrompt = separate.GetByTestId("chat-prompt-input");
        await Assertions.Expect(otherPrompt).ToHaveValueAsync(string.Empty);
        await otherPrompt.FillAsync("Another draft");
        await Assertions.Expect(original.GetByTestId("chat-prompt-input")).ToHaveValueAsync("Private draft");
        await Assertions.Expect(window).ToBeVisibleAsync();
        await CaptureChatAsync(author, "assigned-parallel-drafts");
        await separate.GetByRole(AriaRole.Button, new() { Name = "Hide window", Exact = true }).ClickAsync();
        await Assertions.Expect(author.GetByTestId("floating-agent-chat-close-dialog")).ToContainTextAsync("unsent draft");
        await author.GetByTestId("floating-agent-chat-stop").ClickAsync();
        await Assertions.Expect(allChats).ToHaveCountAsync(1);
        await Assertions.Expect(prompt).ToHaveValueAsync("Private draft");
        await visibleChat.GetByRole(AriaRole.Button, new() { Name = "Hide window", Exact = true }).ClickAsync();
        await author.GetByTestId("floating-agent-chat-keep-active").ClickAsync();
        await Assertions.Expect(visibleChat).ToHaveCountAsync(0);
        await window.GetByRole(AriaRole.Tab, new() { Name = "Active", Exact = true }).ClickAsync();
        await window.GetByRole(AriaRole.Button, new() { Name = "Open", Exact = true }).ClickAsync();
        await Assertions.Expect(prompt).ToHaveValueAsync("Private draft");
        await Assertions.Expect(visibleChat.GetByTestId("assigned-images")).ToContainTextAsync(fileName);
        await window.GetByRole(AriaRole.Tab, new() { Name = "Available", Exact = true }).ClickAsync();
        await window.GetByTestId("assigned-open-chat").ClickAsync();
        await Assertions.Expect(visibleChat).ToHaveCountAsync(2);
        await Assertions.Expect(otherPrompt).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(window).ToBeVisibleAsync();

        await read.UncheckAsync();
        await Assertions.Expect(execute).Not.ToBeCheckedAsync();
        await GrantAndWaitAsync(dialog);
        await Assertions.Expect(author.GetByLabel("Account", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Assertions.Expect(author.GetByTestId("floating-agent-chat-window")).ToHaveCountAsync(0);
        using var stale = await shared.Client.GetAsync("/api/team/projects");
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        await using var revoked = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var after = await SignInAsync(revoked, shared, "author", password);
        await Assertions.Expect(after.GetByTestId("shell-agent-chats-action")).ToHaveCountAsync(0);
        Assert.Equal(404, (await after.GotoAsync(shared.HttpsUrl + "/agents"))?.Status);
    }
}
