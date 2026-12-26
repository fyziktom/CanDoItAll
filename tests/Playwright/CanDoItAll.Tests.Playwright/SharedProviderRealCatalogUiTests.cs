using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Globalization;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit.Sdk;

namespace CanDoItAll.Tests.Playwright;

public sealed class SharedProviderRealCatalogUiTests {
    private const string OpenAiSecretName = "Real shared OpenAI API key";
    private const string SourceSecretName = "UI shared instance JWT";
    private const string SourceName = "UI shared instance";
    private const string ChatProvider = "UI Shared OpenAI Chat";
    private const string ImageProvider = "UI Shared OpenAI Image";
    private const string OllamaProvider = "UI Shared Ollama";
    private const string DefaultChatModel = ManagedSeedProviderFallbacks.OpenAiDefaultModel;
    private const string AlternateChatModel = OpenAiModelIds.Gpt6Sol;

    [Fact]
    [Trait("Category", "ExternalRealSharedProviderUi")]
    public async Task Real_Ollama_inventory_replaces_fixture_data_and_mirrors_without_foreign_prices() {
        var sourceUrl = Required("CANDOITALL_REAL_SHARED_URL");
        var clientUrl = Required("CANDOITALL_REAL_CLIENT_URL");
        var evidence = Required("CANDOITALL_REAL_UI_EVIDENCE");
        var ollamaUrl = Required("CANDOITALL_REAL_OLLAMA_URL");
        var publisherOllamaUrl = Required("CANDOITALL_REAL_PUBLISHER_OLLAMA_URL");
        var development = JsonSerializer.Deserialize<OllamaDevelopmentProfile>(
            await File.ReadAllTextAsync(Required("CANDOITALL_REAL_OLLAMA_PROFILE")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        using var http = new HttpClient();
        using var inventory = await http.GetFromJsonAsync<JsonDocument>($"{ollamaUrl}/api/tags");
        var installed = inventory!.RootElement.GetProperty("models").EnumerateArray()
            .Select(model => model.GetProperty("name").GetString()!).Order(StringComparer.Ordinal).ToArray();
        var models = development.Models.Order(StringComparer.Ordinal).ToArray();
        Assert.Empty(development.Prices);
        Assert.All(models, model => Assert.Contains(model.Contains(':') ? model : model + ":latest", installed));
        Assert.Contains("gptoss20b64k:latest", models);
        Assert.Contains("gemma3:1b", models);
        Directory.CreateDirectory(evidence);
        await File.WriteAllTextAsync(Path.Combine(evidence, "ollama-upstream-models.json"), JsonSerializer.Serialize(models));
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, Channel = "chrome" });
        await using var sourceContext = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        await using var clientContext = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        var source = await sourceContext.NewPageAsync();
        var client = await clientContext.NewPageAsync();
        source.SetDefaultTimeout(45_000);
        client.SetDefaultTimeout(45_000);
        await SharedProviderMetadataUiChecks.OpenProviderAsync(source, sourceUrl, OllamaProvider);
        await source.GetByTestId("providers-kind-select").SelectOptionAsync("OpenAi");
        await Assertions.Expect(source.GetByTestId("providers-model-input")).ToHaveValueAsync("");
        await source.GetByTestId("providers-kind-select").SelectOptionAsync("Ollama");
        await source.GetByTestId("providers-base-url-input").FillAsync(publisherOllamaUrl);
        await source.GetByTestId("providers-model-input").FillAsync(development.DefaultModel);
        await source.GetByTestId("provider-editor-tab-prices").ClickAsync();
        await source.GetByTestId("provider-pricing-refresh-button").ClickAsync();
        await source.GetByText("Provider models loaded", new() { Exact = true }).WaitForAsync();
        Assert.Empty(await source.Locator("[data-testid^='provider-pricing-row-']").AllAsync());
        Assert.True(await source.GetByTestId("provider-private-input").IsCheckedAsync());
        await SharedProviderMetadataUiChecks.OpenRuntimeAsync(source);
        var actual = (await source.GetByTestId("providers-suggested-models").InputValueAsync())
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(installed, actual.Order(StringComparer.Ordinal));
        await source.GetByTestId("providers-suggested-models").FillAsync(string.Join('\n', models));
        await SharedProviderMetadataUiChecks.SelectAdvancedAsync(source);
        await source.GetByTestId("providers-config-json").FillAsync(JsonSerializer.Serialize(new {
            timeoutSeconds = development.TimeoutSeconds,
            modelParameters = new { numPredict = development.ModelParameters.NumPredict }
        }));
        await source.GetByTestId("provider-editor-tab-connection").ClickAsync();
        await source.GetByTestId("providers-model-input").FillAsync(development.DefaultModel);
        await source.GetByTestId("providers-model-input").PressAsync("Tab");
        await source.GetByTestId("providers-save").ClickAsync();
        await source.GetByText("Provider saved", new() { Exact = true }).WaitForAsync();
        await SynchronizeAsync(client, clientUrl);
        var mirrored = await SharedProviderMetadataUiChecks.AssertMirroredAsync(
            source, client, sourceUrl, clientUrl, OllamaProvider, evidence, "real-ollama");
        Assert.Equal(models, mirrored.Order(StringComparer.Ordinal));
        await SharedProviderMetadataUiChecks.AssertAgentModelNamesAsync(client, clientUrl,
            "UI Shared Ollama Agent", development.DefaultModel, evidence, mirrored, development.DefaultModel, "real-ollama");
    }

