using CanDoItAll.Tests.Support;
using Bunit;
using Bunit.TestDoubles;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Components.Gantt;
using CanDoItAll.Components.Mermaid;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Editing;
using CanDoItAll.Editing;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.Modules.Workbench.Pages;
using CanDoItAll.SharedKernel;
using CanDoItAll.Workbench.Planning.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CanDoItAll.Tests.Components.ProjectStructure;

public sealed class ProjectStructureGanttPanelTests
{
    private static IRenderedComponent<GanttChart> WaitForChart(IRenderedComponent<ProjectStructureGanttPanel> cut) {
        cut.WaitForAssertion(() => {
            var presentation = cut.FindComponent<PlanningGanttSurface>().Instance.Presentation;
            Assert.False(presentation.IsLoading);
            Assert.True(presentation.HasProjection);
            Assert.Null(presentation.LoadError);
        });
        return cut.FindComponent<GanttChart>();
    }

    private static Func<Func<CancellationToken, ValueTask>, Task> GuardRead(Action read) => GuardRead(() => {
        read();
        return Task.CompletedTask;
    });

    private static Func<Func<CancellationToken, ValueTask>, Task> GuardRead(Func<Task> read) => async authorize => {
        await authorize(CancellationToken.None);
        await read();
        await authorize(CancellationToken.None);
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Queued_title_callback_cannot_rebind_to_a_successor_view(bool returnToOriginal) {
        using var context = CreateContext([]);
        var originalId = Guid.NewGuid();
        var successorId = Guid.NewGuid();
        var node = CreateTask("task-a", "Same visible title");
        await SeedProjectTaskAsync(context, originalId, node);
        await SeedProjectTaskAsync(context, successorId, node);
        var callbacks = 0;
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, originalId)
            .Add(component => component.Surface, CreateSurface(context, originalId, node))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => callbacks++)));
        var queued = WaitForChart(cut).Instance.TaskTitleChangeRequested;
        await cut.InvokeAsync(() => cut.Render(parameters => parameters
            .Add(component => component.ProjectId, successorId)
            .Add(component => component.Surface, CreateSurface(context, successorId, node))));
        if (returnToOriginal) {
            await cut.InvokeAsync(() => cut.Render(parameters => parameters
                .Add(component => component.ProjectId, originalId)
                .Add(component => component.Surface, CreateSurface(context, originalId, node))));
        }
        WaitForChart(cut);
        await cut.InvokeAsync(() => queued.InvokeAsync(new(new(node.Id), node.Title, "Obsolete input")));
        Assert.Equal(0, callbacks);
        await using var read = await context.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.All(await read.Set<ProjectObjectRecord>().ToListAsync(), item => Assert.Equal(node.Title, item.Title));
    }

    [Fact]
    public async Task Disposed_Gantt_refresh_cannot_overwrite_a_replacement_project_observation() {
        var projectId = Guid.NewGuid();
        var pending = new TaskCompletionSource<IReadOnlyList<ProjectPartyAssignmentDetail>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bridge = new StubProjectPartyIntegrationBridge([], null, pending);
        using var context = CreateContext(bridge);
        await SeedProjectTaskAsync(context, projectId, CreateTask("task-a", "Original"));
        var first = context.Services.GetRequiredService<GanttFixtureAdmissions>().Values[projectId];
        var publishedLifetimes = new List<Guid?>();
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, CreateTask("task-a", "Original")) with { ExpectedProjectAdmission = first })
            .Add(component => component.ObservationChanged, observation => publishedLifetimes.Add(observation?.ObservedProjectLifetime?.LifetimeId)));
        WaitForChart(cut);
        var refresh = cut.InvokeAsync(() => cut.Render(parameters => parameters
            .Add(component => component.Surface, CreateSurface(context, projectId, CreateTask("task-a", "Late original")) with { ExpectedProjectAdmission = first })));
        await bridge.RefreshRequested.WaitAsync(TimeSpan.FromSeconds(2));
        await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());
        using var replacementContext = CreateContext([]);
        await SeedProjectTaskAsync(replacementContext, projectId, CreateTask("task-b", "Successor"));
        var second = replacementContext.Services.GetRequiredService<GanttFixtureAdmissions>().Values[projectId];
        var replacement = replacementContext.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(replacementContext, projectId, CreateTask("task-b", "Successor")) with { ExpectedProjectAdmission = second })
            .Add(component => component.ObservationChanged, observation => publishedLifetimes.Add(observation?.ObservedProjectLifetime?.LifetimeId)));
        replacement.WaitForAssertion(() => Assert.Equal(second.LifetimeId, publishedLifetimes.Last()));
        var publicationsAtDisposal = publishedLifetimes.Count;
        pending.TrySetResult([]);
        await refresh;
        Assert.Equal(publicationsAtDisposal, publishedLifetimes.Count);
        Assert.Equal(second.LifetimeId, publishedLifetimes.Last());
    }

    private static readonly DateTimeOffset Baseline = new(2026, 7, 15, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Mermaid_export_previews_and_downloads_only_the_gantt_projection_tasks()
    {
        using var context = CreateContext([]);
        var projectId = Guid.NewGuid();
        var predecessor = CreateTask("task-a", "Plan implementation");
        var successor = CreateTask("task-b", "Implement feature");
        var note = CreateTask("note-a", "Architecture note") with
        {
            ObjectType = ProjectObjectType.Note,
            ObjectSubtype = "note"
        };
        var nonTaskWorkItem = CreateTask("work-item-a", "Non-task work item") with
        {
            ObjectSubtype = "feature"
        };
        var systemTask = CreateTask("system-task", "System-managed task") with
        {
            IsSystemManaged = true
        };
        var dependency = new ProjectStructureLink(
            successor.Id,
            predecessor.Id,
            ProjectObjectLinkKind.DependsOn,
            true,
            Guid.NewGuid());
        await SeedProjectTaskAsync(context, projectId, predecessor);
        var surface = CreateSurface(
            context,
            projectId,
            [predecessor, successor, note, nonTaskWorkItem, systemTask],
            [dependency]);

        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, surface)
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));

        WaitForChart(cut);
        cut.Find("[data-testid='project-structure-gantt-export-mermaid']").Click();

        var source = cut.FindComponent<MermaidDiagram>().Instance.Source;
        Assert.NotNull(source);
        Assert.Contains("Plan implementation", source, StringComparison.Ordinal);
        Assert.Contains("Implement feature", source, StringComparison.Ordinal);
        Assert.Contains("after task1", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Architecture note", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Non-task work item", source, StringComparison.Ordinal);
        Assert.DoesNotContain("System-managed task", source, StringComparison.Ordinal);
        Assert.Equal(2, source.Split('\n').Count(line => line.Contains(" :", StringComparison.Ordinal)));
        Assert.NotNull(cut.Find("[data-testid='project-structure-gantt-copy-mermaid']"));

        var download = cut.Find("[data-testid='project-structure-gantt-download-mermaid']");
        Assert.Equal("project-schedule-gantt.mmd", download.GetAttribute("download"));
        Assert.StartsWith("data:text/vnd.mermaid;charset=utf-8,", download.GetAttribute("href"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mermaid_export_is_disabled_without_canonical_tasks()
    {
        using var context = CreateContext([]);
        var projectId = Guid.NewGuid();
        var note = CreateTask("note-a", "Architecture note") with
        {
            ObjectType = ProjectObjectType.Note,
            ObjectSubtype = "note"
        };
        await SeedProjectTaskAsync(context, projectId, note);

        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, note))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));

        WaitForChart(cut);
        Assert.True(cut.Find("[data-testid='project-structure-gantt-export-mermaid']").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("[data-testid='project-structure-gantt-mermaid-dialog']"));
    }

    [Fact]
    public async Task Mermaid_preview_closes_when_project_parameters_become_invalid()
    {
        using var context = CreateContext([]);
        var projectId = Guid.NewGuid();
        await SeedProjectTaskAsync(context, projectId, CreateTask("task-a", "Task"));
        var surface = CreateSurface(context, projectId, CreateTask("task-a", "Task"));
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, surface)
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));

        WaitForChart(cut);
        cut.Find("[data-testid='project-structure-gantt-export-mermaid']").Click();
        Assert.NotEmpty(cut.FindAll("[data-testid='project-structure-gantt-mermaid-dialog']"));

        cut.Render(parameters => parameters
            .Add(component => component.ProjectId, Guid.Empty)
            .Add(component => component.Surface, surface)
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));

        Assert.Empty(cut.FindAll("[data-testid='project-structure-gantt-mermaid-dialog']"));
    }

    [Fact]
    public async Task Projection_only_task_allows_schedule_edits_and_loads_assignments()
    {
        var projectId = Guid.NewGuid();
        using var context = CreateContext(
            [CreateAssignment(projectId, "task-a", "Grace Hopper")]);
        await SeedProjectTaskAsync(context, projectId, CreateTask("task-a", "Projected task"));
        var surface = CreateSurface(context, projectId, CreateTask("task-a", "Projected task"));

        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, surface)
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));

        var chart = WaitForChart(cut);
        var task = Assert.Single(chart.Instance.Tasks);
        Assert.Equal(new GanttAssignment(GanttAssignmentKind.Person, "Grace Hopper"), Assert.Single(task.Assignments));
        Assert.NotNull(chart.Instance.ProjectionOnlySelector);
        Assert.True(chart.Instance.ProjectionOnlySelector(task));
        Assert.Null(chart.Instance.TaskScheduleReadOnlySelector);
        Assert.Null(chart.Instance.TaskTitleReadOnlySelector);
        Assert.True(chart.Instance.AllowTaskEditing);
        Assert.True(chart.Instance.TaskDoubleClicked.HasDelegate);
        const string toolsDialog = "[data-testid='project-structure-gantt-tools-dialog']";
        Assert.Empty(cut.FindAll(toolsDialog));
        cut.Find("[data-testid='project-structure-gantt-projection-warning']").Click();
        Assert.Contains("moving or resizing a bar saves the complete displayed schedule", cut.Find(toolsDialog).TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Schedule_mutation_snapshot_covers_the_entire_rendered_graph()
    {
        var projectId = Guid.NewGuid();
        var start = new DateTimeOffset(2026, 7, 15, 8, 0, 0, TimeSpan.Zero);
        var projectedNode = CreateTask("task-a", "Projected");
        var canonicalNode = CreateTask("task-b", "Canonical") with
        {
            StartUtc = start.AddHours(1),
            EndUtc = start.AddHours(2),
            DurationSeconds = 3600
        };
        var projectedTasks = new[]
        {
            new GanttTask(new GanttTaskId(projectedNode.Id), projectedNode.Title, start, start.AddHours(1)),
            new GanttTask(
                new GanttTaskId(canonicalNode.Id),
                canonicalNode.Title,
                canonicalNode.StartUtc.Value,
                canonicalNode.EndUtc.Value)
        };
        var scheduleChange = new GanttTaskScheduleChangeRequest(
            projectedTasks[0].Id,
            GanttScheduleGesture.ResizeEnd,
            [new GanttTaskDateChange(
                projectedTasks[0].Id,
                start,
                start.AddHours(1),
                start,
                start.AddHours(2),
                true)],
            []);

        var mutation = ProjectStructureGanttScheduleMutationFactory.Create(
            scheduleChange,
            new ProjectStructureSurface(projectId, "Gantt test", [projectedNode, canonicalNode], [], null),
            projectedTasks);

        Assert.Equal(2, mutation.ExpectedTaskSchedules.Count);
        var projectedSnapshot = Assert.Single(
            mutation.ExpectedTaskSchedules,
            snapshot => snapshot.TaskId == projectedTasks[0].Id);
        Assert.Null(projectedSnapshot.StartUtc);
        Assert.Null(projectedSnapshot.EndUtc);
        Assert.Equal(start, projectedSnapshot.ProjectedStartUtc);
        Assert.Equal(start.AddHours(1), projectedSnapshot.ProjectedEndUtc);
        var canonicalSnapshot = Assert.Single(
            mutation.ExpectedTaskSchedules,
            snapshot => snapshot.TaskId == projectedTasks[1].Id);
        Assert.Equal(canonicalNode.StartUtc, canonicalSnapshot.StartUtc);
        Assert.Equal(canonicalNode.EndUtc, canonicalSnapshot.EndUtc);
    }

    [Fact]
    public async Task Schedule_resize_keeps_committed_dates_while_authoritative_reload_is_pending()
    {
        using var context = CreateContext([]);
        var projectId = Guid.NewGuid();
        var taskNode = CreateTask("task-a", "Resize task") with
        {
            StartUtc = Baseline,
            EndUtc = Baseline.AddHours(2),
            DurationSeconds = 7200
        };
        await SeedProjectTaskAsync(context, projectId, taskNode);
        var reloadStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseReload = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, taskNode))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(async () =>
            {
                reloadStarted.TrySetResult(true);
                await releaseReload.Task;
            })));
        var chart = WaitForChart(cut);
        var renderedTask = Assert.Single(chart.Instance.Tasks);
        var proposedEnd = renderedTask.End.AddHours(3);
        var request = new GanttTaskScheduleChangeRequest(
            renderedTask.Id,
            GanttScheduleGesture.ResizeEnd,
            [new GanttTaskDateChange(
                renderedTask.Id,
                renderedTask.Start,
                renderedTask.End,
                renderedTask.Start,
                proposedEnd,
                true)],
            []);

        var resizeTask = cut.InvokeAsync(() => chart.Instance.TaskScheduleChangeRequested.InvokeAsync(request));
        await reloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            cut.WaitForAssertion(() =>
            {
                var committedTask = Assert.Single(cut.FindComponent<GanttChart>().Instance.Tasks);
                Assert.Equal(proposedEnd, committedTask.End);
                Assert.False(cut.FindComponent<GanttChart>().Instance.AllowTaskEditing);
            });
            await using var database = await context.Services
                .GetRequiredService<IDbContextFactory<AppDbContext>>()
                .CreateDbContextAsync();
            var persistedTask = await database.Set<ProjectObjectRecord>()
                .SingleAsync(record => record.ProjectId == projectId && record.NodeKey == taskNode.Id);
            Assert.Equal(proposedEnd, persistedTask.EndUtc);
        }
        finally
        {
            releaseReload.TrySetResult(true);
        }

        await resizeTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(proposedEnd, Assert.Single(cut.FindComponent<GanttChart>().Instance.Tasks).End);
    }

    [Fact]
    public async Task Rejected_schedule_resize_restores_the_rendered_dates()
    {
        using var context = CreateContext([]);
        var projectId = Guid.NewGuid();
        var taskNode = CreateTask("task-a", "Reject stale resize") with
        {
            StartUtc = Baseline,
            EndUtc = Baseline.AddHours(2),
            DurationSeconds = 7200
        };
        await SeedProjectTaskAsync(context, projectId, taskNode);
        var committedCount = 0;
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, taskNode))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => committedCount++)));
        var chart = WaitForChart(cut);
        var renderedTask = Assert.Single(chart.Instance.Tasks);
        var request = new GanttTaskScheduleChangeRequest(
            renderedTask.Id,
            GanttScheduleGesture.ResizeEnd,
            [new GanttTaskDateChange(
                renderedTask.Id,
                renderedTask.Start,
                renderedTask.End.AddMinutes(1),
                renderedTask.Start,
                renderedTask.End.AddHours(3),
                true)],
            []);

        await cut.InvokeAsync(() => chart.Instance.TaskScheduleChangeRequested.InvokeAsync(request));

        var restoredTask = Assert.Single(cut.FindComponent<GanttChart>().Instance.Tasks);
        Assert.Equal(renderedTask.Start, restoredTask.Start);
        Assert.Equal(renderedTask.End, restoredTask.End);
        Assert.Equal(0, committedCount);
        var notification = Assert.Single(context.Services.GetRequiredService<NotificationService>().Messages);
        Assert.Equal(NotificationSeverity.Error, notification.Severity);
        Assert.Equal("Project schedule change rejected", notification.Summary);
    }

    [Fact]
    public async Task Schedule_resize_keeps_committed_dates_when_authoritative_reload_fails()
    {
        using var context = CreateContext([]);
        var projectId = Guid.NewGuid();
        var taskNode = CreateTask("task-a", "Committed resize") with
        {
            StartUtc = Baseline,
            EndUtc = Baseline.AddHours(2),
            DurationSeconds = 7200
        };
        await SeedProjectTaskAsync(context, projectId, taskNode);
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, taskNode))
            .Add(
                component => component.ReadAuthoritativeProject,
                GuardRead(() => Task.FromException(new InvalidOperationException("Reload failed.")))));
        var chart = WaitForChart(cut);
        var renderedTask = Assert.Single(chart.Instance.Tasks);
        var proposedEnd = renderedTask.End.AddHours(3);
        var request = new GanttTaskScheduleChangeRequest(
            renderedTask.Id,
            GanttScheduleGesture.ResizeEnd,
            [new GanttTaskDateChange(
                renderedTask.Id,
                renderedTask.Start,
                renderedTask.End,
                renderedTask.Start,
                proposedEnd,
                true)],
            []);

        await cut.InvokeAsync(() => chart.Instance.TaskScheduleChangeRequested.InvokeAsync(request));

        Assert.Equal(proposedEnd, Assert.Single(cut.FindComponent<GanttChart>().Instance.Tasks).End);
        var notification = Assert.Single(context.Services.GetRequiredService<NotificationService>().Messages);
        Assert.Equal(NotificationSeverity.Warning, notification.Severity);
        Assert.Equal("Project schedule saved; reload required", notification.Summary);
    }

    [Fact]
    public async Task Assignment_load_failure_blocks_chart_with_safe_explicit_error()
    {
        using var context = CreateContext([], new InvalidOperationException("private connection detail"));
        var projectId = Guid.NewGuid();
        await SeedProjectTaskAsync(context, projectId, CreateTask("task-a", "Task"));

        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, CreateTask("task-a", "Task")))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));

        var alert = cut.WaitForElement("[data-testid='project-structure-gantt-load-error']");
        Assert.Empty(cut.FindComponents<GanttChart>());
        Assert.Contains("could not be loaded", alert.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private connection detail", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mutation_feedback_uses_notification_service_instead_of_inline_alerts()
    {
        using var context = CreateContext([]);
        var projectId = Guid.NewGuid();
        var taskNode = CreateTask("task-a", "Task");
        await SeedProjectTaskAsync(context, projectId, taskNode);
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, taskNode)));
        var chart = WaitForChart(cut);
        var task = Assert.Single(chart.Instance.Tasks);

        await cut.InvokeAsync(() => chart.Instance.TaskTitleChangeRequested.InvokeAsync(
            new GanttTaskTitleChangeRequest(task.Id, task.Title, "Updated task")));

        var notification = Assert.Single(context.Services.GetRequiredService<NotificationService>().Messages);
        Assert.Equal(NotificationSeverity.Error, notification.Severity);
        Assert.Equal("Project schedule change unavailable", notification.Summary);
        Assert.Contains("authoritative project data", notification.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("project-structure-gantt-mutation-error", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("project-structure-gantt-mutation-status", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_project_refresh_keeps_chart_mounted_until_authoritative_projection_is_ready()
    {
        var projectId = Guid.NewGuid();
        var refreshAssignments = new TaskCompletionSource<IReadOnlyList<ProjectPartyAssignmentDetail>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var bridge = new StubProjectPartyIntegrationBridge([], null, refreshAssignments);
        using var context = CreateContext(bridge);
        await SeedProjectTaskAsync(context, projectId, CreateTask("task-a", "Before refresh"));
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, CreateTask("task-a", "Before refresh")))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));
        var originalChart = WaitForChart(cut).Instance;

        var refreshTask = cut.InvokeAsync(() => cut.Render(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, CreateTask("task-a", "After refresh")))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { }))));
        await bridge.RefreshRequested.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Same(originalChart, cut.FindComponent<GanttChart>().Instance);
        Assert.False(cut.FindComponent<GanttChart>().Instance.AllowTaskEditing);
        Assert.Contains("Before refresh", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Building the Gantt projection", cut.Markup, StringComparison.Ordinal);
        await cut.InvokeAsync(() => originalChart.TaskDoubleClicked.InvokeAsync(new GanttTaskId("task-a")));
        Assert.Empty(context.Services.GetRequiredService<NotificationService>().Messages);

        refreshAssignments.SetResult([]);
        await refreshTask;

        cut.WaitForAssertion(() =>
        {
            Assert.Same(originalChart, cut.FindComponent<GanttChart>().Instance);
            Assert.True(cut.FindComponent<GanttChart>().Instance.AllowTaskEditing);
            Assert.Contains("After refresh", cut.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Task_double_click_opens_authoritative_details_with_delivery_progress_and_pure_effort()
    {
        var projectId = Guid.NewGuid();
        var assignment = CreateAssignment(projectId, "task-a", "Joe Doe");
        using var context = CreateContext([assignment]);
        var dialogHost = context.Render<DialogHost>();
        var metadata = ProjectObjectMetadataSerializer.Serialize(new ProjectObjectMetadataEnvelope
        {
            WorkItem = new ProjectWorkItemMetadata
            {
                WorkItemKind = ProjectWorkItemKind.Task,
                ExpectedEffortHours = 8m,
                ExpectedEffortUnit = ProjectWorkItemEffortUnit.ManDays,
                ExpectedCostAmount = 900m,
                ExpectedCostCurrencyCode = "USD"
            }
        });
        var startUtc = new DateTimeOffset(2026, 7, 15, 8, 0, 0, TimeSpan.Zero);
        var task = CreateTask("task-a", "Customer acceptance") with
        {
            StartUtc = startUtc,
            EndUtc = startUtc.AddDays(7),
            DurationSeconds = (int)TimeSpan.FromDays(7).TotalSeconds,
            ProgressMode = "progress",
            ProgressPercent = 40,
            MetadataJson = metadata
        };
        task = await SeedProjectTaskAsync(context, projectId, task);
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, task))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));
        var chart = WaitForChart(cut);

        var openTask = cut.InvokeAsync(() => chart.Instance.TaskDoubleClicked.InvokeAsync(new GanttTaskId(task.Id)));

        dialogHost.WaitForElement("[data-testid='project-structure-gantt-task-progress']");
        Assert.Equal(
            "40",
            dialogHost.Find("[data-testid='project-structure-gantt-task-progress']").GetAttribute("value"));
        Assert.Equal(
            "1",
            dialogHost.Find("[data-testid='project-structure-gantt-task-estimate-effort']").GetAttribute("value"));
        Assert.Contains("Joe Doe", dialogHost.Markup, StringComparison.Ordinal);
        dialogHost.Find("[data-testid='project-structure-gantt-task-cancel']").Click();
        await openTask.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Task_double_click_with_person_and_agent_opens_read_only_assignment_details()
    {
        var projectId = Guid.NewGuid();
        var primaryPerson = CreateAssignment(
            projectId,
            "task-a",
            "Joe Doe",
            ProjectPartyType.Person,
            isPrimary: true);
        var agent = CreateAssignment(
            projectId,
            "task-a",
            "Delivery agent",
            ProjectPartyType.AiAgent,
            isPrimary: false);
        using var context = CreateContext([agent, primaryPerson]);
        var dialogHost = context.Render<DialogHost>();
        var task = CreateTask("task-a", "Customer acceptance");
        task = await SeedProjectTaskAsync(context, projectId, task);
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, CreateSurface(context, projectId, task))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));
        var chart = WaitForChart(cut);
        var projectedTask = Assert.Single(chart.Instance.Tasks);
        Assert.Equal(2, projectedTask.Assignments.Count);

        var openTask = cut.InvokeAsync(() =>
            chart.Instance.TaskDoubleClicked.InvokeAsync(new GanttTaskId(task.Id)));

        dialogHost.WaitForElement("[data-testid='project-structure-gantt-task-assignee-readonly']");
        var dialog = dialogHost.FindComponent<ProjectStructureGanttTaskDialog>().Instance;
        Assert.False(dialog.EditModel!.CanChangeDirectAssignee);
        Assert.Equal(
            new ProjectStructureTaskResourceSelection(
                ProjectStructureTaskResourceKind.Person,
                primaryPerson.PartyId),
            dialog.EditModel.Assignee);
        Assert.DoesNotContain(
            context.Services.GetRequiredService<NotificationService>().Messages,
            message => string.Equals(
                message.Summary,
                "Task details unavailable",
                StringComparison.Ordinal));

        dialogHost.Find("[data-testid='project-structure-gantt-task-cancel']").Click();
        await openTask.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Missing_displayed_project_admission_refuses_private_projection_and_prevents_title_persistence() {
        using var context = CreateContext([]);
        var projectId = Guid.NewGuid();
        var node = CreateTask("task-a", "Original");
        await SeedProjectTaskAsync(context, projectId, node);
        var surface = CreateSurface(context, projectId, node) with { ExpectedProjectAdmission = null };
        var committed = 0;
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.Surface, surface)
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => committed++)));
        cut.WaitForElement("[data-testid='project-structure-gantt-load-error']");
        Assert.Empty(cut.FindComponents<GanttChart>());
        Assert.Equal(0, committed);
        await using var read = await context.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.Equal(node.Title, (await read.Set<ProjectObjectRecord>().SingleAsync(row => row.ProjectId == projectId && row.NodeKey == node.Id)).Title);
    }

    [Fact]
    public async Task Title_edit_cannot_write_or_retarget_after_its_displayed_opening_retires_before_SQL() {
        var pause = new GanttMutationPause();
        using var context = CreateContext(new StubProjectPartyIntegrationBridge([], null), pause);
        var originalId = Guid.NewGuid();
        var nextId = Guid.NewGuid();
        var original = CreateTask("task-a", "Original project task");
        var next = CreateTask("task-a", "Next project task");
        await SeedProjectTaskAsync(context, originalId, original);
        await SeedProjectTaskAsync(context, nextId, next);
        var cut = context.Render<ProjectStructureGanttPanel>(parameters => parameters
            .Add(component => component.ProjectId, originalId)
            .Add(component => component.Surface, CreateSurface(context, originalId, original))
            .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { })));
        var chart = WaitForChart(cut);
        var edit = cut.InvokeAsync(() => chart.Instance.TaskTitleChangeRequested.InvokeAsync(new(new(original.Id), original.Title, "Changed original")));
        await pause.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try {
            await cut.InvokeAsync(() => cut.Render(parameters => parameters
                .Add(component => component.ProjectId, nextId)
                .Add(component => component.Surface, CreateSurface(context, nextId, next))
                .Add(component => component.ReadAuthoritativeProject, GuardRead(() => { }))));
        } finally {
            pause.Release.TrySetResult();
        }
        await edit.WaitAsync(TimeSpan.FromSeconds(5));
        await using var read = await context.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.Equal(original.Title, (await read.Set<ProjectObjectRecord>().SingleAsync(row => row.ProjectId == originalId)).Title);
        Assert.Equal(next.Title, (await read.Set<ProjectObjectRecord>().SingleAsync(row => row.ProjectId == nextId)).Title);
    }

    private static BunitContext CreateContext(
        IReadOnlyList<ProjectPartyAssignmentDetail> assignments,
        Exception? assignmentFailure = null)
        => CreateContext(new StubProjectPartyIntegrationBridge(assignments, assignmentFailure));

    private static BunitContext CreateContext(StubProjectPartyIntegrationBridge bridge, GanttMutationPause? pause = null) {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddLogging();
        context.Services.AddSingleton<NotificationService>();
        context.Services.AddSingleton<IProjectPartyIntegrationBridge>(bridge);
        context.Services.AddSingleton(bridge);
        context.Services.AddSingleton<ProjectStructureGanttProjectionAdapter>();
        var (workbenchService, dbContextFactory, clock, owners) = CreateWorkbenchService();
        context.Services.AddSingleton(dbContextFactory);
        context.Services.AddSingleton(owners);
        context.Services.AddSingleton(new GanttFixtureAdmissions());
        context.Services.AddSingleton<IClock>(clock);
        var mutationService = new ProjectStructureGanttMutationService(
            pause is null ? owners.WorkbenchFactory : new PausedGanttFactory(owners.WorkbenchFactory, pause),
            owners.Projects,
            owners.Transactions,
                owners.MutationScopes,
            clock,
            NullLogger<ProjectStructureGanttMutationService>.Instance);
        context.Services.AddSingleton(mutationService);
        context.Services.AddSingleton(workbenchService);
        var workAssignments = new ProjectWorkAssignmentService(
            owners.WorkbenchFactory,
            owners.WorkbenchOptions,
            owners.Transactions,
            owners.Projects,
            owners.Admissions,
            new ProjectAssignmentChanges(new CanDoItAll.Infrastructure.Editing.EditingChangeFeed(),
                new(CanDoItAll.Editing.EditingScopeKind.Dataset, owners.Admissions.DatabaseProfileId), new()),
            bridge,
            new ProjectWorkAssignmentQueryService(owners.WorkbenchFactory),
            new ProjectWorkAssignmentStructureChanges(owners.WorkbenchOptions, owners.Transactions,
                owners.Admissions, new ProjectStructureChangeFeed(), new ProjectStructureChangeSession()),
            new ProjectStructureWorkItemAssignmentRevisionService(
                clock, owners.WorkbenchOptions, owners.Transactions, owners.Admissions),
            NullLogger<ProjectWorkAssignmentService>.Instance);
        var assigneeService = new ProjectStructureWorkItemAssigneeService(
            bridge,
            workbenchService,
            workAssignments, owners.WorkbenchFactory, owners.MutationScopes, owners.Transactions);
        var taskResourceService = new ProjectStructureTaskResourceService(
            assigneeService,
            null!,
            null!,
            null!,
            null!,
            workbenchService);
        context.Services.AddSingleton(taskResourceService);
        var rowOrderService = new ProjectStructureGanttRowOrderService(null!, workbenchService);
        context.Services.AddSingleton(rowOrderService);
        var taskResourceCostService = new ProjectStructureTaskResourceCostService([]);
        context.Services.AddSingleton(taskResourceCostService);
        var estimateRefreshService = new ProjectStructureTaskEstimateRefreshService(taskResourceCostService);
        context.Services.AddSingleton(estimateRefreshService);
        context.Services.AddSingleton(new ProjectStructureTaskCreationService(
            null!,
            null!,
            rowOrderService,
            workbenchService,
            estimateRefreshService,
            NullLogger<ProjectStructureTaskCreationService>.Instance));
        var taskApplicationService = new ProjectStructureTaskApplicationService(
            assigneeService,
            estimateRefreshService,
            new ProjectStructureTaskEditCompensationService(
                owners.WorkbenchFactory,
                owners.MutationScopes,
                clock),
            workbenchService,
            NullLogger<ProjectStructureTaskApplicationService>.Instance);
        var taskDetailsService = new ProjectStructureTaskDetailsService(
            mutationService,
            taskApplicationService);
        context.Services.AddSingleton(taskDetailsService);
        var currencyFormatter = new StubCurrencyFormatter();
        context.Services.AddSingleton<ICurrencyFormatter>(currencyFormatter);
        var taskPricingCommitService = new ProjectStructureTaskPricingCommitService(
            workbenchService,
            estimateRefreshService,
            new ProjectStructureTaskPricingPersistenceService(owners.WorkbenchFactory, owners.MutationScopes, clock),
            NullLogger<ProjectStructureTaskPricingCommitService>.Instance);
        context.Services.AddSingleton(taskPricingCommitService);
        var taskResourceAttachmentService = new ProjectStructureTaskResourceAttachmentService(
            taskResourceService,
            taskPricingCommitService,
            NullLogger<ProjectStructureTaskResourceAttachmentService>.Instance);
        context.Services.AddSingleton(taskResourceAttachmentService);
        var editingChanges = new EditingChangeFeed();
        var taskEditing = new ProjectStructureTaskEditingSessions(
            new(owners.WorkbenchFactory, owners.Transactions, owners.Admissions, bridge, new()), editingChanges,
            new EditingUiTestAccess(), new ProjectChanges(editingChanges,
                new(EditingScopeKind.Dataset, owners.Admissions.DatabaseProfileId), new(), []), NullLogger<EditingObservation>.Instance, owners.Admissions);
        context.Services.AddSingleton(taskEditing);
        context.Services.AddScoped(serviceProvider => new ProjectStructureGanttTaskEditCoordinator(
            taskResourceService,
            taskResourceCostService,
            taskDetailsService,
            taskEditing,
            taskResourceAttachmentService,
            serviceProvider.GetRequiredService<DialogService>(),
            serviceProvider.GetRequiredService<NotificationService>(),
            currencyFormatter,
            NullLogger<ProjectStructureGanttTaskEditCoordinator>.Instance));
        return context;
    }

    private static async Task<ProjectStructureNode> SeedProjectTaskAsync(
        BunitContext context,
        Guid projectId,
        ProjectStructureNode taskNode)
    {
        await using var database = await context.Services
            .GetRequiredService<IDbContextFactory<AppDbContext>>()
            .CreateDbContextAsync();
        var project = new Project
        {
            Id = projectId,
            Name = "Gantt panel test",
            Slug = $"gantt-panel-{projectId:N}",
            CreatedAtUtc = Baseline,
            UpdatedAtUtc = Baseline
        };
        database.Set<Project>().Add(project);
        var record = new ProjectObjectRecord
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            NodeKey = taskNode.Id,
            ObjectType = ProjectObjectType.WorkItem,
            ObjectSubtype = "task",
            Title = taskNode.Title,
            ParentNodeKey = taskNode.ParentId ?? string.Empty,
            Subtitle = taskNode.Subtitle,
            Notes = taskNode.Notes,
            Status = taskNode.Status,
            ProgressMode = taskNode.ProgressMode,
            ProgressPercent = taskNode.ProgressPercent,
            MetadataJson = taskNode.MetadataJson,
            MarkersJson = "[]",
            StartUtc = taskNode.StartUtc,
            EndUtc = taskNode.EndUtc,
            DurationSeconds = taskNode.DurationSeconds,
            CreatedAtUtc = Baseline,
            UpdatedAtUtc = Baseline
        };
        database.Set<ProjectObjectRecord>().Add(record);
        foreach (var assignment in context.Services.GetRequiredService<StubProjectPartyIntegrationBridge>().FixtureAssignments
            .Where(assignment => assignment.ProjectId == projectId && assignment.NodeKey == taskNode.Id)) {
            database.Set<ProjectWorkAssignmentRecord>().Add(new() {
                Id = assignment.Id, ProjectId = projectId, ProjectLifetimeId = project.LifetimeId, PartyId = assignment.PartyId,
                PartyOrganizationAffiliationId = assignment.PartyAffiliationId, NodeKey = assignment.NodeKey, IsPrimary = assignment.IsPrimary,
                AllocationPercent = assignment.AllocationPercent, StartsAtUtc = assignment.StartsAtUtc, EndsAtUtc = assignment.EndsAtUtc,
                Source = assignment.Source, Notes = assignment.Notes
            });
        }
        await database.SaveChangesAsync();
        var owners = context.Services.GetRequiredService<WorkbenchOwnerInMemoryFixture>();
        var snapshot = Assert.IsType<ProjectRecordQueryItem>(await owners.Projects.GetAsync(projectId));
        context.Services.GetRequiredService<GanttFixtureAdmissions>().Values[projectId] = owners.MutationScopes.BindSnapshot(snapshot);
        return taskNode with { RecordId = record.Id, ProjectId = projectId };
    }

    private static (
        ProjectWorkbenchService Service,
        IDbContextFactory<AppDbContext> DbContextFactory,
        IClock Clock,
        WorkbenchOwnerInMemoryFixture Owners) CreateWorkbenchService()
    {
        AppDbContextModelRegistry.ConfigureAssemblies(
        [
            typeof(Project).Assembly,
            typeof(ProjectObjectRecord).Assembly
        ]);
        var owners = new WorkbenchOwnerInMemoryFixture("gantt-panel", ignoreTransactionWarning: true);
        var options = owners.CompleteOptions;
        var factory = new TestDbContextFactory(options);
        var clock = new FixedClock();
        return (
            new ProjectWorkbenchService(
                owners.WorkbenchFactory,
                owners.MutationScopes,
                owners.Projects,
                clock,
                new ProjectAssetStorageService(
                    null!,
                    new ProjectAssetCreationService(),
                    null!),
                null!,
                null!,
                null!,
                null!,
                null!,
                null!),
            factory,
            clock,
            owners);
    }

    private sealed class GanttFixtureAdmissions {
        public Dictionary<Guid, ProjectWriteAdmission> Values { get; } = [];
    }

    private sealed class GanttMutationPause {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class PausedGanttFactory(IDbContextFactory<WorkbenchDbContext> inner, GanttMutationPause pause) : IDbContextFactory<WorkbenchDbContext> {
        public WorkbenchDbContext CreateDbContext() => inner.CreateDbContext();
        public async Task<WorkbenchDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) {
            pause.Started.TrySetResult();
            await pause.Release.Task.WaitAsync(cancellationToken);
            return await inner.CreateDbContextAsync(cancellationToken);
        }
    }

    private static ProjectStructureSurface CreateSurface(BunitContext context, Guid projectId, params ProjectStructureNode[] nodes)
        => CreateSurface(context, projectId, nodes, []);

    private static ProjectStructureSurface CreateSurface(
        BunitContext context, Guid projectId,
        IReadOnlyList<ProjectStructureNode> nodes,
        IReadOnlyList<ProjectStructureLink> links)
        => new(projectId, "Gantt test", nodes, links, null) {
            ExpectedProjectAdmission = context.Services.GetRequiredService<GanttFixtureAdmissions>().Values.GetValueOrDefault(projectId)
        };

    private static ProjectStructureNode CreateTask(string id, string title)
        => new(
            Id: id,
            ParentId: null,
            ObjectType: ProjectObjectType.WorkItem,
            ObjectSubtype: "task",
            Title: title,
            Subtitle: string.Empty,
            Status: "Planned",
            Notes: string.Empty,
            Route: string.Empty,
            ArtifactKind: string.Empty,
            ArtifactId: null,
            MediaRelativePath: string.Empty,
            MediaContentType: string.Empty,
            MediaOriginalFileName: string.Empty,
            X: 0,
            Y: 0,
            VisualProfile: new ProjectObjectVisualProfile("pill", "#2563eb", "TK", "Task"),
            Badges: [],
            ProgressMode: string.Empty,
            ProgressPercent: 0,
            MarkerIcon: string.Empty,
            MarkerTone: string.Empty,
            MarkerLabel: string.Empty,
            Markers: [],
            Priority: 0);

    private static ProjectPartyAssignmentDetail CreateAssignment(
        Guid projectId,
        string nodeKey,
        string displayName,
        ProjectPartyType partyType = ProjectPartyType.Person,
        bool isPrimary = false)
        => new(
            Guid.NewGuid(),
            projectId,
            Guid.NewGuid(),
            ProjectPartyAssignmentRole.WorkItemAssignee,
            displayName,
            partyType == ProjectPartyType.Person ? "Person" : "AI agent",
            partyType,
            nodeKey,
            isPrimary,
            null,
            null,
            null,
            string.Empty,
            string.Empty);

    private sealed class StubProjectPartyIntegrationBridge(
        IReadOnlyList<ProjectPartyAssignmentDetail> assignments,
        Exception? assignmentFailure,
        TaskCompletionSource<IReadOnlyList<ProjectPartyAssignmentDetail>>? refreshAssignments = null)
        : IProjectPartyIntegrationBridge, IProjectWorkAssignmentPartyFacts {
        private readonly TaskCompletionSource<bool> refreshRequested = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
        private int assignmentRequestCount;

        public Task RefreshRequested => refreshRequested.Task;
        public IReadOnlyList<ProjectPartyAssignmentDetail> FixtureAssignments => assignments;

        public Task<IReadOnlyList<ProjectPartyAssignmentDetail>> ListAssignmentsDetailedAsync(
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref assignmentRequestCount) > 1 && refreshAssignments is not null)
            {
                refreshRequested.TrySetResult(true);
                return refreshAssignments.Task;
            }

            return assignmentFailure is null
                ? Task.FromResult(assignments)
                : Task.FromException<IReadOnlyList<ProjectPartyAssignmentDetail>>(assignmentFailure);
        }

        public async Task<IReadOnlyList<ProjectPartyAssignmentDetail>> ListAssignmentsDetailedAsync(
            Guid projectId,
            IReadOnlyCollection<ProjectPartyAssignmentRole> roles,
            CancellationToken cancellationToken = default)
        {
            var allAssignments = await ListAssignmentsDetailedAsync(projectId, cancellationToken);
            var allowedRoles = roles.ToHashSet();
            return allAssignments.Where(assignment => allowedRoles.Contains(assignment.Role)).ToArray();
        }

        public async Task<IReadOnlyList<ProjectWorkItemAssigneeBinding>> ListWorkItemAssigneeBindingsAsync(
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            var allAssignments = await ListAssignmentsDetailedAsync(projectId, cancellationToken);
            return allAssignments
                .Where(assignment => assignment.Role == ProjectPartyAssignmentRole.WorkItemAssignee)
                .Select(assignment => new ProjectWorkItemAssigneeBinding(
                    assignment.ProjectId,
                    assignment.NodeKey,
                    assignment.PartyId,
                    assignment.PartyType))
                .ToArray();
        }

        public Task<IReadOnlyDictionary<Guid, ProjectPortfolioPartyContext>> GetPortfolioContextsAsync(
            IReadOnlyCollection<Guid> projectIds,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<ProjectPartyOption>> ListPartyOptionsAsync(
            Guid projectId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProjectPartyOption?> GetPartyOptionAsync(
            Guid partyId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, ProjectWorkAssignmentPartyFact>> ReadForMutationAsync(
            IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, ProjectWorkAssignmentPartyFact>>(assignments.Where(assignment => partyIds.Contains(assignment.PartyId))
                .DistinctBy(assignment => assignment.PartyId).ToDictionary(assignment => assignment.PartyId,
                    assignment => new ProjectWorkAssignmentPartyFact(assignment.PartyId, assignment.PartyType, assignment.PartyDisplayName)));

        public Task<Error?> ValidateAffiliationsForMutationAsync(
            IReadOnlyCollection<ProjectWorkAssignmentAffiliationRequirement> requirements,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("This Gantt projection fixture does not configure party mutations.");

        public Task<Guid?> FindParticipationProjectForMutationAsync(Guid assignmentId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("This Gantt projection fixture does not configure party mutations.");

        public Task<ProjectAssignmentObservation?> ReadParticipationForMutationAsync(Guid assignmentId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("This Gantt projection fixture does not configure participation mutations.");

        public Task<Result<Guid>> SaveAssignmentAsync(
            ProjectPartyAssignmentUpsertRequest request,
            CancellationToken cancellationToken = default, Action<ProjectAssignmentSaveReceipt>? onCommitted = null)
            => throw new NotSupportedException();

        public Task<Result> ReplaceNodeAssignmentsAsync(
            Guid projectId,
            ProjectNodeReference nodeReference,
            IReadOnlyList<ProjectPartyAssignmentUpsertRequest> desiredAssignments,
            IReadOnlyList<ProjectPartyAssignmentRole> targetRoles,
            CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
            IReadOnlyCollection<ProjectPartyAssignmentConcurrencySnapshot>? expectedAssignments = null)
            => throw new NotSupportedException();

        public Task DeleteAssignmentAsync(
            Guid assignmentId,
            CancellationToken cancellationToken = default,
        ProjectAssignmentReference? expectedReference = null, ProjectAssignmentObservation? original = null,
            Action<ProjectAssignmentDeleteReceipt>? onCommitted = null)
            => throw new NotSupportedException();

        public Task DeleteAssignmentsForNodesAsync(
            Guid projectId,
            IReadOnlyCollection<ProjectNodeReference> nodeReferences,
            CancellationToken cancellationToken = default,
        ProjectAssignmentReference? expectedReference = null)
            => throw new NotSupportedException();

        public Task DeleteAssignmentsForProjectAsync(
            Guid projectId,
            CancellationToken cancellationToken = default,
        ProjectAssignmentReference? expectedReference = null)
            => throw new NotSupportedException();

        public Task MoveAssignmentsToProjectAsync(
            ProjectPartyAssignmentMoveOperationId operationId,
            Guid sourceProjectId,
            IReadOnlyCollection<ProjectNodeReference> nodeReferences,
            Guid targetProjectId,
            CancellationToken cancellationToken = default,
        ProjectAssignmentReference? sourceReference = null,
        ProjectWriteAdmission? expectedTargetAdmission = null)
            => throw new NotSupportedException();

        public Task<Result<ProjectPartyQuickCreateResult>> CreatePartyAsync(
            ProjectPartyQuickCreateRequest request,
            CancellationToken cancellationToken = default,
            Func<CancellationToken, ValueTask>? authorizeCommit = null,
            Func<CancellationToken, ValueTask>? authorizeRead = null)
            => throw new NotSupportedException();
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext()
            => new(options);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(CreateDbContext());
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset GetUtcNow()
            => new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class StubCurrencyFormatter : ICurrencyFormatter
    {
        public string CurrencyCode => "USD";

        public string Format(decimal value)
            => $"USD {value:0.##}";
    }
}
