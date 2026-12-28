using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Security;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using ProviderMetadata = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderMetadata;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class LiveVoiceBrowserTests {
    [Fact]
    public async Task UnifiedProviderServicesPersistChatImagesAndVoiceInOneConnection() {
        const string name = "Multimodal provider";
        const string chat = "gpt-5-mini";
        const string image = "gpt-image-1";
        await using var environment = CanDoItAllTestEnvironment.Create("provider-services-browser");
        var profile = environment.CreatePostgreSqlProfile("native");
        Guid secretId;
        await using (var seed = await TestApplicationBootstrap.BuildServiceProviderAsync(profile,
            "ProviderServicesBrowserSeed", TestSchemaBootstrapModules.Full)) {
            await using var scope = seed.CreateAsyncScope();
            var secret = await scope.ServiceProvider.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
                Name = "Editor sample", Kind = SecretKind.ApiKey, SecretValue = Guid.NewGuid().ToString("N"), Scope = "workspace"
            });
            Assert.True(secret.IsSuccess);
            secretId = secret.Value;
        }
        await using var host = new VoiceApp(profile);
        host.UseKestrel(0);
        using var client = host.CreateClient(new() { AllowAutoRedirect = false });
        var origin = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single().TrimEnd('/');
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        var folder = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "provider-services", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var operation = page.GetByTestId("provider-service-operation");
        var submit = page.GetByTestId("provider-service-add");
        var entries = new (Op Operation, string Model)[] {
            (Op.GenerateImage, image),
            (Op.TranscribeSpeech, AgentVoiceDefaults.OpenAiTranscriptionModel),
            (Op.SynthesizeSpeech, AgentVoiceDefaults.OpenAiSpeechModel),
            (Op.TranscribeRealtimeSpeech, AgentVoiceDefaults.OpenAiLiveTranscriptionModel),
            (Op.SynthesizeRealtimeSpeech, AgentVoiceDefaults.OpenAiRealtimeSpeechModel)
        };
        try {
            await OpenAsync();
            var surface = page.GetByTestId("agents-provider-profiles-panel");
            var activation = await surface.GetAttributeAsync("data-editor-activation");
            await page.GetByTestId("providers-new").ClickAsync();
            await Assertions.Expect(surface).Not.ToHaveAttributeAsync("data-editor-activation", activation!);
            await Assertions.Expect(page.GetByTestId("providers-save")).ToBeEnabledAsync();
            await page.GetByTestId("providers-name-input").FillAsync(name);
            await page.GetByTestId("providers-base-url-input").FillAsync("https://api.openai.com/v1");
            await page.GetByTestId("providers-model-input").FillAsync(chat);
            await page.GetByTestId("providers-api-key-input").SelectOptionAsync(ProviderMetadata.CreateSecretReference(secretId));
            await page.GetByTestId("provider-editor-tab-runtime").ClickAsync();
            var start = page.GetByTestId("provider-services-start");
            await start.ScrollIntoViewIfNeededAsync();
            await ShotAsync("initial");
            await start.ClickAsync();
            await page.GetByText(chat + " · default", new() { Exact = true }).WaitForAsync();
            foreach (var entry in entries) {
                await operation.SelectOptionAsync(entry.Operation.ToString());
                if (entry.Operation is Op.TranscribeRealtimeSpeech or Op.SynthesizeRealtimeSpeech) {
                    await page.GetByTestId("provider-service-model").SelectOptionAsync(entry.Model);
                } else {
                    await page.GetByTestId("provider-service-model-id").FillAsync(entry.Model);
                }
                await submit.ClickAsync();
                await page.GetByText(entry.Model + " · default", new() { Exact = true }).WaitForAsync();
            }
            await operation.EvaluateAsync("e => e.scrollIntoView({block:'center'})");
            await ShotAsync("enabled");
            await page.GetByTestId("providers-save").ClickAsync();
            await page.GetByText("Provider saved", new() { Exact = true }).First.WaitForAsync(new() { Timeout = 60_000 });
            await OpenAsync();
            await page.GetByTestId("providers-tree-provider").Filter(new() { HasText = name }).First.ClickAsync();
            await Assertions.Expect(page.GetByTestId("providers-name-input")).ToHaveValueAsync(name);
            await page.GetByTestId("provider-editor-tab-runtime").ClickAsync();
            foreach (var entry in entries.Prepend((Operation: Op.CompleteChat, Model: chat))) {
                await page.GetByText(entry.Model + " · default", new() { Exact = true }).WaitForAsync();
            }
            await operation.EvaluateAsync("e => e.scrollIntoView({block:'center'})");
            await ShotAsync("reloaded");
            foreach (var (kind, model) in entries.Where(item => InferenceServices.IsSpeech(item.Operation))) {
                var voices = $"provider-voices-{kind}";
                await page.GetByTestId($"{voices}-toggle").ClickAsync();
                foreach (var speaker in InferenceServices.OpenAiVoices(kind, model, null)) {
                    await Assertions.Expect(page.GetByTestId($"{voices}-{speaker}")).ToHaveAttributeAsync("aria-pressed", "true");
                }
            }
            await using var check = host.Services.CreateAsyncScope();
            var providers = await check.ServiceProvider.GetRequiredService<IProviderProfileRegistry>().ListProvidersAsync();
            var saved = Assert.Single(providers, item => item.Name == name);
            Assert.Equal(ProviderKind.OpenAi, saved.Kind);
            Assert.Equal(ProviderMetadata.CreateSecretReference(secretId), saved.ApiKeyEnvironmentVariable);
            var services = InferenceServices.Read(saved.ConfigurationJson)!.Services;
            Assert.Equal(6, services.Length);
            Assert.All(services.Where(item => InferenceServices.IsSpeech(item.Operation)), item => Assert.Null(item.Voices));
            foreach (var entry in entries.Prepend((Operation: Op.CompleteChat, Model: chat))) {
                Assert.True(InferenceServices.Allows(saved, entry.Operation, entry.Model));
            }
        } catch {
            await ShotAsync("failure");
            throw;
        }

        async Task OpenAsync() {
            await page.GotoAsync(origin + "/agents?tab=providers");
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await page.WaitForFunctionAsync("() => typeof databaseSwitchListeners !== 'undefined' && databaseSwitchListeners.size === 1");
            await SharedProviderMetadataUiChecks.WaitForCatalogAsync(page);
        }

        Task<byte[]> ShotAsync(string step) => page.ScreenshotAsync(new() { Path = Path.Combine(folder, step + ".png") });
    }
}
