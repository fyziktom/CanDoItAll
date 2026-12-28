using System.Text.RegularExpressions;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Security;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using ProviderMetadata = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderMetadata;

namespace CanDoItAll.Tests.Playwright;

internal sealed class OpenAiSimpleChatVoiceFact : FactAttribute {
    internal const string Key = "OPENAI_API_KEY";

    public OpenAiSimpleChatVoiceFact() {
        if (Environment.GetEnvironmentVariable("CANDOITALL_RUN_LIVE_PROVIDER_TESTS") != "1" ||
            Environment.GetEnvironmentVariable("CANDOITALL_TEST_REALTIME") != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Key)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LocalVoiceBrowserFact.Sample))) {
            Skip = "Enable OpenAI Realtime and supply a synthetic Czech WAV containing 'kolo'.";
        }
    }
}

public sealed partial class LiveVoiceBrowserTests {
    private const string VoiceDefinition = "Czech Realtime dictation";

    [OpenAiSimpleChatVoiceFact]
    public async Task SimpleChatsOpenAiRealtimePreviewsBothDraftsAndKeepsTheFloatingTranscriptAcrossNavigation() {
        var recording = Path.GetFullPath(Environment.GetEnvironmentVariable(LocalVoiceBrowserFact.Sample)!);
        Assert.True(File.Exists(recording));
        await using var environment = CanDoItAllTestEnvironment.Create("simple-chat-realtime");
        var profile = environment.CreatePostgreSqlProfile("native");
        await using (var seed = await TestApplicationBootstrap.BuildServiceProviderAsync(profile,
            "SimpleChatRealtimeSeed", TestSchemaBootstrapModules.Full)) {
            await using var scope = seed.CreateAsyncScope();
            var secret = await scope.ServiceProvider.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
                Name = "Synthetic Czech dictation", Kind = SecretKind.ApiKey, Scope = "workspace",
                SecretValue = Environment.GetEnvironmentVariable(OpenAiSimpleChatVoiceFact.Key)!
            });
            Assert.True(secret.IsSuccess);
            var providers = scope.ServiceProvider.GetRequiredService<IProviderProfileRegistry>();
            var provider = Assert.Single(await providers.ListProvidersAsync(), item => item.Name == ManagedSeedProviderFallbacks.OpenAiDefaultProviderName);
            var editor = await providers.GetProviderEditorAsync(provider.Id);
            Assert.Equal(ManagedSeedProviderFallbacks.OpenAiBaseUrl, editor.BaseUrl.TrimEnd('/'));
            editor.ApiKeyEnvironmentVariable = ProviderMetadata.CreateSecretReference(secret.Value);
            editor.IsEnabled = true;
            editor.ConfigurationJson = OpenAiStarterServices.Configure(editor.ConfigurationJson, editor.BaseUrl, editor.DefaultModel,
                [editor.DefaultModel, AgentVoiceDefaults.OpenAiLiveTranscriptionModel, AgentVoiceDefaults.OpenAiTranscriptionModel]);
            await providers.SaveProviderAsync(editor);
        }
        await using var host = new VoiceApp(profile);
        host.UseKestrel(0);
        using var client = host.CreateClient(new() { AllowAutoRedirect = false });
        var origin = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single().TrimEnd('/');
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() {
            Headless = true, Args = ["--use-fake-ui-for-media-stream", "--use-fake-device-for-media-stream",
                "--use-file-for-fake-audio-capture=" + recording]
        });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        var page = await context.NewPageAsync();
        var folder = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "simple-chat-realtime", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Task<byte[]> ShotAsync(string name) => page.ScreenshotAsync(new() { Path = Path.Combine(folder, name + ".png") });
        var approvals = 0;
        page.Dialog += async (_, dialog) => {
            if (dialog.Type == "confirm" && dialog.Message.Contains("api.openai.com", StringComparison.Ordinal) &&
                dialog.Message.Contains(ManagedSeedProviderFallbacks.OpenAiDefaultProviderName, StringComparison.Ordinal) &&
                dialog.Message.Contains(AgentVoiceDefaults.OpenAiLiveTranscriptionModel, StringComparison.Ordinal) &&
                dialog.Message.Contains("draft", StringComparison.OrdinalIgnoreCase) && Interlocked.Increment(ref approvals) <= 2) {
                await dialog.AcceptAsync();
            } else {
                await dialog.DismissAsync();
            }
        };
        try {
            await NavigateAsync("/agents?tab=simple-chats&simpleChatView=definitions");
            await EnableSimpleChatVoiceAsync(page, ShotAsync);
            await page.GetByTestId("llm-chats-tab-conversations").ClickAsync();
            await page.GetByTestId("llm-chat-new").ClickAsync();
            var start = page.GetByTestId("llm-chat-start-dialog");
            await start.GetByTestId("llm-chat-start-definition-search").FillAsync(VoiceDefinition);
            await start.Locator("[data-testid^='llm-chat-start-definition-']").Filter(new() { HasTextString = VoiceDefinition }).Last.ClickAsync();
            await start.GetByTestId("llm-chat-start-title").FillAsync("Regular dictation");
            await start.GetByTestId("llm-chat-start-confirm").ClickAsync();
            await Assertions.Expect(start).ToHaveCountAsync(0);
            var main = page.GetByTestId("llm-chat-conversation-workspace");
            await Assertions.Expect(main.GetByTestId("llm-chat-selected-title")).ToHaveTextAsync("Regular dictation");
            await RecordSimpleChatAsync(main, "regular", ShotAsync);
            await main.GetByTestId("llm-chat-prompt").FillAsync(string.Empty);
            await Assertions.Expect(main.GetByTestId("llm-chat-send")).ToBeDisabledAsync();

            await NavigateAsync("/");
            var openCatalog = page.GetByTestId("shell-agent-chats-action");
            var catalog = page.GetByTestId("floating-agent-catalog-window");
            await openCatalog.ClickAsync();
            await catalog.GetByRole(AriaRole.Button, new() { Name = $"Start a new chat with {VoiceDefinition}", Exact = true }).ClickAsync();
            var floating = page.GetByTestId("floating-simple-chat-window");
            await Assertions.Expect(floating).ToBeVisibleAsync();
            await HideAsync(catalog);
            var draft = await RecordSimpleChatAsync(floating, "floating", ShotAsync);
            await HideAsync(floating);
            await page.GetByTestId("shell-nav-agents").ClickAsync();
            await page.GetByTestId("agents-shell-tabs").GetByText("Agents", new() { Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("agents-catalog-new")).ToBeVisibleAsync();
            await Assertions.Expect(floating).ToBeHiddenAsync();
            await Assertions.Expect(page.GetByTestId("llm-chat-draft-discard")).ToHaveCountAsync(0);
            await ShotAsync("agents");

            await openCatalog.ClickAsync();
            await catalog.GetByRole(AriaRole.Tab, new() { Name = "Active", Exact = true }).ClickAsync();
            await catalog.GetByRole(AriaRole.Listitem).Filter(new() { HasText = VoiceDefinition })
                .GetByRole(AriaRole.Button, new() { Name = "Open", Exact = true }).ClickAsync();
            await Assertions.Expect(floating).ToBeVisibleAsync();
            await HideAsync(catalog);
            await Assertions.Expect(floating.GetByTestId("llm-chat-prompt")).ToHaveValueAsync(draft);
            await Assertions.Expect(floating.GetByTestId("conversation-message")).ToHaveCountAsync(0);
            Assert.Equal(2, approvals);
            await ShotAsync("reopened");
        } catch {
            await ShotAsync("failure");
            throw;
        }

        async Task NavigateAsync(string route) {
            await page.GotoAsync(origin + route);
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await page.WaitForFunctionAsync("() => typeof databaseSwitchListeners !== 'undefined' && databaseSwitchListeners.size === 1");
        }

        static async Task HideAsync(ILocator window) {
            await window.GetByRole(AriaRole.Button, new() { Name = "Hide window" }).ClickAsync();
            await Assertions.Expect(window).ToBeHiddenAsync();
        }
    }

    private static async Task EnableSimpleChatVoiceAsync(IPage page, Func<string, Task<byte[]>> shot) {
        await page.GetByTestId("llm-chat-definition-create").ClickAsync();
        var editor = page.GetByTestId("llm-chat-definition-editor-dialog");
        await editor.GetByTestId("llm-chat-definition-name").FillAsync(VoiceDefinition);
        await editor.GetByTestId("llm-chat-definition-tab-runtime").ClickAsync();
        await editor.GetByTestId("llm-chat-definition-provider").SelectOptionAsync(
            new SelectOptionValue { Label = ManagedSeedProviderFallbacks.OpenAiDefaultProviderName });
        await editor.GetByTestId("llm-chat-definition-system-prompt").FillAsync("Test voice input.");
        await editor.GetByTestId("llm-chat-definition-tab-voice").ClickAsync();
        var enable = editor.GetByTestId("llm-chat-definition-voice-enabled");
        var service = editor.GetByTestId("llm-chat-definition-voice-service");
        var selected = service.Locator("option:checked");
        var language = editor.GetByTestId("llm-chat-definition-voice-language");
        var delivery = editor.GetByTestId("llm-chat-definition-voice-auto-send");
        await Assertions.Expect(enable).Not.ToBeCheckedAsync();
        await Assertions.Expect(selected).ToContainTextAsync(ManagedSeedProviderFallbacks.OpenAiDefaultProviderName);
        await Assertions.Expect(selected).ToContainTextAsync(AgentVoiceDefaults.OpenAiLiveTranscriptionModel);
        await Assertions.Expect(service.Locator("option").First).ToContainTextAsync(AgentVoiceDefaults.OpenAiLiveTranscriptionModel);
        await Assertions.Expect(delivery.Locator("option:checked")).ToContainTextAsync("Workspace · Review before sending");
        await shot("defaults");
        await enable.CheckAsync();
        await language.SelectOptionAsync("cs");
        await delivery.SelectOptionAsync("false");
        await editor.GetByTestId("llm-chat-definition-editor-save").ClickAsync();
        await Assertions.Expect(editor).ToHaveCountAsync(0);
        await page.Locator("article[data-testid^='llm-chat-definition-']").Filter(new() { HasTextString = VoiceDefinition })
            .GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        await editor.GetByTestId("llm-chat-definition-tab-voice").ClickAsync();
        await Assertions.Expect(enable).ToBeCheckedAsync();
        await Assertions.Expect(selected).ToContainTextAsync(AgentVoiceDefaults.OpenAiLiveTranscriptionModel);
        await Assertions.Expect(language).ToHaveValueAsync("cs");
        await Assertions.Expect(delivery).ToHaveValueAsync("false");
        await shot("saved");
        await editor.GetByTestId("llm-chat-definition-tab-runtime").ClickAsync();
        await editor.GetByTestId("llm-chat-definition-status-active").ClickAsync();
        await Assertions.Expect(editor).ToHaveCountAsync(0);
    }

    private static async Task<string> RecordSimpleChatAsync(ILocator chat, string view, Func<string, Task<byte[]>> shot) {
        var expected = new Regex("kolo", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        await Assertions.Expect(chat.GetByTestId("llm-chat-microphone-service").Locator("option:checked"))
            .ToContainTextAsync(AgentVoiceDefaults.OpenAiLiveTranscriptionModel);
        var toggle = chat.GetByTestId("llm-chat-language-toggle");
        await toggle.ClickAsync();
        await Assertions.Expect(chat.GetByTestId("llm-chat-microphone-language")).ToHaveValueAsync("cs");
        await toggle.ClickAsync();
        var record = chat.GetByTestId("llm-chat-voice-record");
        var draft = chat.GetByTestId("llm-chat-prompt");
        var preview = chat.GetByTestId("llm-chat-voice-transcript");
        await record.ClickAsync();
        await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Stop voice recording", new() { Timeout = 45_000 });
        await Assertions.Expect(preview).ToContainTextAsync(expected, new() { Timeout = 20_000 });
        await Assertions.Expect(preview).ToBeInViewportAsync();
        await Assertions.Expect(draft).ToHaveValueAsync(string.Empty);
        await shot(view + "-preview");
        await record.ClickAsync();
        await Assertions.Expect(draft).ToHaveValueAsync(expected, new() { Timeout = 45_000 });
        await Assertions.Expect(preview).ToHaveCountAsync(0);
        await Assertions.Expect(chat.GetByTestId("llm-chat-send")).ToBeEnabledAsync();
        await Assertions.Expect(chat.GetByTestId("conversation-message")).ToHaveCountAsync(0);
        await Assertions.Expect(chat.GetByTestId("llm-chat-operation-status")).ToHaveCountAsync(0);
        await shot(view + "-draft");
        return await draft.InputValueAsync();
    }
}
