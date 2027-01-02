using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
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
    [Fact]
    public async Task Private_conversations_send_only_reviewed_messages_to_selected_agents_and_dictate_into_a_draft() {
        const string hidden = "This message must stay out of the request.";
        const string selected = "Summarize the delivery date.";
        const string transcript = "Synthetic voice input";
        var calls = new ConcurrentQueue<string>();
        var recordings = 0;
        var server = WebApplication.CreateBuilder();
        server.Logging.ClearProviders();
        server.WebHost.UseUrls("http://127.0.0.1:0");
        await using var probe = server.Build();
        probe.MapPost("/v1/chat/completions", async (HttpRequest request) => {
            using var body = await JsonDocument.ParseAsync(request.Body);
            var messages = body.RootElement.GetProperty("messages");
            calls.Enqueue(messages.GetRawText());
            var answer = messages.GetRawText().Contains(ContinueOriginalQuestion, StringComparison.Ordinal)
                ? """
                    {"action":"Answer","language":"en","answer":"Original chat continued.","edits":[],"name":null,
                     "input":null,"instructionsText":null,"steps":null,"affiliation":null,"rename":null}
                    """
                : $"Private suggestion {calls.Count}";
            return Results.Json(new {
                id = "chatcmpl-private", @object = "chat.completion", created = 1000, model = SharedChatModel,
                choices = new[] { new { index = 0, message = new { role = "assistant", content = answer }, finish_reason = "stop" } },
                usage = new { prompt_tokens = 10, completion_tokens = 2, total_tokens = 12 }
            });
        });
        probe.MapPost("/v1/audio/transcriptions", async (HttpRequest request) => {
            var form = await request.ReadFormAsync();
            if (form.Files.Count != 1 || form.Files[0].Length == 0) {
                return Results.BadRequest();
            }
            Interlocked.Increment(ref recordings);
            return Results.Json(new { text = transcript });
        });
        await probe.StartAsync();
        var address = probe.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var (settings, writer) = await CreatePrivatePairAsync(shared, password);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.PrivateConversationAgents", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var secret = await scope.ServiceProvider.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Local private assistant", Kind = SecretKind.ApiKey, SecretValue = ApiAccessProductionHost.Secret(), Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var provider = await catalog.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = "Conversation test", Kind = ProviderKind.OpenAi, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = address + "/v1", ApiKeyEnvironmentVariable = $"secret:{secret.Value:D}",
            DefaultModel = SharedChatModel, SuggestedModels = [SharedChatModel], IsEnabled = true, ModelPrices = TestPrices()
        });
        var voice = scope.ServiceProvider.GetRequiredService<IAgentVoiceService>();
        var audio = await voice.GetSettingsAsync();
        audio.AutoSendRecording = true;
        audio.SpeechToText = new() { IsEnabled = true, ProviderProfileId = provider, Model = "whisper-1", Language = "en" };
        audio.TextToSpeech = new() { IsEnabled = true, ProviderProfileId = provider, Model = "tts-1", VoiceId = "alloy" };
        await voice.SaveSettingsAsync(audio);
        var agents = new List<Guid>();
        foreach (var name in new[] { "Alpha writer", "Beta reviewer" }) {
            agents.Add(await catalog.SaveAgentAsync(new AgentEditorModel {
                Name = name, Instructions = "Respond in plain text.", ProviderProfileId = provider, Model = SharedChatModel,
                Status = AgentLifecycleStatus.Active, VoiceAccess = new() { CanUseVoiceMode = true }
            }));
        }

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() {
            Headless = true, Args = ["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream"]
        });
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await GrantPrivateAgentsAsync(shared, password, browser, options, agents);

        await using var context = await browser.NewContextAsync(options);
        var page = await OpenPrivatePairAsync(context, shared, password);
        var draft = page.GetByTestId("private-compose");
        var messages = page.GetByTestId("private-message");
        foreach (var text in new[] { hidden, selected }) {
            await draft.FillAsync(text);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(messages.Last).ToContainTextAsync(text);
        }
        await page.GetByTestId("private-tools-toggle").ClickAsync();
        var pane = page.GetByTestId("private-tool-pane");
        foreach (var (agent, name) in agents.Zip(new[] { "Alpha writer", "Beta reviewer" })) {
            await pane.GetByTestId("private-agent").SelectOptionAsync(agent.ToString());
            await pane.GetByRole(AriaRole.Button, new() { Name = "Add to request" }).ClickAsync();
            await Assertions.Expect(pane.GetByRole(AriaRole.Button, new() { Name = name })).ToBeVisibleAsync();
        }
        await page.GetByTestId("private-agent-purpose").SelectOptionAsync("Summary");
        await page.GetByTestId("private-agent-history").SelectOptionAsync("1");
        await Assertions.Expect(pane.GetByText(selected, new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(pane).Not.ToContainTextAsync(hidden);
        await Assertions.Expect(pane).ToContainTextAsync("2 provider requests");
        Assert.Empty(calls);
        await page.GetByTestId("private-agent-confirm").ClickAsync();
        var toDraft = pane.GetByRole(AriaRole.Button, new() { Name = "Add suggestion to draft" });
        try {
            await Assertions.Expect(toDraft.First).ToBeVisibleAsync(new() { Timeout = 30000 });
            await Assertions.Expect(toDraft).ToHaveCountAsync(2, new() { Timeout = 30000 });
            await Assertions.Expect(pane).ToContainTextAsync("Private suggestion 1");
            await Assertions.Expect(pane).ToContainTextAsync("Private suggestion 2");
        } catch (Exception failure) {
            var states = await pane.GetByRole(AriaRole.Status).AllTextContentsAsync();
            await CaptureConversationAsync(page, "agents-incomplete");
            throw new InvalidOperationException($"Expected two agent replies. Provider calls={calls.Count}. {string.Join(" / ", states)}", failure);
        }
        await VerifyConversationLayoutAsync(page, "agents", pane: true);
        var actions = page.GetByTestId("private-agent-actions").GetByRole(AriaRole.Button);
        await Assertions.Expect(actions).ToHaveCountAsync(4);
        Assert.True(await actions.EvaluateAllAsync<bool>("buttons => buttons.every((b,i) => b.offsetTop === buttons[i - (i % 2)].offsetTop && b.scrollWidth <= b.clientWidth + 1)"));
        Assert.Equal(2, calls.Count);
        Assert.All(calls, sent => {
            Assert.Contains(selected, sent);
            Assert.DoesNotContain(hidden, sent);
        });
        await Assertions.Expect(draft).ToHaveValueAsync("");
        await toDraft.First.ClickAsync();
        await Assertions.Expect(draft).ToHaveValueAsync("Alpha writer — Private suggestion 1");
        await page.GetByTestId("private-voice").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-voice-agent")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("private-voice-person")).ToHaveCountAsync(1);
        await Assertions.Expect(page.GetByTestId("private-voice-read")).ToHaveCountAsync(2);
        var speaker = page.GetByTestId("private-voice-person");
        await Assertions.Expect(speaker).ToBeEnabledAsync();
        await speaker.SelectOptionAsync("nova");
        await Assertions.Expect(page.GetByTestId("private-voice-feedback")).ToContainTextAsync("Voice saved");
        await page.GetByTestId("private-voice").ClickAsync();
        await Assertions.Expect(speaker).ToHaveCountAsync(0);
        await page.GetByTestId("private-settings").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-settings-voice")).ToHaveValueAsync("nova");
        await page.GetByTestId("private-settings-voice").SelectOptionAsync("");
        await Assertions.Expect(page.GetByTestId("private-settings-confirmed")).ToContainTextAsync("default restored");
        await Assertions.Expect(page.GetByTestId("private-settings-voice")).ToHaveValueAsync("");
        await page.GetByTestId("private-settings-voice").SelectOptionAsync("nova");
        await Assertions.Expect(page.GetByTestId("private-settings-confirmed")).ToContainTextAsync("Voice saved · nova");
        await Assertions.Expect(page.GetByTestId("private-settings-voice")).ToHaveValueAsync("nova");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.GetByTestId("private-settings-dialog")).ToBeHiddenAsync();
        await page.GetByTestId("private-voice").ClickAsync();
        await Assertions.Expect(speaker).ToHaveValueAsync("nova");
        await Assertions.Expect(page.GetByTestId("private-agent")).ToHaveCountAsync(0);
        await VerifyConversationLayoutAsync(page, "voice", pane: true);
        await page.GetByTestId("private-voice").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-tool-pane")).ToHaveCountAsync(0);
        var start = page.GetByTestId("private-editor").GetByTestId("private-voice-start");
        var stop = page.GetByTestId("private-voice-finish");
        await start.ClickAsync();
        await Assertions.Expect(stop).ToBeVisibleAsync(new() { Timeout = 20000 });
        await page.GetByTestId("private-voice-cancel").ClickAsync();
        await Assertions.Expect(start).ToBeEnabledAsync(new() { Timeout = 20000 });
        await Assertions.Expect(draft).ToHaveValueAsync("Alpha writer — Private suggestion 1");
        Assert.Equal(0, Volatile.Read(ref recordings));
        await start.ClickAsync();
        await Assertions.Expect(stop).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Task.Delay(TimeSpan.FromMilliseconds(600));
        await stop.ClickAsync();
        await Assertions.Expect(draft).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("Private suggestion 1\\s+Synthetic voice input$"), new() { Timeout = 20000 });
        Assert.Equal(1, Volatile.Read(ref recordings));
        await Assertions.Expect(messages).ToHaveCountAsync(2);
        Assert.Equal(2, calls.Count);
        await page.GetByTestId("private-voice").ClickAsync();
        await Assertions.Expect(speaker).ToHaveValueAsync("nova");
        await VerifyAgentSharesAsync(page, shared, password, browser, options, agents[0], owner, writer, settings);
        Assert.Equal(3, calls.Count);
        var continuation = calls.Last();
        Assert.Contains(ContinueOriginalQuestion, continuation);
        Assert.Contains("Shareable deadline is Thursday.", continuation);
        Assert.DoesNotContain(hidden, continuation);
        Assert.DoesNotContain(transcript, continuation);
    }

    private static async Task<(Dictionary<string, string?> Settings, Guid Writer)> CreatePrivatePairAsync(ApiAccessProductionHost shared,
        string password, bool simpleChat = false, bool projectDiscussion = false, int? scannerPort = null,
        bool workflow = false, bool apiHistory = false) {
        var settings = SharedServiceSettings(shared);
        if (scannerPort.HasValue) {
            settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scannerPort.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var bearer = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(bearer);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        var permissions = new List<string> { ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.ExecuteAgents };
        if (simpleChat) {
            permissions.AddRange([ApiAccessScopeNames.ReadLlmChats, ApiAccessScopeNames.ManageLlmChats, ApiAccessScopeNames.ExecuteLlmChats]);
        }
        if (projectDiscussion) {
            permissions = [.. SharedConversationScenario.EditorScopes];
        }
        if (workflow) {
            permissions.AddRange([ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.ExecuteWorkflows]);
        }
        if (apiHistory) {
            permissions.Add(ApiAccessScopeNames.ReadConversations);
        }
        using var writer = await shared.Client.PostAsJsonAsync("/api/access/users",
            new ApiUserCreateRequest("writer", "Private writer", password, true, permissions.ToArray()));
        writer.EnsureSuccessStatusCode();
        using var peer = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("peer", "Private peer", password, true, [ApiAccessScopeNames.ReadAgents]));
        peer.EnsureSuccessStatusCode();
        if (projectDiscussion) {
            using var outsider = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("observer", "Outside observer", password, true, []));
            outsider.EnsureSuccessStatusCode();
        }
        shared.Client.DefaultRequestHeaders.Authorization = null;
        return (settings, (await writer.Content.ReadFromJsonAsync<ApiUserDetails>())!.Id);
    }

    private static async Task GrantPrivateAgentsAsync(ApiAccessProductionHost shared, string password, IBrowser browser,
        BrowserNewContextOptions options, IReadOnlyList<Guid> agents) {
        await using var adminContext = await browser.NewContextAsync(options);
        var admin = await SignInAsync(adminContext, shared, "admin", password);
        await admin.GotoAsync(shared.HttpsUrl + "/settings?tab=api-access");
        await admin.GetByTestId("api-user-card").Filter(new() { HasText = "Private writer" }).GetByTestId("open-account-access").ClickAsync();
        var dialog = admin.GetByTestId("account-access-dialog");
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Agents" }).ClickAsync();
        foreach (var agent in agents) {
            await SelectGrantAsync(dialog, agent, "Agent");
            await dialog.GetByLabel("Execute", new() { Exact = true }).CheckAsync();
            await dialog.GetByTestId("save-account-access").ClickAsync();
            await Assertions.Expect(dialog.GetByText("Access updated.")).ToBeVisibleAsync();
        }
    }

    private static async Task<IPage> OpenPrivatePairAsync(IBrowserContext context, ApiAccessProductionHost shared, string password) {
        var page = await SignInAsync(context, shared, "writer", password);
        await OpenPageAsync(page, "Conversations");
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await page.GetByTestId("private-new").ClickAsync();
        var recipient = page.GetByTestId("private-directory-user").Filter(new() { HasText = "Private peer" });
        await recipient.ClickAsync();
        await Assertions.Expect(recipient).ToHaveAttributeAsync("aria-pressed", "true");
        await page.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync("Private peer");
        return page;
    }

    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Live_private_chat_across_two_accounts_uses_OpenAI_and_Ollama_once_after_review() {
        const string localModel = "qwen3:4b";
        const string approved = "The code for this delivery is COBALT73.";
        const string withheld = "Never include the older message with code TOPAZ86.";
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var (settings, account) = await CreatePrivatePairAsync(shared, password);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.PrivateConversationAgents", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var cloud = await AddLiveProviderAsync(shared, scope.ServiceProvider);
        var local = await catalog.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = "Ollama local", Kind = ProviderKind.Ollama, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = "http://127.0.0.1:11434", DefaultModel = localModel, SuggestedModels = [localModel],
            IsEnabled = true, SupportsStreaming = false, SupportsTools = false
        });
        var agents = new List<Guid>();
        foreach (var (name, provider, model) in new[] { ("Cloud reviewer", cloud, SharedChatModel), ("Local reviewer", local, localModel) }) {
            agents.Add(await catalog.SaveAgentAsync(new AgentEditorModel {
                Name = name, Instructions = "Extract the exact delivery code from the supplied text. Answer with only that code." +
                    (provider == local ? " /no_think" : string.Empty),
                ProviderProfileId = provider, Model = model, Status = AgentLifecycleStatus.Active
            }));
        }
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1680, Height = 1080 } };
        await GrantPrivateAgentsAsync(shared, password, browser, options, agents);
        await using var context = await browser.NewContextAsync(options);
        await using var other = await browser.NewContextAsync(options);
        var page = await OpenPrivatePairAsync(context, shared, password);
        var peer = await SignInAsync(other, shared, "peer", password);
        await peer.GotoAsync(page.Url);
        await Assertions.Expect(peer.GetByTestId("private-title")).ToHaveTextAsync("Private writer");
        await page.GetByTestId("private-compose").FillAsync(withheld);
        await page.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(1);
        await peer.GetByTestId("private-compose").FillAsync(approved);
        await peer.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-message").Last).ToContainTextAsync(approved, new() { Timeout = 20000 });
        await peer.GetByTestId("private-tools-toggle").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-agent")).ToHaveCountAsync(0);
        await page.GetByTestId("private-tools-toggle").ClickAsync();
        foreach (var agent in agents) {
            await page.GetByTestId("private-agent").SelectOptionAsync(agent.ToString());
            await page.GetByRole(AriaRole.Button, new() { Name = "Add to request" }).ClickAsync();
            Assert.Empty(await ReadUsageAsync(shared, account, agent));
        }
        await page.GetByTestId("private-agent-purpose").SelectOptionAsync("Summary");
        await page.GetByTestId("private-agent-history").SelectOptionAsync("1");
        var results = page.GetByRole(AriaRole.Button, new() { Name = "Add suggestion to draft" });
        var started = System.Diagnostics.Stopwatch.StartNew();
        var output = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(output);
        await page.GetByTestId("private-agent-confirm").ClickAsync();
        try {
            await Assertions.Expect(results).ToHaveCountAsync(2, new() { Timeout = 150000 });
        } finally {
            await page.ScreenshotAsync(new() { Path = Path.Combine(output, "private-live-agents.png"), FullPage = true });
        }
        var billed = new List<object>();
        await using var history = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var charges = await history.Set<AccountAgentUsage>().AsNoTracking().ToArrayAsync();
        Assert.Equal(agents.Count, charges.Length);
        foreach (var agent in agents) {
            var record = Assert.Single(charges, row => row.AgentId == agent);
            Assert.Equal(account, record.AccountId);
            Assert.Equal(agent == agents[0] ? cloud : local, record.ProviderId);
            Assert.Equal(agent == agents[0] ? ProviderKind.OpenAi : ProviderKind.Ollama, record.ProviderKind);
            Assert.StartsWith(agent == agents[0] ? SharedChatModel : localModel, record.Model, StringComparison.Ordinal);
            Assert.True(record.InputTokens > 0);
            Assert.True(record.OutputTokens > 0);
            billed.Add(new { Provider = record.ProviderKind.ToString(), record.Model, record.InputTokens, record.OutputTokens, record.CompletedAtUtc });
        }
        await Assertions.Expect(peer.GetByTestId("private-message")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("private-compose")).ToHaveValueAsync("");
        await results.First.ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-compose")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("COBALT73"));
        await results.Last.ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-compose")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("COBALT73[\\s\\S]*COBALT73"));
        var draft = await page.GetByTestId("private-compose").InputValueAsync();
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(draft, "COBALT73").Count);
        Assert.DoesNotContain("TOPAZ86", draft);
        await page.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-message").Last).ToContainTextAsync("COBALT73", new() { Timeout = 20000 });
        await File.WriteAllTextAsync(Path.Combine(output, "private-live-agents.json"),
            JsonSerializer.Serialize(new { ProviderRuns = billed, ElapsedMs = started.ElapsedMilliseconds, SharedText = draft }));
    }
}
