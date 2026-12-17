using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

internal sealed record ProjectAgentTaskInput(string Title, DateTimeOffset StartUtc, DateTimeOffset? EndUtc = null,
    string? AfterTaskNodeId = null, ProjectStructureTaskResourceSelection? Resource = null, ProjectTaskEstimate? Estimate = null,
    string? Notes = null, int? Priority = null, int? Progress = null, ReviewedNodeStatus? Status = null) {
    internal ProjectStructureTaskCreateRequest ToRequest() {
        var duration = ProjectStructureGanttProjectionOptions.DefaultBarDuration;
        if (EndUtc is null && StartUtc > DateTimeOffset.MaxValue - duration) {
            throw new ProjectStructureAgentException(400, "TaskDateRangeInvalid", "The default duration would exceed the supported calendar.");
        }
        var request = new ProjectStructureTaskCreateRequest(Title, StartUtc, EndUtc ?? StartUtc.ToUniversalTime().Add(duration),
            AfterTaskNodeId, Resource, Estimate);
        if (Notes is null && Priority is null && Progress is null && Status is null) {
            return request;
        }
        if (Notes is { Length: > 2000 } || Notes?.Contains('\0') == true || Priority is < 0 or > 6 || Progress is < 0 or > 100 ||
            Status is { } status && (!Enum.IsDefined(status) || Progress.HasValue)) {
            throw new ProjectStructureAgentException(400, "InvalidInitialTaskDetails",
                "Use notes up to 2000 characters, priority 0–6, and either a status or a percentage between 0 and 100.");
        }
        var initial = ProjectWorkbenchObjectModeling.ResolveStatusBackedProgress(Status?.ToString() ?? "Draft");
        var progress = Progress is { } percent ? ProjectNodeInitialProgress.FromPreset("progress", percent)
            : ProjectNodeInitialProgress.FromPreset(initial.Mode, initial.Percent);
        return request with { InitialDetails = new(Notes?.Trim() ?? string.Empty, Status, new(Priority ?? 0, progress)) };
    }
}

internal static class ProjectAgentInput {
    internal static ProjectStructureNodeCreateInput WithMilestoneTime(ProjectStructureNodeCreateInput input) =>
        input.ObjectType == ProjectObjectType.Milestone && input.StartUtc.HasValue &&
        (input.EndUtc is null || input.EndUtc == input.StartUtc) && input.DurationSeconds is null or 0
            ? input with { EndUtc = input.StartUtc, DurationSeconds = 0 }
            : input;

    internal static string? TitleFromNotes(ProjectObjectType kind, string? notes) {
        if (kind is not (ProjectObjectType.ProjectBlock or ProjectObjectType.Note or ProjectObjectType.Decision or ProjectObjectType.Phase or ProjectObjectType.Milestone
            or ProjectObjectType.TestPlan or ProjectObjectType.TestEvidence) || string.IsNullOrWhiteSpace(notes)) {
            return null;
        }
        var first = notes.Trim().AsSpan();
        var end = first.IndexOfAny('\r', '\n');
        if (end >= 0) {
            first = first[..end].TrimEnd();
        }
        const int limit = 80;
        var length = first.Length > limit && char.IsHighSurrogate(first[limit - 1]) ? limit - 1 : Math.Min(limit, first.Length);
        return first[..length].ToString().Replace('\t', ' ').TrimEnd();
    }

    internal static string AssetTitle(string? title, string? mediaName, string? sourceName, string? path) {
        if (!string.IsNullOrWhiteSpace(title)) {
            return title.Trim();
        }
        var name = mediaName ?? sourceName ?? Path.GetFileName(path?.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(name) || name.Trim() is "." or ".." || name.Length > 200 || name.Any(char.IsControl) || name.IndexOfAny(['/', '\\']) >= 0) {
            throw new ProjectStructureAgentException(400, "AssetTitleRequired", "Supply a title or a source file name without directories, up to 200 characters.");
        }
        return name.Trim();
    }
}
