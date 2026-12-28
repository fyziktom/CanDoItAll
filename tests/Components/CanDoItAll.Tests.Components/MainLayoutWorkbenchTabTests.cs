using Bunit;
using CanDoItAll.AppComponents;
using CanDoItAll.Editing.UI;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class MainLayoutWorkbenchTabTests {
    [Fact]
    public async Task Cancelling_navigation_preserves_the_current_tab_recent_tabs_and_workspace() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var cut = harness.Context.Render<MainLayoutRetirementTests.ObservedLayout>();
        await cut.Instance.FirstRender.WaitAsync(TimeSpan.FromSeconds(20));
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var workbench = harness.Context.Services.GetRequiredService<WorkbenchStateService>();
        var shell = cut.FindComponent<AppShell>().Instance;
        var dashboard = workbench.GetActiveTab()!;
        await NavigateAsync(cut, navigation, "/prompt-gallery");
        var recent = workbench.GetActiveTab()!;
        await NavigateAsync(cut, navigation, "/agents?tab=voice");
        await cut.InvokeAsync(() => shell.CloseTab.InvokeAsync(recent.TabId));
        var active = workbench.GetActiveTab()!;
        var tabs = workbench.Tabs;
        var closed = workbench.RecentTabs;
        var workspace = shell.ActiveWorkspaceId;
        var guard = harness.Context.Render<DraftNavigationGuard>(parameters => parameters.Add(item => item.MustRetain, true));

        await StayAsync(shell.SelectTab, dashboard.TabId);
        await StayAsync(shell.SelectWorkspace, "operations");
        await StayAsync(shell.ReopenRecentTab, recent.TabId);
        await StayAsync(shell.CloseTab, active.TabId);
        await StayAsync(shell.CloseOtherTabs, dashboard.TabId);
        await StayAsync(shell.CloseTabsToRight, dashboard.TabId);
        await StayAsync(shell.CloseBackgroundTabs, dashboard.TabId);

        await cut.InvokeAsync(() => shell.SelectTab.InvokeAsync(dashboard.TabId));
        await ChooseAsync("Discard draft and continue");
        await cut.WaitForAssertionAsync(() => Assert.Equal(dashboard.TabId, workbench.ActiveTabId));
        await cut.Instance.NavigationCompletion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(workbench.Tabs, tab => tab.TabId == active.TabId);
        Assert.Equal(closed, workbench.RecentTabs);

        async Task StayAsync(EventCallback<string> command, string id) {
            await cut.InvokeAsync(() => command.InvokeAsync(id));
            await ChooseAsync("Keep editing");
            Assert.Equal(active.Route, new Uri(navigation.Uri).PathAndQuery);
            Assert.Equal(active.TabId, workbench.ActiveTabId);
            Assert.Equal(workspace, shell.ActiveWorkspaceId);
            Assert.Equal(tabs, workbench.Tabs);
            Assert.Equal(closed, workbench.RecentTabs);
        }

        async Task ChooseAsync(string text) {
            guard.WaitForElement("[data-testid='draft-navigation-guard']");
            await guard.FindAll("button").Single(button => button.TextContent.Trim() == text).ClickAsync();
        }
    }

    [Fact]
    public async Task A_query_identity_updates_the_page_tab_and_opens_its_own_tab_only_on_an_explicit_command() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var cut = harness.Context.Render<MainLayoutRetirementTests.ObservedLayout>();
        await cut.Instance.FirstRender.WaitAsync(TimeSpan.FromSeconds(20));
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var workbench = harness.Context.Services.GetRequiredService<WorkbenchStateService>();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        await NavigateAsync(cut, navigation, "/prompt-gallery");
        var page = workbench.GetActiveTab()!;
        var count = workbench.Tabs.Count;
        await NavigateAsync(cut, navigation, $"/prompt-gallery?promptId={first:D}");
        await NavigateAsync(cut, navigation, $"/prompt-gallery?promptId={second:D}");

        Assert.Equal(count, workbench.Tabs.Count);
        Assert.Equal(page.TabId, workbench.ActiveTabId);
        Assert.Equal($"/prompt-gallery?promptId={second:D}", workbench.GetActiveTab()!.Route);

        await NavigateAsync(cut, navigation, $"/prompt-gallery?promptId={first:D}", WorkbenchNavigation.OpenTabHistoryState);

        Assert.Equal(count + 1, workbench.Tabs.Count);
        Assert.Equal($"prompt:{first:N}", workbench.ActiveTabId);
        Assert.Equal(WorkbenchTabKinds.PromptDetail, workbench.GetActiveTab()!.TabKind);

        var shell = cut.FindComponent<AppShell>().Instance;
        await cut.InvokeAsync(() => shell.SelectTab.InvokeAsync(page.TabId));
        await cut.Instance.NavigationCompletion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(count + 1, workbench.Tabs.Count);
        Assert.Equal(page.TabId, workbench.ActiveTabId);
        Assert.Equal($"/prompt-gallery?promptId={second:D}", new Uri(navigation.Uri).PathAndQuery);
    }

    private static async Task NavigateAsync(IRenderedComponent<MainLayoutRetirementTests.ObservedLayout> cut, NavigationManager navigation,
        string uri, string? historyEntryState = null) {
        await cut.InvokeAsync(() => navigation.NavigateTo(uri, new NavigationOptions { HistoryEntryState = historyEntryState }));
        await cut.Instance.NavigationCompletion.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
