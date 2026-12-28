using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.WebUtilities;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Composition;

namespace CanDoItAll.Web.Components.Layout;

public partial class MainLayout
{
    private Task HandleNavigateAsync(string route)
    {
        if (IsLayoutCurrent) {
            Navigation.NavigateTo(route);
        }
        return Task.CompletedTask;
    }

    private Task OpenSettingsFromShellAsync()
        => HandleNavigateAsync("/settings");

    private Task OpenRuntimeCapabilitiesFromShellAsync()
        => HandleNavigateAsync("/settings/runtime-capabilities");

    private Task HandleOpenWorkbenchItemAsync(string tabId) => HandleSelectTabAsync(tabId);

    private Task HandleSelectWorkspaceAsync(string workspaceId)
    {
        if (!IsLayoutCurrent) {
            return Task.CompletedTask;
        }
        var workspace = workspaces.FirstOrDefault(item => item.Id == workspaceId);
        if (workspace is not null)
        {
            Navigation.NavigateTo(workspace.DefaultRoute);
        }

        return Task.CompletedTask;
    }

    private Task HandleSelectTabAsync(string tabId) => RunLayoutWorkAsync(nameof(HandleSelectTabAsync), () => {
        var tab = Workbench.Tabs.FirstOrDefault(candidate => candidate.TabId == tabId);
        if (tab is not null && tab.TabId != Workbench.ActiveTabId && CanLeaveCurrentDefinition()) {
            NavigateToTab(tab);
        }
        return Task.CompletedTask;
    });

    private Task HandleCloseTabAsync(string tabId)
        => CloseTabsAndNavigateAsync(nameof(HandleCloseTabAsync), () => Workbench.CloseAsync(tabId, layoutLifetime.Token),
            tabId == Workbench.ActiveTabId && Workbench.GetActiveTab()?.IsPinned == false);

    private bool CanLeaveCurrentDefinition() => CurrentDefinitionDraft?.CanLeave?.Invoke() != false;

    private Task CloseTabsAndNavigateAsync(string operation, Func<Task> close, bool leavesActive, string? keepId = null) => RunLayoutWorkAsync(operation, async () => {
        if (!leavesActive || Workbench.GetActiveTab() is not { } active) {
            await close();
            return;
        }
        if (!CanLeaveCurrentDefinition()) {
            return;
        }
        var arrival = NavigationCompletion;
        if (!arrival.IsCompleted && Navigation.ToAbsoluteUri(active.Route).AbsolutePath != CurrentUri.AbsolutePath) {
            await close();
            await arrival;
            return;
        }
        var destination = keepId is null
            ? Workbench.Tabs.LastOrDefault(tab => tab.TabId != active.TabId)
            : Workbench.Tabs.FirstOrDefault(tab => tab.TabId == keepId);
        if (destination is not null || keepId is null && active.Route != "/") {
            NavigateToTab(destination, close);
        }
    });

    private Task HandleMoveLeftAsync(string tabId) => RunLayoutWorkAsync(nameof(Workbench.MoveAsync), () => Workbench.MoveAsync(tabId, -1, layoutLifetime.Token));

    private Task HandleMoveRightAsync(string tabId) => RunLayoutWorkAsync(nameof(Workbench.MoveAsync), () => Workbench.MoveAsync(tabId, 1, layoutLifetime.Token));

    private Task HandleTogglePinAsync(string tabId) => RunLayoutWorkAsync(nameof(Workbench.TogglePinAsync), () => Workbench.TogglePinAsync(tabId, layoutLifetime.Token));

    private Task HandleToggleSleepAsync(string tabId) => RunLayoutWorkAsync(nameof(Workbench.ToggleSleepAsync), () => Workbench.ToggleSleepAsync(tabId, layoutLifetime.Token));

    private Task HandleCloseOthersAsync(string tabId) => CloseTabsAndNavigateAsync(nameof(Workbench.CloseOthersAsync),
        () => Workbench.CloseOthersAsync(tabId, layoutLifetime.Token), tabId != Workbench.ActiveTabId, tabId);

    private Task HandleCloseRightAsync(string tabId) => CloseTabsAndNavigateAsync(nameof(Workbench.CloseRightAsync),
        () => Workbench.CloseRightAsync(tabId, layoutLifetime.Token), Workbench.GetActiveTab() is { IsPinned: false } active &&
            active.Order > Workbench.Tabs.FirstOrDefault(tab => tab.TabId == tabId)?.Order, tabId);

