using CanDoItAll.AgentFramework.WorkflowAuthoring.UI;
using CanDoItAll.Editing;
using Bunit;
using AngleSharp.Dom;
using System.Reflection;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AgentFramework.Workflows.Templates;
using CanDoItAll.AgentFramework.Workflows.UI;
using CanDoItAll.AppComponents;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Components.CanvasLib;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.Pages;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using CanDoItAll.Tools.Documents;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WorkflowFailureDiagnosticEnvelope = CanDoItAll.AgentFramework.Workflows.Abstractions.WorkflowFailureDiagnosticEnvelope;
using WorkflowFailureKind = CanDoItAll.AgentFramework.Workflows.Abstractions.WorkflowFailureKind;
using WorkflowFailureRetryability = CanDoItAll.AgentFramework.Workflows.Abstractions.WorkflowFailureRetryability;
using WorkflowFailureSourceContext = CanDoItAll.AgentFramework.Workflows.Abstractions.WorkflowFailureSourceContext;

namespace CanDoItAll.Tests.Components.AgentFramework;

[Trait("Category", "HostPlatform")]
public sealed class WorkflowsPageTests
{
    [Fact]
    public async Task Prerender_has_a_navigation_identity_without_reading_the_workflow_catalog() {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-prerender");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services => {
            services.AddSingleton<WorkflowCatalogReadCounter>();
            services.AddScoped<IWorkflowCatalogSearchService>(provider => new CountingWorkflowCatalogSearch(
                provider.GetRequiredService<PersistentWorkflowCatalogService>(), provider.GetRequiredService<WorkflowCatalogReadCounter>()));
        });
        harness.Context.SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo("/agents/workflows?tab=editor");
        var cut = harness.Context.Render<WorkflowsPage>();
        Assert.NotNull(cut.FindComponent<WorkflowAgentChatContextProvider>());
        Assert.Equal(AgentChatContextAccessState.Loading, ReadAgentChatAccessState(cut.Instance));
        Assert.Equal(0, harness.Context.Services.GetRequiredService<WorkflowCatalogReadCounter>().Calls);
        Assert.NotNull(cut.Find("[data-testid='workflows-loading']"));
    }

    [Fact]
    public async Task Denied_workflow_access_reads_no_catalog_and_renders_no_selected_definition() {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-initial-access");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services => {
            services.AddSingleton<IEditingUiAccess>(new EditingUiTestAccess { Allowed = false });
            services.AddSingleton<WorkflowCatalogReadCounter>();
            services.AddScoped<IWorkflowCatalogSearchService>(provider => new CountingWorkflowCatalogSearch(
                provider.GetRequiredService<PersistentWorkflowCatalogService>(), provider.GetRequiredService<WorkflowCatalogReadCounter>()));
        });
        var original = await CreateCanvasLoadDefinitionAsync(harness.Context.Services.GetRequiredService<IWorkflowCatalogService>());
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/agents/workflows?tab=editor&workflowId={original.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();
        cut.WaitForElement("[data-testid='workflows-error']");
        Assert.Equal(0, harness.Context.Services.GetRequiredService<WorkflowCatalogReadCounter>().Calls);
        Assert.Empty(cut.FindComponents<WorkflowCanvasEditor>());
        Assert.DoesNotContain(original.Name, cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workflow_node_binding_excludes_self_and_revalidates_agent_access_after_reading_choices() {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-binding-access");
        var access = new RevokingAgentCatalogAccess();
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services =>
            services.AddSingleton<IEditingUiAccess>(access));
        var catalog = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var original = await CreateCanvasLoadDefinitionAsync(catalog);
        var other = await CreateHistoryDefinitionAsync(catalog);
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/agents/workflows/{original.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();
        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        var lookup = Assert.IsType<WorkflowNodeBindingLookup>(cut.FindComponent<WorkflowCanvasSurface>().Instance.LoadNodeBindings);
        await cut.InvokeAsync(async () => {
            var choices = await lookup(WorkflowNodeKind.Subworkflow, CancellationToken.None);
            Assert.DoesNotContain(choices, item => item.Id == original.Id.Value);
            Assert.Contains(new WorkflowNodeBindingOption(other.Id.Value, other.Name), choices);
            Assert.Equal(0, access.AgentReads);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => lookup(WorkflowNodeKind.AgentStep, CancellationToken.None));
            Assert.Equal(2, access.AgentReads);
        });
    }

    private sealed class RevokingAgentCatalogAccess : IEditingUiAccess {
        private readonly EditingUiTestAccess access = new();
        public int AgentReads { get; private set; }

        public Task<EditingUiGrant> OpenAsync(EditingTopic topic, CancellationToken token) => access.OpenAsync(topic, token);

        public ValueTask ValidateAsync(EditingUiGrant grant, bool write, CancellationToken token) {
            if (grant.Topic.Owner == EditingOwner.AgentDefinition && ++AgentReads == 2) {
                grant.Revoke();
            }
            return access.ValidateAsync(grant, write, token);
        }
    }

    [Fact]
    public async Task Component_library_rechecks_access_before_accepting_a_late_read_result() {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-library-access");
        var access = new EditingUiTestAccess();
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services => {
            RegisterCountingWorkflowComponentLibrary(services);
            services.AddSingleton<IEditingUiAccess>(access);
        });
        var library = harness.Context.Services.GetRequiredService<IWorkflowComponentLibraryService>();
        var component = CreateWorkflowComponent("Restricted component result");
        await library.SaveComponentAsync(new(component.Id, component.Name, component.ProviderProfileId,
            component.Model, component.Modality, component.ModelSettings, component.Instructions, component.InputShape,
            component.ResultShape, component.Permissions));
        var counter = harness.Context.Services.GetRequiredService<WorkflowComponentLibraryCallCounter>();
        counter.AfterList = () => access.Allowed = false;
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo("/agents/workflows?tab=editor");

        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-error']", TimeSpan.FromSeconds(10));
        Assert.Equal(1, counter.ListComponentsCount);
        Assert.Equal(0, counter.ListProviderOptionsCount);
        Assert.DoesNotContain(component.Name, cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindComponent<WorkflowCanvasEditor>().Instance.Components);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Quiet_catalog_refresh_keeps_the_filter_and_updates_matching_rows(bool filteredOut) {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-catalog-live");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services => {
            services.AddSingleton<IEditingUiAccess, EditingUiTestAccess>();
            services.AddSingleton<WorkflowCatalogReadCounter>();
            services.AddScoped<IWorkflowCatalogSearchService>(provider => new CountingWorkflowCatalogSearch(
                provider.GetRequiredService<PersistentWorkflowCatalogService>(), provider.GetRequiredService<WorkflowCatalogReadCounter>()));
        });
        var catalog = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var original = await CreateCanvasLoadDefinitionAsync(catalog);
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo("/agents/workflows?tab=workflows");
        var cut = harness.Context.Render<WorkflowsPage>();
        cut.WaitForElement("[data-testid='workflows-catalog-search']");
        if (filteredOut) {
            await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-catalog-search']").Input("No matching workflow"));
            await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-catalog-search-submit']").ClickAsync());
            cut.WaitForAssertion(() => Assert.Contains("0 workflows", cut.Find("[data-testid='workflows-catalog-page']").TextContent));
        }
        var counter = harness.Context.Services.GetRequiredService<WorkflowCatalogReadCounter>();
        var priorReads = counter.Calls;
        await catalog.SaveDefinitionAsync(new(original.Id, original.VersionId, "Peer catalog name",
            original.Description, original.Status, original.Graph, original.RuntimePolicy) { InputParameters = original.InputParameters });
        cut.WaitForAssertion(() => {
            Assert.True(counter.Calls > priorReads);
            if (filteredOut) {
                Assert.Equal("No matching workflow", cut.Find("[data-testid='workflows-catalog-search']").GetAttribute("value"));
                Assert.Contains("0 workflows", cut.Find("[data-testid='workflows-catalog-page']").TextContent);
            } else {
                Assert.Contains("Peer catalog name", cut.Find("[data-testid='workflows-catalog-item']").TextContent);
            }
        });
    }

    [Fact]
    public async Task Workflow_history_uses_the_selected_definition_defaults_and_keeps_manual_input_on_tab_changes() {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-preview-defaults");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var catalog = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var original = await CreateCanvasLoadDefinitionAsync(catalog);
        await catalog.SaveDefinitionAsync(new(original.Id, original.VersionId, original.Name,
            original.Description, original.Status, original.Graph, original.RuntimePolicy) {
            InputParameters = [
                new("message", "Message", WorkflowInputParameterKind.Text, true, "", "$.message",
                    "Example", WorkflowInputParameterOptionSource.None, null, null, "")
            ]
        });
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/agents/workflows/{original.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();
        await cut.WaitForElement("[data-testid='workflows-tab-history']").ClickAsync();
        var input = cut.WaitForElement("[data-testid='workflows-test-input']");
        Assert.Equal("""{"message":"Example"}""", input.GetAttribute("value"));
        const string manual = """{"message":"Edited"}""";
        await cut.InvokeAsync(() => input.Change(manual));
        await cut.Find("[data-testid='workflows-tab-editor']").ClickAsync();
        await cut.Find("[data-testid='workflows-tab-history']").ClickAsync();
        cut.WaitForAssertion(() => Assert.Equal(manual, cut.Find("[data-testid='workflows-test-input']").GetAttribute("value")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_late_preview_completion_does_not_open_run_details_over_another_workspace_tab(bool fromCanvas) {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-preview-navigation");
        var pending = new TaskCompletionSource<WorkflowTestRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new CapturingWorkflowTestRunner { Pending = pending.Task };
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services => services.AddSingleton<IWorkflowTestRunner>(runner));
        var definition = await CreateCanvasLoadDefinitionAsync(harness.Context.Services.GetRequiredService<IWorkflowCatalogService>());
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo($"/agents/workflows/{definition.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();
        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        if (!fromCanvas) {
            await cut.Find("[data-testid='workflows-tab-history']").ClickAsync();
        }
        var launch = fromCanvas ? "workflow-canvas-run-preview" : "workflows-run-test";
        var tab = fromCanvas ? "workflows-tab-history" : "workflows-tab-editor";
        var preview = cut.WaitForElement($"[data-testid='{launch}']:not([disabled])").ClickAsync();
        await runner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await cut.Find($"[data-testid='{tab}']").ClickAsync();
        var location = navigation.Uri;

        var run = CreateRun(definition, "late-preview", DateTimeOffset.UtcNow);
        pending.SetResult(new(true, WorkflowValidationResult.Success, run, Events: [], Artifacts: [], PendingExternalRequests: [], ErrorMessage: string.Empty));
        await preview;

        Assert.Equal(run.RunId, fromCanvas
            ? cut.FindComponent<WorkflowCanvasEditor>().Instance.PreviewOwner.Accepted?.RunId
            : cut.Instance.AcceptedPreviewRun?.RunId);
        Assert.Equal("true", cut.Find($"[data-testid='{tab}']").GetAttribute("aria-selected"));
        Assert.Equal(location, navigation.Uri);
        Assert.Empty(cut.FindAll("[data-testid='workflows-run-detail-dialog']"));
    }

    [Fact]
    public async Task Refreshing_a_record_workspace_retains_a_stale_draft_and_rejects_its_save() {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-record-live");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var catalog = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var original = await CreateCanvasLoadDefinitionAsync(catalog);
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/agents/workflows/{original.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();
        await cut.WaitForElement("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("My retained draft"));
        var peer = await catalog.SaveDefinitionAsync(new(original.Id, original.VersionId, "Peer catalog name",
            original.Description, original.Status, original.Graph, original.RuntimePolicy) { InputParameters = original.InputParameters });
        cut.WaitForElement("[data-testid='workflow-canvas-updates']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-tab-history']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-refresh']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-tab-editor']").ClickAsync());
        Assert.Equal("My retained draft", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
        await cut.Find("[data-testid='workflow-canvas-save']").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("Your draft is retained", cut.Find("[data-testid='workflow-canvas-operation-error']").TextContent));
        Assert.Equal(peer.VersionId, (await catalog.GetDefinitionAsync(original.Id))!.Definition.VersionId);
    }

    [Fact]
    public async Task Native_workflow_review_adopts_a_peer_base_without_saving_and_preserves_the_local_name() {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-native-pull");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var catalog = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var original = await CreateCanvasLoadDefinitionAsync(catalog);
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/agents/workflows?tab=editor&workflowId={original.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();
        await cut.WaitForElement("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Local reviewed name"));
        var peer = await catalog.SaveDefinitionAsync(new(original.Id, original.VersionId, original.Name,
            "Peer current description", original.Status, original.Graph, original.RuntimePolicy));
        cut.WaitForElement("[data-testid='workflow-canvas-updates']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-check-current']").ClickAsync());
        cut.WaitForElement("[data-testid='workflow-definition-review-dialog']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-definition-review-apply']").ClickAsync());
        Assert.Equal("Local reviewed name", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
        Assert.Equal("Peer current description", cut.Find("[data-testid='workflow-canvas-description']").GetAttribute("value"));
        Assert.Equal(peer.VersionId, (await catalog.GetDefinitionAsync(original.Id))!.Definition.VersionId);
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        var accepted = (await catalog.GetDefinitionAsync(original.Id))!.Definition;
        Assert.NotEqual(peer.VersionId, accepted.VersionId);
        Assert.Equal("Local reviewed name", accepted.Name);
        Assert.Equal("Peer current description", accepted.Description);
    }

    [Fact]
    public async Task Saving_workflow_sharing_updates_the_catalog_and_keeps_the_unsaved_canvas() {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-sharing-catalog");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services =>
            services.AddSingleton<IEditingUiAccess, EditingUiTestAccess>());
        var catalog = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var saved = await CreateCanvasLoadDefinitionAsync(catalog);
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/agents/workflows?tab=editor&workflowId={saved.Id.Value:D}");
        var page = harness.Context.Render<WorkflowsPage>();
        await page.WaitForElement("[data-testid=workflow-canvas-toggle-inspector]").ClickAsync();
        await page.InvokeAsync(() => page.Find("[data-testid=workflow-canvas-name]").Change("Pending canvas title"));
        await page.InvokeAsync(() => page.Find("[data-testid=workflow-canvas-tab-sharing]").ClickAsync());
        var api = page.WaitForElement("[data-testid=definition-sharing-api]:not([disabled])");
        await page.InvokeAsync(() => api.Change(false));
        await page.InvokeAsync(() => page.Find("[data-testid=definition-sharing-template]").Change(true));
        await page.InvokeAsync(() => page.Find("[data-testid=workflow-sharing-save]").ClickAsync());
        await page.InvokeAsync(() => page.Find("[data-testid=workflow-canvas-tab-definition]").ClickAsync());
        Assert.Equal("Pending canvas title", page.Find("[data-testid=workflow-canvas-name]").GetAttribute("value"));

        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo($"/agents/workflows?tab=workflows&workflowId={saved.Id.Value:D}");
        page.Render();
        page.WaitForAssertion(() => {
            Assert.Equal("shared", page.Find("[data-testid=workflows-detail-tags]").TextContent.Trim());
            Assert.Contains("shared", page.Find($"[data-testid='workflows-catalog-card-{saved.Id.Value:D}']").TextContent, StringComparison.Ordinal);
            var row = Assert.Single(page.FindAll("[data-testid=workflows-catalog-item]"), item => item.TextContent.Contains(saved.Name, StringComparison.Ordinal));
            Assert.DoesNotContain("shared", row.TextContent, StringComparison.Ordinal);
        });
        await page.InvokeAsync(() => page.Find("[data-testid=workflows-detail] button[aria-label='Close']").ClickAsync());
        await page.InvokeAsync(() => page.Find("[data-testid=workflows-catalog-search]").Input("api"));
        await page.InvokeAsync(() => page.Find("[data-testid=workflows-catalog-search-submit]").ClickAsync());
        page.WaitForAssertion(() => Assert.DoesNotContain(page.FindAll("[data-testid=workflows-catalog-item]"),
            item => item.TextContent.Contains(saved.Name, StringComparison.Ordinal)));
        Assert.Equal(saved.VersionId, (await catalog.GetDefinitionAsync(saved.Id))!.Definition.VersionId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Canvas_preview_backend_failures_do_not_disclose_private_detail(int lane) {
        const string poison = "CANVAS_PRIVATE_SENTINEL api_key=test-only-private-canvas /srv/private/canvas at Internal.Preview()";
        var runner = new CapturingWorkflowTestRunner { Failure = lane == 1 ? new InvalidOperationException(poison) : null,
            PublicFailure = lane == 2 ? poison : null };
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(services => {
            services.AddSingleton<IWorkflowTestRunner>(runner);
            services.AddSingleton<IProjectStructureRuntimeGateway>(new PreviewProjectGateway(Guid.NewGuid()) {
                Failure = lane == 0 ? new InvalidOperationException(poison) : null
            });
        });
        var definition = lane == 0 ? CreateProjectStructurePreviewDefinition() : CreatePreviewProgressDefinition();
        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(component => component.Definition, definition)
            .Add(component => component.Components, [])
            .Add(component => component.ProviderOptions, []));
        await RunWorkflowCanvasPreviewAsync(cut, definition);
        if (lane == 0) {
            cut.WaitForAssertion(() => {
                Assert.NotNull(cut.Find("[data-testid='workflow-canvas-preview-input-dialog']"));
                Assert.NotNull(cut.Find("[data-testid='workflow-canvas-preview-project-id']"));
                Assert.Contains("Project list unavailable. Close and reopen the input dialog to retry the read.", cut.Markup, StringComparison.Ordinal);
            });
        } else {
            cut.WaitForAssertion(() => Assert.NotNull(runner.LastRequest));
            await ClickWorkflowCanvasTabAsync(cut, "workflow-canvas-tab-preview");
            cut.WaitForAssertion(() => Assert.Contains(harness.Context.Services.GetRequiredService<NotificationService>().Messages,
                message => message.Summary == (lane == 1 ? "Workflow preview needs attention" : "Workflow preview failed")));
        }
        Assert.DoesNotContain("CANVAS_PRIVATE_SENTINEL", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(harness.Context.Services.GetRequiredService<NotificationService>().Messages,
            message => (message.Detail ?? "").Contains("CANVAS_PRIVATE_SENTINEL", StringComparison.Ordinal));
    }
    [Fact]
    public async Task Workflows_page_opens_exact_workflow_curator_only_after_context_is_ready()
    {
        var launcher = new RecordingWorkflowCuratorChatLauncher();
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-curator-launch-tests");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services =>
        {
            services.RemoveAll<IWorkflowCatalogService>();
            services.AddScoped<BlockingInitialWorkflowCatalogService>();
            services.AddScoped<IWorkflowCatalogService>(serviceProvider =>
                serviceProvider.GetRequiredService<BlockingInitialWorkflowCatalogService>());
            services.RemoveAll<IWorkflowCatalogSearchService>();
            services.AddScoped<IWorkflowCatalogSearchService>(serviceProvider =>
                serviceProvider.GetRequiredService<BlockingInitialWorkflowCatalogService>());
            services.RemoveAll<IAgentChatLauncher>();
            services.AddSingleton<IAgentChatLauncher>(launcher);
        });
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalog = harness.Context.Services.GetRequiredService<BlockingInitialWorkflowCatalogService>();
        await CreateHistoryDefinitionAsync(catalog);

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();
        await catalog.WaitForInitialSearchRequestAsync();

        var openButton = cut.Find("[data-testid='workflows-curator-open']");
        Assert.True(openButton.HasAttribute("disabled"));
        Assert.Equal("Open Workflow Curator Agent", openButton.GetAttribute("aria-label"));
        Assert.True(string.IsNullOrWhiteSpace(openButton.TextContent));
        Assert.EndsWith(
            "/avatar-04.jpg",
            Assert.IsAssignableFrom<IElement>(openButton.QuerySelector("img")).GetAttribute("src"),
            StringComparison.Ordinal);

        Assert.Equal(AgentChatContextAccessState.Loading, ReadAgentChatAccessState(cut.Instance));
        openButton.Click();
        Assert.Empty(launcher.StartedAgentIds);

        catalog.CompleteInitialSearchRequest();
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(AgentChatContextAccessState.Ready, ReadAgentChatAccessState(cut.Instance));
            Assert.False(cut.Find("[data-testid='workflows-curator-open']").HasAttribute("disabled"));
        });

        var avatarAction = Assert.Single(cut.FindComponents<AgentAvatarActionButton>());
        Assert.Equal("Open Workflow Curator Agent", avatarAction.Instance.Label);
        var tooltipTarget = Assert.Single(avatarAction.FindComponents<TooltipTarget>());
        Assert.Equal(TooltipPosition.Bottom, tooltipTarget.Instance.Position);
        Assert.Equal("workflows-curator-tooltip", tooltipTarget.Instance.TestId);

        var surface = ReadAgentChatSurface(cut.Instance);
        var curatorAccess = Assert.Single(surface.AgentAccess);
        Assert.Equal(WorkflowCuratorAgentIdentity.AgentId, curatorAccess.AgentId);
        Assert.Equal(
            AgentChatContextPermission.Read | AgentChatContextPermission.Mutate,
            curatorAccess.Permissions);
        Assert.Equal(
            AgentChatContextCompletionRefreshMode.OnSuccessfulRun,
            surface.CompletionRefreshMode);

        launcher.HoldStartOpen = true;
        var firstOpenTask = cut.Find("[data-testid='workflows-curator-open']")
            .TriggerEventAsync("onclick", new MouseEventArgs());
        await launcher.WaitForStartAsync();
        var secondOpenTask = cut.Find("[data-testid='workflows-curator-open']")
            .TriggerEventAsync("onclick", new MouseEventArgs());

        await secondOpenTask.WaitAsync(TimeSpan.FromSeconds(1));
        var startedAgentId = Assert.Single(launcher.StartedAgentIds);
        Assert.Equal(WorkflowCuratorAgentIdentity.AgentId, startedAgentId);

        launcher.ReleaseStart();
        await firstOpenTask;
        Assert.Single(launcher.StartedAgentIds);

        await cut.Find("[data-testid='workflows-tab-workflows']").ClickAsync();
        Assert.Single(cut.FindAll("[data-testid='workflows-curator-open']"));
    }

    [Fact]
    public async Task Workflows_page_remains_available_and_retries_when_curator_is_missing()
    {
        var workspaceService = DispatchProxy.Create<
            IAgentFrameworkWorkspaceService,
            MissingWorkflowCuratorWorkspaceProxy>();
        var workspace = (MissingWorkflowCuratorWorkspaceProxy)(object)workspaceService;
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-curator-missing-tests");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, services =>
        {
            services.RemoveAll<IAgentFrameworkWorkspaceService>();
            services.AddSingleton(workspaceService);
        });
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Empty(cut.FindAll("[data-testid='workflows-loading']"));
            Assert.Empty(cut.FindAll("[data-testid='workflows-error']"));
            Assert.True(cut.Find("[data-testid='workflows-curator-open']").HasAttribute("disabled"));
            Assert.Contains(
                harness.Context.Services.GetRequiredService<NotificationService>().Messages,
                notification => notification.Summary == "Workflow Curator unavailable");
        }, TimeSpan.FromSeconds(10));

        Assert.Equal(1, workspace.ListAgentsCallCount);
        cut.Find("[data-testid='workflows-refresh']").Click();
        cut.WaitForAssertion(
            () => Assert.Equal(2, workspace.ListAgentsCallCount),
            TimeSpan.FromSeconds(10));
        Assert.Empty(cut.FindAll("[data-testid='workflows-error']"));
    }

    [Fact]
    public async Task Workflows_page_creates_starter_workflow_and_runs_preview()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterDeterministicWorkflowLlmInvoker);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var notificationService = harness.Context.Services.GetRequiredService<NotificationService>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var componentLibrary = harness.Context.Services.GetRequiredService<IWorkflowComponentLibraryService>();
        var runStore = harness.Context.Services.GetRequiredService<IWorkflowRunStore>();

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-create-starter']");
        cut.WaitForAssertion(() =>
        {
            Assert.DoesNotContain("disabled", cut.Find("[data-testid='workflows-create-starter']").OuterHtml, StringComparison.OrdinalIgnoreCase);
        });

        await cut.Find("[data-testid='workflows-create-starter']").ClickAsync();
        await cut.WaitForElement("[data-testid='workflows-starter-provider']").ClickAsync();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow created");
        });
        var created = Assert.Single(await catalogService.ListDefinitionsAsync());
        var component = Assert.Single(await componentLibrary.ListComponentsAsync());
        var defaultProvider = (await componentLibrary.ListProviderOptionsAsync()).FirstOrDefault(option => option.IsEnabled);
        if (defaultProvider is not null)
        {
            Assert.Equal(defaultProvider.ProviderProfileId, component.ProviderProfileId);
            var expectedModel = string.IsNullOrWhiteSpace(defaultProvider.DefaultModel)
                ? defaultProvider.ModelOptions.FirstOrDefault() ?? "gpt-5.4"
                : defaultProvider.DefaultModel;
            Assert.Equal(expectedModel, component.Model);
        }

        Assert.Equal($"/agents/workflows/{created.Id.Value:D}", new Uri(navigation.Uri).AbsolutePath);
        cut.Render();
        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-tab-history']").ClickAsync());
        cut.WaitForElement("[data-testid='workflows-run-test']");
        await cut.Find("[data-testid='workflows-run-test']").ClickAsync();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow test completed");
            Assert.Contains("Succeeded", cut.Find("[data-testid='workflows-test-result']").TextContent);
            Assert.NotEmpty(cut.FindAll("[data-testid='workflows-run-event']"));
        });
        Assert.Single(await runStore.ListRunsAsync());
    }

    [Fact]
    public async Task Workflows_page_publishes_a_valid_draft_and_refreshes_its_status()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var notificationService = harness.Context.Services.GetRequiredService<NotificationService>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.False(cut.Find("[data-testid='workflows-create-starter']").HasAttribute("disabled"));
        });
        await cut.Find("[data-testid='workflows-create-starter']").ClickAsync();
        await cut.WaitForElement("[data-testid='workflows-starter-provider']").ClickAsync();
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow created");
        });
        var created = Assert.Single(await catalogService.ListDefinitionsAsync());
        Assert.Equal($"/agents/workflows/{created.Id.Value:D}", new Uri(navigation.Uri).AbsolutePath);
        navigation.NavigateTo($"/agents/workflows?tab=workflows&workflowId={created.Id.Value:D}");
        cut.Render();
        await cut.WaitForElement("[data-testid='workflows-publish']").ClickAsync();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow published");
            Assert.Contains("Status Active", cut.Find("[data-testid='workflows-detail']").TextContent, StringComparison.Ordinal);
            Assert.Empty(cut.FindAll("[data-testid='workflows-publish']"));
        }, TimeSpan.FromSeconds(30));

        var published = Assert.Single(await catalogService.ListDefinitionsAsync());
        Assert.Equal(WorkflowLifecycleStatus.Active, published.Status);
    }

    [Fact]
    public async Task A_tab_opened_while_a_created_workflow_is_loading_gets_that_workflow_ready()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterRacingWorkflowCatalog);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var racingCatalog = harness.Context.Services.GetRequiredService<RacingWorkflowCatalogService>();

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();
        cut.WaitForAssertion(() =>
        {
            Assert.False(cut.Find("[data-testid='workflows-create-starter']").HasAttribute("disabled"));
        });

        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-create-starter']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-starter-provider']").ClickAsync());
        var created = Assert.Single(await racingCatalog.ListDefinitionsAsync());
        var path = $"/agents/workflows/{created.Id.Value:D}";
        Assert.Equal(path, new Uri(navigation.Uri).AbsolutePath);

        await harness.Context.DisposeRenderedComponentsAsync();
        racingCatalog.Delay(created.Id);
        var workspace = harness.Context.Render<WorkflowsPage>();
        await racingCatalog.WaitForRequestAsync(created.Id).WaitAsync(TimeSpan.FromSeconds(10));
        navigation.NavigateTo(path + "?tab=history");
        workspace.WaitForAssertion(() => Assert.Equal(WorkflowTab.History,
            workspace.FindComponent<WorkflowShellSurface>().Instance.Presentation.ActiveTab));
        racingCatalog.Complete(created.Id);
        workspace.WaitForAssertion(() => {
            Assert.Equal(created.Id, ReadSelectedDefinition(workspace.Instance)?.Id);
            Assert.Equal("true", workspace.Find("[data-testid='workflows-tab-history']").GetAttribute("aria-selected"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Explicit_library_refresh_adopts_peer_components_without_replacing_the_open_workflow_draft(bool globalRefresh) {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterCountingWorkflowComponentLibrary);
        var catalog = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var library = harness.Context.Services.GetRequiredService<IWorkflowComponentLibraryService>();
        var original = await CreateCanvasLoadDefinitionAsync(catalog);
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/agents/workflows?tab=editor&workflowId={original.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();
        await cut.WaitForElement("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindComponent<WorkflowCanvasEditor>().Instance.ProviderOptions));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Keep my workflow draft"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        var counter = harness.Context.Services.GetRequiredService<WorkflowComponentLibraryCallCounter>();
        var reads = counter.ListComponentsCount;
        var component = CreateWorkflowComponent("Peer library component");
        var accepted = await library.SaveComponentAsync(new(component.Id, component.Name, component.ProviderProfileId,
            component.Model, component.Modality, component.ModelSettings, component.Instructions, component.InputShape,
            component.ResultShape, component.Permissions));

        cut.WaitForElement("[data-testid='workflow-canvas-component-updates']", TimeSpan.FromSeconds(10));
        Assert.Equal(reads, counter.ListComponentsCount);
        await cut.InvokeAsync(() => cut.Find(globalRefresh
            ? "[data-testid='workflows-refresh']" : "[data-testid='workflow-canvas-refresh-components']").ClickAsync());

        cut.WaitForAssertion(() => {
            Assert.True(counter.ListComponentsCount > reads);
            Assert.Contains(cut.FindComponent<WorkflowCanvasEditor>().Instance.Components, item => item.Id == accepted.Id);
            Assert.Equal("Keep my workflow draft", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
            Assert.Equal(original.VersionId, cut.FindComponent<WorkflowCanvasEditor>().Instance.Definition!.VersionId);
            Assert.Empty(cut.FindAll("[data-testid='workflow-canvas-component-updates']"));
        });
        Assert.Equal(original.VersionId, (await catalog.GetDefinitionAsync(original.Id))!.Definition.VersionId);
    }

    [Fact]
    public async Task Workflows_page_defers_component_library_until_component_sections_need_it()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterCountingWorkflowComponentLibrary);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var counter = harness.Context.Services.GetRequiredService<WorkflowComponentLibraryCallCounter>();

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-create-starter']");
        cut.WaitForElement("[data-testid='workflows-tabs']");

        Assert.Empty(cut.FindAll("[data-testid='workflows-tab-templates']"));
        Assert.Equal(0, counter.ListComponentsCount);
        Assert.Equal(0, counter.ListProviderOptionsCount);

        await cut.Find("[data-testid='workflows-tab-workflows']").ClickAsync();

        cut.WaitForElement("[data-testid='workflows-catalog']");
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(0, counter.ListComponentsCount);
            Assert.Equal(0, counter.ListProviderOptionsCount);
        });

        await cut.Find("[data-testid='workflows-open-template-catalogue']").ClickAsync();

        cut.WaitForElement("[data-testid='workflows-template-catalogue-dialog']");
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(0, counter.ListComponentsCount);
            Assert.Equal(0, counter.ListProviderOptionsCount);
        });
        await cut.Find("[data-testid='workflows-template-catalogue-close']").ClickAsync();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='workflows-template-catalogue-dialog']")));

        await cut.WaitForElement("[data-testid='workflows-new']:not([disabled])").ClickAsync();
        Assert.Equal("/agents/workflows/new", new Uri(navigation.Uri).AbsolutePath);
        cut.Render();

        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(1, counter.ListComponentsCount);
            Assert.Equal(1, counter.ListProviderOptionsCount);
        });
    }

    [Fact]
    public async Task Workflows_page_loads_full_selected_definition_before_rendering_editor_canvas()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var definition = await CreateCanvasLoadDefinitionAsync(catalogService);
        await CreateHistoryDefinitionAsync(catalogService);

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-tab-workflows']");
        Assert.Empty(cut.FindComponents<WorkflowCanvasEditor>());
        await cut.Find("[data-testid='workflows-tab-workflows']").ClickAsync();
        cut.WaitForElement("[data-testid='workflows-catalog']");
        cut.WaitForAssertion(() => Assert.Contains(
            cut.FindAll("[data-testid='workflows-catalog-item']"),
            item => item.TextContent.Contains(definition.Name, StringComparison.Ordinal)));
        await cut.FindAll("[data-testid='workflows-catalog-item']")
            .First(item => item.TextContent.Contains(definition.Name, StringComparison.Ordinal))
            .ClickAsync();
        await cut.Find("[data-testid='workflows-open-editor']").ClickAsync();
        Assert.Equal($"/agents/workflows/{definition.Id.Value:D}", new Uri(navigation.Uri).AbsolutePath);
        cut.Render();
        cut.WaitForElement("[data-testid='workflow-canvas-editor']");

        cut.WaitForAssertion(() =>
        {
            var surface = cut.FindComponent<CanvasWorkbench>().Instance.Surface;
            Assert.Equal(definition.Graph.Nodes.Count, surface.Nodes.Count);
            Assert.Contains(surface.Nodes, node => node.Id == "work");
            Assert.Contains(surface.Links, link => link.SourceId == "start" && link.TargetId == "work");
            Assert.Contains(surface.Links, link => link.SourceId == "work" && link.TargetId == "end");
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Workflows_page_ignores_late_definition_result_after_newer_selection(bool staleRequestFails)
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterRacingWorkflowCatalog);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var racingCatalog = harness.Context.Services.GetRequiredService<RacingWorkflowCatalogService>();
        var firstDefinition = await CreateCanvasLoadDefinitionAsync(catalogService);
        var secondDefinition = await CreateHistoryDefinitionAsync(catalogService);

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();
        cut.WaitForAssertion(
            () => Assert.Empty(cut.FindAll("[data-testid='workflows-loading']")),
            TimeSpan.FromSeconds(10));
        racingCatalog.Delay(firstDefinition.Id, secondDefinition.Id);

        var firstSelection = cut.InvokeAsync(() => InvokeSelectDefinitionAsync(cut.Instance, firstDefinition.Id));
        await racingCatalog.WaitForRequestAsync(firstDefinition.Id);
        cut.WaitForAssertion(() => Assert.Equal(
            AgentChatContextAccessState.Loading,
            ReadAgentChatAccessState(cut.Instance)));

        var secondSelection = cut.InvokeAsync(() => InvokeSelectDefinitionAsync(cut.Instance, secondDefinition.Id));
        await racingCatalog.WaitForRequestAsync(secondDefinition.Id);

        racingCatalog.Complete(secondDefinition.Id);
        await secondSelection;
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(secondDefinition.Id, ReadSelectedDefinition(cut.Instance)?.Id);
            Assert.Equal(AgentChatContextAccessState.Ready, ReadAgentChatAccessState(cut.Instance));
        });

        if (staleRequestFails)
        {
            racingCatalog.Fail(firstDefinition.Id);
        }
        else
        {
            racingCatalog.Complete(firstDefinition.Id);
        }

        await firstSelection;
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(secondDefinition.Id, ReadSelectedDefinition(cut.Instance)?.Id);
            Assert.Equal(AgentChatContextAccessState.Ready, ReadAgentChatAccessState(cut.Instance));
        });
    }

    [Fact]
    public async Task Workflows_page_ignores_late_history_page_and_run_selection_results()
    {
        var runStore = new CountingWorkflowRunStore(new WorkflowRunStoreCallCounter());
        var runtimeManager = new RacingWorkflowRuntimeManager();
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(services =>
        {
            services.RemoveAll<IWorkflowRunStore>();
            services.RemoveAll<IWorkflowArtifactStore>();
            services.RemoveAll<IWorkflowExternalRequestStore>();
            services.RemoveAll<IWorkflowCheckpointStore>();
            services.RemoveAll<IWorkflowRuntimeManager>();
            services.AddSingleton<IWorkflowRunStore>(runStore);
            services.AddSingleton<IWorkflowArtifactStore>(runStore);
            services.AddSingleton<IWorkflowExternalRequestStore>(runStore);
            services.AddSingleton<IWorkflowCheckpointStore>(runStore);
            services.AddSingleton<IWorkflowRuntimeManager>(runtimeManager);
        });
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var firstDefinition = await CreateCanvasLoadDefinitionAsync(catalogService);
        var secondDefinition = await CreateHistoryDefinitionAsync(catalogService);
        var now = DateTimeOffset.UtcNow;
        var firstRun = CreateRun(firstDefinition, "first-definition-run", now.AddMinutes(-2));
        var secondRun = CreateRun(secondDefinition, "second-definition-run", now.AddMinutes(-1));
        var newestSecondRun = CreateRun(secondDefinition, "newest-second-run", now);
        await runStore.SaveRunAsync(firstRun);
        await runStore.SaveRunAsync(secondRun);
        await runStore.SaveRunAsync(newestSecondRun);
        runtimeManager.AddRuns(firstRun, secondRun, newestSecondRun);

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();
        cut.WaitForAssertion(
            () => Assert.Empty(cut.FindAll("[data-testid='workflows-loading']")),
            TimeSpan.FromSeconds(10));
        await cut.InvokeAsync(() => InvokeSelectDefinitionAsync(cut.Instance, firstDefinition.Id));

        runStore.DelayRunPages(firstDefinition.Id, secondDefinition.Id);
        var staleHistory = cut.InvokeAsync(() => InvokeLoadRunsPageAsync(cut.Instance, firstDefinition.Id));
        await runStore.WaitForRunPageRequestAsync(firstDefinition.Id);
        cut.WaitForAssertion(() => Assert.Equal(
            AgentChatContextAccessState.Loading,
            ReadAgentChatAccessState(cut.Instance)));

        await cut.InvokeAsync(() => InvokeSelectDefinitionAsync(cut.Instance, secondDefinition.Id));
        var currentHistory = cut.InvokeAsync(() => InvokeLoadRunsPageAsync(cut.Instance, secondDefinition.Id));
        await runStore.WaitForRunPageRequestAsync(secondDefinition.Id);
        runStore.CompleteRunPage(secondDefinition.Id);
        await currentHistory;

        runStore.CompleteRunPage(firstDefinition.Id);
        await staleHistory;
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(secondDefinition.Id, ReadSelectedDefinition(cut.Instance)?.Id);
            Assert.All(ReadRuns(cut.Instance), run => Assert.Equal(secondDefinition.Id, run.WorkflowId));
            Assert.Equal(secondDefinition.Id, ReadSelectedRun(cut.Instance)?.WorkflowId);
            Assert.Equal(AgentChatContextAccessState.Ready, ReadAgentChatAccessState(cut.Instance));
        });

        runtimeManager.DelayRuns(secondRun.RunId, newestSecondRun.RunId);
        var staleRunSelection = cut.InvokeAsync(() => InvokeSelectRunAsync(cut.Instance, secondRun.RunId));
        await runtimeManager.WaitForRunRequestAsync(secondRun.RunId);
        var currentRunSelection = cut.InvokeAsync(() => InvokeSelectRunAsync(cut.Instance, newestSecondRun.RunId));
        await runtimeManager.WaitForRunRequestAsync(newestSecondRun.RunId);
        runtimeManager.CompleteRun(newestSecondRun.RunId);
        await currentRunSelection;
        runtimeManager.CompleteRun(secondRun.RunId);
        await staleRunSelection;

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(newestSecondRun.RunId, ReadSelectedRun(cut.Instance)?.RunId);
            Assert.Equal(secondDefinition.Id, ReadSelectedRun(cut.Instance)?.WorkflowId);
            Assert.Equal(AgentChatContextAccessState.Ready, ReadAgentChatAccessState(cut.Instance));
        });
    }

    [Fact]
    public async Task Workflows_page_resolves_exact_non_first_project_workflow_and_run_route()
    {
        var projectGateway = new WorkflowRouteProjectGateway();
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(services =>
        {
            services.RemoveAll<IProjectStructureRuntimeGateway>();
            services.AddSingleton<IProjectStructureRuntimeGateway>(projectGateway);
        });
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var runStore = harness.Context.Services.GetRequiredService<IWorkflowRunStore>();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var targetDefinition = await CreateCanvasLoadDefinitionAsync(catalogService);
        await CreateHistoryDefinitionAsync(catalogService);
        Assert.NotEqual(targetDefinition.Id, (await catalogService.ListDefinitionsAsync())[0].Id);

        var now = DateTimeOffset.UtcNow;
        var requestedRun = CreateRun(targetDefinition, "requested-non-first-run", now.AddMinutes(-2));
        var newerRun = CreateRun(targetDefinition, "newer-run", now);
        await runStore.SaveRunAsync(requestedRun);
        await runStore.SaveRunAsync(newerRun);
        var projectId = Guid.NewGuid();
        projectGateway.SetProjectWorkflow(projectId, "Exact workflow project", targetDefinition.Id);
        navigation.NavigateTo(
            $"/agents/workflows?projectId={projectId:D}&workflowId={targetDefinition.Id.Value:D}&runId={requestedRun.RunId.Value:D}");

        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(AgentChatContextAccessState.Ready, ReadAgentChatAccessState(cut.Instance));
            Assert.Equal(targetDefinition.Id, ReadSelectedDefinition(cut.Instance)?.Id);
            Assert.Equal(requestedRun.RunId, ReadSelectedRun(cut.Instance)?.RunId);
            var surface = ReadAgentChatSurface(cut.Instance);
            Assert.Equal(targetDefinition.Id.Value.ToString("D"), surface.Position.PrimarySelection?.Id);
            Assert.Contains(surface.Position.SelectedEntities, entity =>
                entity.Kind == "project" && entity.Id == projectId.ToString("D"));
            Assert.Contains(surface.Position.SelectedEntities, entity =>
                entity.Kind == "workflow-run" && entity.Id == requestedRun.RunId.Value.ToString("D"));
            Assert.Contains($"projectId={projectId:D}", surface.Position.Route, StringComparison.Ordinal);
            Assert.Contains($"/agents/workflows/{targetDefinition.Id.Value:D}", surface.Position.Route, StringComparison.Ordinal);
            Assert.Contains($"runId={requestedRun.RunId.Value:D}", surface.Position.Route, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Workflows_page_fails_closed_when_requested_workflow_is_missing()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var availableDefinition = await CreateCanvasLoadDefinitionAsync(catalogService);
        var missingWorkflowId = WorkflowId.New();
        navigation.NavigateTo($"/agents/workflows?workflowId={missingWorkflowId.Value:D}");

        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(AgentChatContextAccessState.Failed, ReadAgentChatAccessState(cut.Instance));
            Assert.Null(ReadSelectedDefinitionOrNull(cut.Instance));
            Assert.Null(ReadSelectedRunOrNull(cut.Instance));
            Assert.Contains(missingWorkflowId.ToString(), cut.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain(
                availableDefinition.Name,
                ReadAgentChatSurface(cut.Instance).Position.PrimarySelection?.DisplayName ?? string.Empty,
                StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Workflows_page_fails_closed_when_requested_run_belongs_to_another_workflow()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var runStore = harness.Context.Services.GetRequiredService<IWorkflowRunStore>();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var requestedDefinition = await CreateCanvasLoadDefinitionAsync(catalogService);
        var otherDefinition = await CreateHistoryDefinitionAsync(catalogService);
        var conflictingRun = CreateRun(otherDefinition, "wrong-workflow-run", DateTimeOffset.UtcNow);
        await runStore.SaveRunAsync(conflictingRun);
        navigation.NavigateTo(
            $"/agents/workflows?workflowId={requestedDefinition.Id.Value:D}&runId={conflictingRun.RunId.Value:D}");

        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(AgentChatContextAccessState.Failed, ReadAgentChatAccessState(cut.Instance));
            Assert.Null(ReadSelectedDefinitionOrNull(cut.Instance));
            Assert.Null(ReadSelectedRunOrNull(cut.Instance));
            Assert.Contains(conflictingRun.RunId.ToString(), cut.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Workflows_page_fails_closed_when_workflow_is_not_attached_to_requested_project()
    {
        var projectGateway = new WorkflowRouteProjectGateway();
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(services =>
        {
            services.RemoveAll<IProjectStructureRuntimeGateway>();
            services.AddSingleton<IProjectStructureRuntimeGateway>(projectGateway);
        });
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var requestedDefinition = await CreateCanvasLoadDefinitionAsync(catalogService);
        var attachedDefinition = await CreateHistoryDefinitionAsync(catalogService);
        var projectId = Guid.NewGuid();
        projectGateway.SetProjectWorkflow(projectId, "Different workflow project", attachedDefinition.Id);
        navigation.NavigateTo(
            $"/agents/workflows?projectId={projectId:D}&workflowId={requestedDefinition.Id.Value:D}");

        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(AgentChatContextAccessState.Failed, ReadAgentChatAccessState(cut.Instance));
            Assert.Null(ReadSelectedDefinitionOrNull(cut.Instance));
            Assert.Contains("is not attached", cut.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Workflows_page_ignores_late_route_result_after_newer_route_identity()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterRacingWorkflowCatalog);
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var racingCatalog = harness.Context.Services.GetRequiredService<RacingWorkflowCatalogService>();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var staleDefinition = await CreateCanvasLoadDefinitionAsync(catalogService);
        var currentDefinition = await CreateHistoryDefinitionAsync(catalogService);
        racingCatalog.Delay(staleDefinition.Id, currentDefinition.Id);
        navigation.NavigateTo($"/agents/workflows?workflowId={staleDefinition.Id.Value:D}");

        var cut = harness.Context.Render<WorkflowsPage>();
        await racingCatalog.WaitForRequestAsync(staleDefinition.Id);

        navigation.NavigateTo($"/agents/workflows?workflowId={currentDefinition.Id.Value:D}");
        await racingCatalog.WaitForRequestAsync(currentDefinition.Id);
        racingCatalog.Complete(currentDefinition.Id);
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(currentDefinition.Id, ReadSelectedDefinition(cut.Instance)?.Id);
            Assert.Equal(AgentChatContextAccessState.Ready, ReadAgentChatAccessState(cut.Instance));
        });

        racingCatalog.Complete(staleDefinition.Id);
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(currentDefinition.Id, ReadSelectedDefinition(cut.Instance)?.Id);
            Assert.Equal(AgentChatContextAccessState.Ready, ReadAgentChatAccessState(cut.Instance));
        });
    }

    [Fact]
    public async Task Persistent_workflow_catalog_uses_same_latest_version_for_summary_and_detail()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var dbContextFactory = harness.Context.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var workflowId = WorkflowId.New();
        var timestamp = DateTimeOffset.UtcNow;
        var oldVersion = new WorkflowVersionId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var latestVersion = new WorkflowVersionId(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"));
        var oldDefinition = CreateCanvasLoadDefinition(
            workflowId,
            oldVersion,
            "Older tied workflow version",
            includeWorkNode: false,
            timestamp);
        var latestDefinition = CreateCanvasLoadDefinition(
            workflowId,
            latestVersion,
            "Latest tied workflow version",
            includeWorkNode: true,
            timestamp);

        await using (var dbContext = await dbContextFactory.CreateDbContextAsync())
        {
            dbContext.Set<WorkflowDefinitionRecord>().AddRange(
                WorkflowDefinitionRecord.FromDefinition(oldDefinition, revision: 1),
                WorkflowDefinitionRecord.FromDefinition(latestDefinition, revision: 2));
            dbContext.Set<WorkflowDefinitionHeadRecord>().Add(new WorkflowDefinitionHeadRecord
            {
                WorkflowId = workflowId.Value,
                VersionId = latestVersion.Value
            });
            await dbContext.SaveChangesAsync();
        }

        var summary = Assert.Single(await catalogService.ListDefinitionsAsync(), item => item.Id == workflowId);
        var detail = await catalogService.GetDefinitionAsync(workflowId);

        Assert.NotNull(detail);
        Assert.Equal(summary.VersionId, detail.Definition.VersionId);
        Assert.Equal(summary.Name, detail.Definition.Name);
        Assert.Contains(detail.Definition.Graph.Nodes, node => node.Id.Value == "work");
    }

    [Fact]
    public async Task Workflows_page_defers_runtime_history_until_history_needs_it()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterCountingWorkflowRunStore);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var runStore = harness.Context.Services.GetRequiredService<IWorkflowRunStore>();
        var counter = harness.Context.Services.GetRequiredService<WorkflowRunStoreCallCounter>();
        var definition = await CreateHistoryDefinitionAsync(catalogService);
        var runId = WorkflowRunId.New();
        var now = DateTimeOffset.UtcNow;
        await runStore.SaveRunAsync(new WorkflowRunSnapshot(
            runId,
            definition.Id,
            definition.VersionId,
            WorkflowRunState.Completed,
            WorkflowRuntimeBackendKind.InProcess,
            "lazy-history-run",
            "Lazy history run should load only after History is selected.",
            now,
            now));
        await runStore.SaveEventAsync(new WorkflowEventRecord(
            Guid.NewGuid(),
            runId,
            WorkflowEventKind.Completed,
            new WorkflowNodeId("lazy-node"),
            "Lazy history event loaded on demand.",
            "{\"loaded\":true}",
            now));
        await runStore.SaveArtifactAsync(new WorkflowArtifactRecord(
            WorkflowArtifactId.New(),
            runId,
            WorkflowArtifactKind.Text,
            new WorkflowNodeId("lazy-node"),
            "lazy-history.txt",
            "text/plain",
            "workflow-runs/lazy-history/lazy-history.txt",
            "Lazy history artifact.",
            now));
        await runStore.SaveExternalRequestAsync(new WorkflowExternalRequestRecord(
            WorkflowExternalRequestId.New(),
            runId,
            WorkflowExternalRequestKind.Approval,
            new WorkflowNodeId("lazy-node"),
            "approval:lazy-history",
            "{}",
            string.Empty,
            now,
            RespondedAtUtc: null));

        navigation.NavigateTo($"/agents/workflows/{definition.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-tabs']");

        Assert.Equal(0, counter.ListRunPageCount);
        Assert.Equal(0, counter.GetRunCount);
        Assert.Equal(0, counter.ListEventPageCount);
        Assert.Equal(0, counter.ListArtifactsCount);
        Assert.Equal(0, counter.ListPendingExternalRequestsCount);
        Assert.DoesNotContain("Lazy history run", cut.Markup, StringComparison.Ordinal);

        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-tab-history']").ClickAsync());

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(1, counter.ListRunPageCount);
            Assert.Equal(1, counter.GetRunCount);
            Assert.Equal(1, counter.ListEventPageCount);
            Assert.Equal(1, counter.ListArtifactsCount);
            Assert.Equal(1, counter.ListPendingExternalRequestsCount);
            Assert.Single(cut.FindAll("[data-testid='workflows-run-item']"));
            Assert.Single(cut.FindAll("[data-testid='workflows-run-event']"));
            Assert.Contains("Lazy history run", cut.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Workflows_template_catalogue_dialog_loads_examples_from_workflows_tab()
    {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-template-page-tests");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-tab-workflows']");
        Assert.Empty(cut.FindAll("[data-testid='workflows-tab-templates']"));
        AssertNoWorkflowPageError(cut);
        await cut.Find("[data-testid='workflows-tab-workflows']").ClickAsync();
        cut.WaitForElement("[data-testid='workflows-open-template-catalogue']");
        await cut.Find("[data-testid='workflows-open-template-catalogue']").ClickAsync();
        cut.WaitForElement("[data-testid='workflows-template-catalogue-dialog']");

        cut.WaitForAssertion(() =>
        {
            var templates = cut.FindAll("[data-testid='workflows-template-catalogue-item']");
            Assert.Contains(templates, item => item.TextContent.Contains("Local Folder Summary Markdown Report", StringComparison.Ordinal));
            Assert.Contains(templates, item => item.TextContent.Contains("File Diff Markdown Report", StringComparison.Ordinal));
            Assert.Contains(templates, item => item.TextContent.Contains("HTTP Download Document Extraction Report", StringComparison.Ordinal));
            Assert.Contains(templates, item => item.TextContent.Contains("JSON Transform Project Task Creation", StringComparison.Ordinal));
            Assert.Contains(templates, item => item.TextContent.Contains("Approval Gated HTTP Action", StringComparison.Ordinal));
            Assert.NotEmpty(cut.FindAll("[data-testid='workflows-template-preview']"));
            Assert.Contains("Seed", cut.Find("[data-testid='workflows-template-catalogue-dialog']").TextContent, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task Workflows_template_catalogue_loads_pack_only_when_dialog_opens()
    {
        var invalidPackRoot = Path.Combine(Path.GetTempPath(), $"invalid-workflow-template-pack-{Guid.NewGuid():N}");
        Directory.CreateDirectory(invalidPackRoot);
        File.WriteAllText(Path.Combine(invalidPackRoot, "manifest.yaml"), "packKey: [");
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(services =>
        {
            services.RemoveAll<WorkflowTemplatePackLoader>();
            services.AddScoped(_ => new WorkflowTemplatePackLoader(invalidPackRoot));
        });
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-tab-workflows']");
        Assert.Empty(cut.FindAll("[data-testid='workflows-error']"));

        await cut.Find("[data-testid='workflows-tab-workflows']").ClickAsync();
        cut.WaitForElement("[data-testid='workflows-catalog']");
        Assert.Empty(cut.FindAll("[data-testid='workflows-error']"));

        await cut.Find("[data-testid='workflows-open-template-catalogue']").ClickAsync();
        cut.WaitForElement("[data-testid='workflows-template-catalogue-dialog']");

        cut.WaitForAssertion(() =>
        {
            var error = cut.Find("[data-testid='workflows-template-catalogue-error']");
            Assert.False(string.IsNullOrWhiteSpace(error.TextContent));
        });
    }

    [Fact]
    public async Task Workflows_template_preview_dialog_renders_canvas_without_saving()
    {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-template-preview-tests");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var initialDefinitionCount = (await catalogService.ListDefinitionsAsync()).Count;

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        await OpenTemplatePreviewAsync(cut, "Local Folder Summary Markdown Report");

        cut.WaitForElement("[data-testid='workflows-template-preview-dialog']");
        cut.WaitForElement("[data-testid='workflows-template-preview-canvas']");
        cut.WaitForAssertion(() =>
        {
            var canvas = Assert.Single(cut.FindComponent<WorkflowTemplatePreviewDialog>().FindComponents<CanvasWorkbench>());
            Assert.NotEmpty(canvas.Instance.Surface.Nodes);
            Assert.Equal(0.48, canvas.Instance.Surface.UiState.Zoom, 2);
            Assert.Equal(144, canvas.Instance.Surface.UiState.PanX, 2);
            Assert.Equal(88, canvas.Instance.Surface.UiState.PanY, 2);
            Assert.Empty(cut.FindComponent<WorkflowTemplatePreviewDialog>().FindAll("[data-testid='workflow-canvas-save']"));
        });
        Assert.Equal(initialDefinitionCount, (await catalogService.ListDefinitionsAsync()).Count);
    }

    [Fact]
    public async Task Workflows_template_add_to_drafts_uses_next_prefix_when_name_exists()
    {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-template-draft-name-tests");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var componentLibrary = harness.Context.Services.GetRequiredService<IWorkflowComponentLibraryService>();
        var notificationService = harness.Context.Services.GetRequiredService<NotificationService>();
        var templatePack = new WorkflowTemplatePackLoader().Load();
        var template = templatePack.Workflows.Single(item =>
            string.Equals(item.Name, "Local Folder Summary Markdown Report", StringComparison.Ordinal));
        await SaveTemplateDraftAsync(catalogService, componentLibrary, templatePack, template, template.Name);
        await SaveTemplateDraftAsync(catalogService, componentLibrary, templatePack, template, $"01 {template.Name}");

        navigation.NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();

        await OpenTemplatePreviewAsync(cut, template.Name);
        await cut.WaitForElement("[data-testid='workflows-template-add-draft']").ClickAsync();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Template added to drafts");
        });

        var definitions = await catalogService.ListDefinitionsAsync();
        var created = Assert.Single(definitions, definition =>
            string.Equals(definition.Name, $"02 {template.Name}", StringComparison.Ordinal));
        Assert.Equal(WorkflowLifecycleStatus.Draft, created.Status);
    }

    [Fact]
    public async Task Workflow_canvas_toolbox_exposes_executor_catalog_metadata()
    {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-canvas-catalog-tests");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/agents/workflows/new");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        var toolboxSearch = await OpenWorkflowToolboxAsync(cut);

        toolboxSearch.Input("json");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("workflow-toolbox-executor-json-transform", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Deterministic preview", cut.Markup, StringComparison.Ordinal);
        });

        toolboxSearch.Input("markdown");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("workflow-toolbox-executor-markdown-render", cut.Markup, StringComparison.Ordinal);
        });

        toolboxSearch.Input("delay");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("workflow-toolbox-executor-utility-delay", cut.Markup, StringComparison.Ordinal);
        });

        toolboxSearch.Input("http");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Approval required", cut.Markup, StringComparison.Ordinal);
        });

        toolboxSearch.Input("command");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("workflow-toolbox-executor-command-process", cut.Markup, StringComparison.Ordinal);
            Assert.True(cut.Find("[data-testid='workflow-toolbox-executor-command-process']").HasAttribute("disabled"));
        });
    }

    [Fact]
    public async Task Workflow_canvas_toolbox_opens_custom_executor_settings_in_the_node_inspector()
    {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-canvas-custom-settings-tests");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/agents/workflows/new");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        var toolboxSearch = await OpenWorkflowToolboxAsync(cut);

        toolboxSearch.Input("image generation");
        await cut.WaitForElement("[data-testid='workflow-toolbox-executor-image-generate']").ClickAsync();

        cut.WaitForAssertion(() =>
        {
            var providerSelector = cut.Find("[data-testid='workflow-canvas-executor-settings-providerProfileId']");
            Assert.Equal("select", providerSelector.TagName, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain("Create Image generation", cut.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Workflow_canvas_hides_executor_instructions_and_preserves_other_node_instructions()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var component = CreateWorkflowComponent("Instruction visibility call");
        var definition = CreateInstructionVisibilityDefinition(component.Id);

        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(editor => editor.Definition, definition)
            .Add(editor => editor.Components, [component])
            .Add(editor => editor.ProviderOptions, []));

        await SelectWorkflowCanvasNodeAsync(cut, "HTTP request");
        Assert.Empty(cut.FindAll("[data-testid='workflow-node-settings']"));
        await cut.Find("[data-testid='workflow-canvas-open-selected-node-details']").ClickAsync();
        var executor = cut.WaitForElement("[data-testid='workflow-node-window-http-request']");
        Assert.Null(executor.QuerySelector("[data-testid='workflow-canvas-node-instructions']"));
        await executor.QuerySelector("[data-testid='workflow-node-tab-json']")!.ClickAsync();
        await SelectWorkflowCanvasNodeAsync(cut, "Ask for hobby");
        await cut.Find("[data-testid='workflow-canvas-open-selected-node-details']").ClickAsync();
        var human = cut.WaitForElement("[data-testid='workflow-node-window-ask-for-hobby']");
        Assert.False(human.QuerySelector("[data-testid='workflow-canvas-node-instructions']")!.HasAttribute("readonly"));
        Assert.NotNull(executor.QuerySelector("[data-testid='workflow-canvas-node-settings-json']"));
        await SelectWorkflowCanvasNodeAsync(cut, "Summarize hobby");
        await cut.Find("[data-testid='workflow-canvas-open-selected-node-details']").ClickAsync();
        var llm = cut.WaitForElement("[data-testid='workflow-node-window-summarize-hobby']");
        Assert.True(llm.QuerySelector("[data-testid='workflow-canvas-node-instructions']")!.HasAttribute("readonly"));
        Assert.Equal(3, cut.FindAll("[data-testid='workflow-node-settings']").Count);
    }

    [Fact]
    public async Task Workflow_canvas_places_llm_component_validates_runs_and_saves_definition()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterDeterministicWorkflowLlmInvoker);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var notificationService = harness.Context.Services.GetRequiredService<NotificationService>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var componentLibrary = harness.Context.Services.GetRequiredService<IWorkflowComponentLibraryService>();
        var runStore = harness.Context.Services.GetRequiredService<IWorkflowRunStore>();
        const string promptTitle = "Workflow canvas prompt";
        var dialogHost = await PrepareFinalWorkflowPromptAsync(
            harness,
            promptTitle,
            "Return a concise workflow canvas test summary.");

        navigation.NavigateTo("/agents/workflows/new");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        cut.WaitForElement("[data-testid='workflow-canvas-provider-options']");
        await SelectWorkflowPromptFromGalleryAsync(cut, dialogHost, promptTitle);
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Gallery prompt bound", notificationService.Messages.Select(message => message.Summary));
            Assert.NotEmpty(cut.FindAll("[data-testid='workflow-canvas-component']"));
        });
        cut.WaitForAssertion(() =>
        {
            Assert.DoesNotContain("disabled", cut.Find("[data-testid='workflow-canvas-validate']").OuterHtml, StringComparison.OrdinalIgnoreCase);
        });
        var component = Assert.Single(await componentLibrary.ListComponentsAsync());

        await ClickWorkflowCanvasTabAsync(cut, "workflow-canvas-tab-routes");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(component.Name, cut.Markup);
            Assert.NotEmpty(cut.FindAll("[data-testid='workflow-canvas-edge-row']"));
        });

        await cut.Find("[data-testid='workflow-canvas-open-selected-node-details']").ClickAsync();
        Assert.NotEmpty(cut.FindAll("[data-testid='workflow-canvas-node-prompt-identity']"));
        Assert.NotEmpty(cut.FindAll("[data-testid='workflow-canvas-node-provider']"));
        Assert.NotEmpty(cut.FindAll("[data-testid='workflow-canvas-node-model-selector']"));
        Assert.True(cut.Find("[data-testid='workflow-canvas-node-instructions']").HasAttribute("readonly"));
        cut.Find("[data-testid='workflow-canvas-validate']").Click();
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow canvas valid");
            Assert.DoesNotContain("workflow-canvas-validation-issue", cut.Markup);
        });

        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-run-preview']").ClickAsync());
        await ClickWorkflowCanvasTabAsync(cut, "workflow-canvas-tab-preview");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow preview completed");
            Assert.Contains("Succeeded", cut.Find("[data-testid='workflow-canvas-test-result']").TextContent);
            var dialog = cut.Find("[data-testid='workflows-run-detail-dialog']");
            Assert.Contains("Summary", dialog.TextContent);
            Assert.Contains("Result", dialog.TextContent);
            Assert.Contains("Workflow LLM test output", dialog.TextContent);
            Assert.Contains("Events", dialog.TextContent);
        });
        Assert.Single(await runStore.ListRunsAsync());

        await cut.Find("[data-testid='workflow-canvas-save']").ClickAsync();
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow saved");
        });

        var definition = Assert.Single(await catalogService.ListDefinitionsAsync());
        Assert.Equal($"/agents/workflows/{definition.Id.Value:D}", new Uri(navigation.Uri).AbsolutePath);
        var detail = await catalogService.GetDefinitionAsync(definition.Id);

        Assert.NotNull(detail);
        var llmNode = Assert.Single(detail!.Definition.Graph.Nodes, node => node.Kind == WorkflowNodeKind.LlmCall);
        Assert.Equal(component.Id, llmNode.Settings.ComponentId);
        Assert.Equal(component.ProviderProfileId, llmNode.Settings.ProviderProfileId);
        Assert.Equal(component.Model, llmNode.Settings.Model);
        Assert.Equal(component.Instructions, llmNode.Settings.Instructions);
        Assert.Contains(detail.Definition.Graph.Nodes, node => node.CanvasX != 0 && node.CanvasY != 0);
    }

    [Fact]
    public async Task Workflow_prompt_details_dialog_preserves_workflow_route_and_parent_dialogs()
    {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-nested-prompt-details-tests");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var notifications = harness.Context.Services.GetRequiredService<NotificationService>();
        var componentLibrary = harness.Context.Services.GetRequiredService<IWorkflowComponentLibraryService>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        const string promptTitle = "Workflow nested prompt details";
        const string workflowName = "Workflow with nested Gallery details";
        var dialogHost = await PrepareFinalWorkflowPromptAsync(
            harness,
            promptTitle,
            "Keep the workflow editor active while reviewing these prompt details.");
        var llmComponent = await componentLibrary.SaveComponentAsync(new LlmCallComponentSaveRequest(
            Id: null,
            Name: "Nested Gallery details LLM",
            ProviderProfileId: null,
            Model: ManagedSeedProviderFallbacks.OpenAiDefaultModel,
            WorkflowModality.Text,
            new WorkflowModelSettings(
                Temperature: 0.2,
                MaxOutputTokens: 800,
                RequireJsonOutput: false,
                ResponseFormatJsonSchema: string.Empty),
            Instructions: "Summarize the current workflow payload.",
            WorkflowValueShape.Text,
            WorkflowValueShape.Text,
            AgentPermissionsPolicy.Default));
        var definition = await catalogService.SaveDefinitionAsync(new WorkflowDefinitionSaveRequest(
            Id: null,
            ExpectedVersionId: null,
            workflowName,
            Description: "Exercises nested Prompt Gallery details from an LLM node.",
            WorkflowLifecycleStatus.Draft,
            CreateStarterGraph(llmComponent.Id),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false)));

        var workspacePath = $"/agents/workflows/{definition.Id.Value:D}";
        navigation.NavigateTo(workspacePath);
        var cut = harness.Context.Render<WorkflowsPage>();
        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        Assert.Empty(cut.FindAll("[data-testid='workflow-canvas-selection-window']"));
        await SelectWorkflowCanvasNodeAsync(cut, "LlmCall");
        cut.WaitForElement("[data-testid='workflow-canvas-open-selected-node-details']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-open-selected-node-details']").ClickAsync());

        cut.WaitForElement("[data-testid='workflow-node-settings']");
        const string promptPicker = "[data-testid='workflow-node-settings'] [data-testid='prompt-gallery-picker-button']:not([disabled])";
        cut.WaitForElement(promptPicker);
        await cut.InvokeAsync(() => cut.Find(promptPicker).ClickAsync());

        dialogHost.WaitForElement("[data-testid='prompt-gallery-picker-dialog']");
        await dialogHost.InvokeAsync(() => dialogHost.Find("[data-testid='prompt-gallery-search']")
            .InputAsync(new ChangeEventArgs { Value = promptTitle }));
        dialogHost.WaitForAssertion(() =>
        {
            Assert.Contains(promptTitle, dialogHost.Markup, StringComparison.Ordinal);
            Assert.Single(dialogHost.FindAll("[data-testid='prompt-gallery-edit']"));
        });
        var openedDetails = dialogHost.InvokeAsync(() => dialogHost.Find("[data-testid='prompt-gallery-edit']").ClickAsync());

        dialogHost.WaitForAssertion(() =>
        {
            Assert.Equal(
                promptTitle,
                dialogHost.Find("[data-testid='prompt-gallery-editor-title']").GetAttribute("value"));
            Assert.Equal(workspacePath, new Uri(navigation.Uri).AbsolutePath);
            Assert.NotEmpty(cut.FindAll("[data-testid='workflow-node-settings']"));
        });

        await dialogHost.InvokeAsync(() => dialogHost.Find("[data-testid='prompt-gallery-item-editor'] button[type='submit']").ClickAsync());
        dialogHost.WaitForAssertion(() =>
        {
            Assert.Contains(notifications.Messages, message => message.Summary == "Prompt draft saved");
        });

        await dialogHost.InvokeAsync(() => dialogHost.Find("[data-testid='prompt-gallery-item-editor']")
            .QuerySelectorAll("button")
            .Single(button => button.TextContent.Contains("Cancel", StringComparison.Ordinal))
            .ClickAsync());
        await openedDetails;

        dialogHost.WaitForAssertion(() =>
        {
            Assert.Empty(dialogHost.FindAll("[data-testid='prompt-gallery-item-editor']"));
            Assert.NotEmpty(dialogHost.FindAll("[data-testid='prompt-gallery-picker-dialog']"));
            Assert.Equal(
                promptTitle,
                dialogHost.Find("[data-testid='prompt-gallery-search']").GetAttribute("value"));
            Assert.NotEmpty(cut.FindAll("[data-testid='workflow-node-settings']"));
            Assert.Equal(workspacePath, new Uri(navigation.Uri).AbsolutePath);
        });
    }

    [Fact]
    public async Task Workflow_canvas_preview_prompts_for_project_context_and_can_skip_project_writes()
    {
        var projectId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var runner = new CapturingWorkflowTestRunner();
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(services =>
        {
            services.RemoveAll<IWorkflowTestRunner>();
            services.AddSingleton<IWorkflowTestRunner>(runner);
            services.RemoveAll<IProjectStructureRuntimeGateway>();
            services.AddSingleton<IProjectStructureRuntimeGateway>(new PreviewProjectGateway(projectId));
        });
        var definition = CreateProjectStructurePreviewDefinition();

        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(component => component.Definition, definition)
            .Add(component => component.Components, [])
            .Add(component => component.ProviderOptions, []));

        await RunWorkflowCanvasPreviewAsync(cut, definition);

        cut.WaitForElement("[data-testid='workflow-canvas-preview-input-dialog']");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Project structure preview target", cut.Markup);
            Assert.Contains(projectId.ToString("D"), cut.Find("[data-testid='workflow-canvas-preview-project-id']").GetAttribute("value"));
        });

        await cut.InvokeAsync(() =>
            cut.Find("[data-testid='workflow-canvas-preview-node-id']").Change("custom:test-parent-node"));
        await cut.InvokeAsync(() =>
            cut.Find("[data-testid='workflow-canvas-preview-simulate-store']").Change(true));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-preview-input-run']").ClickAsync());
        await ClickWorkflowCanvasTabAsync(cut, "workflow-canvas-tab-preview");

        cut.WaitForAssertion(() =>
        {
            Assert.NotNull(runner.LastRequest);
            Assert.Contains("Succeeded", cut.Find("[data-testid='workflow-canvas-test-result']").TextContent);
        });

        Assert.NotNull(runner.LastRequest);
        using var inputDocument = System.Text.Json.JsonDocument.Parse(runner.LastRequest!.InputJson);
        Assert.Equal(projectId.ToString("D"), inputDocument.RootElement.GetProperty("projectId").GetString());
        Assert.Equal(projectId.ToString("D"), inputDocument.RootElement.GetProperty("project").GetProperty("id").GetString());
        Assert.Equal("custom:test-parent-node", inputDocument.RootElement.GetProperty("nodeId").GetString());
        Assert.Equal("custom:test-parent-node", inputDocument.RootElement.GetProperty("runContext").GetProperty("workflowNodeId").GetString());
        var storeNode = Assert.Single(runner.LastRequest.DraftDefinition!.Graph.Nodes, node => node.Id.Value == "store");
        Assert.Equal(WorkflowNodeKind.Executor, storeNode.Kind);
        Assert.Equal(WorkflowExecutorIds.ProjectStructure, storeNode.Settings.ExecutorId);
        var simulatedStep = Assert.Single(runner.LastRequest.PreviewSimulationPlan.Steps);
        Assert.Equal(storeNode.Id, simulatedStep.NodeId);
        Assert.Equal(WorkflowExecutorIds.ProjectStructure, simulatedStep.SourceExecutorId);
        Assert.Contains("inputPayload", simulatedStep.OutputTemplateJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workflow_canvas_previews_a_published_workflow_as_an_unsaved_draft()
    {
        var runner = new CapturingWorkflowTestRunner();
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(services =>
        {
            services.RemoveAll<IWorkflowTestRunner>();
            services.AddSingleton<IWorkflowTestRunner>(runner);
        });
        var published = CreatePreviewProgressDefinition() with { Status = WorkflowLifecycleStatus.Active };

        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(component => component.Definition, published)
            .Add(component => component.Components, [])
            .Add(component => component.ProviderOptions, []));
        await RunWorkflowCanvasPreviewAsync(cut, published);

        // The launch service admits only Draft definitions as draft previews, so an Active canvas must be sent as an
        // unsaved draft of its current content rather than failing every preview with a generic error.
        cut.WaitForAssertion(() => Assert.NotNull(runner.LastRequest));
        var draft = Assert.IsType<WorkflowDefinition>(runner.LastRequest!.DraftDefinition);
        Assert.Equal(WorkflowLifecycleStatus.Draft, draft.Status);
        Assert.Equal(published.Id, draft.Id);
        Assert.NotEqual(published.VersionId, draft.VersionId);
        Assert.Null(runner.LastRequest.WorkflowId);
        Assert.Null(runner.LastRequest.VersionId);
    }

    [Fact]
    public async Task Workflow_canvas_marks_planned_runtime_backends_unavailable()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var definition = CreatePreviewProgressDefinition();

        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(component => component.Definition, definition)
            .Add(component => component.Components, [])
            .Add(component => component.ProviderOptions, []));

        await cut.WaitForElement("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        var runtimeSelect = cut.WaitForElement("[data-testid='workflow-canvas-runtime']");
        var durableOption = Assert.Single(
            runtimeSelect.QuerySelectorAll("option"),
            option => string.Equals(option.GetAttribute("value"), nameof(WorkflowRuntimeBackendKind.DurableTask), StringComparison.Ordinal));

        Assert.True(durableOption.HasAttribute("disabled"));
        Assert.Contains("Planned", durableOption.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not registered", durableOption.GetAttribute("title"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Workflow_canvas_floating_windows_stay_below_the_canvas_toolbar()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var definition = CreatePreviewProgressDefinition();

        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(component => component.Definition, definition)
            .Add(component => component.Components, [])
            .Add(component => component.ProviderOptions, []));

        Assert.Empty(cut.FindComponents<CanvasFloatingWindow>());
        await cut.WaitForElement("[data-testid='workflow-canvas-toggle-toolbox']").ClickAsync();
        await cut.WaitForElement("[data-testid='workflow-canvas-toggle-selection']").ClickAsync();

        cut.WaitForAssertion(() => {
            var windows = cut.FindComponents<CanvasFloatingWindow>();

            Assert.Equal(2, windows.Count);
            Assert.All(windows, window => Assert.Equal(".cw-toolbar", window.Instance.SafeTopSelector));
            Assert.Empty(cut.FindAll(".workflow-canvas-overlay-safe-top"));
        });
    }

    [Fact]
    public async Task Workflow_canvas_reports_immutable_current_definition_node_selection()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var definition = CreatePreviewProgressDefinition();
        WorkflowAgentChatNodeSelection? selected = null;

        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(component => component.Definition, definition)
            .Add(component => component.Components, [])
            .Add(component => component.ProviderOptions, [])
            .Add(component => component.SelectedNodeChanged,
                EventCallback.Factory.Create<WorkflowAgentChatNodeSelection?>(
                    this,
                    value => selected = value)));

        cut.WaitForAssertion(() =>
        {
            Assert.NotNull(selected);
            Assert.Equal(definition.Id, selected!.DefinitionId);
            Assert.Equal(definition.Graph.StartNodeId, selected.NodeId);
        });

        var anotherNode = definition.Graph.Nodes.First(node => node.Id != definition.Graph.StartNodeId);
        await SelectWorkflowCanvasNodeAsync(cut, anotherNode.Name);

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(definition.Id, selected?.DefinitionId);
            Assert.Equal(anotherNode.Id, selected?.NodeId);
            Assert.Equal(anotherNode.Name, selected?.Name);
            Assert.Equal(anotherNode.Kind, selected?.Kind);
        });
    }

    [Fact]
    public async Task Workflow_canvas_stats_count_workflow_node_usages_not_available_inventory()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var usedComponent = CreateWorkflowComponent("Used summary call");
        var definition = CreateWorkflowUsageStatsDefinition(usedComponent.Id);

        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(component => component.Definition, definition)
            .Add(component => component.Components,
            [
                usedComponent,
                CreateWorkflowComponent("Unused research call"),
                CreateWorkflowComponent("Unused validation call")
            ])
            .Add(component => component.ProviderOptions, []));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Workflow usage stats target", cut.Markup, StringComparison.Ordinal);
            var stats = cut.FindAll(".cw-stage-stats .cw-stat-chip")
                .ToDictionary(
                    chip => chip.QuerySelector("span")!.TextContent.Trim(),
                    chip => chip.QuerySelector("strong")!.TextContent.Trim());

            Assert.Equal("6", stats["Nodes"]);
            Assert.Equal("5", stats["Edges"]);
            Assert.Equal("2", stats["Components"]);
            Assert.Equal("2", stats["Executors"]);
            Assert.Equal("Not validated", stats["Validation"]);
        });
    }

    [Fact]
    public async Task Workflow_canvas_preview_selects_running_node_from_progress()
    {
        var runner = new NodeProgressWorkflowTestRunner(new WorkflowNodeId("work"));
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(services =>
        {
            services.RemoveAll<IWorkflowTestRunner>();
            services.AddSingleton<IWorkflowTestRunner>(runner);
        });
        var definition = CreatePreviewProgressDefinition();

        var cut = harness.Context.Render<WorkflowCanvasEditor>(parameters => parameters
            .Add(component => component.Authorize, (_, _) => ValueTask.CompletedTask)
            .Add(component => component.Definition, definition)
            .Add(component => component.Components, [])
            .Add(component => component.ProviderOptions, []));

        await RunWorkflowCanvasPreviewAsync(cut, definition);
        await ClickWorkflowCanvasTabAsync(cut, "workflow-canvas-tab-preview");

        cut.WaitForAssertion(() =>
        {
            Assert.True(runner.HadProgressObserver);
            Assert.Contains("Succeeded", cut.Find("[data-testid='workflow-canvas-test-result']").TextContent);
            var surface = cut.FindComponent<CanvasWorkbench>().Instance.Surface;
            Assert.Equal(["work"], surface.UiState.SelectedNodeIds);
        });
    }

    [Fact]
    public async Task Workflow_canvas_reconnects_linear_route_after_delete_and_accepts_canvas_connections()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterDeterministicWorkflowLlmInvoker);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var notificationService = harness.Context.Services.GetRequiredService<NotificationService>();
        const string promptTitle = "Linear route prompt";
        var dialogHost = await PrepareFinalWorkflowPromptAsync(
            harness,
            promptTitle,
            "Keep the workflow route linear.");

        navigation.NavigateTo("/agents/workflows/new");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        await SelectWorkflowPromptFromGalleryAsync(cut, dialogHost, promptTitle);
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Gallery prompt bound", notificationService.Messages.Select(message => message.Summary));
        });
        cut.WaitForElement("[data-testid='workflow-canvas-place-component']");

        cut.WaitForAssertion(() =>
        {
            Assert.Single(
                cut.FindComponent<CanvasWorkbench>().Instance.Surface.Nodes,
                node => node.Kind == WorkflowNodeKind.LlmCall.ToString());
        });
        await SelectWorkflowPromptFromGalleryAsync(cut, dialogHost, promptTitle);
        cut.WaitForAssertion(() =>
        {
            var surface = cut.FindComponent<CanvasWorkbench>().Instance.Surface;
            Assert.Equal(CanvasWorkbenchModes.Authoring, surface.Mode);
            Assert.Equal(2, surface.Nodes.Count(node => node.Kind == WorkflowNodeKind.LlmCall.ToString()));
            Assert.Contains(surface.Links, link => link.SourceId == "start" && link.TargetId == "llm");
            Assert.Contains(surface.Links, link => link.SourceId == "llm" && link.TargetId == "llm-1");
            Assert.Contains(surface.Links, link => link.SourceId == "llm-1" && link.TargetId == "end");
        });

        var removeNode = cut.InvokeAsync(() => cut.FindComponent<CanvasWorkbench>().Instance.OnContextAction("llm", "workflow-node:remove", 0, 0));
        await dialogHost.WaitForElement("[data-testid='confirm-link-removal']").ClickAsync(new());
        await removeNode;

        cut.WaitForAssertion(() =>
        {
            var surface = cut.FindComponent<CanvasWorkbench>().Instance.Surface;
            Assert.DoesNotContain(surface.Nodes, node => node.Id == "llm");
            Assert.Contains(surface.Links, link => link.SourceId == "start" && link.TargetId == "llm-1");
            Assert.DoesNotContain(surface.Links, link => link.SourceId == "llm" || link.TargetId == "llm");
        });

        var deleteRequest = new CanvasWorkbenchContextActionRequest(
            NodeId: "llm-1",
            ActionId: "delete-link",
            X: 0,
            Y: 0,
            TargetKind: "link",
            LinkSourceId: "start",
            LinkTargetId: "llm-1",
            LinkKind: "Always",
            LinkSourcePortId: "workflow:output",
            LinkTargetPortId: "workflow:input");
        var removeEdge = cut.InvokeAsync(() => cut.FindComponent<CanvasWorkbench>().Instance.OnContextActionRequest(SerializationPersistencePack.Serialize(deleteRequest)));
        await dialogHost.WaitForElement("[data-testid='confirm-link-removal']").ClickAsync(new());
        await removeEdge;

        cut.WaitForAssertion(() =>
        {
            Assert.DoesNotContain(
                cut.FindComponent<CanvasWorkbench>().Instance.Surface.Links,
                link => link.SourceId == "start" && link.TargetId == "llm-1");
        });

        var createRequest = deleteRequest with
        {
            ActionId = "connection:create"
        };
        await cut.InvokeAsync(() => cut.FindComponent<CanvasWorkbench>().Instance.OnContextActionRequest(SerializationPersistencePack.Serialize(createRequest)));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains(
                cut.FindComponent<CanvasWorkbench>().Instance.Surface.Links,
                link => link.SourceId == "start" && link.TargetId == "llm-1");
        });

        cut.Find("[data-testid='workflow-canvas-validate']").Click();
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow canvas valid");
            Assert.DoesNotContain("workflow-canvas-validation-issue", cut.Markup);
        });
    }

    [Fact]
    public async Task Workflow_canvas_authors_typed_predicate_route_metadata()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterDeterministicWorkflowLlmInvoker);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var notificationService = harness.Context.Services.GetRequiredService<NotificationService>();
        const string promptTitle = "Predicate route prompt";
        var dialogHost = await PrepareFinalWorkflowPromptAsync(
            harness,
            promptTitle,
            "Route high-value invoices with a typed predicate.");

        navigation.NavigateTo("/agents/workflows/new");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflow-canvas-editor']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        await SelectWorkflowPromptFromGalleryAsync(cut, dialogHost, promptTitle);
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Gallery prompt bound", notificationService.Messages.Select(message => message.Summary));
        });
        await ClickWorkflowCanvasTabAsync(cut, "workflow-canvas-tab-routes");
        cut.WaitForElement("[data-testid='workflow-canvas-edit-edge']");

        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-edit-edge']").Click());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-edge-route-kind']").Change(WorkflowRouteKind.Predicate.ToString()));
        cut.WaitForElement("[data-testid='workflow-canvas-edge-route-json-path']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-edge-route-label']").Change("High value"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-edge-route-json-path']").Change("$.invoice.total"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-edge-route-operator']").Change(WorkflowRouteOperator.GreaterThanOrEqual.ToString()));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-edge-route-value-kind']").Change(WorkflowRouteValueKind.Number.ToString()));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-edge-route-expected-value']").Change("5000"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-add-edge']").Click());

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("High value", cut.Find("[data-testid='workflow-canvas-edge-route-summary']").TextContent);
            Assert.Contains("$.invoice.total", cut.Find("[data-testid='workflow-canvas-edge-route-summary']").TextContent);
        });

        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-validate']").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(notificationService.Messages, message => message.Summary == "Workflow canvas valid");
            Assert.DoesNotContain("workflow-canvas-validation-issue", cut.Markup);
        });
    }

    [Fact]
    public async Task Workflow_canvas_decision_context_action_adds_and_edits_routes_in_node_dialog()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterDeterministicWorkflowLlmInvoker);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/agents/workflows/new");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflow-canvas-editor']");

        var request = new CanvasWorkbenchCreateActionRequest(
            "workflow-decision:create:Switch",
            SourceNodeId: "start",
            X: 420,
            Y: 220,
            ParentNodeId: "start",
            Title: "SWITCH",
            Subtitle: string.Empty,
            Notes: "Route by workflow category.",
            PlacementKind: "child",
            CreateMode: "dialog",
            ObjectSubtype: "Switch",
            UploadedFile: null,
            InputValues:
            [
                new CanvasWorkbenchInputValue { Key = "jsonPath", Value = "$.route" },
                new CanvasWorkbenchInputValue { Key = "caseValues", Value = "alpha, beta" },
                new CanvasWorkbenchInputValue { Key = "defaultLabel", Value = "DEFAULT" }
            ]);

        await cut.InvokeAsync(() => cut.FindComponent<CanvasWorkbench>().Instance.OnCreateAction(SerializationPersistencePack.Serialize(request)));

        cut.WaitForAssertion(() =>
        {
            var switchNode = cut.FindComponent<CanvasWorkbench>().Instance.Surface.Nodes.Single(node => node.Title == "SWITCH");
            Assert.Contains(switchNode.ContextActions, action =>
                action.Children.Any(child => child.ActionId == "workflow-decision:add-route"));
        });

        var nodeId = cut.FindComponent<CanvasWorkbench>().Instance.Surface.Nodes.Single(node => node.Title == "SWITCH").Id;
        await cut.InvokeAsync(() => cut.FindComponent<CanvasWorkbench>().Instance.OnContextAction(nodeId, "workflow-decision:add-route", 0, 0));

        cut.WaitForElement("[data-testid='workflow-canvas-decision-route-editor']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-decision-route-label']").ChangeAsync(new ChangeEventArgs { Value = "Case Gamma" }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-decision-route-expected-value']").ChangeAsync(new ChangeEventArgs { Value = "gamma" }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-decision-save-route']").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() =>
        {
            var surface = cut.FindComponent<CanvasWorkbench>().Instance.Surface;
            Assert.Contains(surface.Links, link => link.Label == "Case Gamma");
            Assert.Contains(surface.Nodes, node => node.Title == "Case Gamma");
            Assert.Contains("4 route(s)", cut.Markup);
        });

        await cut.InvokeAsync(() => cut.FindAll("[data-testid='workflow-canvas-decision-edit-route']").First().ClickAsync(new MouseEventArgs()));
        cut.WaitForElement("[data-testid='workflow-canvas-decision-route-editor']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-decision-route-label']").ChangeAsync(new ChangeEventArgs { Value = "Case Alpha Updated" }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-decision-save-route']").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains(cut.FindComponent<CanvasWorkbench>().Instance.Surface.Links, link => link.Label == "Case Alpha Updated");
            Assert.Contains("Case Alpha Updated", cut.Markup);
        });
    }

    [Fact]
    public async Task Workflow_example_seed_creates_production_examples_when_enabled()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), $"workflow-example-seed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workspaceRoot);
        var store = new InMemoryWorkflowCatalogStore();
        var catalogService = new InMemoryWorkflowCatalogService(store, new WorkflowDefinitionValidator());
        var templatePack = new WorkflowTemplatePackLoader().Load();
        var physicalPathPolicyFactory = new PhysicalFileSystemPathPolicyFactory();
        var seeder = new WorkflowExampleCatalogSeedService(
            catalogService,
            catalogService,
            catalogService,
            new WorkspaceFileService(workspaceRoot, physicalPathPolicyFactory),
            new WorkspacePathResolutionService(workspaceRoot, physicalPathPolicyFactory),
            new ClosedXmlSpreadsheetDocumentService(),
            Options.Create(new WorkflowExampleCatalogSeedOptions
            {
                Enabled = true,
                SeedSampleWorkspaceFiles = true
            }),
            NullLogger<WorkflowExampleCatalogSeedService>.Instance);

        try
        {
            await seeder.EnsureSeededAsync();
        }
        finally
        {
            if (Directory.Exists(workspaceRoot))
            {
                Directory.Delete(workspaceRoot, recursive: true);
            }
        }

        var definitions = await catalogService.ListDefinitionsAsync();
        var examples = definitions
            .Where(item => item.Name.StartsWith("Example:", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(templatePack.Workflows.Count, examples.Length);

        var components = await catalogService.ListComponentsAsync();
        Assert.Equal(templatePack.Workflows.Count, components.Count(component => component.Name.StartsWith("Example LLM:", StringComparison.Ordinal)));
        foreach (var example in examples)
        {
            var detail = await catalogService.GetDefinitionAsync(example.Id);
            Assert.NotNull(detail);
            Assert.True(detail!.Validation.Succeeded, string.Join("; ", detail.Validation.Issues.Select(issue => issue.Message)));
        }

        var invoice = Assert.Single(examples, item => item.Name == "Example: Invoice Workbook Risk Switch");
        var invoiceDetail = await catalogService.GetDefinitionAsync(invoice.Id);
        Assert.NotNull(invoiceDetail);
        Assert.True(invoiceDetail!.Validation.Succeeded);
        Assert.Contains(invoiceDetail.Definition.Graph.Edges, edge => edge.Routing.Kind == WorkflowRouteKind.SwitchDefault);

        var fanOut = Assert.Single(examples, item => item.Name == "Example: Pipeline Workbook Fan-out");
        var fanOutDetail = await catalogService.GetDefinitionAsync(fanOut.Id);
        Assert.NotNull(fanOutDetail);
        Assert.True(fanOutDetail!.Validation.Succeeded);
        Assert.Contains(fanOutDetail.Definition.Graph.Edges, edge => edge.Routing.Kind == WorkflowRouteKind.FanOutSelector);

        var internet = Assert.Single(examples, item => item.Name == "Example: Internet Research Capture");
        var internetDetail = await catalogService.GetDefinitionAsync(internet.Id);
        Assert.NotNull(internetDetail);
        Assert.True(internetDetail!.Validation.Succeeded);
        Assert.Contains(internetDetail.Definition.Graph.Nodes, node =>
            node.Settings.ExecutorId == WorkflowExecutorIds.HttpFetch &&
            node.Settings.ExecutorSettingsJson.Contains("urlJsonPath", StringComparison.Ordinal));

        var folderReport = Assert.Single(examples, item => item.Name == "Example: Local Folder Summary Markdown Report");
        var folderReportDetail = await catalogService.GetDefinitionAsync(folderReport.Id);
        Assert.NotNull(folderReportDetail);
        Assert.True(folderReportDetail!.Validation.Succeeded);
        Assert.Contains(folderReportDetail.Definition.Graph.Nodes, node => node.Settings.ExecutorId == WorkflowExecutorIds.MarkdownRender);

        var taskTransform = Assert.Single(examples, item => item.Name == "Example: JSON Transform Project Task Creation");
        var taskTransformDetail = await catalogService.GetDefinitionAsync(taskTransform.Id);
        Assert.NotNull(taskTransformDetail);
        Assert.True(taskTransformDetail!.Validation.Succeeded);
        Assert.Contains(taskTransformDetail.Definition.Graph.Nodes, node => node.Settings.ExecutorId == WorkflowExecutorIds.JsonTransform);
    }

    [Fact]
    public async Task Workflow_example_seed_preserves_non_managed_definitions_with_template_names()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), $"workflow-example-seed-preserve-{Guid.NewGuid():N}");
        var store = new InMemoryWorkflowCatalogStore();
        var catalogService = new InMemoryWorkflowCatalogService(store, new WorkflowDefinitionValidator());
        var templatePack = new WorkflowTemplatePackLoader().Load();
        var template = templatePack.Workflows[0];
        var component = await catalogService.SaveComponentAsync(new LlmCallComponentSaveRequest(
            Id: null,
            Name: "User component",
            ProviderProfileId: null,
            Model: "gpt-5-mini",
            WorkflowModality.Text,
            new WorkflowModelSettings(0.2, 256, RequireJsonOutput: false, ResponseFormatJsonSchema: string.Empty),
            "User-owned workflow component.",
            WorkflowValueShape.Text,
            WorkflowValueShape.Text,
            AgentPermissionsPolicy.Default));
        var userDescription = "User-owned workflow. No managed seed marker.";
        var userDefinition = await catalogService.SaveDefinitionAsync(new WorkflowDefinitionSaveRequest(
            Id: null,
            ExpectedVersionId: null,
            Name: $"{templatePack.Manifest.DefinitionNamePrefix}{template.Name}",
            Description: userDescription,
            WorkflowLifecycleStatus.Active,
            CreateStarterGraph(component.Id),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false)));
        var physicalPathPolicyFactory = new PhysicalFileSystemPathPolicyFactory();
        var seeder = new WorkflowExampleCatalogSeedService(
            catalogService,
            catalogService,
            catalogService,
            new WorkspaceFileService(workspaceRoot, physicalPathPolicyFactory),
            new WorkspacePathResolutionService(workspaceRoot, physicalPathPolicyFactory),
            new ClosedXmlSpreadsheetDocumentService(),
            Options.Create(new WorkflowExampleCatalogSeedOptions
            {
                Enabled = true,
                SeedSampleWorkspaceFiles = false
            }),
            NullLogger<WorkflowExampleCatalogSeedService>.Instance);

        try
        {
            await seeder.EnsureSeededAsync();
        }
        finally
        {
            if (Directory.Exists(workspaceRoot))
            {
                Directory.Delete(workspaceRoot, recursive: true);
            }
        }

        var preserved = await catalogService.GetDefinitionAsync(userDefinition.Id);
        var definitions = await catalogService.ListDefinitionsAsync();

        Assert.NotNull(preserved);
        Assert.Equal(userDescription, preserved!.Definition.Description);
        Assert.DoesNotContain(templatePack.Manifest.SeedMarker, preserved.Definition.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(templatePack.Workflows.Count, definitions.Count(item => item.Name.StartsWith("Example:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Workflow_history_paginates_runs_and_events_and_moves_full_payload_to_detail_dialog()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterDeterministicWorkflowLlmInvoker);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var runStore = harness.Context.Services.GetRequiredService<IWorkflowRunStore>();
        var definition = await CreateHistoryDefinitionAsync(catalogService);
        var newestRunId = new WorkflowRunId(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"));
        var now = DateTimeOffset.UtcNow;

        for (var index = 0; index < 12; index++)
        {
            var runId = index == 0
                ? newestRunId
                : new WorkflowRunId(Guid.Parse($"00000000-0000-0000-0000-{index:x12}"));
            await runStore.SaveRunAsync(new WorkflowRunSnapshot(
                runId,
                definition.Id,
                definition.VersionId,
                WorkflowRunState.Completed,
                WorkflowRuntimeBackendKind.InProcess,
                $"history-run-{index}",
                $"History run {index} completed with compact card coverage.",
                now.AddMinutes(-index),
                now.AddMinutes(-index)));
        }

        var hiddenTail = "UNIQUE_FULL_EVENT_TAIL";
        for (var index = 0; index < 11; index++)
        {
            var message = index == 0
                ? $"Executor completed with a long payload summary {new string('x', 180)} {hiddenTail}"
                : $"Executor event {index}";
            await runStore.SaveEventAsync(new WorkflowEventRecord(
                Guid.Parse($"00000000-0000-0000-0000-{index + 1:x12}"),
                newestRunId,
                index == 0 ? WorkflowEventKind.Output : index % 2 == 0 ? WorkflowEventKind.ExecutorCompleted : WorkflowEventKind.SuperStep,
                new WorkflowNodeId("history-node"),
                message,
                $"{{\"index\":{index},\"marker\":\"payload-{index}\"}}",
                now.AddSeconds(index)));
        }

        navigation.NavigateTo($"/agents/workflows/{definition.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-tab-history']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-tab-history']").ClickAsync());

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(8, cut.FindAll("[data-testid='workflows-run-item']").Count);
            Assert.Equal(8, cut.FindAll("[data-testid='workflows-run-event']").Count);
            Assert.Contains("Page 1 of 2 - 12 runs", cut.Find("[data-testid='workflows-run-pager']").TextContent);
            Assert.Contains("Page 1 of 2 - 11 events", cut.Find("[data-testid='workflows-event-pager']").TextContent);
            Assert.DoesNotContain(hiddenTail, cut.Markup);
        });

        await cut.InvokeAsync(() => cut.FindAll("[data-testid='workflows-event-detail']").First().ClickAsync());

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("workflows-event-detail-dialog", cut.Markup);
            Assert.Contains(hiddenTail, cut.Markup);
            Assert.Contains("payload-0", cut.Markup);
        });

        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-event-detail-dialog'] button[aria-label='Close']").ClickAsync());
        await cut.InvokeAsync(() => cut.FindAll("[data-testid='workflows-run-detail']").First().ClickAsync());

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("workflows-run-detail-dialog", cut.Markup);
            Assert.Contains("history-run-0", cut.Markup);
        });

        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-run-page-next']").ClickAsync());

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Page 2 of 2 - 12 runs", cut.Find("[data-testid='workflows-run-pager']").TextContent);
            Assert.Equal(4, cut.FindAll("[data-testid='workflows-run-item']").Count);
        });
    }

    [Fact]
    public async Task Workflow_history_displays_typed_failure_diagnostic_without_raw_message()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterDeterministicWorkflowLlmInvoker);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var catalogService = harness.Context.Services.GetRequiredService<IWorkflowCatalogService>();
        var runStore = harness.Context.Services.GetRequiredService<IWorkflowRunStore>();
        var definition = await CreateHistoryDefinitionAsync(catalogService);
        var runId = WorkflowRunId.New();
        var now = DateTimeOffset.UtcNow;
        var diagnostic = new WorkflowFailureDiagnosticEnvelope(
            WorkflowFailureKind.Executor,
            WorkflowFailureRetryability.RetryableAfterRepair,
            "Executor settings are invalid.",
            "Fix the executor settings JSON for node 'store-project'.",
            "Executor settings parse failure: token=[REDACTED]",
            "corr-workflows-page",
            definition.Id,
            definition.VersionId,
            runId,
            new WorkflowNodeId("store-project"),
            WorkflowExecutorIds.ProjectStructure,
            WorkflowFailureSourceContext.ForExecutor(WorkflowExecutorIds.ProjectStructure),
            now);
        var payloadJson = WorkflowEventPayloads.Serialize(
            WorkflowEventPayloadSource.Runtime,
            "WorkflowExecutorFailed",
            nodeId: new WorkflowNodeId("store-project"),
            executorId: WorkflowExecutorIds.ProjectStructure,
            inlineJson: WorkflowRuntimeFailureDiagnosticMapper.Serialize(diagnostic));

        await runStore.SaveRunAsync(new WorkflowRunSnapshot(
            runId,
            definition.Id,
            definition.VersionId,
            WorkflowRunState.Failed,
            WorkflowRuntimeBackendKind.InProcess,
            "failure-history-run",
            "Workflow executor failed with token=raw-token-value.",
            now,
            now));
        await runStore.SaveEventAsync(new WorkflowEventRecord(
            Guid.NewGuid(),
            runId,
            WorkflowEventKind.ExecutorFailed,
            new WorkflowNodeId("store-project"),
            "Workflow executor failed with token=raw-token-value.",
            payloadJson,
            now));

        navigation.NavigateTo($"/agents/workflows/{definition.Id.Value:D}");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflows-tab-history']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-tab-history']").ClickAsync());

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Fix the executor settings JSON", cut.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("raw-token-value", cut.Markup, StringComparison.Ordinal);
        });

        await cut.Find("[data-testid='workflows-event-detail']").ClickAsync();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("workflows-event-detail-dialog", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Executor settings parse failure: token=[REDACTED]", cut.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("raw-token-value", cut.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Workflow_canvas_preserves_maximized_state_when_selection_changes()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync(RegisterDeterministicWorkflowLlmInvoker);
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/agents/workflows/new");
        var cut = harness.Context.Render<WorkflowsPage>();

        cut.WaitForElement("[data-testid='workflow-canvas-editor']");

        FindButtonByTitle(cut, "Maximize canvas").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.True(cut.FindComponent<CanvasWorkbench>().Instance.Surface.UiState.IsMaximized);
        });

        var workbench = cut.FindComponent<CanvasWorkbench>().Instance;
        var committed = workbench.Surface.UiState.ToJson();
        await cut.InvokeAsync(() => workbench.OnSelectionChanged("end", "[\"end\"]", 1));

        // The first callback must not push a partial state back into the open context menu.
        Assert.Equal(committed, workbench.Surface.UiState.ToJson());
        var state = CanvasWorkbenchUiState.Parse(committed);
        state.SelectedNodeIds = ["end"];
        await cut.InvokeAsync(() => workbench.OnStateChanged(state.ToJson(), 1));

        cut.WaitForAssertion(() =>
        {
            var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
            Assert.True(canvas.Surface.UiState.IsMaximized);
            Assert.Equal(new[] { "end" }, canvas.Surface.UiState.SelectedNodeIds);
        });
    }

    [Fact]
    public async Task Agents_shell_exposes_workflows_page_navigation()
    {
        await using var harness = await CreateAuthorizedWorkflowHarnessAsync();
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("/agents");
        var cut = harness.Context.Render<AgentsHomePage>();
        cut.WaitForDashboardLoaded();

        cut.WaitForElement("[data-testid='agents-shell-open-workflows']");
        cut.WaitForAssertion(() =>
        {
            Assert.DoesNotContain("Loading canonical agent runtime", cut.Markup);
        });
        Assert.Contains("Open workflows", cut.Markup, StringComparison.Ordinal);
        await cut.Find("[data-testid='agents-shell-open-workflows']").ClickAsync();

        Assert.EndsWith("/agents/workflows", navigation.Uri, StringComparison.Ordinal);
    }

    private static void RegisterDeterministicWorkflowLlmInvoker(IServiceCollection services)
    {
        services.RemoveAll<IWorkflowLlmComponentInvoker>();
        services.AddScoped<IWorkflowLlmComponentInvoker, DeterministicWorkflowLlmComponentInvoker>();
    }

    private sealed class WorkflowCatalogReadCounter {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public void Count() => Interlocked.Increment(ref calls);
    }

    private sealed class CountingWorkflowCatalogSearch(IWorkflowCatalogSearchService inner, WorkflowCatalogReadCounter counter) : IWorkflowCatalogSearchService {
        public Task<WorkflowCatalogSearchPage> SearchDefinitionsAsync(WorkflowCatalogSearchQuery query, CancellationToken cancellationToken = default) {
            counter.Count();
            return inner.SearchDefinitionsAsync(query, cancellationToken);
        }
    }

    private static void RegisterCountingWorkflowComponentLibrary(IServiceCollection services)
    {
        services.AddSingleton<WorkflowComponentLibraryCallCounter>();
        services.RemoveAll<IWorkflowComponentLibraryService>();
        services.AddScoped<IWorkflowComponentLibraryService>(serviceProvider => new CountingWorkflowComponentLibraryService(
            serviceProvider.GetRequiredService<PersistentWorkflowCatalogService>(),
            serviceProvider.GetRequiredService<WorkflowComponentLibraryCallCounter>()));
    }

    private static void RegisterRacingWorkflowCatalog(IServiceCollection services)
    {
        services.RemoveAll<IWorkflowCatalogService>();
        services.AddScoped<RacingWorkflowCatalogService>();
        services.AddScoped<IWorkflowCatalogService>(serviceProvider =>
            serviceProvider.GetRequiredService<RacingWorkflowCatalogService>());
    }

    private static void RegisterCountingWorkflowRunStore(IServiceCollection services)
    {
        services.AddSingleton<WorkflowRunStoreCallCounter>();
        services.RemoveAll<IWorkflowRunStore>();
        services.RemoveAll<IWorkflowArtifactStore>();
        services.RemoveAll<IWorkflowExternalRequestStore>();
        services.RemoveAll<IWorkflowCheckpointStore>();
        services.AddSingleton<CountingWorkflowRunStore>();
        services.AddSingleton<IWorkflowRunStore>(serviceProvider => serviceProvider.GetRequiredService<CountingWorkflowRunStore>());
        services.AddSingleton<IWorkflowArtifactStore>(serviceProvider => serviceProvider.GetRequiredService<CountingWorkflowRunStore>());
        services.AddSingleton<IWorkflowExternalRequestStore>(serviceProvider => serviceProvider.GetRequiredService<CountingWorkflowRunStore>());
        services.AddSingleton<IWorkflowCheckpointStore>(serviceProvider => serviceProvider.GetRequiredService<CountingWorkflowRunStore>());
    }

    private static Task<ComponentTestHarness> CreateAuthorizedWorkflowHarnessAsync(
        Action<IServiceCollection>? configureServices = null,
        TestHarnessOptions? options = null) {
        return ComponentTestHarness.CreateAsync(services => {
            services.AddSingleton<IPromptGalleryUiAccess, PromptGalleryUiTestAccess>();
            services.AddSingleton<IEditingUiAccess, EditingUiTestAccess>();
            configureServices?.Invoke(services);
        }, options);
    }

    internal static Task<ComponentTestHarness> CreateInMemoryWorkflowHarnessAsync(
        CanDoItAllTestEnvironment environment,
        Action<IServiceCollection>? configureServices = null)
    {
        var profile = environment.CreateInMemoryProfile("primary", databaseName: Guid.NewGuid().ToString("N"));
        return CreateAuthorizedWorkflowHarnessAsync(configureServices, new TestHarnessOptions
        {
            TestEnvironment = environment,
            ActiveProfile = profile,
            SchemaModules = TestSchemaBootstrapModules.Default
        });
    }

    private static async Task<IRenderedComponent<DialogHost>> PrepareFinalWorkflowPromptAsync(
        ComponentTestHarness harness,
        string title,
        string content)
    {
        var promptGallery = harness.Context.Services.GetRequiredService<IPromptGalleryService>();
        var saveResult = await promptGallery.SaveDraftAsync(new PromptGalleryDraft(
            Id: null,
            ProjectId: null,
            CollectionId: null,
            title,
            "Canonical prompt for a workflow canvas component test.",
            PromptGalleryItemKind.FullPrompt,
            "workflow",
            content,
            Tags: ["workflow"],
            SupportedConsumers: [PromptGalleryConsumer.Workflow]));
        Assert.True(saveResult.IsSuccess);
        var saveReceipt = saveResult.Value;
        var versionResult = await promptGallery.CreateVersionAsync(
            saveReceipt.PromptArtifactId,
            new PromptVersionCreateRequest(
                "Workflow canvas test fixture",
                saveReceipt.UpdatedAtUtc));
        Assert.True(
            versionResult.IsSuccess,
            string.Join(" ", versionResult.Errors.Select(error => $"{error.Code}: {error.Message}")));
        return harness.Context.Render<DialogHost>();
    }

    private static async Task SelectWorkflowPromptFromGalleryAsync(
        IRenderedComponent<IComponent> workflow,
        IRenderedComponent<IComponent> dialogHost,
        string promptTitle)
    {
        workflow.WaitForElement("[data-testid='workflow-canvas-components-window'] [data-testid='prompt-gallery-picker-button']:not([disabled])");
        await workflow.InvokeAsync(() => workflow.Find(
            "[data-testid='workflow-canvas-components-window'] [data-testid='prompt-gallery-picker-button']").ClickAsync());
        dialogHost.WaitForElement("[data-testid='prompt-gallery-picker-dialog']");
        await dialogHost.InvokeAsync(() => dialogHost.Find("[data-testid='prompt-gallery-search']")
            .InputAsync(new ChangeEventArgs { Value = promptTitle }));
        dialogHost.WaitForAssertion(() =>
        {
            Assert.Contains(promptTitle, dialogHost.Markup, StringComparison.Ordinal);
            Assert.Single(dialogHost.FindAll("[data-testid='prompt-gallery-select']"));
        });
        await dialogHost.InvokeAsync(() => dialogHost.Find("[data-testid='prompt-gallery-select']").ClickAsync());
    }

    private static async Task OpenTemplatePreviewAsync(IRenderedComponent<IComponent> cut, string templateName)
    {
        cut.WaitForElement("[data-testid='workflows-tab-workflows']");
        await cut.Find("[data-testid='workflows-tab-workflows']").ClickAsync();
        await cut.WaitForElement("[data-testid='workflows-open-template-catalogue']").ClickAsync();
        cut.WaitForElement("[data-testid='workflows-template-catalogue-dialog']");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains(
                cut.FindAll("[data-testid='workflows-template-catalogue-item']"),
                item => item.TextContent.Contains(templateName, StringComparison.Ordinal));
        });

        var templateItem = cut.FindAll("[data-testid='workflows-template-catalogue-item']")
            .First(item => item.TextContent.Contains(templateName, StringComparison.Ordinal));
        var preview = Assert.Single(templateItem.QuerySelectorAll("[data-testid='workflows-template-preview']"));
        await preview.ClickAsync();
    }

    private static async Task SaveTemplateDraftAsync(
        IWorkflowCatalogService catalogService,
        IWorkflowComponentLibraryService componentLibrary,
        WorkflowTemplatePack templatePack,
        WorkflowTemplateDefinition template,
        string name)
    {
        var component = await componentLibrary.SaveComponentAsync(new LlmCallComponentSaveRequest(
            Id: null,
            Name: $"Test LLM: {name}",
            ProviderProfileId: null,
            Model: ManagedSeedProviderFallbacks.OpenAiDefaultModel,
            WorkflowModality.Text,
            templatePack.CreateModelSettings(),
            templatePack.CreateComponentInstructions(template),
            templatePack.JsonShape,
            templatePack.JsonShape,
            AgentPermissionsPolicy.Default));
        await catalogService.SaveDefinitionAsync(new WorkflowDefinitionSaveRequest(
            Id: null,
            ExpectedVersionId: null,
            Name: name,
            Description: template.Description,
            Status: WorkflowLifecycleStatus.Draft,
            Graph: templatePack.CreateGraph(template, component.Id),
            RuntimePolicy: templatePack.RuntimePolicy)
        {
            InputParameters = templatePack.CreateInputParameters(template)
        });
    }

    private static IElement FindButtonByTitle(IRenderedComponent<IComponent> cut, string title)
        => cut.FindAll("button")
            .First(button => button.GetAttribute("title")?.Contains(title, StringComparison.Ordinal) == true);

    private static Task InvokeSelectDefinitionAsync(WorkflowsPage page, WorkflowId definitionId)
    {
        var method = typeof(WorkflowsPage).GetMethod(
            "SelectDefinitionAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return Assert.IsAssignableFrom<Task>(method?.Invoke(page, [definitionId]));
    }

    private static Task InvokeLoadRunsPageAsync(WorkflowsPage page, WorkflowId definitionId)
    {
        var method = typeof(WorkflowsPage).GetMethod(
            "LoadRunsPageAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return Assert.IsAssignableFrom<Task>(method?.Invoke(page, [definitionId, 0, null, null]));
    }

    private static Task InvokeSelectRunAsync(WorkflowsPage page, WorkflowRunId runId)
    {
        var method = typeof(WorkflowsPage).GetMethod(
            "SelectRunAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return Assert.IsAssignableFrom<Task>(method?.Invoke(page, [runId, true, null, null, null]));
    }

    private static WorkflowDefinition? ReadSelectedDefinition(WorkflowsPage page)
    {
        var field = typeof(WorkflowsPage).GetField(
            "selectedDefinition",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return Assert.IsType<WorkflowDefinition>(field?.GetValue(page));
    }

    private static WorkflowDefinition? ReadSelectedDefinitionOrNull(WorkflowsPage page)
    {
        var field = typeof(WorkflowsPage).GetField(
            "selectedDefinition",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return field?.GetValue(page) as WorkflowDefinition;
    }

    private static WorkflowRunSnapshot? ReadSelectedRun(WorkflowsPage page)
    {
        var field = typeof(WorkflowsPage).GetField(
            "selectedRun",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return Assert.IsType<WorkflowRunSnapshot>(field?.GetValue(page));
    }

    private static WorkflowRunSnapshot? ReadSelectedRunOrNull(WorkflowsPage page)
    {
        var field = typeof(WorkflowsPage).GetField(
            "selectedRun",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return field?.GetValue(page) as WorkflowRunSnapshot;
    }

    private static IReadOnlyList<WorkflowRunSnapshot> ReadRuns(WorkflowsPage page)
    {
        var field = typeof(WorkflowsPage).GetField(
            "runs",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return Assert.IsAssignableFrom<IReadOnlyList<WorkflowRunSnapshot>>(field?.GetValue(page));
    }

    private static AgentChatContextAccessState ReadAgentChatAccessState(WorkflowsPage page)
    {
        var property = typeof(WorkflowsPage).GetProperty(
            "AgentChatAccessState",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return Assert.IsType<AgentChatContextAccessState>(property?.GetValue(page));
    }

    private static AgentChatContextSurface ReadAgentChatSurface(WorkflowsPage page)
    {
        var property = typeof(WorkflowsPage).GetProperty(
            "AgentChatSurface",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return Assert.IsType<AgentChatContextSurface>(property?.GetValue(page));
    }

    private static WorkflowRunSnapshot CreateRun(
        WorkflowDefinition definition,
        string backendRunId,
        DateTimeOffset createdAtUtc)
        => new(
            WorkflowRunId.New(),
            definition.Id,
            definition.VersionId,
            WorkflowRunState.Completed,
            WorkflowRuntimeBackendKind.InProcess,
            backendRunId,
            $"{backendRunId} completed.",
            createdAtUtc,
            createdAtUtc);

    private static async Task RunWorkflowCanvasPreviewAsync(
        IRenderedComponent<WorkflowCanvasEditor> cut,
        WorkflowDefinition definition) {
        await OpenWorkflowSettingsAsync(cut);
        cut.WaitForAssertion(() => Assert.Equal(
            definition.Name,
            cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value")));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-run-preview']").ClickAsync());
    }

    private static async Task OpenWorkflowSettingsAsync(IRenderedComponent<IComponent> cut) {
        const string selector = "[data-testid='workflow-canvas-toggle-inspector']";
        cut.WaitForElement(selector);
        await cut.InvokeAsync(() => {
            var toggle = cut.Find(selector);
            return toggle.GetAttribute("aria-pressed") == "false" ? toggle.ClickAsync() : Task.CompletedTask;
        });
    }

    private static async Task ClickWorkflowCanvasTabAsync(IRenderedComponent<IComponent> cut, string testId) {
        await OpenWorkflowSettingsAsync(cut);
        await cut.InvokeAsync(() => {
            var tab = cut.Find($"[data-testid='{testId}']");
            var button = tab.LocalName == "button" ? tab : tab.QuerySelector("button") ?? tab.QuerySelector("[role='tab']")
                ?? throw new InvalidOperationException($"Workflow canvas tab '{testId}' did not render a clickable tab element.");
            return button.ClickAsync();
        });
    }

    private static async Task SelectWorkflowCanvasNodeAsync(IRenderedComponent<IComponent> cut, string nodeName) {
        if (cut.FindAll("[data-testid='workflow-canvas-selection-window']").Count == 0) {
            const string toggle = "[data-testid='workflow-canvas-toggle-selection']";
            cut.WaitForElement(toggle);
            await cut.InvokeAsync(() => cut.Find(toggle).ClickAsync());
        }
        const string nodes = "[data-testid='workflow-canvas-select-node']";
        cut.WaitForAssertion(() => Assert.Contains(
            cut.FindAll(nodes),
            item => item.TextContent.Contains(nodeName, StringComparison.Ordinal)));
        await cut.InvokeAsync(() => cut.FindAll(nodes)
            .Single(item => item.TextContent.Contains(nodeName, StringComparison.Ordinal))
            .ClickAsync());
    }

    private static async Task<IElement> OpenWorkflowToolboxAsync(IRenderedComponent<IComponent> cut) {
        const string searchSelector = "input[placeholder='Search nodes, executors, files, HTTP, spreadsheets']";
        Assert.Empty(cut.FindAll("[data-testid='workflow-canvas-toolbox-window']"));
        await cut.WaitForElement("[data-testid='workflow-canvas-toggle-toolbox']").ClickAsync();
        return cut.WaitForElement(searchSelector);
    }

    private static void AssertNoWorkflowPageError(IRenderedComponent<IComponent> cut)
    {
        var errors = cut.FindAll("[data-testid='workflows-error']");
        Assert.True(errors.Count == 0, string.Join(" | ", errors.Select(error => error.TextContent.Trim())));
    }

    private static WorkflowDefinition CreateCanvasLoadDefinition(
        WorkflowId workflowId,
        WorkflowVersionId versionId,
        string name,
        bool includeWorkNode,
        DateTimeOffset timestamp)
    {
        var start = new WorkflowNodeId("start");
        var work = new WorkflowNodeId("work");
        var end = new WorkflowNodeId("end");
        var graph = includeWorkNode
            ? new WorkflowGraph(
                start,
                [
                    CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                    CreateHistoryNode(work, WorkflowNodeKind.StrictLogic, inputShape: WorkflowValueShape.Text, resultShape: WorkflowValueShape.Text),
                    CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
                ],
                [
                    new WorkflowEdge(
                        new WorkflowEdgeId("start-to-work"),
                        start,
                        SourcePortId: null,
                        work,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty),
                    new WorkflowEdge(
                        new WorkflowEdgeId("work-to-end"),
                        work,
                        SourcePortId: null,
                        end,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty)
                ])
            : new WorkflowGraph(
                start,
                [
                    CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                    CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
                ],
                [
                    new WorkflowEdge(
                        new WorkflowEdgeId("start-to-end"),
                        start,
                        SourcePortId: null,
                        end,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty)
                ]);

        return new WorkflowDefinition(
            workflowId,
            versionId,
            name,
            "Workflow definition used to verify selected editor loading.",
            WorkflowLifecycleStatus.Active,
            graph,
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false),
            timestamp,
            timestamp);
    }

    private static Task<WorkflowDefinition> CreateCanvasLoadDefinitionAsync(IWorkflowCatalogService catalogService)
    {
        var start = new WorkflowNodeId("start");
        var work = new WorkflowNodeId("work");
        var end = new WorkflowNodeId("end");
        return catalogService.SaveDefinitionAsync(new WorkflowDefinitionSaveRequest(
            Id: null,
            ExpectedVersionId: null,
            Name: "Editor full load workflow",
            Description: "Workflow definition used to verify selected editor loading.",
            WorkflowLifecycleStatus.Active,
            new WorkflowGraph(
                start,
                [
                    CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                    CreateHistoryNode(work, WorkflowNodeKind.StrictLogic, inputShape: WorkflowValueShape.Text, resultShape: WorkflowValueShape.Text),
                    CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
                ],
                [
                    new WorkflowEdge(
                        new WorkflowEdgeId("start-to-work"),
                        start,
                        SourcePortId: null,
                        work,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty),
                    new WorkflowEdge(
                        new WorkflowEdgeId("work-to-end"),
                        work,
                        SourcePortId: null,
                        end,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty)
                ]),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false)));
    }

    internal static Task<WorkflowDefinition> CreateHistoryDefinitionAsync(IWorkflowCatalogService catalogService)
    {
        var start = new WorkflowNodeId("start");
        var end = new WorkflowNodeId("end");
        return catalogService.SaveDefinitionAsync(new WorkflowDefinitionSaveRequest(
            Id: null,
            ExpectedVersionId: null,
            Name: "Paged history workflow",
            Description: "Workflow definition used to verify bounded history paging.",
            WorkflowLifecycleStatus.Active,
            new WorkflowGraph(
                start,
                [
                    CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                    CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
                ],
                [
                    new WorkflowEdge(
                        new WorkflowEdgeId("start-to-end"),
                        start,
                        SourcePortId: null,
                        end,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty)
                ]),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false)));
    }

    private static WorkflowDefinition CreateProjectStructurePreviewDefinition()
    {
        var start = new WorkflowNodeId("start");
        var store = new WorkflowNodeId("store");
        var end = new WorkflowNodeId("end");
        var now = DateTimeOffset.UtcNow;
        return new WorkflowDefinition(
            WorkflowId.New(),
            WorkflowVersionId.New(),
            "Project structure preview target",
            "Workflow used to verify preview input prompting.",
            WorkflowLifecycleStatus.Draft,
            new WorkflowGraph(
                start,
                [
                    CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                    new WorkflowNode(
                        store,
                        WorkflowNodeKind.Executor,
                        "Store preview output",
                        [],
                        new WorkflowNodeSettings(
                            ComponentId: null,
                            AgentId: null,
                            SubworkflowId: null,
                            ExternalRequestKind: null,
                            Instructions: "Create a project asset during preview.",
                            InputShape: WorkflowValueShape.Text,
                            ResultShape: WorkflowValueShape.Text)
                        {
                            ExecutorId = WorkflowExecutorIds.ProjectStructure,
                            ExecutorSettingsJson = "{\"operation\":\"CreateAsset\",\"title\":\"Preview artifact\",\"contentFromInput\":true}"
                        }),
                    CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
                ],
                [
                    new WorkflowEdge(
                        new WorkflowEdgeId("start-to-store"),
                        start,
                        SourcePortId: null,
                        store,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty),
                    new WorkflowEdge(
                        new WorkflowEdgeId("store-to-end"),
                        store,
                        SourcePortId: null,
                        end,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty)
                ]),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false),
            now,
            now);
    }

    private static WorkflowDefinition CreatePreviewProgressDefinition()
    {
        var start = new WorkflowNodeId("start");
        var work = new WorkflowNodeId("work");
        var end = new WorkflowNodeId("end");
        var now = DateTimeOffset.UtcNow;
        return new WorkflowDefinition(
            WorkflowId.New(),
            WorkflowVersionId.New(),
            "Preview progress workflow",
            "Workflow used to verify canvas selection follows preview execution.",
            WorkflowLifecycleStatus.Draft,
            new WorkflowGraph(
                start,
                [
                    CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                    CreateHistoryNode(work, WorkflowNodeKind.StrictLogic, inputShape: WorkflowValueShape.Text, resultShape: WorkflowValueShape.Text),
                    CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
                ],
                [
                    new WorkflowEdge(
                        new WorkflowEdgeId("start-to-work"),
                        start,
                        SourcePortId: null,
                        work,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty),
                    new WorkflowEdge(
                        new WorkflowEdgeId("work-to-end"),
                        work,
                        SourcePortId: null,
                        end,
                        TargetPortId: null,
                        WorkflowEdgeKind.Direct,
                        ConditionExpression: string.Empty)
                ]),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false),
            now,
            now);
    }

    private static WorkflowDefinition CreateWorkflowUsageStatsDefinition(WorkflowComponentId componentId)
    {
        var start = new WorkflowNodeId("start");
        var firstLlm = new WorkflowNodeId("llm-a");
        var firstExecutor = new WorkflowNodeId("executor-a");
        var secondLlm = new WorkflowNodeId("llm-b");
        var secondExecutor = new WorkflowNodeId("executor-b");
        var end = new WorkflowNodeId("end");
        var now = DateTimeOffset.UtcNow;

        return new WorkflowDefinition(
            WorkflowId.New(),
            WorkflowVersionId.New(),
            "Workflow usage stats target",
            "Workflow used to verify canvas stat counts.",
            WorkflowLifecycleStatus.Draft,
            new WorkflowGraph(
                start,
                [
                    CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                    CreateLlmUsageNode(firstLlm, componentId),
                    CreateExecutorUsageNode(firstExecutor),
                    CreateLlmUsageNode(secondLlm, componentId),
                    CreateExecutorUsageNode(secondExecutor),
                    CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
                ],
                [
                    CreateWorkflowEdge("start-to-llm-a", start, firstLlm),
                    CreateWorkflowEdge("llm-a-to-executor-a", firstLlm, firstExecutor),
                    CreateWorkflowEdge("executor-a-to-llm-b", firstExecutor, secondLlm),
                    CreateWorkflowEdge("llm-b-to-executor-b", secondLlm, secondExecutor),
                    CreateWorkflowEdge("executor-b-to-end", secondExecutor, end)
                ]),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false),
            now,
            now);
    }

    private static WorkflowDefinition CreateInstructionVisibilityDefinition(WorkflowComponentId componentId)
    {
        var start = new WorkflowNodeId("start");
        var llm = new WorkflowNodeId("summarize-hobby");
        var executor = new WorkflowNodeId("http-request");
        var humanInput = new WorkflowNodeId("ask-for-hobby");
        var end = new WorkflowNodeId("end");
        var now = DateTimeOffset.UtcNow;

        return new WorkflowDefinition(
            WorkflowId.New(),
            WorkflowVersionId.New(),
            "Instruction visibility workflow",
            "Workflow used to verify node-kind-specific instruction editing.",
            WorkflowLifecycleStatus.Draft,
            new WorkflowGraph(
                start,
                [
                    CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                    new WorkflowNode(
                        llm,
                        WorkflowNodeKind.LlmCall,
                        "Summarize hobby",
                        [],
                        new WorkflowNodeSettings(
                            componentId,
                            AgentId: null,
                            SubworkflowId: null,
                            ExternalRequestKind: null,
                            Instructions: "Summarize the current hobby payload.",
                            InputShape: WorkflowValueShape.Text,
                            ResultShape: WorkflowValueShape.Text)),
                    new WorkflowNode(
                        executor,
                        WorkflowNodeKind.Executor,
                        "HTTP request",
                        [],
                        new WorkflowNodeSettings(
                            ComponentId: null,
                            AgentId: null,
                            SubworkflowId: null,
                            ExternalRequestKind: null,
                            Instructions: "This stored text is ignored by the HTTP executor.",
                            InputShape: WorkflowValueShape.Text,
                            ResultShape: WorkflowValueShape.Text)
                        {
                            ExecutorId = WorkflowExecutorIds.HttpFetch,
                            ExecutorSettingsJson = "{\"url\":\"https://example.test\"}"
                        }),
                    new WorkflowNode(
                        humanInput,
                        WorkflowNodeKind.HumanInput,
                        "Ask for hobby",
                        [],
                        new WorkflowNodeSettings(
                            ComponentId: null,
                            AgentId: null,
                            SubworkflowId: null,
                            ExternalRequestKind: WorkflowExternalRequestKind.HumanInput,
                            Instructions: "Ask the person for their main hobby.",
                            InputShape: WorkflowValueShape.Text,
                            ResultShape: WorkflowValueShape.Text)),
                    CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
                ],
                [
                    CreateWorkflowEdge("start-to-llm", start, llm),
                    CreateWorkflowEdge("llm-to-http", llm, executor),
                    CreateWorkflowEdge("http-to-human", executor, humanInput),
                    CreateWorkflowEdge("human-to-end", humanInput, end)
                ]),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false),
            now,
            now);
    }

    private static WorkflowNode CreateLlmUsageNode(WorkflowNodeId id, WorkflowComponentId componentId)
        => new(
            id,
            WorkflowNodeKind.LlmCall,
            id.Value,
            [],
            new WorkflowNodeSettings(
                componentId,
                AgentId: null,
                SubworkflowId: null,
                ExternalRequestKind: null,
                Instructions: "Summarize the current payload.",
                InputShape: WorkflowValueShape.Text,
                ResultShape: WorkflowValueShape.Text));

    private static WorkflowNode CreateExecutorUsageNode(WorkflowNodeId id)
        => new(
            id,
            WorkflowNodeKind.Executor,
            id.Value,
            [],
            new WorkflowNodeSettings(
                ComponentId: null,
                AgentId: null,
                SubworkflowId: null,
                ExternalRequestKind: null,
                Instructions: "Store the current payload.",
                InputShape: WorkflowValueShape.Text,
                ResultShape: WorkflowValueShape.Text)
            {
                ExecutorId = WorkflowExecutorIds.ProjectStructure,
                ExecutorSettingsJson = "{}"
            });

    private static WorkflowEdge CreateWorkflowEdge(
        string id,
        WorkflowNodeId sourceNodeId,
        WorkflowNodeId targetNodeId)
        => new(
            new WorkflowEdgeId(id),
            sourceNodeId,
            SourcePortId: null,
            targetNodeId,
            TargetPortId: null,
            WorkflowEdgeKind.Direct,
            ConditionExpression: string.Empty);

    private static LlmCallComponent CreateWorkflowComponent(string name)
    {
        var now = DateTimeOffset.UtcNow;

        return new LlmCallComponent(
            WorkflowComponentId.New(),
            name,
            ProviderProfileId: null,
            "gpt-5.4",
            WorkflowModality.Text,
            new WorkflowModelSettings(
                Temperature: 0.2,
                MaxOutputTokens: 800,
                RequireJsonOutput: false,
                ResponseFormatJsonSchema: string.Empty),
            "Summarize the input.",
            WorkflowValueShape.Text,
            WorkflowValueShape.Text,
            AgentPermissionsPolicy.Default,
            now,
            now);
    }

    private static WorkflowNode CreateHistoryNode(
        WorkflowNodeId id,
        WorkflowNodeKind kind,
        WorkflowValueShape? inputShape = null,
        WorkflowValueShape? resultShape = null)
        => new(
            id,
            kind,
            id.Value,
            [],
            new WorkflowNodeSettings(
                ComponentId: null,
                AgentId: null,
                SubworkflowId: null,
                ExternalRequestKind: null,
                Instructions: string.Empty,
                InputShape: inputShape ?? WorkflowValueShape.Text,
                ResultShape: resultShape ?? WorkflowValueShape.Text));

    private static WorkflowGraph CreateStarterGraph(WorkflowComponentId componentId)
    {
        var start = new WorkflowNodeId("start");
        var llm = new WorkflowNodeId("llm");
        var end = new WorkflowNodeId("end");
        return new WorkflowGraph(
            start,
            [
                CreateHistoryNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                new WorkflowNode(
                    llm,
                    WorkflowNodeKind.LlmCall,
                    "LLM",
                    [],
                    new WorkflowNodeSettings(
                        componentId,
                        AgentId: null,
                        SubworkflowId: null,
                        ExternalRequestKind: null,
                        Instructions: "Summarize.",
                        InputShape: WorkflowValueShape.Text,
                        ResultShape: WorkflowValueShape.Text)),
                CreateHistoryNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
            ],
            [
                new WorkflowEdge(
                    new WorkflowEdgeId("start-to-llm"),
                    start,
                    SourcePortId: null,
                    llm,
                    TargetPortId: null,
                    WorkflowEdgeKind.Direct,
                    ConditionExpression: string.Empty),
                new WorkflowEdge(
                    new WorkflowEdgeId("llm-to-end"),
                    llm,
                    SourcePortId: null,
                    end,
                    TargetPortId: null,
                    WorkflowEdgeKind.Direct,
                    ConditionExpression: string.Empty)
            ]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Template_unknown_acknowledgement_retains_ids_and_blocks_replay_after_reopening(bool committed) {
        await using var environment = CanDoItAllTestEnvironment.Create("workflow-template-unknown");
        await using var harness = await CreateInMemoryWorkflowHarnessAsync(environment, RegisterRacingWorkflowCatalog);
        var catalog = harness.Context.Services.GetRequiredService<RacingWorkflowCatalogService>();
        var library = harness.Context.Services.GetRequiredService<IWorkflowComponentLibraryService>();
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo("/agents/workflows");
        var cut = harness.Context.Render<WorkflowsPage>();
        const string templateName = "Local Folder Summary Markdown Report";
        await OpenTemplatePreviewAsync(cut, templateName);
        cut.WaitForElement("[data-testid='workflows-template-add-draft']:not([disabled])");
        var originalComponents = (await library.ListComponentsAsync()).Select(item => item.Id).ToHashSet();
        var originalDefinitions = (await catalog.ListDefinitionsAsync()).Count;
        var saves = catalog.SaveCalls;
        catalog.LoseSaveAcknowledgement = true;
        catalog.CommitBeforeFailure = committed;
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-template-add-draft']").ClickAsync());
        cut.WaitForAssertion(() => {
            Assert.True(cut.Find("[data-testid='workflows-template-add-draft']").HasAttribute("disabled"));
            Assert.Contains("Draft creation could not be confirmed", cut.Markup, StringComparison.Ordinal);
            Assert.Contains(catalog.LastSubmittedId!.Value.Value.ToString("D"), cut.Markup, StringComparison.Ordinal);
        });
        var retained = Assert.Single(await library.ListComponentsAsync(), item => !originalComponents.Contains(item.Id));
        Assert.Contains(retained.Id.Value.ToString("D"), cut.Markup, StringComparison.Ordinal);
        Assert.Equal(originalDefinitions + (committed ? 1 : 0), (await catalog.ListDefinitionsAsync()).Count);
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-template-preview-close']").ClickAsync());
        await cut.InvokeAsync(() => cut.FindAll("[data-testid='workflows-template-catalogue-item']")
            .First(row => row.TextContent.Contains(templateName, StringComparison.Ordinal))
            .QuerySelector("[data-testid='workflows-template-preview']")!.ClickAsync());
        cut.WaitForAssertion(() => Assert.True(cut.Find("[data-testid='workflows-template-add-draft']").HasAttribute("disabled")));
        Assert.Equal(saves + 1, catalog.SaveCalls);
        Assert.Single(await library.ListComponentsAsync(), component => !originalComponents.Contains(component.Id));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-template-preview-close']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-template-catalogue-close']").ClickAsync());
        Assert.True(cut.Find("[data-testid='workflows-create-starter']").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid='workflows-open-inspected-draft']").HasAttribute("disabled"));
        var unconfirmedId = catalog.LastSubmittedId!.Value;
        if (committed) {
            var name = (await catalog.GetDefinitionAsync(unconfirmedId))!.Definition.Name;
            await ChangeTabAsync(WorkflowTab.Catalog);
            cut.WaitForAssertion(() => Assert.Equal("true",
                cut.Find("[data-testid='workflows-tree-status-Draft']").GetAttribute("aria-expanded")));
            cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("[data-testid='workflows-catalog-item']"),
                row => row.TextContent.Contains(name, StringComparison.Ordinal)));
            await cut.InvokeAsync(() => cut.FindAll("[data-testid='workflows-catalog-item']")
                .First(row => row.TextContent.Contains(name, StringComparison.Ordinal)).ClickAsync());
            cut.WaitForAssertion(() => Assert.Equal(unconfirmedId, ReadSelectedDefinition(cut.Instance)!.Id));
        }
        if (!committed) {
            catalog.Delay(unconfirmedId);
            catalog.Fail(unconfirmedId);
            await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-inspect-unconfirmed-draft']").ClickAsync());
            Assert.Contains("remains unconfirmed", cut.Find("[data-testid='workflows-draft-inspection-error']").TextContent);
            Assert.True(cut.Find("[data-testid='workflows-open-inspected-draft']").HasAttribute("disabled"));
            catalog.ClearDelay(unconfirmedId);
        }
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-inspect-unconfirmed-draft']").ClickAsync());
        var recovery = cut.Find("[data-testid='workflows-draft-recovery']").TextContent;
        Assert.Contains(retained.Name, recovery, StringComparison.Ordinal);
        Assert.Contains("does not confirm the earlier creation", recovery, StringComparison.Ordinal);
        Assert.True(cut.Find("[data-testid='workflows-create-starter']").HasAttribute("disabled"));
        Assert.Equal(!committed, cut.Find("[data-testid='workflows-open-inspected-draft']").HasAttribute("disabled"));
        Assert.Equal(saves + 1, catalog.SaveCalls);
        if (committed) {
            var native = harness.Context.Services.GetRequiredService<PersistentWorkflowCatalogService>();
            var observed = (await native.GetDefinitionAsync(unconfirmedId))!.Definition;
            var peer = await native.SaveDefinitionAsync(new(observed.Id, observed.VersionId, "Peer revised recovered workflow",
                observed.Description, observed.Status, observed.Graph, observed.RuntimePolicy) { InputParameters = observed.InputParameters });
            await ChangeTabAsync(WorkflowTab.Dashboard);
            await cut.InvokeAsync(() => cut.Find("[data-testid='workflows-open-inspected-draft']").ClickAsync());
            cut.WaitForAssertion(() => {
                Assert.Empty(cut.FindAll("[data-testid='workflows-draft-recovery']"));
                Assert.Equal(peer.VersionId, ReadSelectedDefinition(cut.Instance)!.VersionId);
            });
            Assert.Equal(saves + 1, catalog.SaveCalls);
        } else {
            Assert.Contains("Not found", recovery, StringComparison.Ordinal);
        }

        Task ChangeTabAsync(WorkflowTab tab) => cut.InvokeAsync(() => {
            var shell = cut.FindComponent<WorkflowShellSurface>().Instance;
            return shell.Intent.InvokeAsync(new(shell.Presentation.Revision, WorkflowAction.ChangeTab, Tab: tab));
        });
    }

    private sealed class RacingWorkflowCatalogService(
        PersistentWorkflowCatalogService inner) : IWorkflowCatalogService
    {
        private readonly Dictionary<WorkflowId, PendingDefinitionRequest> pendingRequests = [];
        public bool LoseSaveAcknowledgement { get; set; }
        public bool CommitBeforeFailure { get; set; }
        public int SaveCalls { get; private set; }
        public WorkflowId? LastSubmittedId { get; private set; }

        public void Delay(params WorkflowId[] definitionIds)
        {
            foreach (var definitionId in definitionIds)
            {
                pendingRequests[definitionId] = new PendingDefinitionRequest();
            }
        }

        public Task WaitForRequestAsync(WorkflowId definitionId)
            => GetPendingRequest(definitionId).Started.Task;

        public void Complete(WorkflowId definitionId)
            => GetPendingRequest(definitionId).Completion.TrySetResult(null);

        public void Fail(WorkflowId definitionId)
            => GetPendingRequest(definitionId).Completion.TrySetResult(
                new InvalidOperationException($"Delayed workflow '{definitionId}' failed."));

        public void ClearDelay(WorkflowId definitionId) => pendingRequests.Remove(definitionId);

        public Task<IReadOnlyList<WorkflowCatalogItem>> ListDefinitionsAsync(CancellationToken cancellationToken = default)
            => inner.ListDefinitionsAsync(cancellationToken);

        public async Task<WorkflowDefinitionDetail?> GetDefinitionAsync(
            WorkflowId workflowId,
            WorkflowVersionId? versionId = null,
            CancellationToken cancellationToken = default)
        {
            if (pendingRequests.TryGetValue(workflowId, out var pendingRequest))
            {
                pendingRequest.Started.TrySetResult();
                var exception = await pendingRequest.Completion.Task.WaitAsync(cancellationToken);
                if (exception is not null)
                {
                    throw exception;
                }
            }

            return await inner.GetDefinitionAsync(workflowId, versionId, cancellationToken);
        }

        public Task<WorkflowDefinitionDetail?> GetLatestDefinitionByStatusAsync(
            WorkflowId workflowId,
            WorkflowLifecycleStatus status,
            CancellationToken cancellationToken = default)
            => inner.GetLatestDefinitionByStatusAsync(workflowId, status, cancellationToken);

        public async Task<WorkflowDefinition> SaveDefinitionAsync(
            WorkflowDefinitionSaveRequest request,
            CancellationToken cancellationToken = default) {
            SaveCalls++;
            LastSubmittedId = request.Id;
            if (LoseSaveAcknowledgement && !CommitBeforeFailure) {
                throw new IOException("Injected response failure before definition commit");
            }
            var result = await inner.SaveDefinitionAsync(request, cancellationToken);
            if (LoseSaveAcknowledgement) {
                throw new IOException("Injected response failure after definition commit");
            }
            return result;
        }

        public Task<WorkflowDefinition> ChangeDefinitionStatusAsync(
            WorkflowDefinitionStatusChangeRequest request,
            CancellationToken cancellationToken = default)
            => inner.ChangeDefinitionStatusAsync(request, cancellationToken);

        public Task<WorkflowDefinitionExportEnvelope?> ExportDefinitionAsync(
            WorkflowId workflowId,
            WorkflowVersionId? versionId = null,
            CancellationToken cancellationToken = default)
            => inner.ExportDefinitionAsync(workflowId, versionId, cancellationToken);

        public Task<WorkflowDefinition> ImportDefinitionAsync(
            WorkflowDefinitionImportRequest request,
            CancellationToken cancellationToken = default)
            => inner.ImportDefinitionAsync(request, cancellationToken);

        public Task DeleteDefinitionAsync(
            WorkflowDefinitionDeleteRequest request,
            CancellationToken cancellationToken = default)
            => inner.DeleteDefinitionAsync(request, cancellationToken);

        public Task<WorkflowValidationResult> ValidateDefinitionAsync(
            WorkflowDefinition definition,
            CancellationToken cancellationToken = default)
            => inner.ValidateDefinitionAsync(definition, cancellationToken);

        private PendingDefinitionRequest GetPendingRequest(WorkflowId definitionId)
            => pendingRequests.TryGetValue(definitionId, out var pendingRequest)
                ? pendingRequest
                : throw new InvalidOperationException($"Workflow '{definitionId}' is not delayed.");

        private sealed class PendingDefinitionRequest
        {
            public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource<Exception?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private sealed class BlockingInitialWorkflowCatalogService(
        PersistentWorkflowCatalogService inner) : IWorkflowCatalogService, IWorkflowCatalogSearchService
    {
        private readonly TaskCompletionSource initialSearchStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource initialSearchCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WaitForInitialSearchRequestAsync()
            => initialSearchStarted.Task;

        public void CompleteInitialSearchRequest()
            => initialSearchCompletion.TrySetResult();

        public Task<IReadOnlyList<WorkflowCatalogItem>> ListDefinitionsAsync(
            CancellationToken cancellationToken = default)
            => inner.ListDefinitionsAsync(cancellationToken);

        public async Task<WorkflowCatalogSearchPage> SearchDefinitionsAsync(WorkflowCatalogSearchQuery query, CancellationToken cancellationToken = default) {
            initialSearchStarted.TrySetResult();
            await initialSearchCompletion.Task.WaitAsync(cancellationToken);
            return await inner.SearchDefinitionsAsync(query, cancellationToken);
        }

        public Task<WorkflowDefinitionDetail?> GetDefinitionAsync(
            WorkflowId workflowId,
            WorkflowVersionId? versionId = null,
            CancellationToken cancellationToken = default)
            => inner.GetDefinitionAsync(workflowId, versionId, cancellationToken);

        public Task<WorkflowDefinitionDetail?> GetLatestDefinitionByStatusAsync(
            WorkflowId workflowId,
            WorkflowLifecycleStatus status,
            CancellationToken cancellationToken = default)
            => inner.GetLatestDefinitionByStatusAsync(workflowId, status, cancellationToken);

        public Task<WorkflowDefinition> SaveDefinitionAsync(
            WorkflowDefinitionSaveRequest request,
            CancellationToken cancellationToken = default)
            => inner.SaveDefinitionAsync(request, cancellationToken);

        public Task<WorkflowDefinition> ChangeDefinitionStatusAsync(
            WorkflowDefinitionStatusChangeRequest request,
            CancellationToken cancellationToken = default)
            => inner.ChangeDefinitionStatusAsync(request, cancellationToken);

        public Task<WorkflowDefinitionExportEnvelope?> ExportDefinitionAsync(
            WorkflowId workflowId,
            WorkflowVersionId? versionId = null,
            CancellationToken cancellationToken = default)
            => inner.ExportDefinitionAsync(workflowId, versionId, cancellationToken);

        public Task<WorkflowDefinition> ImportDefinitionAsync(
            WorkflowDefinitionImportRequest request,
            CancellationToken cancellationToken = default)
            => inner.ImportDefinitionAsync(request, cancellationToken);

        public Task DeleteDefinitionAsync(
            WorkflowDefinitionDeleteRequest request,
            CancellationToken cancellationToken = default)
            => inner.DeleteDefinitionAsync(request, cancellationToken);

        public Task<WorkflowValidationResult> ValidateDefinitionAsync(
            WorkflowDefinition definition,
            CancellationToken cancellationToken = default)
            => inner.ValidateDefinitionAsync(definition, cancellationToken);
    }

    private sealed class RecordingWorkflowCuratorChatLauncher : IAgentChatLauncher
    {
        private readonly TaskCompletionSource startObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource startRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<Guid> StartedAgentIds { get; } = [];

        public bool HoldStartOpen { get; set; }

        public void ShowCatalog(AgentChatCatalogTab tab = AgentChatCatalogTab.Agents)
        {
        }

        public async Task<ActiveAgentChat> StartNewChatAsync(
            Guid agentId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StartedAgentIds.Add(agentId);
            startObserved.TrySetResult();
            if (HoldStartOpen)
            {
                await startRelease.Task.WaitAsync(cancellationToken);
            }

            return CreateActiveChat(agentId, chatSessionId: null);
        }

        public Task WaitForStartAsync()
            => startObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));

        public void ReleaseStart()
            => startRelease.TrySetResult();

        public Task<ActiveAgentChat> OpenChatAsync(
            Guid agentId,
            Guid chatSessionId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(CreateActiveChat(agentId, chatSessionId));

        private static ActiveAgentChat CreateActiveChat(Guid agentId, Guid? chatSessionId)
        {
            var now = DateTimeOffset.UtcNow;
            return new ActiveAgentChat(
                AgentChatHandleId.Create(),
                new AgentChatIdentity(agentId, "Workflow Curator Agent", "Workflow specialist", null),
                chatSessionId,
                ActiveAgentChatVisibility.Visible,
                ActiveAgentChatRunState.Idle,
                now,
                now,
                HiddenAtUtc: null);
        }
    }

    private class MissingWorkflowCuratorWorkspaceProxy : DispatchProxy
    {
        public int ListAgentsCallCount { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name is "add_ExecutionUpdated" or "remove_ExecutionUpdated")
            {
                return null;
            }

            if (targetMethod?.Name == nameof(IAgentFrameworkWorkspaceService.ListAgentsAsync))
            {
                ListAgentsCallCount++;
                return Task.FromResult<IReadOnlyList<AgentDefinition>>([]);
            }

            throw new InvalidOperationException(
                $"Workspace service member '{targetMethod?.Name}' was not expected in this component test.");
        }
    }

    private sealed class RacingWorkflowRuntimeManager(params WorkflowRunSnapshot[] runs) : IWorkflowRuntimeManager
    {
        private readonly Dictionary<WorkflowRunId, WorkflowRunSnapshot> runsById = runs.ToDictionary(run => run.RunId);
        private readonly Dictionary<WorkflowRunId, PendingRunRequest> pendingRuns = [];

        public void AddRuns(params WorkflowRunSnapshot[] addedRuns)
        {
            foreach (var run in addedRuns)
            {
                runsById.Add(run.RunId, run);
            }
        }

        public void DelayRuns(params WorkflowRunId[] runIds)
        {
            foreach (var runId in runIds)
            {
                pendingRuns[runId] = new PendingRunRequest();
            }
        }

        public Task WaitForRunRequestAsync(WorkflowRunId runId)
            => GetPendingRun(runId).Started.Task;

        public void CompleteRun(WorkflowRunId runId)
            => GetPendingRun(runId).Completion.TrySetResult();

        public Task<WorkflowRunSnapshot> StartAsync(
            WorkflowDefinition definition,
            WorkflowRunStartRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async Task<WorkflowRunSnapshot?> GetRunAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
        {
            if (pendingRuns.TryGetValue(runId, out var pendingRequest))
            {
                pendingRequest.Started.TrySetResult();
                await pendingRequest.Completion.Task.WaitAsync(cancellationToken);
            }

            return runsById.GetValueOrDefault(runId);
        }

        public Task<IReadOnlyList<WorkflowRunSnapshot>> ListRunsAsync(
            WorkflowId? workflowId = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WorkflowRunSnapshot>>(runsById.Values
                .Where(run => !workflowId.HasValue || run.WorkflowId == workflowId.Value)
                .ToList());

        public Task<IReadOnlyList<WorkflowEventRecord>> ListEventsAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WorkflowEventRecord>>([]);

        public Task<IReadOnlyList<WorkflowCheckpointRecord>> ListCheckpointsAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WorkflowCheckpointRecord>>([]);

        public Task<WorkflowListPage<WorkflowEventRecord>> ListEventPageAsync(
            WorkflowEventPageRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<WorkflowRunSnapshot> CancelAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<WorkflowRunCancellationResult> RequestCancellationAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        private PendingRunRequest GetPendingRun(WorkflowRunId runId)
            => pendingRuns.TryGetValue(runId, out var pendingRequest)
                ? pendingRequest
                : throw new InvalidOperationException($"Workflow run '{runId}' is not delayed.");

        private sealed class PendingRunRequest
        {
            public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private sealed class DeterministicWorkflowLlmComponentInvoker : IWorkflowLlmComponentInvoker
    {
        public ValueTask<WorkflowNodeExecutionResult> ExecuteAsync(
            WorkflowDefinition definition,
            WorkflowNode node,
            LlmCallComponent component,
            WorkflowNodeInput input,
            CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(new WorkflowNodeExecutionResult(
                node.Id,
                $"Workflow LLM test output: {input.PayloadJson}",
                component.ResultShape));
        }
    }

    private sealed class WorkflowComponentLibraryCallCounter
    {
        public Action? AfterList { get; set; }
        private int listComponentsCount;
        private int listProviderOptionsCount;

        public int ListComponentsCount => listComponentsCount;

        public int ListProviderOptionsCount => listProviderOptionsCount;

        public void IncrementListComponents()
        {
            Interlocked.Increment(ref listComponentsCount);
        }

        public void IncrementListProviderOptions()
        {
            Interlocked.Increment(ref listProviderOptionsCount);
        }
    }

    private sealed class CountingWorkflowComponentLibraryService(
        IWorkflowComponentLibraryService inner,
        WorkflowComponentLibraryCallCounter counter) : IWorkflowComponentLibraryService
    {
        public async Task<IReadOnlyList<WorkflowProviderOption>> ListProviderOptionsAsync(CancellationToken cancellationToken = default)
        {
            counter.IncrementListProviderOptions();
            return await inner.ListProviderOptionsAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<LlmCallComponent>> ListComponentsAsync(CancellationToken cancellationToken = default)
        {
            counter.IncrementListComponents();
            var result = await inner.ListComponentsAsync(cancellationToken);
            counter.AfterList?.Invoke();
            return result;
        }

        public Task<LlmCallComponent?> GetComponentAsync(
            WorkflowComponentId componentId,
            CancellationToken cancellationToken = default)
            => inner.GetComponentAsync(componentId, cancellationToken);

        public Task<LlmCallComponent> SaveComponentAsync(
            LlmCallComponentSaveRequest request,
            CancellationToken cancellationToken = default)
            => inner.SaveComponentAsync(request, cancellationToken);

        public Task DeleteComponentAsync(
            WorkflowComponentDeleteRequest request,
            CancellationToken cancellationToken = default)
            => inner.DeleteComponentAsync(request, cancellationToken);
    }

    private sealed class WorkflowRunStoreCallCounter
    {
        private int getRunCount;
        private int listRunPageCount;
        private int listEventsCount;
        private int listEventPageCount;
        private int listArtifactsCount;
        private int listPendingExternalRequestsCount;

        public int GetRunCount => getRunCount;

        public int ListRunPageCount => listRunPageCount;

        public int ListEventsCount => listEventsCount;

        public int ListEventPageCount => listEventPageCount;

        public int ListArtifactsCount => listArtifactsCount;

        public int ListPendingExternalRequestsCount => listPendingExternalRequestsCount;

        public void IncrementGetRun()
        {
            Interlocked.Increment(ref getRunCount);
        }

        public void IncrementListRunPage()
        {
            Interlocked.Increment(ref listRunPageCount);
        }

        public void IncrementListEvents()
        {
            Interlocked.Increment(ref listEventsCount);
        }

        public void IncrementListEventPage()
        {
            Interlocked.Increment(ref listEventPageCount);
        }

        public void IncrementListArtifacts()
        {
            Interlocked.Increment(ref listArtifactsCount);
        }

        public void IncrementListPendingExternalRequests()
        {
            Interlocked.Increment(ref listPendingExternalRequestsCount);
        }
    }

    private sealed class CountingWorkflowRunStore(WorkflowRunStoreCallCounter counter) :
        IWorkflowRunStore,
        IWorkflowArtifactStore,
        IWorkflowExternalRequestStore
    {
        private readonly InMemoryWorkflowRunStore inner = new();
        private readonly Dictionary<WorkflowId, PendingRunRequest> pendingRunPages = [];

        public void DelayRunPages(params WorkflowId[] workflowIds)
        {
            foreach (var workflowId in workflowIds)
            {
                pendingRunPages[workflowId] = new PendingRunRequest();
            }
        }

        public Task WaitForRunPageRequestAsync(WorkflowId workflowId)
            => GetPendingRunPage(workflowId).Started.Task;

        public void CompleteRunPage(WorkflowId workflowId)
            => GetPendingRunPage(workflowId).Completion.TrySetResult();

        public Task CreateRunWithStartedEventAsync(
            WorkflowRunSnapshot run,
            WorkflowEventRecord startedEvent,
            CancellationToken cancellationToken = default)
            => inner.CreateRunWithStartedEventAsync(run, startedEvent, cancellationToken);

        public Task<WorkflowRunTransitionResult> TryTransitionRunAsync(
            WorkflowRunId runId,
            IReadOnlyCollection<WorkflowRunState> expectedStates,
            WorkflowRunSnapshot updatedRun,
            WorkflowEventRecord? transitionEvent = null,
            CancellationToken cancellationToken = default)
            => inner.TryTransitionRunAsync(
                runId,
                expectedStates,
                updatedRun,
                transitionEvent,
                cancellationToken);

        public Task<WorkflowExternalResponseAcceptanceResult> TryAcceptExternalResponseAsync(
            WorkflowExternalRequestId requestId,
            string responseJson,
            DateTimeOffset respondedAtUtc,
            CancellationToken cancellationToken = default)
            => inner.TryAcceptExternalResponseAsync(
                requestId,
                responseJson,
                respondedAtUtc,
                cancellationToken);

        public Task SaveRunAsync(
            WorkflowRunSnapshot run,
            CancellationToken cancellationToken = default)
            => inner.SaveRunAsync(run, cancellationToken);

        public Task<WorkflowRunSnapshot?> GetRunAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
        {
            counter.IncrementGetRun();
            return inner.GetRunAsync(runId, cancellationToken);
        }

        public Task<IReadOnlyList<WorkflowRunSnapshot>> ListRunsAsync(
            WorkflowId? workflowId = null,
            CancellationToken cancellationToken = default)
            => inner.ListRunsAsync(workflowId, cancellationToken);

        public async Task<WorkflowListPage<WorkflowRunSnapshot>> ListRunPageAsync(
            WorkflowRunPageRequest request,
            CancellationToken cancellationToken = default)
        {
            counter.IncrementListRunPage();
            if (request.WorkflowId is { } workflowId &&
                pendingRunPages.TryGetValue(workflowId, out var pendingRequest))
            {
                pendingRequest.Started.TrySetResult();
                await pendingRequest.Completion.Task.WaitAsync(cancellationToken);
            }

            return await inner.ListRunPageAsync(request, cancellationToken);
        }

        public Task SaveEventAsync(
            WorkflowEventRecord workflowEvent,
            CancellationToken cancellationToken = default)
            => inner.SaveEventAsync(workflowEvent, cancellationToken);

        public Task<IReadOnlyList<WorkflowEventRecord>> ListEventsAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
        {
            counter.IncrementListEvents();
            return inner.ListEventsAsync(runId, cancellationToken);
        }

        public Task<WorkflowListPage<WorkflowEventRecord>> ListEventPageAsync(
            WorkflowEventPageRequest request,
            CancellationToken cancellationToken = default)
        {
            counter.IncrementListEventPage();
            return inner.ListEventPageAsync(request, cancellationToken);
        }

        public Task<WorkflowCheckpointRecord> SaveCheckpointAsync(
            WorkflowCheckpointRecord checkpoint,
            CancellationToken cancellationToken = default)
            => inner.SaveCheckpointAsync(checkpoint, cancellationToken);

        public Task<WorkflowCheckpointRecord?> GetCheckpointAsync(
            WorkflowCheckpointId checkpointId,
            CancellationToken cancellationToken = default)
            => inner.GetCheckpointAsync(checkpointId, cancellationToken);

        public Task<IReadOnlyList<WorkflowCheckpointRecord>> ListCheckpointsAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
            => inner.ListCheckpointsAsync(runId, cancellationToken);

        public Task<WorkflowCheckpointRecord> MarkCheckpointResumedAsync(
            WorkflowCheckpointId checkpointId,
            DateTimeOffset resumedAtUtc,
            CancellationToken cancellationToken = default)
            => inner.MarkCheckpointResumedAsync(checkpointId, resumedAtUtc, cancellationToken);

        public Task SaveExternalRequestAsync(
            WorkflowExternalRequestRecord request,
            CancellationToken cancellationToken = default)
            => inner.SaveExternalRequestAsync(request, cancellationToken);

        public Task<WorkflowExternalRequestRecord?> GetExternalRequestAsync(
            WorkflowExternalRequestId requestId,
            CancellationToken cancellationToken = default)
            => inner.GetExternalRequestAsync(requestId, cancellationToken);

        public Task<IReadOnlyList<WorkflowExternalRequestRecord>> ListPendingExternalRequestsAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
        {
            counter.IncrementListPendingExternalRequests();
            return inner.ListPendingExternalRequestsAsync(runId, cancellationToken);
        }

        public Task SaveArtifactAsync(
            WorkflowArtifactRecord artifact,
            CancellationToken cancellationToken = default)
            => inner.SaveArtifactAsync(artifact, cancellationToken);

        public Task<IReadOnlyList<WorkflowArtifactRecord>> ListArtifactsAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken = default)
        {
            counter.IncrementListArtifacts();
            return inner.ListArtifactsAsync(runId, cancellationToken);
        }

        async Task<WorkflowArtifactRecord> IWorkflowArtifactStore.SaveArtifactAsync(
            WorkflowArtifactRecord artifact,
            CancellationToken cancellationToken)
        {
            await inner.SaveArtifactAsync(artifact, cancellationToken);
            return artifact;
        }

        Task<IReadOnlyList<WorkflowExternalRequestRecord>> IWorkflowExternalRequestStore.ListPendingRequestsAsync(
            WorkflowRunId runId,
            CancellationToken cancellationToken)
            => ListPendingExternalRequestsAsync(runId, cancellationToken);

        Task<WorkflowExternalRequestRecord> IWorkflowExternalRequestStore.SaveRequestAsync(
            WorkflowExternalRequestRecord request,
            CancellationToken cancellationToken)
            => ((IWorkflowExternalRequestStore)inner).SaveRequestAsync(request, cancellationToken);

        Task<WorkflowExternalRequestRecord> IWorkflowExternalRequestStore.MarkRespondedAsync(
            WorkflowExternalRequestId requestId,
            string responseJson,
            DateTimeOffset respondedAtUtc,
            CancellationToken cancellationToken)
            => ((IWorkflowExternalRequestStore)inner).MarkRespondedAsync(requestId, responseJson, respondedAtUtc, cancellationToken);

        private PendingRunRequest GetPendingRunPage(WorkflowId workflowId)
            => pendingRunPages.TryGetValue(workflowId, out var pendingRequest)
                ? pendingRequest
                : throw new InvalidOperationException($"Workflow '{workflowId}' does not have a delayed run page.");

        private sealed class PendingRunRequest
        {
            public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private sealed class CapturingWorkflowTestRunner : IWorkflowTestRunner
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<WorkflowTestRunResult>? Pending { get; init; }
        public Exception? Failure { get; init; }
        public string? PublicFailure { get; init; }
        public WorkflowTestRunRequest? LastRequest { get; private set; }

        public Task<WorkflowTestRunResult> RunAsync(
            WorkflowTestRunRequest request,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            Started.TrySetResult();
            if (Pending is not null) {
                return Pending;
            }
            if (Failure is not null) {
                return Task.FromException<WorkflowTestRunResult>(Failure);
            }
            var definition = request.DraftDefinition ?? CreateProjectStructurePreviewDefinition();
            var now = DateTimeOffset.UtcNow;
            var run = new WorkflowRunSnapshot(
                WorkflowRunId.New(),
                definition.Id,
                definition.VersionId,
                WorkflowRunState.Completed,
                WorkflowRuntimeBackendKind.InProcess,
                BackendRunId: "captured-preview",
                Summary: "Captured preview completed.",
                now,
                now);
            return Task.FromResult(new WorkflowTestRunResult(
                Succeeded: PublicFailure is null,
                WorkflowValidationResult.Success,
                run,
                Events: [],
                Artifacts: [],
                PendingExternalRequests: [],
                ErrorMessage: PublicFailure ?? string.Empty));
        }
    }

    private sealed class NodeProgressWorkflowTestRunner(WorkflowNodeId runningNodeId) : IWorkflowTestRunner
    {
        public bool HadProgressObserver { get; private set; }

        public async Task<WorkflowTestRunResult> RunAsync(
            WorkflowTestRunRequest request,
            CancellationToken cancellationToken = default)
        {
            var definition = request.DraftDefinition ?? CreatePreviewProgressDefinition();
            var observer = WorkflowNodeExecutionProgressScope.Current;
            HadProgressObserver = observer is not null;
            if (observer is not null)
            {
                await observer.RecordAsync(
                    new WorkflowNodeExecutionProgress(
                        definition.Id,
                        definition.VersionId,
                        RunId: null,
                        runningNodeId,
                        WorkflowNodeExecutionProgressState.Started,
                        DateTimeOffset.UtcNow),
                    cancellationToken);
            }

            var now = DateTimeOffset.UtcNow;
            var run = new WorkflowRunSnapshot(
                WorkflowRunId.New(),
                definition.Id,
                definition.VersionId,
                WorkflowRunState.Completed,
                WorkflowRuntimeBackendKind.InProcess,
                BackendRunId: "progress-preview",
                Summary: "Progress preview completed.",
                now,
                now);
            return new WorkflowTestRunResult(
                Succeeded: true,
                WorkflowValidationResult.Success,
                run,
                Events: [],
                Artifacts: [],
                PendingExternalRequests: [],
                ErrorMessage: string.Empty);
        }
    }

    private sealed class WorkflowRouteProjectGateway : IProjectStructureRuntimeGateway
    {
        private ProjectStructureRuntimeProjectSummary? project;
        private WorkflowId? workflowId;

        public void SetProjectWorkflow(Guid projectId, string projectName, WorkflowId attachedWorkflowId)
        {
            project = new ProjectStructureRuntimeProjectSummary(
                projectId,
                projectName,
                ProjectStructureRuntimeProjectStatus.Active,
                CurrentPhase: "Execution",
                PhaseCount: 1,
                ParentCount: 0,
                ChildCount: 0,
                DateTimeOffset.UtcNow);
            workflowId = attachedWorkflowId;
        }

        public Task<IReadOnlyList<ProjectStructureRuntimeProjectSummary>> ListProjectsAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProjectStructureRuntimeProjectSummary>>(
                project is null ? [] : [project]);

        public Task<ProjectStructureRuntimeReadResponse> ReadStructureAsync(
            Guid projectId,
            ProjectStructureRuntimeReadRequest request,
            CancellationToken cancellationToken = default)
        {
            if (project?.Id != projectId || !workflowId.HasValue)
            {
                throw new InvalidOperationException($"Project '{projectId:D}' was not configured for the route test.");
            }

            var metadata = ProjectObjectMetadataSerializer.Serialize(new ProjectObjectMetadataEnvelope
            {
                Workflow = new ProjectWorkflowNodeMetadata
                {
                    WorkflowId = workflowId.Value,
                    WorkflowName = "Attached workflow"
                }
            });
            IReadOnlyList<ProjectStructureRuntimeNodeSummary> nodes =
            [
                new ProjectStructureRuntimeNodeSummary(
                    Id: "workflow-route-node",
                    ParentId: null,
                    ObjectType: ProjectObjectType.WorkflowDefinition,
                    ObjectSubtype: string.Empty,
                    Title: "Attached workflow",
                    Subtitle: string.Empty,
                    Status: "Ready",
                    Notes: null,
                    Route: $"/agents/workflows?projectId={projectId:D}&workflowId={workflowId.Value.Value:D}",
                    ArtifactKind: "workflow-definition",
                    ArtifactId: workflowId.Value.Value,
                    MediaRelativePath: null,
                    MediaContentType: null,
                    MediaOriginalFileName: null,
                    Badges: [],
                    ProgressMode: string.Empty,
                    ProgressPercent: 0,
                    MarkerIcon: string.Empty,
                    MarkerTone: string.Empty,
                    MarkerLabel: string.Empty,
                    Priority: 0,
                    EffectivePriority: 0,
                    StartUtc: null,
                    EndUtc: null,
                    MetadataJson: metadata,
                    ProjectRole: ProjectStructureRuntimeProjectRole.ActiveProject,
                    RelatedProjectId: null,
                    ParentProjectCount: 0,
                    X: null,
                    Y: null)
            ];
            return Task.FromResult(new ProjectStructureRuntimeReadResponse(
                projectId,
                project.Name,
                nodes,
                Links: [],
                Warnings: []));
        }

        public Task<ProjectStructureRuntimeNodeSummary> CreateNodeAsync(
            Guid projectId,
            ProjectStructureRuntimeNodeCreateRequest request,
            ProjectStructureRuntimeAgentContext agent,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Route tests only read project structure.");

        public Task<ProjectStructureRuntimeNodeSummary> CreateAssetAsync(
            Guid projectId,
            ProjectStructureRuntimeAssetCreateRequest request,
            ProjectStructureRuntimeAgentContext agent,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Route tests only read project structure.");
    }

    private sealed class PreviewProjectGateway(Guid projectId) : IProjectStructureRuntimeGateway
    {
        public Exception? Failure { get; init; }
        public Task<IReadOnlyList<ProjectStructureRuntimeProjectSummary>> ListProjectsAsync(CancellationToken cancellationToken = default)
            => Failure is not null ? Task.FromException<IReadOnlyList<ProjectStructureRuntimeProjectSummary>>(Failure)
                : Task.FromResult<IReadOnlyList<ProjectStructureRuntimeProjectSummary>>(
            [
                new ProjectStructureRuntimeProjectSummary(
                    projectId,
                    "Project structure preview target",
                    ProjectStructureRuntimeProjectStatus.Active,
                    CurrentPhase: "Execution",
                    PhaseCount: 1,
                    ParentCount: 0,
                    ChildCount: 0,
                    DateTimeOffset.UtcNow)
            ]);

        public Task<ProjectStructureRuntimeReadResponse> ReadStructureAsync(
            Guid projectId,
            ProjectStructureRuntimeReadRequest request,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Preview gateway only lists projects.");

        public Task<ProjectStructureRuntimeNodeSummary> CreateNodeAsync(
            Guid projectId,
            ProjectStructureRuntimeNodeCreateRequest request,
            ProjectStructureRuntimeAgentContext agent,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Preview gateway only lists projects.");

        public Task<ProjectStructureRuntimeNodeSummary> CreateAssetAsync(
            Guid projectId,
            ProjectStructureRuntimeAssetCreateRequest request,
            ProjectStructureRuntimeAgentContext agent,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Preview gateway only lists projects.");
    }
}
