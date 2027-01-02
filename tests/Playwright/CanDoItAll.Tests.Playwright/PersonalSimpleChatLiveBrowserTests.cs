using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Live_personal_simple_chats_resume_an_answer_without_changing_the_other_window() {
        await using var host = new ApiAccessProductionHost();
        await host.StartAsync(ApiAccessProductionHost.Secret());
        await using var services = await TestApplicationBootstrap.BuildServiceProviderAsync(host.OwnedDatabaseProfile,
            "CanDoItAll.Tests.PersonalSimpleChat", TestSchemaBootstrapModules.Full, HostServiceSettings(host, []));
        await using var scope = services.CreateAsyncScope();
        var provider = await AddLiveProviderAsync(host, scope.ServiceProvider);
        var definitions = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>();
        const string name = "Dispatch calculator";
        var created = await definitions.CreateAsync(new(name, "Count deliveries", "", "Answer with the number only.",
            provider, SharedChatModel, new(), null, null, "Personal chat verification"));
        Assert.True(created.IsSuccess);
        var definition = created.Value!.Definition;
        if (definition.Status != LlmChatDefinitionStatus.Active) {
            Assert.True((await definitions.ChangeStatusAsync(new(definition.Id, LlmChatDefinitionStatus.Active, definition.ConcurrencyToken))).IsSuccess);
        }
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var context = await browser.NewContextAsync(new() {
            IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1680, Height = 1000 }
        });
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await page.GotoAsync($"{host.HttpsUrl}/conversations");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 20000 });
        var windows = page.GetByTestId("floating-simple-chat-window").Filter(new() { Visible = true });
        const string other = "Reserved shipment";
        const string draft = "Check the private manifest before dispatch.";
        const string title = "Morning deliveries";
        var reserved = await StartAsync(other);
        await reserved.GetByTestId("llm-chat-prompt").FillAsync(draft);
        await HideAsync(reserved);
        var active = await StartAsync(title);
        var prompt = active.GetByTestId("llm-chat-prompt");
        var transcript = active.Locator("[data-testid='conversation-message'][data-state='normal']");
        var answers = transcript.Filter(new() { HasText = "Assistant" }).Locator(".chat-markdown");
        await Assertions.Expect(prompt).ToHaveValueAsync("");
        await AskAsync("We received 27 boxes and then 41 more. How many boxes do we have?", "68");
        await HideAsync(active);
        await SelectHistoryAsync(title);
        var messages = page.GetByTestId("private-floating-message");
        await Assertions.Expect(messages).ToHaveCountAsync(2);
        await Assertions.Expect(messages.Last).ToContainTextAsync("68");
        await CaptureConversationAsync(page, "personal-simple-live-history");
        await page.GetByTestId("private-floating-resume").ClickAsync();
        await Assertions.Expect(answers).ToHaveCountAsync(1);
        await AskAsync("We shipped 11 of those boxes. How many remain?", "57");
        await Assertions.Expect(answers).ToHaveCountAsync(2);
        await CaptureConversationAsync(page, "personal-simple-live-continued");
        await HideAsync(active);
        await SelectHistoryAsync(other);
        await Assertions.Expect(messages).ToHaveCountAsync(0);
        await page.GetByTestId("private-floating-resume").ClickAsync();
        await Assertions.Expect(reserved.GetByTestId("llm-chat-prompt")).ToHaveValueAsync(draft);
        await Assertions.Expect(reserved.GetByTestId("conversation-message")).ToHaveCountAsync(0);
        Assert.Empty(errors);

        async Task<ILocator> StartAsync(string topic) {
            await page.GetByTestId("private-new").ClickAsync();
            await page.GetByTestId("private-start-simple").ClickAsync();
            await page.GetByTestId("private-simple-choice").Filter(new() { HasText = name }).ClickAsync();
            await page.GetByTestId("private-simple-topic").FillAsync(topic);
            await page.GetByTestId("private-simple-start").ClickAsync();
            var window = windows.Filter(new() { HasText = topic });
            await Assertions.Expect(window.GetByTestId("llm-chat-selected-title")).ToHaveTextAsync(topic, new() { Timeout = 30000 });
            return window;
        }

        async Task AskAsync(string question, string answer) {
            var previous = await answers.CountAsync();
            var response = answers.Nth(previous);
            var error = active.GetByTestId("llm-chat-workspace-error");
            var status = active.GetByTestId("llm-chat-operation-status");
            var failure = status.Filter(new() { HasTextRegex = new("Failed|Cancelled|Recovery required") });
            await prompt.FillAsync(question);
            await active.GetByTestId("llm-chat-send").ClickAsync();
            try {
                await Assertions.Expect(response.Or(error).Or(failure).First).ToBeVisibleAsync(new() { Timeout = 90000 });
                await Assertions.Expect(error.Or(failure)).ToHaveCountAsync(0);
                await Assertions.Expect(status).ToContainTextAsync("Completed");
                await Assertions.Expect(transcript).ToHaveCountAsync((previous + 1) * 2);
                await Assertions.Expect(transcript.Nth(previous * 2)).ToContainTextAsync(question);
                Assert.Equal(answer, (await response.InnerTextAsync()).Trim().TrimEnd('.'));
            } catch (Exception exception) {
                await CaptureConversationAsync(page, $"personal-simple-live-failed-{previous + 1}");
                var diagnostics = string.Join(" | ", await status.Or(error).AllTextContentsAsync());
                throw new InvalidOperationException($"Simple Chat turn {previous + 1} failed. Messages: {await transcript.CountAsync()}. Status: {diagnostics}", exception);
            }
            await Assertions.Expect(prompt).ToHaveValueAsync("");
            await Assertions.Expect(active).Not.ToContainTextAsync(draft);
        }

        async Task SelectHistoryAsync(string topic) {
            await page.GetByTestId("private-floating-history").ClickAsync();
            await page.GetByTestId("private-floating-simple").ClickAsync();
            await page.GetByTestId("private-floating-row").Filter(new() { HasText = topic }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("private-floating-resume")).ToBeEnabledAsync();
        }

        static async Task HideAsync(ILocator window) {
            await window.GetByRole(AriaRole.Button, new() { Name = "Hide window" }).ClickAsync();
            await Assertions.Expect(window).ToHaveCountAsync(0);
        }
    }
}