    private Task HandleCloseBackgroundAsync(string tabId) => CloseTabsAndNavigateAsync(nameof(Workbench.CloseAllBackgroundAsync),
        () => Workbench.CloseAllBackgroundAsync(tabId, layoutLifetime.Token), tabId != Workbench.ActiveTabId && Workbench.GetActiveTab()?.IsPinned == false, tabId);

    private Task HandleReopenRecentAsync(string tabId) => RunLayoutWorkAsync(nameof(HandleReopenRecentAsync), () => {
        var recent = Workbench.RecentTabs.FirstOrDefault(tab => tab.TabId == tabId);
        if (recent is not null && CanLeaveCurrentDefinition()) {
            NavigateToTab(recent, () => Workbench.ReopenRecentAsync(tabId, layoutLifetime.Token));
        }
        return Task.CompletedTask;
    });

    private Task HandleClearRecentTabsAsync() => RunLayoutWorkAsync(nameof(Workbench.ClearRecentTabsAsync), () => Workbench.ClearRecentTabsAsync(layoutLifetime.Token));

    private void HandleWorkbenchChanged()
        => _ = RunLayoutWorkAsync(nameof(HandleWorkbenchChanged), () => InvokeAsync(() => {
            if (IsLayoutCurrent) {
                ReleaseClosedDefinitionDrafts();
                StateHasChanged();
            }
        }));

    private void HandleLocationChanged(object? sender, LocationChangedEventArgs e) {
        if (!IsLayoutCurrent || !workbenchInitialized) {
            return;
        }
        var read = BeginNavigationRead(e.HistoryEntryState);
        NavigationCompletion = RunLayoutWorkAsync(nameof(HandleLocationChanged), () => InvokeAsync(() => TrackNavigationAsync(read)));
        _ = RunLayoutWorkAsync(nameof(LoadCollaborationShellStateAsync), LoadCollaborationShellStateAsync);
    }

    private void HandleCollaborationChanged(object? sender, EventArgs e) => _ = RefreshCollaborationBadgeAsync();

    private async Task RefreshCollaborationBadgeAsync() {
        try {
            await InvokeAsync(LoadCollaborationShellStateAsync);
        } catch (Exception exception) {
            CollaborationLogger.LogWarning(exception, "Unable to dispatch the Collaboration shell badge refresh.");
        }
    }

    private async Task CloseDeletedProjectTabsAsync(NavigationRead read)
    {
        var projectIds = (await ProjectsService.ListAsync(read.Cancellation.Token))
            .Select(project => project.Id)
            .ToHashSet();
        EnsureCurrent(read);
        var staleProjectTabIds = Workbench.Tabs
            .Where(tab => IsProjectScopedWorkbenchTab(tab) && !projectIds.Contains(tab.ProjectId!.Value))
            .Select(tab => tab.TabId)
            .ToArray();

        if (staleProjectTabIds.Length == 0)
        {
            return;
        }

        var staleActiveTab = Workbench.ActiveTabId is not null &&
            staleProjectTabIds.Contains(Workbench.ActiveTabId, StringComparer.Ordinal);
        await Workbench.CloseTabsAsync(staleProjectTabIds, rememberRecent: false, cancellationToken: read.Cancellation.Token);
        EnsureCurrent(read);

        if (staleActiveTab)
        {
            NavigateToTab(Workbench.GetActiveTab()?.Route ?? "/projects", replace: true);
        }
    }

