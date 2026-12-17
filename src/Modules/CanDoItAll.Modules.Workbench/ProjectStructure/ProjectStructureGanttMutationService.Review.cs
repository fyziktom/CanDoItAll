using System.Globalization;
using CanDoItAll.Components.Gantt;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed partial class ProjectStructureGanttMutationService {
    internal async Task<ReviewedProjectEdit> ReviewAsync(SharedStructureGraph graph, ProjectEdit[] edits,
        ProjectStructureAgentContext owner, ProjectStructureLeaseService leases,
        Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        if (graph.Plan is not { IsValid: true } plan) {
            throw new ProjectEditRefusedException(ProjectEditBlock.NoPlan);
        }
        var project = graph.Project.ProjectId;
        await using var preview = await dbContextFactory.CreateDbContextAsync(token);
        var state = await ReadRowsAsync(preview, project, token);
        var rows = plan.Tasks.Select(task => task.Id.Value).ToArray();
        var visible = graph.Nodes.Where(node => node.Kind == ProjectObjectType.WorkItem && node.Subtype == TaskSubtype)
            .ToDictionary(node => node.Id, StringComparer.Ordinal);
        if (rows.Any(id => !visible.TryGetValue(id, out var node) || !state.TasksByNodeKey.TryGetValue(id, out var record)
            || record.Id != node.RecordId || record.UpdatedAtUtc != node.UpdatedAtUtc || record.Title != node.Title) ||
            !plan.Dependencies.Select(edge => (edge.PredecessorId.Value, edge.SuccessorId.Value)).ToHashSet()
                .SetEquals(state.Dependencies.Select(edge => (edge.PredecessorId, edge.SuccessorId)))) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
        }
        var keys = edits.Select(_ => ProjectStructureGanttMutationConventions.CreateCustomTaskId()).ToArray();
        var versions = Versions(state);
        var links = Links(state);
        var description = StageReview(preview, state, rows, edits, keys, clock.GetUtcNow());
        return new(description, current => leases.RunWithProjectMutationLeaseAsync(project, null, owner,
            "review-project-plan", ct => ExecuteAsync(project, (context, fresh, now, _) => {
                if (!versions.SequenceEqual(Versions(fresh)) || !links.SequenceEqual(Links(fresh)) ||
                    description != StageReview(context, fresh, rows, edits, keys, now)) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
                }
                return Task.FromResult(Result([]));
            }, ct, owner, authorize), current));

        static (Guid, string, DateTimeOffset)[] Versions(MutationState state) => state.TasksByNodeKey.Values
            .OrderBy(row => row.Id).Select(row => (row.Id, row.NodeKey, row.UpdatedAtUtc)).ToArray();
        static (Guid, string, string)[] Links(MutationState state) => state.Dependencies.OrderBy(edge => edge.Record.Id)
            .Select(edge => (edge.Record.Id, edge.PredecessorId, edge.SuccessorId)).ToArray();
    }

    private static string StageReview(WorkbenchDbContext context, MutationState state, string[] rows, ProjectEdit[] edits,
        GanttTaskId[] keys, DateTimeOffset now) {
        var edges = state.Dependencies.ToList();
        var tasks = new Dictionary<string, ProjectObjectRecord>(state.TasksByNodeKey, StringComparer.Ordinal);
        var current = state with { TasksByNodeKey = tasks, Dependencies = edges };
        var created = new List<ProjectObjectRecord>();
        var lines = new List<string>();
        ProjectObjectRecord Resolve(int? row) {
            if (row is > 0 && row <= rows.Length) {
                return RequireEditableTask(state, new(rows[row.Value - 1]));
            }
            if (row is < 0 && row >= -created.Count) {
                return created[-row.Value - 1];
            }
            throw new ProjectStructureGanttMutationException(ProjectStructureGanttMutationErrorCode.TaskNotFound,
                "The task reference does not match a current row or an earlier addition.");
        }
        void Link(ProjectObjectRecord from, ProjectObjectRecord to, bool remove) {
            if (from == to) {
                throw new ProjectStructureGanttMutationException(ProjectStructureGanttMutationErrorCode.CycleDetected,
                    "A task cannot depend on itself.");
            }
            if (remove) {
                var existing = edges.SingleOrDefault(edge => edge.SuccessorId == to.NodeKey && edge.PredecessorId == from.NodeKey)
                    ?? throw new ProjectStructureGanttMutationException(ProjectStructureGanttMutationErrorCode.DependencyNotFound,
                        "The requested finish-to-start dependency does not exist.");
                RejectSystemManaged(existing);
                edges.Remove(existing);
                context.Remove(existing.Record);
            } else {
                RejectDuplicateDependency(edges, from.NodeKey, to.NodeKey);
                var link = NewDependencyRecord(Guid.NewGuid(), state.ProjectId, from.NodeKey, to.NodeKey, now);
                edges.Add(new(link, from.NodeKey, to.NodeKey));
                context.Add(link);
            }
            from.UpdatedAtUtc = now;
            to.UpdatedAtUtc = now;
            lines.Add($"{(remove ? "−" : "+")} {from.Title} → {to.Title}");
        }
        for (var i = 0; i < edits.Length; i++) {
            var edit = edits[i];
            if (edit.Minutes is < 1 or > 525600) {
                throw new ProjectEditRefusedException(ProjectEditBlock.InvalidDuration);
            }
            if (edit.StartUtc is { Offset.Ticks: not 0 }) {
                throw Invalid();
            }
            if (edit.Kind is ProjectEditKind.AddDependency or ProjectEditKind.RemoveDependency) {
                if (edit.After is null or 0 || edit.Row is null or 0) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.MissingDependency);
                }
                if (edit.Title is not null || edit.Notes is not null || edit.StartUtc.HasValue || edit.Minutes.HasValue || edit.Progress.HasValue) {
                    throw Invalid();
                }
                Link(Resolve(edit.After), Resolve(edit.Row), edit.Kind == ProjectEditKind.RemoveDependency);
                continue;
            }
            ProjectObjectRecord task;
            if (edit.Kind == ProjectEditKind.AddTask) {
                if (edit.Row.HasValue) {
                    throw Invalid();
                }
                if (edit.Title is null) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.MissingTaskTitle);
                }
                var previous = edit.After is null ? null : Resolve(edit.After);
                if (previous is { EndUtc: null }) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.NoPlan);
                }
                var start = edit.StartUtc ?? previous?.EndUtc ?? throw new ProjectEditRefusedException(ProjectEditBlock.MissingStart);
                if (previous?.EndUtc > start) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.PredecessorOverlap);
                }
                var duration = edit.Minutes is { } minutes
                    ? TimeSpan.FromMinutes(minutes)
                    : ProjectStructureGanttProjectionOptions.DefaultBarDuration;
                var id = keys[i];
                if (state.AllObjectsByNodeKey.ContainsKey(id.Value)) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
                }
                var parent = state.AllObjectsByNodeKey.Values.FirstOrDefault(node => !node.IsSystemManaged &&
                    node.ObjectType == ProjectObjectType.ProjectBlock && node.ObjectSubtype == "backlog" && node.Title == "Main" &&
                    node.ParentNodeKey == ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(state.ProjectId));
                var x = (previous?.PositionX ?? parent?.PositionX ?? 0) + 360;
                var y = previous?.PositionY ?? parent?.PositionY ?? 0;
                var attempts = state.AllObjectsByNodeKey.Count + created.Count;
                while (state.AllObjectsByNodeKey.Values.Concat(created).Any(other =>
                    Math.Abs(other.PositionX - x) < 320 && Math.Abs(other.PositionY - y) < 240)) {
                    if (attempts-- <= 0) {
                        throw Invalid();
                    }
                    y += 260;
                }
                task = CreatePlannedTask(state.ProjectId, new(id, edit.Title.Trim(), start, start.Add(duration)),
                    parent?.NodeKey ?? ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(state.ProjectId), x, y, now);
                created.Add(task);
                tasks.Add(task.NodeKey, task);
                context.Add(task);
                var length = duration.Minutes == 0 ? $"{(int)duration.TotalHours} h" : $"{(int)duration.TotalMinutes} min";
                lines.Add($"+ {task.Title} · {Range(task)} · {length}{(edit.Minutes is null ? " (*)" : "")}");
                if (previous is not null) {
                    Link(previous, task, false);
                }
            } else {
                if (edit.Kind != ProjectEditKind.EditTask || edit.After.HasValue) {
                    throw Invalid();
                }
                if (edit.Row is not > 0) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.MissingTarget);
                }
                if (edit.Title is null && edit.Progress is null && edit.Minutes is null && edit.StartUtc is null &&
                    edit.Priority is null && edit.Status is null && edit.Notes is null) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.MissingChange);
                }
                task = Resolve(edit.Row);
                if (edit.Title is not null) {
                    lines.Add($"{task.Title} → {edit.Title.Trim()}");
                    task.Title = edit.Title.Trim();
                }
                if (edit.StartUtc.HasValue || edit.Minutes.HasValue) {
                    var start = edit.StartUtc ?? task.StartUtc ?? throw new ProjectEditRefusedException(ProjectEditBlock.MissingStart);
                    var duration = edit.Minutes is { } minutes ? TimeSpan.FromMinutes(minutes)
                        : task.EndUtc - task.StartUtc ?? throw new ProjectEditRefusedException(ProjectEditBlock.NoPlan);
                    ApplyDates(task, start, start.Add(duration), now);
                    lines.Add($"{task.Title} · {Range(task)}");
                }
                task.UpdatedAtUtc = now;
            }
            if (edit.Notes is { } notes) {
                task.Notes = notes.Trim();
                lines.Add($"{task.Title} · Notes → {task.Notes}");
            }
            if (edit.Priority is { } priority) {
                lines.Add($"{task.Title} · Priority {task.Priority} → {priority}");
                task.Priority = priority;
            }
            if (edit.Status is { } status) {
                var progress = ProjectWorkbenchObjectModeling.ResolveStatusBackedProgress(status.ToString());
                lines.Add($"{task.Title} · {task.Status} → {status} · {task.ProgressPercent} % → {progress.Percent} %");
                task.Status = status.ToString();
                task.ProgressMode = progress.Mode;
                task.ProgressPercent = progress.Percent;
            }
            if (edit.Progress is { } percent) {
                var progress = ProjectNodeInitialProgress.FromPreset("progress", percent);
                task.ProgressMode = progress.Mode;
                task.ProgressPercent = progress.Percent;
                lines.Add($"{task.Title} · {percent} %");
            }
        }
        ValidateGraph(current.TaskIds, edges);
        var shifted = SharedProjectEdits.ChangesSchedule(edits) ? ShiftConstrainedSuccessors(current, edges, now) : Enumerable.Empty<string>();
        foreach (var id in shifted.Order(StringComparer.Ordinal)) {
            if (tasks[id].IsSystemManaged || !rows.Contains(id, StringComparer.Ordinal) && !created.Contains(tasks[id])) {
                throw Invalid();
            }
            lines.Add($"↳ {tasks[id].Title} · {Range(tasks[id])}");
        }
        ValidateGraphAndSchedule(current);
        return string.Join('\n', lines);

        static string Range(ProjectObjectRecord item) => string.Create(CultureInfo.InvariantCulture,
            $"{item.StartUtc:yyyy-MM-dd HH:mm} – {item.EndUtc:yyyy-MM-dd HH:mm} UTC");
        static ProjectEditRefusedException Invalid() => new(ProjectEditBlock.Invalid);
    }
}
