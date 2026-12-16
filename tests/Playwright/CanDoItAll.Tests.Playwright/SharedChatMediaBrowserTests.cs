using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Usage;
using CanDoItAll.Modules.AgentFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static async Task VerifySimpleHistoryAsync(IPage a, IPage b, string host, IProviderUsageProjectionSource usage) {
        var url = host + "/agents?tab=simple-chats&simpleChatView=conversations";
        const string definition = "Shared pilot chat";
        const string left = "Lemon notebook";
        const string right = "Peach notebook";
        await a.GotoAsync(host + "/agents?tab=simple-chats&simpleChatView=definitions");
        await a.GetByTestId("llm-chat-definition-create").ClickAsync();
        var editor = a.GetByTestId("llm-chat-definition-editor-dialog");
        await editor.GetByTestId("llm-chat-definition-name").FillAsync(definition);
        await editor.GetByTestId("llm-chat-definition-tab-runtime").ClickAsync();
        await editor.GetByTestId("llm-chat-definition-provider").SelectOptionAsync(new SelectOptionValue { Label = "Shared assistant" });
        await editor.GetByTestId("llm-chat-definition-system-prompt").FillAsync("Answer with the number only.");
        await editor.GetByTestId("llm-chat-definition-editor-save").ClickAsync();
        await Assertions.Expect(editor).ToHaveCountAsync(0);
        await a.Locator("article[data-testid^='llm-chat-definition-']").Filter(new() { HasTextString = definition })
            .GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        await editor.GetByTestId("llm-chat-definition-tab-runtime").ClickAsync();
        await editor.GetByTestId("llm-chat-definition-status-active").ClickAsync();
        await Assertions.Expect(editor).ToHaveCountAsync(0);
        async Task<(string Url, string Usage)> ConverseAsync(IPage page, string title, string prompt, string answer) {
            await page.GotoAsync(url);
            await page.GetByTestId("llm-chat-new").ClickAsync();
            var start = page.GetByTestId("llm-chat-start-dialog");
            await start.GetByTestId("llm-chat-start-definition-search").FillAsync(definition);
            await start.Locator("[data-testid^='llm-chat-start-definition-']").Filter(new() { HasTextString = definition }).Last.ClickAsync();
            await start.GetByTestId("llm-chat-start-title").FillAsync(title);
            await start.GetByTestId("llm-chat-start-confirm").ClickAsync();
            await Assertions.Expect(start).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("llm-chat-conversation-workspace")).ToContainTextAsync(title);
            var composer = page.GetByTestId("llm-chat-prompt");
            await composer.FillAsync(prompt);
            await Assertions.Expect(composer).ToHaveValueAsync(prompt);
            await page.GetByTestId("llm-chat-send").ClickAsync();
            var response = page.GetByTestId("llm-chat-conversation-workspace").Locator("[data-testid='conversation-message'].justify-start .chat-markdown").Last;
            await Assertions.Expect(response).ToContainTextAsync(answer, new() { Timeout = 90000 });
            await page.ReloadAsync();
            await Assertions.Expect(response).ToContainTextAsync(answer);
            await Assertions.Expect(response).ToBeInViewportAsync(new() { Ratio = 0.8f });
            await Assertions.Expect(page.Locator("body")).ToContainTextAsync(title);
            var cost = page.GetByTestId("simple-thread-usage");
            await Assertions.Expect(cost).ToBeVisibleAsync();
            var records = await usage.ReadAsync();
            Assert.Equal(ProviderUsageSourceState.Complete, records.State);
            Assert.Equal(title == left ? 1 : 2, records.Contributions.Count);
            var record = records.Contributions.MaxBy(row => row.OccurredAtUtc)!;
            var tokens = record.Tokens;
            var expected = (tokens.InputTokens - 0.5m * tokens.CachedInputTokens + 2m * tokens.OutputTokens) / 1_000_000m;
            Assert.True(expected > 0 && expected == record.CostUsd,
                $"Pricing for {record.Model} ({record.UsageCompleteness}, {record.PricingCompleteness}) expected {expected}, recorded {record.CostUsd}.");
            var amount = expected.ToString("0.00########", System.Globalization.CultureInfo.InvariantCulture);
            await Assertions.Expect(cost).ToHaveTextAsync($"{tokens.TotalTokens} tokens \u00b7 USD {amount}");
            var details = await cost.InnerTextAsync();
            await CaptureChatAsync(page, "simple-" + title.Split(' ')[0]);
            var link = page.Url;
            await page.GotoAsync(host + "/");
            var stats = page.GetByTestId("dashboard-chat-usage");
            await Assertions.Expect(stats).ToContainTextAsync(details);
            await CaptureChatAsync(page, "dashboard-" + title.Split(' ')[0]);
            await page.GotoAsync(link);
            await Assertions.Expect(response).ToContainTextAsync(answer);
            return (page.Url, details);
        }
        var (firstUrl, firstUsage) = await ConverseAsync(a, left, "What is 31 + 22?", "53");
        var (secondUrl, secondUsage) = await ConverseAsync(b, right, "For this separate notebook, calculate the sum of the two integers 41 + 26. Return only the result.", "67");
        Assert.NotEqual(firstUrl, secondUrl);
        Assert.NotEqual(firstUsage, secondUsage);
        await Assertions.Expect(b.Locator("body")).Not.ToContainTextAsync(left);
        await CaptureChatAsync(b, "simple-peach");
        await a.GotoAsync(host + "/");
        var ownStats = a.GetByTestId("dashboard-chat-usage");
        await Assertions.Expect(ownStats).ToContainTextAsync(firstUsage);
        await Assertions.Expect(ownStats).Not.ToContainTextAsync(secondUsage);
        await a.GotoAsync(secondUrl);
        await Assertions.Expect(a.GetByTestId("llm-chat-conversation-workspace")).ToBeVisibleAsync();
        await Assertions.Expect(a.Locator("body")).Not.ToContainTextAsync(right);
        await Assertions.Expect(a.Locator("body")).Not.ToContainTextAsync("41 + 26");
        await a.GotoAsync(firstUrl);
        await Assertions.Expect(a.GetByTestId("llm-chat-conversation-workspace")).ToContainTextAsync("31 + 22");
        await Assertions.Expect(a.Locator("body")).Not.ToContainTextAsync(right);
        await CaptureChatAsync(a, "simple-lemon");

        await a.SetViewportSizeAsync(2560, 1440);
        await a.GotoAsync(host + "/");
        await a.GetByTestId("shell-agent-chats-action").ClickAsync();
        var catalog = a.GetByTestId("floating-agent-catalog-window");
        await catalog.GetByRole(AriaRole.Button, new() { Name = $"Open conversation history for {definition}" }).ClickAsync();
        var history = a.GetByTestId("floating-simple-chat-history-dialog");
        await Assertions.Expect(history).ToContainTextAsync(left);
        await Assertions.Expect(history).Not.ToContainTextAsync(right);
        await history.GetByTestId("agent-thread-history-row").ClickAsync();
        var windows = a.GetByTestId("floating-simple-chat-window").Filter(new() { Visible = true });
        var saved = windows.Filter(new() { HasText = left });
        var savedDraft = saved.GetByTestId("llm-chat-prompt");
        await savedDraft.FillAsync("Continue this conversation");
        await catalog.GetByRole(AriaRole.Button, new() { Name = $"Start a new chat with {definition}" }).ClickAsync();
        await Assertions.Expect(windows).ToHaveCountAsync(2);
        var fresh = windows.Filter(new() { HasNotText = left });
        var freshDraft = fresh.GetByTestId("llm-chat-prompt");
        await Assertions.Expect(freshDraft).ToHaveValueAsync(string.Empty);
        await freshDraft.FillAsync("Separate discussion");
        await Assertions.Expect(fresh).Not.ToContainTextAsync("31 + 22");
        await Assertions.Expect(savedDraft).ToHaveValueAsync("Continue this conversation");
        await Assertions.Expect(catalog).ToBeVisibleAsync();
        await CaptureChatAsync(a, "simple-parallel");
        await saved.GetByRole(AriaRole.Button, new() { Name = "Hide window" }).ClickAsync();
        await Assertions.Expect(windows).ToHaveCountAsync(1);
        await Assertions.Expect(freshDraft).ToHaveValueAsync("Separate discussion");
        await catalog.GetByRole(AriaRole.Tab, new() { Name = "Active", Exact = true }).ClickAsync();
        await catalog.GetByRole(AriaRole.Listitem).Filter(new() { HasText = left })
            .GetByRole(AriaRole.Button, new() { Name = "Open", Exact = true }).ClickAsync();
        await Assertions.Expect(windows).ToHaveCountAsync(2);
        await Assertions.Expect(savedDraft).ToHaveValueAsync("Continue this conversation");
        await Assertions.Expect(freshDraft).ToHaveValueAsync("Separate discussion");
    }

    private static List<ProviderModelTokenPriceEditorModel> TestPrices() =>
        new[] { "gpt-4.1-mini", "gpt-4.1-mini-2025-04-14" }.Select(model => new ProviderModelTokenPriceEditorModel {
            Model = model, TariffKind = ProviderTariffKind.Configured,
            InputPerMillionTokensUsd = 1, CachedInputPerMillionTokensUsd = 0.5m, OutputPerMillionTokensUsd = 2
        }).ToList();

    private static async Task CaptureChatAsync(IPage page, string name) {
        if (Environment.GetEnvironmentVariable("CANDOITALL_REAL_UI_EVIDENCE") is { Length: > 0 } path) {
            await page.ScreenshotAsync(new() { Path = Path.Combine(path, name + ".png"), Animations = ScreenshotAnimations.Disabled });
        }
    }

    private static async Task<AccountAgentUsage[]> ReadUsageAsync(ApiAccessProductionHost shared, Guid account, Guid agent) {
        await using var db = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var entries = await db.Set<AccountAgentUsage>().AsNoTracking().ToArrayAsync();
        Assert.All(entries, item => {
            Assert.Equal(account, item.AccountId);
            Assert.Equal(agent, item.AgentId);
            var billed = (item.InputTokens - item.CachedInputTokens * 0.5m + 2m * item.OutputTokens) / 1_000_000m;
            Assert.True(billed > 0);
            Assert.Equal(billed, item.CostUsd);
        });
        return entries;
    }

    private static async Task CheckUsageAsync(ILocator display, AccountAgentUsage[] entries) {
        Assert.NotEmpty(entries);
        var tokens = entries.Sum(item => item.InputTokens + item.OutputTokens);
        var amount = entries.Sum(item => item.CostUsd!.Value).ToString("0.00########", System.Globalization.CultureInfo.InvariantCulture);
        var digits = string.Join(@"[\s,.]?", tokens.ToString(System.Globalization.CultureInfo.InvariantCulture).ToCharArray());
        await Assertions.Expect(display).ToContainTextAsync(new System.Text.RegularExpressions.Regex(
            digits + @" tokens\s*·\s*USD " + System.Text.RegularExpressions.Regex.Escape(amount) + @"(?!\d)"));
    }

    private static async Task ChooseImageAsync(IPage page, ILocator chat, FilePayload payload) {
        await Assertions.Expect(chat.GetByTestId("chat-image-attachment-input")).ToBeEnabledAsync();
        var chooser = await page.RunAndWaitForFileChooserAsync(() => chat.GetByTestId("chat-image-attachment-button").ClickAsync());
        await chooser.SetFilesAsync(payload);
    }

    private static async Task CheckFirstImageSelectionAsync(IPage page, ILocator chat) {
        await ChooseImageAsync(page, chat, new FilePayload { Name = "invalid.png", MimeType = "image/png", Buffer = [1, 2, 3] });
        await Assertions.Expect(chat).ToContainTextAsync("matching media type");
        var file = chat.GetByTestId("chat-file-attachment-input");
        await Assertions.Expect(file).ToBeEnabledAsync();
        var chooser = await page.RunAndWaitForFileChooserAsync(() => chat.GetByTestId("chat-file-attachment-button").ClickAsync());
        await chooser.SetFilesAsync(new FilePayload { Name = "invalid.pdf", MimeType = "application/pdf", Buffer = [0, 1, 2] });
        await Assertions.Expect(chat).ToContainTextAsync("Choose UTF-8 text");
        await file.SetInputFilesAsync(new FilePayload { Name = "brief.md", MimeType = "text/markdown", Buffer = "Synthetic draft"u8.ToArray() });
        var pending = chat.GetByTestId("assigned-images");
        await Assertions.Expect(pending).ToContainTextAsync("brief.md");
        await pending.GetByTitle("Remove document").ClickAsync();
        await Assertions.Expect(pending).ToHaveCountAsync(0);
    }

    private static async Task ExerciseMediaAsync(IPage page, ApiAccessProductionHost shared, Guid agent, Guid account, bool speechFixture) {
        await page.GotoAsync(shared.HttpsUrl + "/");
        await page.GetByTestId("shell-agent-chats-action").ClickAsync();
        var window = page.GetByTestId("floating-agent-catalog-window");
        await window.GetByTestId("floating-agent-chat-search").FillAsync("portfolio");
        await window.GetByTestId("assigned-open-chat").ClickAsync();
        var chat = page.GetByTestId("assigned-agent-thread");
        await CheckFirstImageSelectionAsync(page, chat);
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
        await ChooseImageAsync(page, chat, file);
        var staged = chat.GetByTestId("assigned-images");
        await staged.GetByText("sample.png").ClickAsync();
        await Assertions.Expect(staged).ToHaveCountAsync(0);
        await ChooseImageAsync(page, chat, file);
        await Assertions.Expect(staged).ToContainTextAsync("sample.png");
        var document = new FilePayload { Name = "reference.txt", MimeType = "text/plain", Buffer = "Confirmation code = APRICOT77"u8.ToArray() };
        await chat.GetByTestId("chat-file-attachment-input").SetInputFilesAsync(document);
        await Assertions.Expect(staged).ToContainTextAsync(document.Name);
        var sample = await page.Context.NewPageAsync();
        await sample.SetContentAsync("<h1>Document code MAPLE42</h1>");
        var pdf = new FilePayload { Name = "receipt.pdf", MimeType = "application/pdf", Buffer = await sample.PdfAsync() };
        await sample.CloseAsync();
        await chat.GetByTestId("chat-file-attachment-input").SetInputFilesAsync(pdf);
        await Assertions.Expect(staged).ToContainTextAsync(pdf.Name);
        await chat.GetByTestId("chat-prompt-input").FillAsync("Which color fills this image? Return its English name and both codes from the attached text and PDF.");
        await CaptureChatAsync(page, "image-staged");
        await chat.GetByTestId("chat-send-button").ClickAsync();
        var messages = chat.GetByTestId("conversation-message");
        await Assertions.Expect(messages.Last).ToContainTextAsync("blue", new() { IgnoreCase = true, Timeout = 90000 });
        await Assertions.Expect(messages.Last).ToContainTextAsync("APRICOT77");
        await Assertions.Expect(messages.Last).ToContainTextAsync("MAPLE42");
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
            await Assertions.Expect(chat).ToContainTextAsync("Audio mode on");
        }
        await mode.ClickAsync();
        await Assertions.Expect(chat).Not.ToContainTextAsync("Audio mode on");
        await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Start voice recording");
        await Assertions.Expect(record).ToBeEnabledAsync();
        await CheckMinimizedRecordingAsync(page, chat, record);
        await page.ReloadAsync();
        await page.GetByTestId("shell-agent-chats-action").ClickAsync();
        await window.GetByTestId($"floating-agent-chat-agent-list-history-{agent:N}").ClickAsync();
        var row = page.GetByTestId("agent-thread-history-row").Filter(new() { HasText = "Which color" });
        await Assertions.Expect(row).ToContainTextAsync(speechFixture ? "4 messages" : "2 messages");
        await Assertions.Expect(row).ToContainTextAsync("Open this thread to read the messages.");
        await Assertions.Expect(row).Not.ToContainTextAsync("No messages captured");
        await Assertions.Expect(row).ToBeInViewportAsync();
        await row.ClickAsync(new() { Trial = true });
        await CaptureChatAsync(page, "agent-history");
        await row.ClickAsync();
        await Assertions.Expect(messages.Nth(1)).ToContainTextAsync("blue", new() { IgnoreCase = true });
        await Assertions.Expect(chat).ToContainTextAsync("sample.png");
        var entries = await ReadUsageAsync(shared, account, agent);
        var conversation = entries.Where(row => row.Activity == AccountAgentActivity.Conversation).ToArray();
        Assert.Equal(speechFixture ? 2 : 1, conversation.Length);
        await CheckUsageAsync(chat.GetByTestId("assigned-thread-usage"), conversation);
        await Assertions.Expect(messages.Last).ToBeInViewportAsync(new() { Ratio = 0.15f });
        await CaptureChatAsync(page, "agent-reopened");
        await messages.First.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(messages.First).ToBeInViewportAsync();
        await CaptureChatAsync(page, "agent-first-message");
        await messages.Last.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(messages.Last).ToBeInViewportAsync();
        await page.GotoAsync(shared.HttpsUrl + "/");
        var usage = page.GetByTestId("dashboard-chat-usage");
        await Assertions.Expect(usage).ToContainTextAsync("Project chats");
        await Assertions.Expect(usage).ToContainTextAsync("Agent chats");
        await Assertions.Expect(usage).ToContainTextAsync("All chats");
        await CheckUsageAsync(usage, entries);
        await CheckUsageAsync(usage, conversation);
        await CheckUsageAsync(usage, entries.Where(row => row.Activity == AccountAgentActivity.Project).ToArray());
        await CaptureChatAsync(page, "dashboard-agent");
    }

    private static async Task CheckMinimizedRecordingAsync(IPage page, ILocator chat, ILocator record) {
        var window = page.GetByTestId("floating-agent-chat-window").Filter(new() { Has = chat });
        var prompt = chat.GetByTestId("chat-prompt-input");
        const string draft = "Keep this unsent draft";
        await prompt.FillAsync(draft);
        await Assertions.Expect(chat.GetByTestId("chat-send-button")).ToBeEnabledAsync();
        await page.EvaluateAsync("""
            () => {
                const devices = navigator.mediaDevices;
                const acquire = devices.getUserMedia;
                devices.getUserMedia = async constraints => {
                    devices.getUserMedia = acquire;
                    const stream = await acquire.call(devices, constraints);
                    window.chatMicrophone = stream.getAudioTracks()[0];
                    return stream;
                };
            }
            """);
        await record.ClickAsync();
        await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Stop voice recording");
        await CaptureChatAsync(page, "second-recording");
        Assert.Equal("live", await page.EvaluateAsync<string>("() => window.chatMicrophone.readyState"));
        await window.GetByRole(AriaRole.Button, new() { Name = "Minimize window", Exact = true }).ClickAsync();
        await Assertions.Expect(prompt).ToBeHiddenAsync();
        await page.WaitForFunctionAsync("() => window.chatMicrophone.readyState === 'ended'");
        await window.GetByRole(AriaRole.Button, new() { Name = "Expand window", Exact = true }).ClickAsync();
        await Assertions.Expect(prompt).ToBeVisibleAsync();
        await Assertions.Expect(prompt).ToHaveValueAsync(draft);
        await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Start voice recording");
        await prompt.FillAsync("");
    }
}