    private async Task<WorkbenchTabDescriptor> ResolveCurrentTabDescriptorAsync(NavigationRead read)
    {
        var uri = read.Uri;
        var path = uri.AbsolutePath;
        var query = QueryHelpers.ParseQuery(uri.Query);
        var route = $"{path}{uri.Query}";

        if (IsMember && !TryReadProjectSurface(path, "structure", out _) &&
            !TryReadProjectSurface(path, "calendar", out _) && !TryReadProjectProcessesSurface(path, out _, out _)) {
            return CurrentDefinitionTab ?? BuildPageDescriptor(path, route);
        }
        if (CurrentDefinitionTab is { } definition) {
            if (definition.ProjectId is { } ownerId) {
                var owner = await LoadExistingProjectForWorkbenchAsync(ownerId, read);
                if (owner is null) {
                    Navigation.NavigateTo("/projects", replace: true);
                    return BuildPageDescriptor("/projects", "/projects");
                }
                definition = definition with { ProjectName = owner.Name, PhaseName = owner.CurrentPhase };
            }
            return definition with { Title = CurrentDefinitionDraft?.Title ?? definition.Title };
        }

        if (read.ExplicitTab &&
            string.Equals(path, "/projects", StringComparison.OrdinalIgnoreCase) &&
            TryReadGuid(query, "projectId", out var projectId))
        {
            var project = await LoadExistingProjectForWorkbenchAsync(projectId, read);
            if (project is null)
            {
                Navigation.NavigateTo("/projects", replace: true);
                return BuildPageDescriptor("/projects", "/projects");
            }

            return new WorkbenchTabDescriptor(
                $"project:{projectId:N}",
                string.IsNullOrWhiteSpace(project.Name) ? "Project Overview" : project.Name,
                route,
                WorkbenchTabKinds.ProjectOverview,
                ProjectId: projectId,
                ArtifactId: projectId,
                ArtifactKind: "project",
                ArtifactKey: $"project:{projectId:N}",
                RestoreKey: $"project:{projectId:N}",
                ProjectScope: projectId.ToString(),
                ProjectName: project.Name,
                PhaseName: project.CurrentPhase,
                Description: "Wizard-first project overview and editing session.",
                TabGroup: "Projects");
        }

        if (TryReadProjectSurface(path, "structure", out var structureProjectId))
        {
            var project = await LoadExistingProjectForWorkbenchAsync(structureProjectId, read);
            if (project is null)
            {
                Navigation.NavigateTo("/projects", replace: true);
                return BuildPageDescriptor("/projects", "/projects");
            }

            return new WorkbenchTabDescriptor(
                $"project-structure:{structureProjectId:N}",
                $"{project.Name} · Structure",
                route,
                WorkbenchTabKinds.ProjectStructure,
                ProjectId: structureProjectId,
                ArtifactId: structureProjectId,
                ArtifactKind: "project-structure",
                ArtifactKey: $"project-structure:{structureProjectId:N}",
                RestoreKey: $"project-structure:{structureProjectId:N}",
                ProjectScope: structureProjectId.ToString(),
                ProjectName: project.Name,
                PhaseName: project.CurrentPhase,
                Description: "Canvas-driven project structure workbench.",
                TabGroup: "Projects");
        }

        if (TryReadProjectSurface(path, "calendar", out var calendarProjectId))
        {
            var project = await LoadExistingProjectForWorkbenchAsync(calendarProjectId, read);
            if (project is null)
            {
                Navigation.NavigateTo("/projects", replace: true);
                return BuildPageDescriptor("/projects", "/projects");
            }

            return new WorkbenchTabDescriptor(
                $"project-calendar:{calendarProjectId:N}",
                $"{project.Name} · Calendar",
                route,
                WorkbenchTabKinds.ProjectCalendar,
                ProjectId: calendarProjectId,
                ArtifactId: calendarProjectId,
                ArtifactKind: "project-calendar",
                ArtifactKey: $"project-calendar:{calendarProjectId:N}",
                RestoreKey: $"project-calendar:{calendarProjectId:N}",
                ProjectScope: calendarProjectId.ToString(),
                ProjectName: project.Name,
                PhaseName: project.CurrentPhase,
                Description: "Project calendar and scheduled artifact surface.",
                TabGroup: "Projects");
        }

        if (TryReadProjectProcessesSurface(path, out var processProjectId, out var isProjectLiveProcesses))
        {
            var project = await LoadExistingProjectForWorkbenchAsync(processProjectId, read);
            if (project is null)
            {
                Navigation.NavigateTo("/projects", replace: true);
                return BuildPageDescriptor("/projects", "/projects");
            }

            var title = isProjectLiveProcesses
                ? $"{project.Name} · Live Processes"
                : $"{project.Name} · Processes";
            var artifactKind = isProjectLiveProcesses
                ? "process-live-dashboard"
                : "process-workspace";

            return new WorkbenchTabDescriptor(
                isProjectLiveProcesses
                    ? $"project-processes-live:{processProjectId:N}"
                    : $"project-processes:{processProjectId:N}",
                title,
                route,
                WorkbenchTabKinds.Processes,
                ProjectId: processProjectId,
                ArtifactId: processProjectId,
                ArtifactKind: artifactKind,
                ArtifactKey: $"{artifactKind}:{processProjectId:N}",
                RestoreKey: $"{artifactKind}:{processProjectId:N}",
                ProjectScope: processProjectId.ToString("D"),
                ProjectName: project.Name,
                PhaseName: project.CurrentPhase,
                Description: isProjectLiveProcesses
                    ? "Project-scoped live process projection shell."
                    : "Project-scoped process workspace projection shell.",
                TabGroup: "Processes");
        }

        if (string.Equals(path, "/processes", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, "/processes/live", StringComparison.OrdinalIgnoreCase))
        {
            var isLiveProcesses = path.EndsWith("/live", StringComparison.OrdinalIgnoreCase);
            var artifactKind = isLiveProcesses
                ? "process-live-dashboard"
                : "process-workspace";

            return new WorkbenchTabDescriptor(
                isLiveProcesses ? "route:processes-live" : "route:processes",
                isLiveProcesses ? "Live Processes" : "Processes",
                route,
                WorkbenchTabKinds.Processes,
                ArtifactKind: artifactKind,
                ArtifactKey: artifactKind,
                RestoreKey: artifactKind,
                Description: isLiveProcesses
                    ? "Global live process projection shell."
                    : "Global process workspace projection shell.",
                TabGroup: "Processes",
                IsPinned: false);
        }

        if (read.ExplicitTab &&
            string.Equals(path, "/test-lab", StringComparison.OrdinalIgnoreCase) &&
            TryReadGuid(query, "planId", out var testPlanId))
        {
            return new WorkbenchTabDescriptor(
                $"test-plan:{testPlanId:N}",
                "Test Plan",
                route,
                WorkbenchTabKinds.TestPlan,
                ArtifactId: testPlanId,
                ArtifactKind: "test-plan",
                ArtifactKey: $"test-plan:{testPlanId:N}",
                RestoreKey: $"test-plan:{testPlanId:N}",
                Description: "Test plan artifact session.",
                TabGroup: "Testing");
        }

        if (read.ExplicitTab &&
            string.Equals(path, "/prompt-gallery", StringComparison.OrdinalIgnoreCase) &&
            TryReadGuid(query, "promptId", out var promptId))
        {
            return new WorkbenchTabDescriptor(
                $"prompt:{promptId:N}",
                "Prompt Detail",
                route,
                WorkbenchTabKinds.PromptDetail,
                ArtifactId: promptId,
                ArtifactKind: "prompt",
                ArtifactKey: $"prompt:{promptId:N}",
                RestoreKey: $"prompt:{promptId:N}",
                Description: "Prompt detail artifact.",
                TabGroup: "Prompt Gallery");
        }

        return BuildPageDescriptor(path, route);
    }

