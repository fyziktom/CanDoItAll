using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright.Smoke;

[Collection(PlaywrightCollection.Name)]
[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed class PersonalFloatingChatBrowserTests(PlaywrightAppFixture fixture) {
    [Fact]
    public async Task Simple_chats_open_independent_windows_and_history_resumes_the_exact_conversation() {
        var key = Guid.NewGuid().ToString("N")[..8];
        var first = $"Inspection {key}";
        var second = $"Dispatch {key}";
        var topic = $"Freight {key}";
        var archive = $"Earlier {key}";
        await SeedSimpleChatsAsync(first, second, archive, topic);
        var artifacts = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(artifacts);
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1680, Height = 1000 } });
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add(message);
        await page.GotoAsync($"{fixture.BaseUrl}/conversations");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 20000 });
        var windows = page.GetByTestId("floating-simple-chat-window").Filter(new() { Visible = true });
        var rows = page.GetByTestId("private-floating-row");
        var choices = page.GetByTestId("private-simple-choice");
        await StartAsync();
        await choices.Filter(new() { HasText = first }).ClickAsync();
        await choices.Filter(new() { HasText = second }).ClickAsync();
        await page.GetByTestId("private-simple-topic").FillAsync(topic);
        await page.GetByTestId("private-start-agent-tab").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-simple-topic")).ToBeHiddenAsync();
        await page.GetByTestId("private-start-simple").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-simple-topic")).ToHaveValueAsync(topic);
        await Assertions.Expect(page.GetByTestId("private-simple-query")).ToHaveValueAsync(key);
        await Assertions.Expect(page.GetByTestId("private-simple-start")).ToContainTextAsync("Open 2 chats");
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "personal-simple-start.png") });
        await page.GetByTestId("private-simple-start").ClickAsync();
        await Assertions.Expect(windows).ToHaveCountAsync(2, new() { Timeout = 30000 });
        var left = windows.Filter(new() { HasText = first });
        var right = windows.Filter(new() { HasText = second });
        await Assertions.Expect(left.GetByTestId("llm-chat-selected-title")).ToHaveTextAsync($"{topic} · {first}");
        await Assertions.Expect(right.GetByTestId("llm-chat-selected-title")).ToHaveTextAsync($"{topic} · {second}");
        await right.GetByTestId("llm-chat-prompt").FillAsync("Private dispatch draft");
        await HideAsync(right);
        await Assertions.Expect(left.GetByTestId("llm-chat-prompt")).ToHaveValueAsync("");
        await left.GetByTestId("llm-chat-prompt").FillAsync("Private inspection draft");
        await HideAsync(left);
        await page.GetByTestId("private-floating-history").ClickAsync();
        await page.GetByTestId("private-floating-simple").ClickAsync();
        await SearchAsync(archive);
        await Assertions.Expect(rows).ToHaveCountAsync(20);
        await page.GetByTestId("private-floating-older").ClickAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(21);
        await Assertions.Expect(rows.Last).ToContainTextAsync($"{archive} 0");
        var list = page.GetByTestId("private-floating-list").And(page.Locator("[data-position-key]"));
        await Assertions.Expect(list).ToBeVisibleAsync();
        await rows.Last.ClickAsync();
        await Assertions.Expect(rows.Last).ToHaveAttributeAsync("aria-current", "true");
        var scroll = await list.EvaluateAsync<double>("el => el.scrollTop");
        Assert.True(scroll > 0);
        await page.GetByTestId("private-floating-agents").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-floating-query")).ToHaveValueAsync("");
        await page.GetByTestId("private-floating-simple").ClickAsync();
        await ExpectHistoryAsync();
        await page.GetByTestId("private-chats").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-floating-section")).ToHaveCountAsync(0);
        await page.GetByTestId("private-floating-history").ClickAsync();
        await ExpectHistoryAsync();
        await StartAsync();
        await choices.Filter(new() { HasText = first }).ClickAsync();
        await page.GetByTestId("private-simple-topic").FillAsync("Discard this launch");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.GetByTestId("private-picker")).ToHaveCountAsync(0);
        await ExpectHistoryAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "personal-simple-restored.png") });
        await SearchAsync(topic);
        await Assertions.Expect(rows).ToHaveCountAsync(2);
        await rows.Filter(new() { HasText = first }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-floating-message")).ToHaveCountAsync(0);
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "personal-simple-history.png") });
        await page.GetByTestId("private-floating-resume").ClickAsync();
        await Assertions.Expect(left.GetByTestId("llm-chat-prompt")).ToHaveValueAsync("Private inspection draft");
        await Assertions.Expect(windows).ToHaveCountAsync(1);
        await HideAsync(left);

        await StartAsync();
        await choices.Filter(new() { HasText = second }).ClickAsync();
        await page.GetByTestId("private-simple-start").ClickAsync();
        await Assertions.Expect(right.GetByTestId("llm-chat-selected-title")).ToHaveTextAsync($"{second} chat");
        await Assertions.Expect(right.GetByTestId("llm-chat-prompt")).ToHaveValueAsync("");
        Assert.Empty(errors);

        async Task StartAsync() {
            await page.GetByTestId("private-new").ClickAsync();
            await Assertions.Expect(page.GetByTestId("private-simple-query")).ToHaveCountAsync(0);
            await page.GetByTestId("private-start-simple").ClickAsync();
            var input = page.GetByTestId("private-simple-query");
            await Assertions.Expect(page.GetByTestId("private-simple-topic")).ToHaveValueAsync("");
            await Assertions.Expect(page.GetByTestId("private-simple-start")).ToBeDisabledAsync();
            await input.FillAsync(key);
            await input.PressAsync("Enter");
            await Assertions.Expect(choices).ToHaveCountAsync(2);
        }

        async Task ExpectHistoryAsync() {
            await Assertions.Expect(page.GetByTestId("private-floating-simple")).ToHaveAttributeAsync("aria-pressed", "true");
            await Assertions.Expect(page.GetByTestId("private-floating-query")).ToHaveValueAsync(archive);
            await Assertions.Expect(rows).ToHaveCountAsync(21);
            await Assertions.Expect(rows.Last).ToHaveAttributeAsync("aria-current", "true");
            await Assertions.Expect(rows.Last).ToBeInViewportAsync();
            await Assertions.Expect(page.GetByTestId("private-floating-resume")).ToBeVisibleAsync();
            Assert.InRange(Math.Abs(scroll - await list.EvaluateAsync<double>("el => el.scrollTop")), 0, 1);
        }

        async Task SearchAsync(string value) {
            var input = page.GetByRole(AriaRole.Textbox, new() { Name = "Simple Chat name or title", Exact = true });
            await Assertions.Expect(input).ToBeEnabledAsync();
            await input.FillAsync(value);
            await input.PressAsync("Enter");
            await Assertions.Expect(input).ToHaveValueAsync(value);
            await Assertions.Expect(rows.First).ToContainTextAsync(value);
        }

        static async Task HideAsync(ILocator window) {
            await window.GetByRole(AriaRole.Button, new() { Name = "Hide window" }).ClickAsync();
            await Assertions.Expect(window).ToHaveCountAsync(0);
        }
    }

    private async Task SeedSimpleChatsAsync(string first, string second, string archive, string topic) {
        await using var services = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
            "Collaboration.Personal.SimpleChats", TestSchemaBootstrapModules.Full,
            new Dictionary<string, string?> { ["DevelopmentManager:TuningModeEnabled"] = "false" });
        await using var scope = services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        const string model = "qwen3:4b";
        var profile = await catalog.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = $"Provider {first}", Kind = ProviderKind.Ollama, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = fixture.BaseUrl, DefaultModel = model, SuggestedModels = [model], IsEnabled = true
        });
        var definitions = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>();
        var chats = scope.ServiceProvider.GetRequiredService<ILlmChatConversationApplicationService>();
        var id = await CreateAsync(first);
        await CreateAsync(second);
        for (var index = 0; index <= 20; index++) {
            Assert.True((await chats.CreateAsync(new(id, $"{archive} {index}", LlmChatConversationOrigin.Application))).IsSuccess);
        }
        Assert.True((await chats.CreateAsync(new(id, $"{topic} via API", LlmChatConversationOrigin.Api))).IsSuccess);
        Assert.True((await chats.CreateAsync(new(id, $"{topic} for another account", LlmChatConversationOrigin.Application) {
            OwnerAccountId = Guid.NewGuid()
        })).IsSuccess);

        async Task<LlmChatDefinitionId> CreateAsync(string name) {
            var created = await definitions.CreateAsync(new(name, "Logistics", "", "Internal dispatch instructions.",
                profile, model, new(), null, null, "Personal conversation test"));
            Assert.True(created.IsSuccess);
            var definition = created.Value!.Definition;
            if (definition.Status != LlmChatDefinitionStatus.Active) {
                Assert.True((await definitions.ChangeStatusAsync(new(definition.Id, LlmChatDefinitionStatus.Active, definition.ConcurrencyToken))).IsSuccess);
            }
            return definition.Id;
        }
    }

    [Fact]
    public async Task History_finds_an_older_floating_session_previews_pages_and_hands_off_to_draft_or_original_session() {
        var key = Guid.NewGuid().ToString("N")[..8];
        var agent = $"Inventory reviewer {key}";
        var title = $"Warehouse inspection {key}";
        var lastAnswer = $"Dock 32 closes on Monday. Reference {key}.";
        var artifacts = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(artifacts);
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1600, Height = 1000 } });
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add(message);
        await page.GotoAsync($"{fixture.BaseUrl}/conversations");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 20000 });
        await Assertions.Expect(page.GetByTestId("private-floating-section")).ToHaveCountAsync(0);
        await SeedAsync(agent, title, lastAnswer);
        await SearchAsync(agent.ToUpperInvariant());
        var rows = page.GetByTestId("private-floating-row");
        await Assertions.Expect(rows).ToHaveCountAsync(20);
        await Assertions.Expect(rows.Filter(new() { HasText = title })).ToHaveCountAsync(0);
        await page.GetByTestId("private-floating-older").ClickAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(21);
        await Assertions.Expect(rows.Last).ToContainTextAsync(title);
        await Assertions.Expect(page.GetByTestId("private-floating-older")).ToHaveCountAsync(0);
        await page.GetByTestId("private-chats").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-floating-section")).ToHaveCountAsync(0);

        var start = await page.GetByTestId("private-title").IsVisibleAsync() ? "private-new" : "private-start-agents";
        await page.GetByTestId(start).ClickAsync();
        await page.GetByTestId("private-agent-choice").Filter(new() { HasText = agent }).ClickAsync();
        await page.GetByTestId("private-next").ClickAsync();
        var destination = $"Morning briefing {key}";
        await page.GetByTestId("private-subject").FillAsync(destination);
        await page.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync(destination);
        var composer = page.GetByTestId("private-compose");
        const string draft = "Share this update with Operations.";
        await composer.FillAsync(draft);

        await SearchAsync(title);
        await rows.ClickAsync();
        var messages = page.GetByTestId("private-floating-message");
        await Assertions.Expect(messages).ToHaveCountAsync(20);
        await Assertions.Expect(messages.Last).ToContainTextAsync(lastAnswer);
        await page.GetByTestId("private-floating-before").ClickAsync();
        await Assertions.Expect(messages).ToHaveCountAsync(2);
        await Assertions.Expect(messages.First).ToContainTextAsync("Opening inspection");
        await page.GetByTestId("private-floating-simple").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-floating-query")).ToHaveValueAsync("");
        await page.GetByTestId("private-floating-agents").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-floating-query")).ToHaveValueAsync(title);
        await Assertions.Expect(messages).ToHaveCountAsync(2);
        await Assertions.Expect(messages.First).ToContainTextAsync("Opening inspection");
        await Assertions.Expect(page.GetByTestId("private-floating-section")).Not.ToContainTextAsync("Internal instruction");
        await page.GetByTestId("private-floating-latest").ClickAsync();
        await Assertions.Expect(messages.Last).ToContainTextAsync(lastAnswer);
        var preview = page.GetByTestId("private-floating-preview").And(page.Locator("[data-position-key]"));
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await messages.First.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(messages.First).ToBeInViewportAsync();
        var scroll = await preview.EvaluateAsync<double>("el => el.scrollTop");
        Assert.True(scroll < 0);
        await page.GetByTestId("private-chats").ClickAsync();
        await Assertions.Expect(composer).ToHaveValueAsync(draft);
        await page.GetByTestId("private-floating-history").ClickAsync();
        await Assertions.Expect(messages.First).ToBeInViewportAsync();
        Assert.InRange(Math.Abs(scroll - await preview.EvaluateAsync<double>("el => el.scrollTop")), 0, 1);
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "personal-floating-history.png") });
        await messages.Last.GetByTestId("private-floating-append").ClickAsync();
        await Assertions.Expect(composer).ToHaveValueAsync($"{draft}\n\n{lastAnswer}");
        await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(0);

        await SearchAsync(title);
        await rows.ClickAsync();
        await page.GetByTestId("private-floating-resume").ClickAsync();
        var floating = page.GetByTestId("floating-agent-chat-window").Filter(new() { Visible = true, HasText = agent });
        await Assertions.Expect(floating).ToContainTextAsync(lastAnswer, new() { Timeout = 30000 });
        await Assertions.Expect(composer).ToHaveValueAsync($"{draft}\n\n{lastAnswer}");
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "personal-floating-resumed.png") });
        Assert.Empty(errors);

        async Task SearchAsync(string term) {
            await page.GetByTestId("private-floating-history").ClickAsync();
            var search = page.GetByTestId("private-floating-query");
            await search.FillAsync(term);
            await search.PressAsync("Enter");
            await Assertions.Expect(page.GetByTestId("private-floating-row")).ToHaveCountAsync(term == title ? 1 : 20);
            await Assertions.Expect(page.GetByTestId("private-floating-error")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("private-floating-row").First).ToContainTextAsync(agent);
        }
    }

    private async Task SeedAsync(string name, string title, string lastAnswer) {
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
            "Collaboration.Personal.FloatingHistory", TestSchemaBootstrapModules.Full,
            new Dictionary<string, string?> { ["DevelopmentManager:TuningModeEnabled"] = "false" });
        await using var scope = provider.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var storage = Assert.IsAssignableFrom<ISandboxWorkspaceChatSessionStore>(scope.ServiceProvider.GetRequiredService<ISandboxWorkspaceStore>());
        const string model = "qwen3:4b";
        var profile = await catalog.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = $"History {name}", Kind = ProviderKind.Ollama, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = fixture.BaseUrl, DefaultModel = model, SuggestedModels = [model],
            IsEnabled = true, SupportsStreaming = false, SupportsTools = false
        });
        var id = await catalog.SaveAgentAsync(new AgentEditorModel {
            Name = name, Instructions = "Review logistics.", ProviderProfileId = profile,
            RoleTitle = "Reviewer", AvatarImageUrl = AgentAvatarImageCatalog.BundledAvatarUrls[0],
            Model = model, Status = AgentLifecycleStatus.Active
        });
        var time = DateTimeOffset.UtcNow.AddHours(-1);
        ChatMessageRecord Message(ChatMessageRole role, string content) => new(Guid.NewGuid(), role, content, time, 5);
        var messages = new List<ChatMessageRecord> { Message(ChatMessageRole.System, "Internal instruction") };
        for (var index = 0; index < 11; index++) {
            messages.Add(Message(ChatMessageRole.User, index == 0 ? "Opening inspection" : $"Confirm checkpoint {index}."));
            messages.Add(Message(ChatMessageRole.Assistant, index == 10 ? lastAnswer : $"Checkpoint {index} is clear."));
        }
        await storage.CreateChatSessionAsync(new(Guid.NewGuid(), id, title, time, time, messages));
        for (var index = 1; index <= 20; index++) {
            await storage.CreateChatSessionAsync(new(Guid.NewGuid(), id, $"Planning {index}", time, time.AddMinutes(1),
                [Message(ChatMessageRole.User, $"Newer task {index}.")]));
        }
    }
}
