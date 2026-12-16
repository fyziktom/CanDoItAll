using CanDoItAll.AgentFramework.Models;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static List<ProviderModelTokenPriceEditorModel> TestPrices() => [
        new() {
            Model = "gpt-4.1-mini", TariffKind = ProviderTariffKind.Configured,
            InputPerMillionTokensUsd = 1, CachedInputPerMillionTokensUsd = 0.5m, OutputPerMillionTokensUsd = 2
        }
    ];

    private static async Task CaptureChatAsync(IPage page, string name) {
        if (Environment.GetEnvironmentVariable("CANDOITALL_REAL_UI_EVIDENCE") is { Length: > 0 } path) {
            await page.ScreenshotAsync(new() { Path = Path.Combine(path, name + ".png") });
        }
    }

    private static async Task ExerciseMediaAsync(IPage page, ApiAccessProductionHost shared, Guid agent, bool speechFixture) {
        await page.GotoAsync(shared.HttpsUrl + "/");
        await page.GetByTestId("shell-agent-chats-action").ClickAsync();
        var window = page.GetByTestId("floating-agent-catalog-window");
        await window.GetByTestId("floating-agent-chat-search").FillAsync("portfolio");
        await window.GetByTestId("assigned-open-chat").ClickAsync();
        var chat = page.GetByTestId("assigned-agent-thread");
        var upload = chat.GetByTestId("chat-image-attachment-input");
        await Assertions.Expect(upload).ToBeEnabledAsync();
        await upload.SetInputFilesAsync(new FilePayload { Name = "invalid.png", MimeType = "image/png", Buffer = [1, 2, 3] });
        await Assertions.Expect(chat).ToContainTextAsync("matching media type");
        var png = await page.EvaluateAsync<string>("""
            () => {
                const canvas = document.createElement('canvas');
                canvas.width = canvas.height = 100;
                const ctx = canvas.getContext('2d');
                ctx.fillStyle = '#0000ff';
                ctx.fillRect(0, 0, 100, 100);
                return canvas.toDataURL().split(',')[1];
            }
            """);
        var file = new FilePayload { Name = "sample.png", MimeType = "image/png", Buffer = Convert.FromBase64String(png) };
        await upload.SetInputFilesAsync(file);
        var staged = chat.GetByTestId("assigned-images");
        await staged.GetByText("sample.png").ClickAsync();
        await Assertions.Expect(staged).ToHaveCountAsync(0);
        await upload.SetInputFilesAsync(file);
        await Assertions.Expect(staged).ToContainTextAsync("sample.png");
        await chat.GetByTestId("chat-prompt-input").FillAsync("Which color fills this image? Answer in one English word.");
        await CaptureChatAsync(page, "image-staged");
        await chat.GetByTestId("chat-send-button").ClickAsync();
        var messages = chat.GetByTestId("conversation-message");
        await Assertions.Expect(messages.Last).ToContainTextAsync("blue", new() { IgnoreCase = true, Timeout = 90000 });
        await Assertions.Expect(staged).ToHaveCountAsync(0);
        await page.EvaluateAsync("""
            () => {
                window.played = 0;
                const play = HTMLMediaElement.prototype.play;
                HTMLMediaElement.prototype.play = async function () {
                    await play.call(this);
                    if (this instanceof HTMLAudioElement && this.src.startsWith('blob:')) {
                        window.played++;
                    }
                };
            }
            """);
        await chat.GetByTestId("chat-voice-speak-button").ClickAsync();
        await page.WaitForFunctionAsync("() => window.played > 0", null, new() { Timeout = 60000 });
        var mode = chat.GetByTestId("chat-voice-mode-button");
        await mode.ClickAsync();
        await Assertions.Expect(chat).ToContainTextAsync("Audio mode on");
        var record = chat.GetByTestId("chat-voice-record-button");
        await record.ClickAsync();
        await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Stop voice recording");
        await CaptureChatAsync(page, "voice-recording");
        if (speechFixture) {
            await Task.Delay(TimeSpan.FromSeconds(4));
            await record.ClickAsync();
            await Assertions.Expect(messages).ToHaveCountAsync(4, new() { Timeout = 90000 });
            await Assertions.Expect(messages.Nth(2)).ToContainTextAsync("hello", new() { IgnoreCase = true });
            await page.WaitForFunctionAsync("() => window.played > 1", null, new() { Timeout = 60000 });
        }
        await mode.ClickAsync();
        await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Start voice recording");
        await page.ReloadAsync();
        await page.GetByTestId("shell-agent-chats-action").ClickAsync();
        await window.GetByTestId($"floating-agent-chat-agent-list-history-{agent:N}").ClickAsync();
        var row = page.GetByTestId("agent-thread-history-row").Filter(new() { HasText = "Which color" });
        await row.WaitForAsync();
        await CaptureChatAsync(page, "agent-history");
        await row.ClickAsync();
        await Assertions.Expect(messages.Nth(1)).ToContainTextAsync("blue", new() { IgnoreCase = true });
        await Assertions.Expect(chat).ToContainTextAsync("sample.png");
        await CaptureChatAsync(page, "agent-reopened");
    }
}
