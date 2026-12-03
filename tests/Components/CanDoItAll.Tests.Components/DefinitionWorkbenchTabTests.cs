using Bunit;
using CanDoItAll.AppComponents;
using CanDoItAll.Modules.Workbench;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class DefinitionWorkbenchTabTests {
    [Fact]
    public async Task Referencing_another_definition_retains_the_draft_until_its_tab_is_closed() {
        await using var harness = await ComponentTestHarness.CreateAsync();
        var cut = harness.Context.Render<MainLayoutRetirementTests.ObservedLayout>();
        await cut.Instance.FirstRender.WaitAsync(TimeSpan.FromSeconds(20));
        var navigation = harness.Context.Services.GetRequiredService<NavigationManager>();
        var workbench = harness.Context.Services.GetRequiredService<WorkbenchStateService>();
        if (cut.FindAll("[data-testid='database-startup-continue']").Count > 0) {
            await cut.Find("[data-testid='database-startup-continue']").ClickAsync(new());
        }

        var workflow = $"/agents/workflows/{Guid.NewGuid():D}";
        await VisitAsync("/agents/workflows?tab=workflows");
        var catalogId = workbench.ActiveTabId;
        await VisitAsync(workflow);
        var workflowTab = workbench.GetActiveTab()!;
        var draft = CurrentSlot();
        draft.Store("unsaved node label");
        await cut.InvokeAsync(() => draft.SetTitleAsync("Intake"));
        await VisitAsync(workflow + "?tab=history");
        Assert.Same(draft, CurrentSlot());
        Assert.Equal("Intake", workbench.GetActiveTab()!.Title);
        Assert.Equal(workflowTab.TabId, workbench.ActiveTabId);
        await VisitAsync("/processes/workspace?definitionKey=Item");
        var uppercaseId = workbench.ActiveTabId;
        await VisitAsync("/processes/workspace?definitionKey=item");
        Assert.NotEqual(uppercaseId, workbench.ActiveTabId);
        Assert.Null(CurrentSlot().Read<string>());
        Assert.Contains(workbench.Tabs, tab => tab.TabId == catalogId && tab.Route == "/agents/workflows?tab=workflows");
        var shell = cut.FindComponent<AppShell>().Instance;
        await cut.InvokeAsync(() => shell.SelectTab.InvokeAsync(workflowTab.TabId));
        await cut.Instance.NavigationCompletion;
        Assert.EndsWith("?tab=history", navigation.Uri, StringComparison.Ordinal);
        Assert.Equal("unsaved node label", CurrentSlot().Read<string>());
        draft.CanLeave = () => false;
        await cut.InvokeAsync(() => shell.SelectTab.InvokeAsync(catalogId!));
        await cut.InvokeAsync(() => shell.CloseTab.InvokeAsync(workflowTab.TabId));
        await cut.InvokeAsync(() => shell.CloseBackgroundTabs.InvokeAsync(catalogId!));
        await cut.InvokeAsync(() => shell.CloseTabsToRight.InvokeAsync(catalogId!));
        await cut.InvokeAsync(() => shell.ToggleTabPin.InvokeAsync(workflowTab.TabId));
        await cut.InvokeAsync(() => shell.CloseOtherTabs.InvokeAsync(catalogId!));
        Assert.Equal(workflowTab.TabId, workbench.ActiveTabId);
        Assert.EndsWith("?tab=history", navigation.Uri, StringComparison.Ordinal);
        await cut.InvokeAsync(() => shell.ToggleTabPin.InvokeAsync(workflowTab.TabId));
        draft.CanLeave = null;
        await cut.InvokeAsync(() => shell.CloseTab.InvokeAsync(workflowTab.TabId));
        await cut.Instance.NavigationCompletion;
        draft.Store("late callback");
        Assert.Null(draft.Read<string>());
        await VisitAsync(workflow);
        Assert.NotSame(draft, CurrentSlot());
        Assert.Null(CurrentSlot().Read<string>());

        await VisitAsync("/agents/workflows/new");
        var unsaved = workbench.GetActiveTab()!;
        var newDraft = CurrentSlot();
        newDraft.Store("typed during save");
        await cut.InvokeAsync(() => shell.ToggleTabPin.InvokeAsync(unsaved.TabId));
        var saved = $"/agents/workflows/{Guid.NewGuid():D}";
        await cut.InvokeAsync(() => newDraft.MoveTo(navigation.ToAbsoluteUri(saved)));
        await VisitAsync(saved);
        Assert.Same(newDraft, CurrentSlot());
        Assert.Equal("typed during save", CurrentSlot().Read<string>());
        Assert.Equal(unsaved.Order, workbench.GetActiveTab()!.Order);
        Assert.True(workbench.GetActiveTab()!.IsPinned);
        Assert.DoesNotContain(workbench.Tabs.Concat(workbench.RecentTabs), tab => tab.TabId == unsaved.TabId);

        WorkbenchDraftSlot CurrentSlot() => cut.FindComponent<CascadingValue<WorkbenchDraftSlot>>().Instance.Value!;
        async Task VisitAsync(string route) {
            await cut.InvokeAsync(() => navigation.NavigateTo(route));
            await cut.Instance.NavigationCompletion.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
