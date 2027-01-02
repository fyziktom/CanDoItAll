using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright.Smoke;

[Collection(PlaywrightCollection.Name)]
[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed class PersonalConversationBrowserTests(PlaywrightAppFixture fixture) {
    [Fact]
    public async Task Personal_inbox_starts_a_persistent_multi_agent_chat_and_preview_never_calls_the_provider() {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var probe = builder.Build();
        var requests = 0;
        probe.MapPost("/{**path}", () => {
            Interlocked.Increment(ref requests);
            return Results.BadRequest();
        });
        await probe.StartAsync();
        var address = probe.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

        var artifacts = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(artifacts);
        var key = Guid.NewGuid().ToString("N")[..8];
        var title = $"Release planning {key}";
        var names = new[] { $"Alex {key}", $"Dana {key}" };
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1600, Height = 1000 } });
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        page.Console += (_, message) => {
            if (message.Type == "error") {
                errors.Add(message.Text);
            }
        };

        await page.GotoAsync($"{fixture.BaseUrl}/collaboration");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await CollaborationBrowserTests.ReadyAsync(page);
        await SeedAgentsAsync(names, address);
        var start = page.GetByTestId("collaboration-new-chat");
        await Assertions.Expect(start).ToHaveAttributeAsync("href", "/conversations?new=agents");
        await start.ClickAsync();
        await WaitForWorkspaceAsync();
        await page.WaitForURLAsync("**/conversations");
        for (var index = 0; index < names.Length; index++) {
            var choice = page.GetByTestId("private-agent-choice").Filter(new() { HasText = names[index] });
            await Assertions.Expect(choice.Locator("img")).ToHaveAttributeAsync("src", AgentAvatarImageCatalog.BundledAvatarUrls[index]);
            await choice.ClickAsync();
            await Assertions.Expect(choice).ToHaveAttributeAsync("aria-pressed", "true");
        }
        await page.GetByTestId("private-agent-choice").Filter(new() { HasText = names[0] }).ScrollIntoViewIfNeededAsync();
        await CaptureAsync("pick-agents");
        await page.GetByTestId("private-next").ClickAsync();
        await page.GetByTestId("private-subject").FillAsync(title);
        await CaptureAsync("new-chat");
        await page.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync(title);
        await page.WaitForURLAsync("**/conversations?conversationId=**");
        var conversationId = Guid.Parse((await page.GetByTestId("private-workspace").GetAttributeAsync("data-selected-id"))!);
        var messages = page.GetByTestId("private-message");
        await CheckMembersAsync("members");
        const string first = "The release is scheduled for Thursday.";
        const string second = "QA will confirm the backup by noon.";
        await SendAsync(first);
        await SendAsync(second);
        var tag = $"Release {key}";
        await messages.Last.GetByTestId("private-tag").ClickAsync();
        await page.GetByTestId("private-tag-name").FillAsync(tag);
        await page.GetByTestId("private-tag-last-2").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-tag-count")).ToHaveValueAsync("2");
        await Assertions.Expect(page.GetByTestId("private-tag-preview")).ToBeVisibleAsync();
        await page.GetByTestId("private-tag-save").ClickAsync();
        await Assertions.Expect(messages.Filter(new() { HasText = tag })).ToHaveCountAsync(2);

        await page.ReloadAsync();
        await WaitForWorkspaceAsync();
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-selected-id", conversationId.ToString("D"));
        await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync(title);
        await Assertions.Expect(messages).ToHaveCountAsync(2);
        await Assertions.Expect(messages).ToContainTextAsync([first, second]);
        await Assertions.Expect(messages.Filter(new() { HasText = tag })).ToHaveCountAsync(2);
        await CheckMembersAsync("members-reloaded");
        await CaptureAsync("chat");
        await page.GetByTestId("private-settings").ClickAsync();
        await page.GetByTestId("private-settings-Display").ClickAsync();
        await page.GetByTestId("private-settings-times").ClickAsync();
        await Assertions.Expect(messages.Locator("time")).ToHaveCountAsync(0);
        await page.Keyboard.PressAsync("Escape");
        await page.GetByTestId("private-tags").ClickAsync();
        var anchor = await messages.First.GetAttributeAsync("data-message-id");
        await page.GetByTestId("private-tag-end").SelectOptionAsync(anchor!);
        await page.Locator("[data-testid='private-marker'][data-tag='marker:flag']").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-tag-name-editor").Locator(".cad-tag-textedit__chip")).ToContainTextAsync("marker:flag");
        await page.GetByTestId("private-tag-save").ClickAsync();
        await Assertions.Expect(messages.First.Locator("[data-tag='marker:flag']")).ToHaveCountAsync(1);
        await page.ReloadAsync();
        await WaitForWorkspaceAsync();
        await Assertions.Expect(messages.Locator("time")).ToHaveCountAsync(0);
        await page.GetByTestId("private-search").ClickAsync();
        await page.Locator("[data-testid='private-marker'][data-tag='marker:flag']").ClickAsync();
        await page.GetByTestId("private-hit").ClickAsync();
        await Assertions.Expect(messages.First).ToHaveAttributeAsync("aria-current", "true");
        await Assertions.Expect(messages.First).ToHaveAttributeAsync("data-message-id", anchor!);
        await Assertions.Expect(page.GetByTestId("private-refresh")).ToBeEnabledAsync();
        await Assertions.Expect(messages.First.Locator("[data-tag='marker:flag']")).ToBeVisibleAsync();
        await CaptureAsync("marker");

        await CheckDialogAsync("private-link", "private-link-query");
        await CheckDialogAsync("private-upload", "private-upload-save");
        await CheckDialogAsync("private-transfer", "private-transfer-home");
        await CheckToolAsync("private-task", "private-task-project");
        await Assertions.Expect(page.GetByTestId("private-editor").GetByTestId("private-voice-start")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("private-voice-read")).ToHaveCountAsync(2);
        await CheckToolAsync("private-voice", "private-tool-pane");
        await Assertions.Expect(page.GetByTestId("private-voice-agent")).ToHaveCountAsync(0);
        await CheckToolAsync("private-tools-toggle", "private-agent");
        await CheckToolAsync("private-review", "private-review-first");

        const string draft = "What is still missing from the release plan?";
        var composer = page.GetByTestId("private-compose");
        await composer.FillAsync(draft);
        await page.GetByTestId("private-ask").ClickAsync();
        var preview = page.GetByTestId("private-ask-preview");
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await Assertions.Expect(preview).ToContainTextAsync(draft);
        await Assertions.Expect(preview).ToContainTextAsync(first);
        await Assertions.Expect(preview).ToContainTextAsync(second);
        var recipients = page.GetByTestId("private-picker").Locator("button[aria-pressed=true]");
        await Assertions.Expect(recipients).ToHaveCountAsync(names.Length);
        foreach (var name in names) {
            await Assertions.Expect(recipients.Filter(new() { HasText = name })).ToBeVisibleAsync();
        }
        await CaptureAsync("ask-preview");
        await page.GetByTestId("private-ask-cancel").ClickAsync();
        await Assertions.Expect(preview).ToBeHiddenAsync();
        await Assertions.Expect(composer).ToHaveValueAsync(draft);
        await Assertions.Expect(messages).ToHaveCountAsync(2);
        Assert.Equal(0, Volatile.Read(ref requests));
        Assert.Empty(errors);

        Task WaitForWorkspaceAsync() => Assertions.Expect(page.GetByTestId("private-workspace"))
            .ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 20000 });

        async Task CheckMembersAsync(string stage) {
            await page.GetByTestId("private-members").ClickAsync();
            var agents = page.GetByTestId("private-agent-member");
            await Assertions.Expect(agents).ToHaveCountAsync(names.Length);
            for (var index = 0; index < names.Length; index++) {
                var card = agents.Filter(new() { HasText = names[index] });
                await Assertions.Expect(card).ToBeVisibleAsync();
                await Assertions.Expect(card.Locator("img")).ToHaveAttributeAsync("src", AgentAvatarImageCatalog.BundledAvatarUrls[index]);
            }
            await CaptureAsync(stage);
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.GetByTestId("private-picker")).ToBeHiddenAsync();
        }

        async Task SendAsync(string text) {
            await page.GetByTestId("private-compose").FillAsync(text);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(messages.Last).ToContainTextAsync(text);
        }

        async Task CheckDialogAsync(string trigger, string child) {
            var button = page.GetByTestId(trigger);
            await button.ClickAsync();
            var content = page.GetByTestId(child);
            await Assertions.Expect(content).ToBeVisibleAsync();
            await Assertions.Expect(button).ToBeEnabledAsync();
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(content).ToBeHiddenAsync();
        }

        async Task CheckToolAsync(string trigger, string child) {
            var toggle = page.GetByTestId(trigger);
            await toggle.ClickAsync();
            var content = page.GetByTestId(child);
            await Assertions.Expect(content).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("private-tools-status")).ToHaveCountAsync(0);
            await toggle.ClickAsync();
            await Assertions.Expect(content).ToBeHiddenAsync();
        }

        Task CaptureAsync(string stage) => page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, $"personal-{stage}.png") });
    }

    private async Task SeedAgentsAsync(string[] names, string address) {
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
            "Collaboration.Personal.Agents", TestSchemaBootstrapModules.Full,
            new Dictionary<string, string?> { ["DevelopmentManager:TuningModeEnabled"] = "false" });
        await using var scope = provider.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        const string model = "qwen3:4b";
        var profile = await catalog.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = $"Review only {names[0]}", Kind = ProviderKind.Ollama, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = address, DefaultModel = model, SuggestedModels = [model],
            IsEnabled = true, SupportsStreaming = false, SupportsTools = false
        });
        for (var index = 0; index < names.Length; index++) {
            await catalog.SaveAgentAsync(new AgentEditorModel {
                Name = names[index], Instructions = "Review the release plan.", ProviderProfileId = profile,
                RoleTitle = index == 0 ? "Release planner" : "QA reviewer",
                AvatarImageUrl = AgentAvatarImageCatalog.BundledAvatarUrls[index],
                Model = model, Status = AgentLifecycleStatus.Active
            });
        }
    }
}