    [Fact]
    [Trait("Category", "ExternalRealSharedProviderUi")]
    public async Task Real_shared_providers_execute_simple_chats_through_UI() {
        var clientUrl = Required("CANDOITALL_REAL_CLIENT_URL");
        var evidence = Required("CANDOITALL_REAL_UI_EVIDENCE");
        var started = DateTimeOffset.UtcNow;
        Directory.CreateDirectory(evidence);
        await File.WriteAllTextAsync(Path.Combine(evidence, "execution-start.json"), JsonSerializer.Serialize(started));
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, Channel = "chrome" });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(45_000);
        var token = await IssueTokenAsync(page, clientUrl,
            "api.llm-chats.read api.llm-chats.manage api.llm-chats.execute");
        var authority = new Uri(clientUrl).Authority;
        await context.RouteAsync("**/*", route => new Uri(route.Request.Url).Authority == authority
            ? route.ContinueAsync() : route.AbortAsync());
        await context.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" });
        var openAiModels = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(Path.Combine(evidence, "upstream-models.json")))!;
        var ollamaModels = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(Path.Combine(evidence, "ollama-upstream-models.json")))!;
        var development = JsonSerializer.Deserialize<OllamaDevelopmentProfile>(
            await File.ReadAllTextAsync(Required("CANDOITALL_REAL_OLLAMA_PROFILE")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        await SharedProviderMetadataUiChecks.ExerciseSimpleChatAsync(page, clientUrl, ChatProvider,
            DefaultChatModel, openAiModels, AlternateChatModel, evidence, "real-openai", "REAL_OPENAI_CHAT_OK");
        await SharedProviderMetadataUiChecks.ExerciseSimpleChatAsync(page, clientUrl, ChatProvider,
            DefaultChatModel, openAiModels, OpenAiModelIds.Gpt6Astra, evidence, "real-astra", "REAL_ASTRA_CHAT_OK");
        await SharedProviderMetadataUiChecks.ExerciseSimpleChatAsync(page, clientUrl, OllamaProvider,
            development.DefaultModel, ollamaModels, "gemma3:4b", evidence, "real-ollama", "4",
            "What is two plus two? Reply using only the number.", new Regex("^(4|four)[.!]?$", RegexOptions.IgnoreCase));
        await File.WriteAllTextAsync(Path.Combine(evidence, "simple-chat-execution-result.json"), JsonSerializer.Serialize(new {
            StartedAtUtc = started, FinishedAtUtc = DateTimeOffset.UtcNow,
            Models = new[] { AlternateChatModel, OpenAiModelIds.Gpt6Astra, "gemma3:4b" }
        }));
    }

    [Fact]
    [Trait("Category", "ExternalRealSharedProviderUi")]
    public async Task Real_shared_providers_execute_agents_image_and_vision_through_UI() {
        var clientUrl = Required("CANDOITALL_REAL_CLIENT_URL");
        var evidence = Required("CANDOITALL_REAL_UI_EVIDENCE");
        var started = DateTimeOffset.UtcNow;
        Directory.CreateDirectory(evidence);
        await File.WriteAllTextAsync(Path.Combine(evidence, "execution-start.json"), JsonSerializer.Serialize(started));
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, Channel = "chrome" });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(45_000);
        await SharedProviderTwoInstanceUiAcceptanceTests.NavigateAsync(page, $"{clientUrl}/agents?tab=agents");
        await page.GetByTestId("agents-catalog-card-shell").Filter(new() { HasTextString = "UI Shared Multimedia Agent" }).First.DblClickAsync();
        var dialog = page.GetByTestId("agents-details-dialog").Last;
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Images", Exact = true }).ClickAsync();
        await dialog.GetByTestId("agents-catalog-image-generation-enabled").CheckAsync();
        await dialog.GetByTestId("agents-catalog-image-generation-provider").SelectOptionAsync(new SelectOptionValue { Label = ImageProvider });
        await dialog.GetByTestId("agents-catalog-image-model-choice").SelectOptionAsync(new SelectOptionValue { Label = "Provider default (gpt-image-2.5-flare)" });
        await dialog.GetByTestId("agents-catalog-save").ClickAsync();
        await page.GetByText("Agent saved", new() { Exact = true }).WaitForAsync();
        await SharedProviderTwoInstanceUiAcceptanceTests.NavigateAsync(page, $"{clientUrl}/agents?tab=chat");
        await SwitchAgentAsync(page, "UI Shared Ollama Agent");
        await SendNewChatAsync(page, "Reply with exactly REAL_OLLAMA_AGENT_OK and nothing else.");
        await ExpectAgentAnswerAsync(page, "REAL_OLLAMA_AGENT_OK", evidence, "real-ollama");
        await page.ScreenshotAsync(new() { Path = Path.Combine(evidence, "real-ollama-agent-response.png"), FullPage = true });
        await SwitchAgentAsync(page, "UI Shared Multimedia Agent");
        await SendNewChatAsync(page, "Reply with exactly REAL_OPENAI_AGENT_OK and nothing else.");
        await ExpectAgentAnswerAsync(page, "REAL_OPENAI_AGENT_OK", evidence, "real-openai");
        await page.ScreenshotAsync(new() { Path = Path.Combine(evidence, "real-openai-agent-response.png"), FullPage = true });
        var outputPath = $"shared-provider-real-validation/lighthouse-{started.ToUnixTimeSeconds()}.png";
        await SendNewChatAsync(page, $"Call image_generation_create exactly once to create a simple blue geometric lighthouse. Use the configured gpt-image-2.5-flare model, quality low, size 1024x1024, one image. Save it to {outputPath}. After successful creation reply exactly REAL_IMAGE_CREATED_OK.");
        await page.GetByTestId("chat-approve-once-button").WaitForAsync(new() { Timeout = 90_000 });
        await page.ScreenshotAsync(new() { Path = Path.Combine(evidence, "real-image-approval.png"), FullPage = true });
        await page.GetByTestId("chat-approve-once-button").ClickAsync();
        await ExpectAgentAnswerAsync(page, "REAL_IMAGE_CREATED_OK", evidence, "real-image", timeoutMilliseconds: 180_000);
        await page.ScreenshotAsync(new() { Path = Path.Combine(evidence, "real-image-response.png"), FullPage = true });
        await File.WriteAllTextAsync(Path.Combine(evidence, "image-output-path.txt"), outputPath);
        await using var visualContext = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 480, Height = 320 } });
        var visual = await visualContext.NewPageAsync();
        await visual.SetContentAsync("<html><body style='margin:0;background:white'><svg width='480' height='320'><circle cx='120' cy='160' r='70' fill='blue'/><rect x='280' y='90' width='140' height='140' fill='orange'/></svg></body></html>");
        var visionPath = Path.Combine(evidence, "vision-input.png");
        await visual.ScreenshotAsync(new() { Path = visionPath });
        await StartNewThreadAsync(page);
        await page.GetByTestId("chat-image-attachment-input").SetInputFilesAsync(visionPath);
        await page.GetByText("1 staged", new() { Exact = true }).WaitForAsync();
        await page.GetByTestId("chat-prompt-input").FillAsync("Describe the two shapes and their colors in the attached image in one sentence.");
        await page.GetByTestId("chat-send-button").ClickAsync();
        var answer = page.GetByTestId("conversation-message").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("blue.*circle|circle.*blue", System.Text.RegularExpressions.RegexOptions.IgnoreCase) }).Last;
        await answer.WaitForAsync(new() { Timeout = 120_000 });
        await Assertions.Expect(answer).ToContainTextAsync("orange", new() { IgnoreCase = true });
        await Assertions.Expect(answer).ToContainTextAsync("square", new() { IgnoreCase = true });
        await WaitForCompletedAgentRunAsync(page);
        await page.ScreenshotAsync(new() { Path = Path.Combine(evidence, "real-vision-response.png"), FullPage = true });
        await File.WriteAllTextAsync(Path.Combine(evidence, "execution-result.json"), JsonSerializer.Serialize(new {
            StartedAtUtc = started, FinishedAtUtc = DateTimeOffset.UtcNow,
            Agents = new[] { OpenAiModelIds.Gpt6Astra, "Ollama provider default" },
            ImageModel = OpenAiModelIds.GptImage25Flare, ImagePath = outputPath, VisionAnswer = await answer.InnerTextAsync()
        }));
    }

    private static Task WaitForCompletedAgentRunAsync(IPage page) =>
        Assertions.Expect(page.GetByTestId("agent-execution-activity-phase"))
            .ToHaveTextAsync("Completed", new() { Timeout = 30_000 });

    private static async Task SwitchAgentAsync(IPage page, string name) {
        await page.GetByTestId("agent-switch-button").ClickAsync();
        var dialog = page.GetByTestId("agent-switch-dialog");
        await page.GetByTestId("agent-switch-search").FillAsync(name);
        await dialog.GetByTestId("agent-switch-card-shell").Filter(new() { HasTextString = name }).GetByTestId("agent-switch-card").ClickAsync();
        await dialog.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await Assertions.Expect(page.GetByTestId("agent-thread-selected-agent")).ToContainTextAsync(name);
    }

    private static async Task StartNewThreadAsync(IPage page) {
        await page.GetByRole(AriaRole.Button, new() { Name = "New thread", Exact = true }).First.ClickAsync();
        await page.GetByText("New thread created.", new() { Exact = true }).WaitForAsync();
        await Assertions.Expect(page.GetByTestId("chat-prompt-input")).ToBeEnabledAsync();
    }

    private static async Task SendNewChatAsync(IPage page, string prompt) {
        await StartNewThreadAsync(page);
        await page.GetByTestId("chat-prompt-input").FillAsync(prompt);
        await page.GetByTestId("chat-prompt-input").PressAsync("Tab");
        await page.GetByTestId("chat-send-button").ClickAsync();
        await page.GetByTestId("chat-workspace-panel").GetByText(prompt, new() { Exact = true }).WaitForAsync();
    }

    private static async Task ExpectAgentAnswerAsync(IPage page, string answer, string evidence, string label, float timeoutMilliseconds = 300_000) {
        try {
            var phase = page.GetByTestId("agent-execution-activity-phase");
            await Assertions.Expect(phase).ToHaveTextAsync(new Regex("^(Completed|Failed)$"), new() { Timeout = timeoutMilliseconds });
            await Assertions.Expect(phase).ToHaveTextAsync("Completed");
            await page.GetByTestId("chat-workspace-panel").GetByText(answer, new() { Exact = true }).WaitForAsync();
        } catch {
            await page.ScreenshotAsync(new() { Path = Path.Combine(evidence, $"{label}-agent-failure.png") });
            await File.WriteAllTextAsync(Path.Combine(evidence, $"{label}-agent-failure.txt"),
                await page.GetByTestId("chat-workspace-panel").InnerTextAsync());
            throw;
        }
    }

    [Fact]
    [Trait("Category", "ExternalRealSharedProviderUi")]
    public async Task Real_OpenAi_inventory_is_configured_in_UI_and_mirrored_without_aliases_or_fake_prices() {
        var sourceUrl = Required("CANDOITALL_REAL_SHARED_URL");
        var clientUrl = Required("CANDOITALL_REAL_CLIENT_URL");
        var evidence = Required("CANDOITALL_REAL_UI_EVIDENCE");
        var apiKey = Required("OPENAI_API_KEY");
        Directory.CreateDirectory(evidence);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var inventory = await http.GetFromJsonAsync<JsonDocument>("https://api.openai.com/v1/models");
        var allModels = inventory!.RootElement.GetProperty("data").EnumerateArray()
            .Select(model => model.GetProperty("id").GetString()!).Order(StringComparer.Ordinal).ToArray();
        var realModels = allModels.Where(OpenAiModelSuggestions.IsMainModel).ToArray();
        Assert.Contains(DefaultChatModel, realModels);
        Assert.Contains(AlternateChatModel, realModels);
        Assert.Contains(OpenAiModelIds.Gpt6Astra, realModels);
        Assert.Contains(OpenAiModelIds.GptImage25Flare, allModels);
        Assert.Contains(OpenAiModelIds.GptImage25Sunburst, allModels);
        await File.WriteAllTextAsync(Path.Combine(evidence, "upstream-models.json"), JsonSerializer.Serialize(realModels));

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, Channel = "chrome" });
        await using var sourceContext = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        await using var clientContext = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        var source = await sourceContext.NewPageAsync();
        var client = await clientContext.NewPageAsync();
        source.SetDefaultTimeout(45_000);
        client.SetDefaultTimeout(45_000);
        await SaveSecretSafelyAsync(source, sourceUrl, OpenAiSecretName, apiKey);
        await ConfigureChatAsync(source, sourceUrl, allModels, realModels);
        var imageModels = allModels.Where(model => model.StartsWith("gpt-image-", StringComparison.Ordinal)).ToArray();
        await ConfigureImagesAsync(source, sourceUrl, imageModels);
        var token = await IssueTokenAsync(source, sourceUrl,
            "api.shared-providers.catalog.read api.shared-providers.invoke");
        await SaveSecretSafelyAsync(client, clientUrl, SourceSecretName, token);
        await SynchronizeAsync(client, clientUrl);
        var mirroredChat = await SharedProviderMetadataUiChecks.AssertMirroredAsync(
            source, client, sourceUrl, clientUrl, ChatProvider, evidence, "real-openai");
        Assert.Equal(realModels, mirroredChat.Order(StringComparer.Ordinal));
        var mirroredImages = await SharedProviderMetadataUiChecks.AssertMirroredAsync(
            source, client, sourceUrl, clientUrl, ImageProvider, evidence, "real-images");
        Assert.Equal(imageModels, mirroredImages.Order(StringComparer.Ordinal));
        var pricedModels = await client.Locator("[data-testid^='provider-pricing-model-']")
            .EvaluateAllAsync<string[]>("elements => elements.map(element => element.value)");
        foreach (var model in new[] { OpenAiModelIds.GptImage25Flare, OpenAiModelIds.GptImage25Sunburst }) {
            var row = Array.IndexOf(pricedModels, model);
            Assert.True(row >= 0, $"Missing price for {model}.");
            await Assertions.Expect(client.GetByTestId($"provider-pricing-image-input-{row}")).ToHaveValueAsync(new Regex("^8(?:\\.0+)?$"));
            await Assertions.Expect(client.GetByTestId($"provider-pricing-cached-image-input-{row}")).ToHaveValueAsync(new Regex("^2(?:\\.0+)?$"));
        }
        await SharedProviderMetadataUiChecks.AssertAgentModelNamesAsync(client, clientUrl,
            "UI Shared Multimedia Agent", DefaultChatModel, evidence, mirroredChat, OpenAiModelIds.Gpt6Astra, "real-openai");
        await File.WriteAllTextAsync(Path.Combine(evidence, "catalog-result.json"), JsonSerializer.Serialize(new {
            ChatModels = mirroredChat, ImageModels = mirroredImages,
            Source = sourceUrl, Client = clientUrl, ProviderDefault = DefaultChatModel,
            SelectedNondefaultAgentModel = OpenAiModelIds.Gpt6Astra, PricesAndPrivateFlagMatch = true,
            ConfiguredThroughUi = true
        }));
    }

    private static async Task ConfigureChatAsync(IPage page, string url, IReadOnlyList<string> allModels, IReadOnlyList<string> realModels) {
        await SharedProviderMetadataUiChecks.OpenProviderAsync(page, url, ChatProvider);
        await page.GetByTestId("providers-base-url-input").FillAsync("https://api.openai.com/v1");
        await page.GetByTestId("providers-model-input").FillAsync(DefaultChatModel);
        await page.GetByTestId("providers-api-key-input").SelectOptionAsync(new SelectOptionValue { Label = OpenAiSecretName });
        await page.GetByTestId("provider-editor-tab-prices").ClickAsync();
        await ClearPricesAsync(page);
        await page.GetByTestId("provider-pricing-refresh-button").ClickAsync();
        await page.GetByText("Provider models loaded", new() { Exact = true }).WaitForAsync();
        await WaitForPricingModelsAsync(page, DefaultChatModel);
        var pricedModels = await page.Locator("[data-testid^='provider-pricing-model-']")
            .EvaluateAllAsync<string[]>("elements => elements.map(element => element.value)");
        var defaultRow = Array.IndexOf(pricedModels, DefaultChatModel);
        Assert.True(defaultRow >= 0, $"The refreshed catalog must price {DefaultChatModel}.");
        var price = Assert.Single(ProviderPricingDefaults.CreateDefaultPrices(ProviderKind.OpenAi, DefaultChatModel),
            candidate => candidate.Model == DefaultChatModel);
        foreach (var (field, expected) in new[] {
            ("input", price.InputPerMillionTokensUsd), ("cached", price.CachedInputPerMillionTokensUsd),
            ("output", price.OutputPerMillionTokensUsd)
        }) {
            Assert.Equal(expected, decimal.Parse(await page.GetByTestId($"provider-pricing-{field}-{defaultRow}")
                .InputValueAsync(), CultureInfo.InvariantCulture));
        }

        await SharedProviderMetadataUiChecks.OpenRuntimeAsync(page);
        var loaded = (await page.GetByTestId("providers-suggested-models").InputValueAsync())
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(allModels, loaded.Order(StringComparer.Ordinal));
        await page.GetByTestId("providers-transport-select").SelectOptionAsync("Responses");
        await page.GetByTestId("providers-suggested-models").FillAsync(string.Join('\n', realModels));
        await SharedProviderMetadataUiChecks.SelectAdvancedAsync(page);
        await page.GetByTestId("providers-config-json").FillAsync("""{"timeoutSeconds":180,"modelParameters":{"reasoningEffort":"medium","maxOutputTokens":2048}}""");
        await page.GetByTestId("providers-save").ClickAsync();
        await page.GetByText("Provider saved", new() { Exact = true }).WaitForAsync();
    }

    private static async Task ConfigureImagesAsync(IPage page, string url, IReadOnlyList<string> imageModels) {
        await SharedProviderMetadataUiChecks.OpenProviderAsync(page, url, ImageProvider);
        await page.GetByTestId("providers-base-url-input").FillAsync("https://api.openai.com/v1");
        await page.GetByTestId("providers-model-input").FillAsync(OpenAiModelIds.GptImage25Flare);
        await page.GetByTestId("providers-api-key-input").SelectOptionAsync(new SelectOptionValue { Label = OpenAiSecretName });
        await SharedProviderMetadataUiChecks.OpenRuntimeAsync(page);
        await page.GetByTestId("providers-suggested-models").FillAsync(string.Join('\n', imageModels));
        await page.GetByTestId("provider-editor-tab-prices").ClickAsync();
        await ClearPricesAsync(page);
        await page.GetByTestId("provider-pricing-refresh-button").ClickAsync();
        await page.GetByText("Provider models loaded", new() { Exact = true }).WaitForAsync();
        await WaitForPricingModelsAsync(page, OpenAiModelIds.GptImage25Flare, OpenAiModelIds.GptImage25Sunburst);
        var pricedRows = page.Locator("[data-testid^='provider-pricing-row-']");
        for (var index = await pricedRows.CountAsync() - 1; index >= 0; index--) {
            if (!imageModels.Contains(await page.GetByTestId($"provider-pricing-model-{index}").InputValueAsync(), StringComparer.Ordinal)) {
                await pricedRows.Nth(index).GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();
                await page.GetByTestId("destructive-action-confirm").ClickAsync();
            }
        }
        await SharedProviderMetadataUiChecks.OpenRuntimeAsync(page);
        await page.GetByTestId("providers-suggested-models").FillAsync(string.Join('\n', imageModels));
        await SharedProviderMetadataUiChecks.SelectAdvancedAsync(page);
        await page.GetByTestId("providers-config-json").FillAsync("""{"timeoutSeconds":240}""");
        await page.GetByTestId("providers-save").ClickAsync();
        await page.GetByText("Provider saved", new() { Exact = true }).WaitForAsync();
    }

    private static async Task ClearPricesAsync(IPage page) {
        var rows = page.Locator("[data-testid^='provider-pricing-row-']");
        for (var index = await rows.CountAsync() - 1; index >= 0; index--) {
            await rows.Nth(index).GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();
            await page.GetByTestId("destructive-action-confirm").ClickAsync();
        }
        await Assertions.Expect(rows).ToHaveCountAsync(0);
    }

    private static async Task WaitForPricingModelsAsync(IPage page, params string[] models) {
        await using var readiness = await page.WaitForFunctionAsync("""
            expected => {
                const actual = Array.from(document.querySelectorAll("[data-testid^='provider-pricing-model-']"), input => input.value);
                return expected.every(model => actual.includes(model));
            }
            """, models);
    }

    private static async Task<string> IssueTokenAsync(IPage page, string url, string scopes) {
        await SharedProviderTwoInstanceUiAcceptanceTests.NavigateAsync(page, $"{url}/settings?tab=api-access");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Token subject", Exact = true }).FillAsync("real-provider-validation-client");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Token display name", Exact = true }).FillAsync("Real provider validation");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Token lifetime minutes", Exact = true }).FillAsync("10080");
        await page.GetByTestId("api-token-scopes").FillAsync(scopes);
        await page.GetByTestId("api-token-scopes").PressAsync("Tab");
        await page.GetByRole(AriaRole.Button, new() { Name = "Create token", Exact = true }).ClickAsync();
        var output = page.Locator("textarea[readonly]");
        await output.WaitForAsync();
        var token = await output.InputValueAsync();
        Assert.True(token.StartsWith("eyJ", StringComparison.Ordinal), "The UI did not issue a JWT.");
        return token;
    }

    private static async Task SaveSecretSafelyAsync(IPage page, string url, string name, string value) {
        try {
            await SharedProviderTwoInstanceUiAcceptanceTests.CreateSecretAsync(page, url, name, value);
        } catch {
            throw new XunitException($"UI secret entry failed for '{name}'. Credential details were suppressed.");
        }
    }

    private static async Task SynchronizeAsync(IPage page, string url) {
        await SharedProviderTwoInstanceUiAcceptanceTests.NavigateAsync(page, $"{url}/agents?tab=providers");
        await page.GetByTestId("providers-tree-provider").First.WaitForAsync();
        await page.GetByTestId("providers-connections").ClickAsync();
        var source = page.GetByTestId("shared-provider-source-card").Filter(new() { HasTextString = SourceName });
        await source.GetByTestId("shared-provider-source-discover").ClickAsync();
        var dialog = page.GetByTestId("shared-provider-catalog-dialog");
        await dialog.WaitForAsync();
        var selections = dialog.GetByTestId("shared-provider-catalog-selection");
        for (var index = 0; index < await selections.CountAsync(); index++) {
            await selections.Nth(index).SetCheckedAsync(true);
        }
        await page.GetByTestId("shared-provider-catalog-apply").ClickAsync();
        await dialog.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await page.GetByText("Shared providers imported", new() { Exact = true }).WaitForAsync();
        await SharedProviderTwoInstanceUiAcceptanceTests.CloseSharedConnectionsAsync(page);
    }

    private sealed record OllamaDevelopmentProfile(string DefaultModel, string[] Models,
        JsonElement[] Prices, OllamaDevelopmentParameters ModelParameters, int TimeoutSeconds);
    private sealed record OllamaDevelopmentParameters(int NumPredict);

    private static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        ? value : throw SkipException.ForSkip($"Set {name} to run the explicitly configured real-provider UI check.");
}
