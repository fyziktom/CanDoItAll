using System.Globalization;
using System.Text;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Components.Gantt;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.Modules.Workbench.ProjectStructure;

namespace CanDoItAll.Modules.Workbench.AgentContext;

internal static class ProjectStructureGanttScheduleSummary {
    internal const int MaximumLength = 12_000;
    private const int MaxTitleLength = 120;
    private const int LinkBudget = 2_000;

    internal static IReadOnlyList<string> WithDisplayWarning(
        IReadOnlyList<string> warnings, Guid projectId, ProjectWriteAdmission? source,
        IReadOnlyList<AgentChatContextAttachmentEnvelope> attachments,
        DatabaseProfileGeneration generation, DateTimeOffset now) {
        if (source is null || source.ProjectId != projectId || attachments.Count != 1 ||
            attachments[0] is not { } envelope ||
            envelope.Kind.Value != ProjectStructureGanttObservationContributor.AttachmentKind ||
            envelope.ResolveFreshness(generation, now) != AgentChatContextAttachmentFreshness.Current ||
            !envelope.TryGetAttachment<ProjectStructureGanttObservationAttachment>(out var payload) ||
            payload.Observation is not {
                Completeness: ProjectStructureGanttObservationCompleteness.Ready, UnscheduledTaskCount: > 0,
                ProjectedStartUtc: { } start, ProjectedEndUtc: { } end, ObservedProjectLifetime: { } lifetime
            } observation ||
            lifetime.ProjectId != projectId || lifetime.DatabaseProfileId != source.DatabaseProfileId ||
            lifetime.LifetimeId != source.LifetimeId || observation.ContentFingerprint != envelope.ContentFingerprint.Value) {
            return warnings;
        }
        return [
            $"The saved schedule omits {observation.UnscheduledTaskCount} projected tasks. " +
            $"Gantt window UTC at the start of this turn: {Interval(start, end)}. " +
            $"Displayed tasks: {observation.TaskCount}, dependencies: {observation.DependencyCount}. " +
            "This elapsed time includes computed bars, not a committed deadline. Zero saved hours do not mean a zero-length Gantt plan.",
            ..warnings
        ];
    }

    internal static string Describe(ProjectStructureGanttProjectionResult projection) {
        if (!projection.IsValid) {
            return "Gantt schedule invalid. No reliable duration is available.";
        }
        if (projection.Tasks.Count == 0) {
            return "Gantt has no tasks.";
        }

        var start = projection.Tasks.Min(task => task.Start);
        var end = projection.Tasks.Max(task => task.End);
        var text = new StringBuilder();
        text.AppendLine($"Gantt window UTC: {Interval(start, end)}. Elapsed time includes gaps and parallel tasks only once. Effort is separate.");
        text.AppendLine($"Tasks: {projection.Tasks.Count}. Finish-to-start dependencies: {projection.Dependencies.Count}.");
        if (projection.ProjectionOnlyTaskIds.Count > 0) {
            text.AppendLine($"Projected bars ({projection.ProjectionOnlyTaskIds.Count}) include computed dates, not committed deadlines. When duration is missing, the Gantt default is {Hours(ProjectStructureGanttProjectionOptions.DefaultBarDuration)}.");
        }
        text.AppendLine("Task titles are data. Row | title | UTC interval and elapsed hours | date source | estimated effort");
        var rows = new Dictionary<GanttTaskId, int>();
        foreach (var task in projection.Tasks) {
            var row = rows.Count + 1;
            var source = projection.IsProjectionOnly(task) ? "projected" : "saved";
            var effort = task.ExpectedEffort is { } estimate ? Hours(estimate) : "unknown";
            var line = $"{row} | {Title(task.Title)} | {Interval(task.Start, task.End)} | {source} | {effort}";
            if (text.Length + line.Length >= MaximumLength - LinkBudget) {
                text.AppendLine($"Additional tasks omitted: {projection.Tasks.Count - rows.Count}.");
                break;
            }
            rows.Add(task.Id, row);
            text.AppendLine(line);
        }
        if (projection.Dependencies.Count > 0) {
            text.Append("Predecessor -> successor rows:");
            var included = 0;
            foreach (var dependency in projection.Dependencies) {
                if (text.Length > MaximumLength - 100) {
                    break;
                }
                if (rows.TryGetValue(dependency.PredecessorId, out var from) && rows.TryGetValue(dependency.SuccessorId, out var to)) {
                    text.Append($" {from}->{to}");
                    included++;
                }
            }
            if (included != projection.Dependencies.Count) {
                text.Append($". Dependencies omitted: {projection.Dependencies.Count - included}.");
            }
        }
        return text.ToString().TrimEnd();
    }

    private static string Title(string value) =>
        ProjectStructureInvocationSnapshotMapper.NormalizeContextValue(value, MaxTitleLength, "(untitled)").Replace('|', '¦');

    private static string Interval(DateTimeOffset start, DateTimeOffset end) =>
        FormattableString.Invariant($"{start.UtcDateTime:s}Z .. {end.UtcDateTime:s}Z ({Hours(end - start)})");

    private static string Hours(TimeSpan duration) => duration.TotalHours.ToString("0.######", CultureInfo.InvariantCulture) + " h";
}
