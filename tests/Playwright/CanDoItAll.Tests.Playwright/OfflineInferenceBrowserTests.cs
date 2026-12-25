using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed class OfflineInferenceBrowserTests {
    private const string ModelVariable = "CANDOITALL_LIVE_OFFLINE_OLLAMA_MODEL";

    private sealed class LiveOfflineFactAttribute : FactAttribute {
        public LiveOfflineFactAttribute() {
            if (Environment.GetEnvironmentVariable("CANDOITALL_RUN_LIVE_PROVIDER_TESTS") != "1" ||
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ModelVariable))) {
                Skip = "Opt in to live provider checks and specify an installed offline Ollama model.";
            }
        }
    }

    [LiveOfflineFact]
    public async Task OfflineCatalogsShowOnlyVerifiedLocalOptionsAndPreserveSavedCloudBindings() {
        var model = Environment.GetEnvironmentVariable(ModelVariable)!;
        var root = new Uri(Environment.GetEnvironmentVariable("CANDOITALL_TEST_OLLAMA_ROOT") ?? "http://127.0.0.1:11434");
        Assert.True(root.IsLoopback);
        Assert.False(InferencePlacement.RemoteModel(model));
        var fixture = new PlaywrightAppFixture {
            RuntimeConfiguration = new Dictionary<string, string?> { ["Inference:OfflineMode"] = "true" }
        };
        await fixture.InitializeAsync();
        try {
            await using var services = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
                "CanDoItAll.Tests.Playwright.Offline", TestSchemaBootstrapModules.Full,
                new Dictionary<string, string?> { ["DevelopmentManager:TuningModeEnabled"] = "false" });
            await using var scope = services.CreateAsyncScope();
            var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
            var chats = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>();
            var workflows = scope.ServiceProvider.GetRequiredService<IWorkflowCatalogService>();
            var endpoint = root.AbsoluteUri.TrimEnd('/');
            var provider = await workspace.SaveProviderAsync(new ProviderProfileEditorModel {
                Name = "Offline catalog check", Kind = ProviderKind.Ollama, Transport = ProviderTransportKind.ChatCompletions,
                BaseUrl = endpoint, DefaultModel = model, SuggestedModels = [model, "agent:cloud"], IsEnabled = true,
                ModelPrices = [
                    new() { Model = model, TariffKind = ProviderTariffKind.ExplicitFree },
                    new() { Model = "agent:cloud", TariffKind = ProviderTariffKind.ExplicitFree }
                ],
                ConfigurationJson = InferenceDeployment.Write("{}", new(InferenceLocation.Host,
                    [new(AgentProviderOperationKind.CompleteChat, model, DateTimeOffset.UtcNow)], endpoint))
            });
            await SeedAsync("Local", model);
            var unavailable = await SeedAsync("Remote", "agent:cloud");
            await fixture.RestartOwnedApplicationAsync();
            await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1440, Height = 960 } });
            var page = await context.NewPageAsync();
            page.SetDefaultTimeout(30_000);
            foreach (var (route, kind, catalogId) in new[] {
                ("/agents?tab=agents", "Agent", "agents-catalog-results"),
                ("/agents?tab=simple-chats&simpleChatView=definitions", "Chat", "llm-chat-definition-catalog"),
                ("/agents/workflows?tab=workflows", "Workflow", "workflows-catalog")
            }) {
                await page.GotoAsync(fixture.BaseUrl + route);
                await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
                var filter = page.GetByTestId("inference-filter").Filter(new() { Visible = true });
                await Assertions.Expect(filter).ToContainTextAsync("Offline");
                var catalog = page.GetByTestId(catalogId);
                var check = page.GetByTestId("inference-check").Filter(new() { Visible = true });
                await check.ClickAsync();
                await Assertions.Expect(catalog.GetByText("Local " + kind, new() { Exact = true }).First)
                    .ToBeVisibleAsync(new() { Timeout = 15_000 });
                await Assertions.Expect(check).ToBeEnabledAsync();
                await Assertions.Expect(catalog.GetByText("Remote " + kind, new() { Exact = true })).ToHaveCountAsync(0);
                await Assertions.Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
                if (Environment.GetEnvironmentVariable("CANDOITALL_PLAYWRIGHT_CAPTURE_EVIDENCE") == "true") {
                    await page.ScreenshotAsync(new() {
                        Path = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", $"offline-{kind}.png"),
                        FullPage = true
                    });
                }
            }
            var saved = await workspace.GetAgentEditorAsync(unavailable);
            Assert.Equal("agent:cloud", saved.Model);
            Assert.Equal(provider, saved.ProviderProfileId);

            async Task<Guid> SeedAsync(string label, string target) {
                var id = await workspace.SaveAgentAsync(new AgentEditorModel {
                    Name = label + " Agent", RoleTitle = "Catalog check", Instructions = "Answer briefly.",
                    Status = AgentLifecycleStatus.Active, ProviderProfileId = provider, Model = target, SelectedCapabilityIds = []
                });
                var chat = await chats.CreateAsync(new(label + " Chat", "Availability check", "", "Answer briefly.",
                    provider, target, new(), null, null, "Catalog check"));
                Assert.True(chat.IsSuccess);
                var definition = chat.Value!.Definition;
                if (definition.Status != LlmChatDefinitionStatus.Active) {
                    var activated = await chats.ChangeStatusAsync(new(definition.Id, LlmChatDefinitionStatus.Active, definition.ConcurrencyToken));
                    Assert.True(activated.IsSuccess);
                }
                var start = Node("start", WorkflowNodeKind.Start);
                var component = await scope.ServiceProvider.GetRequiredService<IWorkflowComponentLibraryService>().SaveComponentAsync(
                    new(null, label + " Component", provider, target, WorkflowModality.Text,
                        new(null, 256, false, string.Empty), "Answer briefly.", WorkflowValueShape.Text, WorkflowValueShape.Text,
                        AgentPermissionsPolicy.Default));
                var agent = Node("agent", WorkflowNodeKind.LlmCall, component.Id);
                var end = Node("end", WorkflowNodeKind.End);
                await workflows.SaveDefinitionAsync(new(null, null, label + " Workflow", "Availability check", WorkflowLifecycleStatus.Active,
                    new(start.Id, [start, agent, end], [
                        new(new("start-agent"), start.Id, null, agent.Id, null, WorkflowEdgeKind.Direct, "") { Routing = WorkflowEdgeRouting.Always },
                        new(new("agent-end"), agent.Id, null, end.Id, null, WorkflowEdgeKind.Direct, "") { Routing = WorkflowEdgeRouting.Always }
                    ]), new(WorkflowRuntimeBackendKind.InProcess, true, false, false, false)));
                return id;
            }
        } finally {
            await fixture.DisposeAsync();
        }
    }

    private static WorkflowNode Node(string id, WorkflowNodeKind kind, WorkflowComponentId? component = null) =>
        new(new(id), kind, id, [], new(component, null, null, null, component.HasValue ? "Answer briefly." : "",
            WorkflowValueShape.Text, WorkflowValueShape.Text));
}
