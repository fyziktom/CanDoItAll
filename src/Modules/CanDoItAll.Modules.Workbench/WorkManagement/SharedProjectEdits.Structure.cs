using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public sealed partial class SharedProjectEdits {
    private async Task<ReviewedProjectEdit> ReviewStructureAsync(SharedStructureGraph graph, ProjectEdit edit,
        ProjectStructureAgentContext owner, Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        if (edit.Title is not null || edit.Notes is not null || edit.Row is not > 0) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
        }
        var project = graph.Project.ProjectId;
        var surface = await workbench.GetStructureAsync(project, token);
        if (surface.ExpectedProjectAdmission != graph.Project) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
        }
        var visible = graph.TextNodes.ToArray();
        var byId = surface.Nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        ProjectStructureNode Resolve(SharedStructureItem? snapshot) {
            if (snapshot is null || snapshot.Kind == ProjectObjectType.WorkItem) {
                throw new ProjectEditRefusedException(ProjectEditBlock.RestrictedBranch);
            }
            if (!byId.TryGetValue(snapshot.Id, out var item) || item.IsSystemManaged || item.RecordId != snapshot.RecordId ||
                item.Title != snapshot.Title || item.Notes != snapshot.Notes || item.ObjectType != snapshot.Kind ||
                item.Priority != snapshot.Priority || item.Status != snapshot.Status ||
                (item.ParentId ?? graph.RootId) != (snapshot.ParentId ?? graph.RootId)) {
                throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
            }
            return item;
        }
        var node = Resolve(visible.ElementAtOrDefault(edit.Row.Value - 1));
        var keys = new[] { node.Id };
        string description;
        Func<CancellationToken, Task<IReadOnlyList<ProjectStructureNode>>> write;
        switch (edit.Kind) {
            case ProjectEditKind.SetPriority when edit.Priority is { } priority:
                description = $"{node.Title} · Priority {node.Priority} → {priority}";
                write = current => workbench.UpdateObjectPriorityDetailedAsync(project, keys, priority, current,
                    graph.Project, agentMutationAdmission: owner.AgentMutationAdmission, expectedStates: ProjectStructureNodeStateGuard.CaptureMany([node], graph.Project), authorizeCommit: authorize);
                break;
            case ProjectEditKind.SetStatus when edit.Status is { } status:
                var progress = ProjectWorkbenchObjectModeling.ResolveStatusBackedProgress(status.ToString());
                description = $"{node.Title} · {node.Status} → {status} · {node.ProgressPercent} % → {progress.Percent} %";
                write = current => workbench.UpdateObjectStatusesDetailedAsync(project, keys, status.ToString(), current,
                    graph.Project, agentMutationAdmission: owner.AgentMutationAdmission, expectedStates: ProjectStructureNodeStateGuard.CaptureMany([node], graph.Project), authorizeCommit: authorize);
                break;
            case ProjectEditKind.MoveBranch when edit.Parent is >= 0:
                var target = edit.Parent == 0 ? null : Resolve(visible.ElementAtOrDefault(edit.Parent.Value - 1));
                var parent = target?.Id ?? graph.RootId;
                if ((node.ParentId ?? graph.RootId) == parent) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.SameParent);
                }
                var children = surface.Nodes.ToLookup(child => child.ParentId, StringComparer.Ordinal);
                var subtree = new List<ProjectStructureNode> { node };
                var visited = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < subtree.Count; i++) {
                    var key = subtree[i].Id;
                    if (key == parent || !visited.Add(key)) {
                        throw new ProjectEditRefusedException(ProjectEditBlock.HierarchyCycle);
                    }
                    foreach (var child in children[key]) {
                        subtree.Add(Resolve(visible.SingleOrDefault(item => item.Id == child.Id)));
                    }
                }
                var source = visible.FirstOrDefault(item => item.Id == node.ParentId)?.Title;
                description = $"{node.Title} · {source ?? (node.ParentId is null || node.ParentId == graph.RootId ? graph.Name : "…")} → {target?.Title ?? graph.Name}";
                foreach (var child in subtree.Skip(1)) {
                    description += $"\n  ↳ {child.ObjectType} · {child.Title}";
                }
                owner = owner with { ExpectedGraph = ProjectStructureGraphStateGuard.Capture(surface) };
                write = current => workbench.ReparentSubtreesAsync(project, keys, parent, current, owner, authorizeCommit: authorize);
                break;
            default:
                throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
        }

        return new(description, async current => {
            try {
                await leases.RunWithProjectMutationLeaseAsync(project, null, owner, "review-project-structure", async ct => {
                    await authorize(ct);
                    return await write(ct);
                }, current);
            } catch (ProjectStructureEditConflictException) {
                throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
            }
        });
    }
}
