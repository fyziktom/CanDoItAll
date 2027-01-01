using CanDoItAll.AgentFramework.Core;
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
        await Assertions.Expect(page.GetByTestId("private-floating-section")).Not.ToContainTextAsync("Internal instruction");
        await page.GetByTestId("private-floating-latest").ClickAsync();
        await Assertions.Expect(messages.Last).ToContainTextAsync(lastAnswer);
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