    private const string ArtifactChangePrefix = WorkbenchNavigation.OpenTabHistoryState + ":";
    private const string PageChangePrefix = "cda-workbench:page:";
    private sealed record TabChange(string EntryState, Func<Task> Commit);
    private TabChange? pendingTabChange;

    private void NavigateToTab(WorkbenchTabState? target, Func<Task>? onArrival = null) {
        var page = target is null or { TabKind: WorkbenchTabKinds.Page };
        var state = page ? null : WorkbenchNavigation.OpenTabHistoryState;
        if (onArrival is not null) {
            state = $"{(page ? PageChangePrefix : ArtifactChangePrefix)}{Guid.NewGuid():N}";
            pendingTabChange = new(state, onArrival);
        }
        NavigateToTab(target?.Route ?? "/", entryState: state);
    }

    private void NavigateToTab(string route, bool replace = false, string? entryState = WorkbenchNavigation.OpenTabHistoryState)
        => Navigation.NavigateTo(route, new NavigationOptions {
            ReplaceHistoryEntry = replace,
            HistoryEntryState = entryState
        });

    private static bool TryReadGuid(IDictionary<string, Microsoft.Extensions.Primitives.StringValues> query, string key, out Guid value)
        => Guid.TryParse(query.TryGetValue(key, out var raw) ? raw.ToString() : null, out value);

