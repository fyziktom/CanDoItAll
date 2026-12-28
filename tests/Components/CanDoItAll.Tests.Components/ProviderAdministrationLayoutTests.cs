using System.Reflection;
using Bunit;
using CanDoItAll.AgentFramework.Core;
using ProviderProfileEditorModel = CanDoItAll.AgentFramework.Models.ProviderProfileEditorModel;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Usage;
using CanDoItAll.Modules.AgentFramework.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection.Extensions;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class ProviderAdministrationLayoutTests {
    [Theory]
    [InlineData(AgentWorkspaceTabs.Providers)]
    [InlineData(AgentWorkspaceTabs.RequestHistory)]
    public async Task History_hosts_make_no_aggregate_or_history_reads_until_requested(string tab) {
        var history = new ProviderHistoryUiFixture();
        var usage = new RecordingUsageSource();
        var overviewReads = 0;
        await using var harness = await ComponentTestHarness.CreateAsync(services => {
            services.AddSingleton<IProviderRequestHistory>(history);
            services.RemoveAll<IProviderUsageProjectionSource>();
            services.AddSingleton<IProviderUsageProjectionSource>(usage);
            var workspaceFactory = services.Last(descriptor => descriptor.ServiceType == typeof(IAgentFrameworkWorkspaceService))
                .ImplementationFactory ?? throw new InvalidOperationException("Expected the existing workspace factory registration.");
            services.AddScoped<IAgentFrameworkWorkspaceService>(provider => {
                var proxy = DispatchProxy.Create<IAgentFrameworkWorkspaceService, RecordingWorkspaceProxy>();
                var recorder = (RecordingWorkspaceProxy)(object)proxy;
                recorder.Target = (IAgentFrameworkWorkspaceService)workspaceFactory(provider);
                recorder.OverviewRead = () => overviewReads++;
                return proxy;
            });
        });
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/agents?tab={tab}&usageScope=agents");
        var cut = harness.Context.Render<AgentsHomePage>();
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-testid='agents-hr-agent-open-header']").HasAttribute("disabled")), TimeSpan.FromSeconds(10));
        if (tab == AgentWorkspaceTabs.Providers) {
            cut.WaitForElement("[data-testid='providers-cards']");
            Assert.Empty(history.Queries);
            Assert.Equal(0, history.MetadataReads);
            await cut.InvokeAsync(() => cut.Find("[data-testid='providers-card-open']").ClickAsync());
            await OpenProviderTabAsync(cut, "History");
        }
        cut.WaitForElement("[data-testid='history-search-form']");
        Assert.Empty(history.Queries);
        Assert.Equal(0, history.MetadataReads);
        Assert.Empty(history.ContentReads);
        Assert.Equal(0, usage.Reads);
        Assert.Equal(0, overviewReads);
        await cut.InvokeAsync(() => cut.FindAll("[data-testid='agents-shell-tabs'] button")
            .Single(button => button.TextContent.Trim() == "Overview").ClickAsync());
        cut.WaitForElement("[data-testid='agents-overview-dashboard']");
        cut.WaitForDashboardLoaded();
        cut.WaitForAssertion(() => {
            Assert.Equal(1, usage.Reads);
            Assert.Equal(1, overviewReads);
        });
        Assert.Empty(history.Queries);
    }

    [Fact]
    public async Task History_submit_cannot_save_provider_edits_and_editor_context_survives_tab_switches() {
        var history = new ProviderHistoryUiFixture();
        await using var harness = await ComponentTestHarness.CreateAsync(services => services.AddSingleton<IProviderRequestHistory>(history));
        var cut = harness.Context.Render<AgentProviderProfilesPanel>();
        cut.WaitForElement("[data-testid='providers-name-input']");
        var context = cut.FindComponent<ProviderProfileEditorForm>().Instance.Context;
        var model = Assert.IsType<ProviderProfileEditorModel>(context.Model);
        var originalName = model.Name;
        cut.Find("[data-testid='providers-name-input']").Input("Unsaved provider edit");
        await OpenProviderTabAsync(cut, "History");
        var form = cut.WaitForElement("[data-testid='history-search-form']");
        Assert.Equal(5, cut.FindAll("form").Count);
        Assert.Empty(cut.FindAll("form form"));
        Assert.All(cut.FindComponents<ProviderProfileEditorForm>(), editor => Assert.Same(context, editor.Instance.Context));
        Assert.Empty(cut.FindAll("[data-testid='providers-save']"));
        await form.SubmitAsync();
        Assert.Single(history.Queries);
        var service = harness.Context.Services.GetRequiredService<IProviderRuntimeAdministrationService>();
        Assert.Equal(originalName, (await service.GetProviderEditorAsync(model.Id!.Value)).Name);
        await OpenProviderTabAsync(cut, "Connection");
        Assert.Same(context, cut.FindComponent<ProviderProfileEditorForm>().Instance.Context);
        Assert.Equal("Unsaved provider edit", model.Name);
        await cut.InvokeAsync(() => cut.Find("[data-testid='providers-new']").ClickAsync());
        await OpenProviderTabAsync(cut, "History");
        Assert.Contains("Save this provider first", cut.Markup);
        Assert.Empty(cut.FindAll("[data-testid='history-search-form']"));
        Assert.Single(history.Queries);
    }

    private static Task OpenProviderTabAsync<T>(IRenderedComponent<T> cut, string name) where T : IComponent {
        cut.WaitForElement("[data-testid='provider-editor-tabs']");
        return cut.InvokeAsync(() => cut.FindAll("[data-testid='provider-editor-tabs'] button[role='tab']")
            .Single(button => button.TextContent.Contains(name, StringComparison.Ordinal)).ClickAsync());
    }

    public class RecordingWorkspaceProxy : DispatchProxy {
        public IAgentFrameworkWorkspaceService Target { get; set; } = default!;
        public Action OverviewRead { get; set; } = default!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) {
            if (targetMethod!.Name == nameof(IAgentFrameworkWorkspaceService.GetAgentOverviewAsync)) {
                throw new InvalidOperationException("Overview must not request the legacy usage aggregate.");
            }
            if (targetMethod.Name == nameof(IAgentFrameworkWorkspaceService.GetDashboardAsync)) {
                OverviewRead();
            }
            return targetMethod.Invoke(Target, args);
        }
    }

    private sealed class RecordingUsageSource : IBoundedProviderUsageProjectionSource {
        public string SourceName => nameof(RecordingUsageSource);
        public ProviderUsageWorkloadKind WorkloadKind => ProviderUsageWorkloadKind.Agent;
        internal int Reads { get; private set; }
        public ValueTask<ProviderUsageSourceResult> ReadAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Overview must not request unbounded usage.");
        public ValueTask<ProviderUsageSourceResult> ReadWindowAsync(ProviderUsageWindow window, CancellationToken cancellationToken = default) {
            Reads++;
            return ValueTask.FromResult(new ProviderUsageSourceResult(SourceName, WorkloadKind, ProviderUsageSourceState.Complete, [], DateTimeOffset.UtcNow) { Window = window });
        }
    }

    [Fact]
    public async Task Catalog_actions_have_accessible_names_and_connections_load_only_when_opened() {
        var service = new RecordingSharedProviderManagementService(
            SharedProviderPublicationPanelTests.CreateLocalState(Guid.NewGuid(), false, true));
        await using var harness = await ComponentTestHarness.CreateAsync(
            services => services.AddSingleton<ISharedProviderManagementService>(service));
        var cut = harness.Context.Render<AgentProviderProfilesPanel>();

        var actions = cut.WaitForElement("[data-testid='providers-actions']");
        Assert.Contains("New provider", actions.QuerySelector("[data-testid='providers-new']")!.TextContent);
        Assert.Contains("Shared connections", actions.QuerySelector("[data-testid='providers-connections']")!.TextContent);
        Assert.Equal("Refresh providers", actions.QuerySelector("[data-testid='providers-refresh']")!.GetAttribute("aria-label"));
        Assert.NotNull(cut.Find("[data-testid='providers-filter'] [data-testid='providers-search']"));
        Assert.Empty(cut.Find("[data-testid='providers-tree-scroll']").QuerySelectorAll("input, select"));
        Assert.Empty(cut.FindAll("[data-testid='shared-provider-connections-dialog']"));
        Assert.Equal(0, service.ListSourcesCallCount);

        await cut.InvokeAsync(() => cut.Find("[data-testid='providers-connections']").ClickAsync());
        cut.WaitForElement("[data-testid='shared-provider-connections-dialog']");
        Assert.Equal(1, service.ListSourcesCallCount);
        await cut.InvokeAsync(() => cut.Find("[data-testid='shared-provider-source-add']").ClickAsync());
        cut.WaitForElement("[data-testid='shared-provider-source-dialog']");
    }

    [Fact]
    public async Task Publication_settings_do_not_render_or_load_source_connections() {
        var service = new RecordingSharedProviderManagementService(
            SharedProviderPublicationPanelTests.CreateLocalState(Guid.NewGuid(), false, true));
        await using var harness = await ComponentTestHarness.CreateAsync(
            services => services.AddSingleton<ISharedProviderManagementService>(service));
        var cut = harness.Context.Render<SharedProviderManagementPanel>();

        Assert.Contains("No provider selected", cut.Markup);
        Assert.Empty(cut.FindAll("[data-testid='shared-provider-source-add']"));
        Assert.Equal(0, service.ListSourcesCallCount);
    }

    [Fact]
    public async Task Compact_filter_can_be_cleared() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var cut = harness.Context.Render<AgentProviderProfilesPanel>();

        cut.WaitForElement("[data-testid='providers-search']").Input("no-such-provider");
        cut.WaitForAssertion(() => Assert.StartsWith("0 /", cut.Find("[data-testid='providers-filter-count']").TextContent));
        await cut.InvokeAsync(() => cut.Find("[data-testid='providers-search-reset']").ClickAsync());
        cut.WaitForAssertion(() => Assert.Equal(string.Empty, cut.Find("[data-testid='providers-search']").GetAttribute("value") ?? string.Empty));
    }
}
