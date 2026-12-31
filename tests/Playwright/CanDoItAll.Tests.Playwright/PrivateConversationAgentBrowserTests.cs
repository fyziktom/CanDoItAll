using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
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
            var answer = $"Private suggestion {calls.Count}";
            return Results.Json(new {
                id = "chatcmpl-private", @object = "chat.completion", created = 1000, model = "gpt-4.1-mini",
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
        var settings = SharedServiceSettings(shared);
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var bearer = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(bearer);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var writer = await shared.Client.PostAsJsonAsync("/api/access/users",
            new ApiUserCreateRequest("writer", "Private writer", password, true, [ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.ExecuteAgents]));
        writer.EnsureSuccessStatusCode();
        using var peer = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("peer", "Private peer", password, true, []));
        peer.EnsureSuccessStatusCode();
        shared.Client.DefaultRequestHeaders.Authorization = null;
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
            DefaultModel = "gpt-4.1-mini", SuggestedModels = ["gpt-4.1-mini"], IsEnabled = true, ModelPrices = TestPrices()
        });
        var voice = scope.ServiceProvider.GetRequiredService<IAgentVoiceService>();
        var audio = await voice.GetSettingsAsync();
        audio.AutoSendRecording = true;
        audio.SpeechToText = new() { IsEnabled = true, ProviderProfileId = provider, Model = "whisper-1", Language = "en" };
        await voice.SaveSettingsAsync(audio);
        var agents = new List<Guid>();
        foreach (var name in new[] { "Alpha writer", "Beta reviewer" }) {
            agents.Add(await catalog.SaveAgentAsync(new AgentEditorModel {
                Name = name, Instructions = "Respond in plain text.", ProviderProfileId = provider, Model = "gpt-4.1-mini",
                Status = AgentLifecycleStatus.Active, VoiceAccess = new() { CanUseVoiceMode = true }
            }));
        }

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() {
            Headless = true, Args = ["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream"]
        });
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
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

        await using var context = await browser.NewContextAsync(options);
        var page = await SignInAsync(context, shared, "writer", password);
        await OpenPageAsync(page, "Conversations");
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await page.GetByTestId("private-new").ClickAsync();
        var recipient = page.GetByTestId("private-directory-user").Filter(new() { HasText = "Private peer" });
        await recipient.ClickAsync();
        await Assertions.Expect(recipient).ToHaveAttributeAsync("aria-pressed", "true");
        await page.GetByTestId("private-create").ClickAsync();
        var draft = page.GetByTestId("private-compose");
        var messages = page.GetByTestId("private-message");
        foreach (var text in new[] { hidden, selected }) {
            await draft.FillAsync(text);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(messages.Last).ToContainTextAsync(text);
        }
        await page.GetByTestId("private-tools-toggle").ClickAsync();
        foreach (var agent in agents) {
            await page.GetByTestId("private-agent").SelectOptionAsync(agent.ToString());
            await page.GetByRole(AriaRole.Button, new() { Name = "Add to request" }).ClickAsync();
        }
        await page.GetByTestId("private-agent-purpose").SelectOptionAsync("Summary");
        await page.GetByTestId("private-agent-history").SelectOptionAsync("1");
        Assert.Empty(calls);
        await page.GetByTestId("private-agent-confirm").ClickAsync();
        var toDraft = page.GetByRole(AriaRole.Button, new() { Name = "Add suggestion to draft" });
        await Assertions.Expect(toDraft).ToHaveCountAsync(2, new() { Timeout = 30000 });
        Assert.Equal(2, calls.Count);
        Assert.All(calls, sent => {
            Assert.Contains(selected, sent);
            Assert.DoesNotContain(hidden, sent);
        });
        await Assertions.Expect(draft).ToHaveValueAsync("");
        await toDraft.First.ClickAsync();
        await Assertions.Expect(draft).ToHaveValueAsync("Alpha writer — Private suggestion 1");
        await page.GetByTestId("private-voice").ClickAsync();
        await page.GetByTestId("private-voice-agent").SelectOptionAsync(agents[0].ToString());
        await page.GetByTestId("private-voice-start").ClickAsync();
        await page.GetByTestId("private-voice-cancel").ClickAsync();
        await Assertions.Expect(draft).ToHaveValueAsync("Alpha writer — Private suggestion 1");
        Assert.Equal(0, Volatile.Read(ref recordings));
        await page.GetByTestId("private-voice-start").ClickAsync();
        var stop = page.GetByTestId("private-voice-finish");
        await Assertions.Expect(stop).ToBeVisibleAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(600));
        await stop.ClickAsync();
        await Assertions.Expect(draft).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("Private suggestion 1\\s+Synthetic voice input$"), new() { Timeout = 20000 });
        Assert.Equal(1, Volatile.Read(ref recordings));
        await Assertions.Expect(messages).ToHaveCountAsync(2);
        Assert.Equal(2, calls.Count);
    }
}