    private static bool TryReadProjectSurface(string path, string surfaceSegment, out Guid projectId)
    {
        projectId = Guid.Empty;
        var segments = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 3 &&
               string.Equals(segments[0], "projects", StringComparison.OrdinalIgnoreCase) &&
               Guid.TryParse(segments[1], out projectId) &&
               string.Equals(segments[2], surfaceSegment, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryReadProjectProcessesSurface(string path, out Guid projectId, out bool isLive)
    {
        projectId = Guid.Empty;
        isLive = false;
        var segments = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length is not 3 and not 4 ||
            !string.Equals(segments[0], "projects", StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParse(segments[1], out projectId) ||
            !string.Equals(segments[2], "processes", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (segments.Length == 3)
        {
            return true;
        }

        isLive = string.Equals(segments[3], "live", StringComparison.OrdinalIgnoreCase);
        return isLive;
    }

    private readonly Dictionary<Guid, Guid> projectLifetimes = [];

    private async Task ReviewProjectTabsAsync(CancellationToken token) {
        if (!IsLayoutCurrent || !workbenchInitialized || SharedSession is not { Account.IsAdministrator: false } shell) {
            return;
        }
        var candidates = Workbench.Tabs.Concat(Workbench.RecentTabs).Where(IsProjectScopedWorkbenchTab).ToArray();
        if (candidates.Length == 0) {
            return;
        }
        var ids = candidates.Select(tab => tab.ProjectId!.Value).Distinct().ToArray();
        var lifetimes = await shell.Projects.ReadVisibleLifetimesAsync(token, ids);
        if (!IsLayoutCurrent || SharedSession != shell) {
            return;
        }
        var unavailable = candidates.Where(tab => tab.ProjectId is { } id &&
            (!lifetimes.TryGetValue(id, out var lifetime) || projectLifetimes.GetValueOrDefault(id) != lifetime))
            .Select(tab => tab.TabId).ToArray();
        await Workbench.CloseTabsAsync(unavailable, rememberRecent: false, cancellationToken: token);
    }

    private sealed record ProjectTabInfo(string Name, string CurrentPhase);

    private async Task<ProjectTabInfo?> LoadExistingProjectForWorkbenchAsync(Guid projectId, NavigationRead read) {
        if (SharedSession is { Account.IsAdministrator: false } shell) {
            try {
                var memberProject = await shell.Projects.RequireProjectAsync(projectId, read.Cancellation.Token);
                EnsureCurrent(read);
                projectLifetimes[projectId] = memberProject.LifetimeId;
                return new(memberProject.Name, memberProject.CurrentPhase);
            } catch (UnauthorizedAccessException) {
                EnsureCurrent(read);
                return null;
            }
        }

        var project = await ProjectsService.GetAsync(projectId, read.Cancellation.Token);
        EnsureCurrent(read);
        return project.Id.HasValue ? new(project.Name, project.CurrentPhase) : null;
    }

    internal WorkbenchTabDescriptor BuildPageDescriptor(string path, string route)
    {
        var navigation = ShellNavigation.MatchRoute(path.TrimStart('/'), ShellNavigationContributors);
        var title = CrmHrRouteCatalog.TryResolve(path, out var crmHrRoute)
            ? crmHrRoute.WorkbenchTitle
            : navigation.Title;

        return new WorkbenchTabDescriptor(
            string.Equals(path, "/settings", StringComparison.OrdinalIgnoreCase) ? "route:settings" : BuildPageTabId(path),
            title,
            route,
            string.Equals(path, "/settings", StringComparison.OrdinalIgnoreCase) ? WorkbenchTabKinds.Settings : WorkbenchTabKinds.Page,
            ArtifactKind: navigation.Title,
            ArtifactKey: NormalizeArtifactKey(path),
            RestoreKey: NormalizeArtifactKey(path),
            Description: navigation.Description,
            TabGroup: ResolvePageGroup(path),
            IsPinned: navigation.PinnedByDefault,
            CanClose: !navigation.PinnedByDefault);
    }

    private static bool IsProjectScopedWorkbenchTab(WorkbenchTabState tab)
        => tab.ProjectId.HasValue &&
           tab.TabKind is WorkbenchTabKinds.ProjectOverview or WorkbenchTabKinds.ProjectStructure or WorkbenchTabKinds.ProjectCalendar or WorkbenchTabKinds.Processes or WorkbenchTabKinds.ProcessDefinition;

    private static string ResolveWorkspaceId(string path)
        => path.Trim().ToLowerInvariant() switch
        {
            "/test-lab" => "quality",
            "/scheduler" or "/settings" => "operations",
            _ => "delivery"
        };

    private static string ResolvePageGroup(string path)
    {
        var normalized = path.Trim().ToLowerInvariant();
        if (normalized.StartsWith("/projects/", StringComparison.Ordinal) &&
            (normalized.EndsWith("/processes", StringComparison.Ordinal) ||
             normalized.EndsWith("/processes/live", StringComparison.Ordinal)))
        {
            return "Processes";
        }

        return normalized switch
        {
            var candidate when candidate.StartsWith("/crm-hr", StringComparison.Ordinal) => "CRM / HR",
            var candidate when candidate.StartsWith("/processes", StringComparison.Ordinal) => "Processes",
            "/test-lab" => "Testing",
            "/scheduler" => "Scheduler",
            "/settings" => "Settings",
            _ => "Workspace"
        };
    }

    private static string NormalizeArtifactKey(string path)
        => string.IsNullOrWhiteSpace(path) || string.Equals(path, "/", StringComparison.Ordinal) ? "/" : path.Trim();

    private static string BuildPageTabId(string path)
    {
        var normalized = string.IsNullOrWhiteSpace(path) || string.Equals(path, "/", StringComparison.Ordinal)
            ? "dashboard"
            : path.Trim('/').Replace('/', ':');
        return $"route:{normalized}";
    }
}
