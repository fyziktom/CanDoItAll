using System.ComponentModel;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;

namespace CanDoItAll.Web.Api;

internal static class ProcessPreviousTeamsApi {
    internal static void MapProcessPreviousTeamsApi(this RouteGroupBuilder processes) {
        processes.MapGet("/launch/previous-teams", ListAsync)
            .WithName("ListPreviousProcessTeams")
            .Produces<ProcessPreviousTeamsApiResponse>()
            .ProducesApiErrors(StatusCodes.Status400BadRequest, StatusCodes.Status401Unauthorized, StatusCodes.Status403Forbidden)
            .DescribeApi("List previous teams for a process launch",
                "Lists up to 30 ended runs with agent assignments for the given definition and current project lifetime. Omit projectId for organization runs. Repeat the same query with nextCursor to continue. Use a runId as previousTeamRunId on launch. Requires process read permission. Does not start a run or contact an agent.",
                "Reusable run identities, newest first, and an opaque continuation cursor.");
    }

    internal static async Task<IResult> ListAsync([Description("Process definition ID returned in launchPlan.definitionId.")] Guid definitionId,
        [Description("Current project ID. Omit for organization runs.")] Guid? projectId,
        [Description("Opaque nextCursor from the previous page, repeated with the same scope and definition.")] string? cursor,
        HttpContext context, ProcessTeamHistory history, IProcessLaunchOperatorAuthoritySource authoritySource, CancellationToken token) {
        if (definitionId == Guid.Empty || projectId == Guid.Empty) {
            return ApiEndpointResults.BadRequest("Supply a nonempty definition ID and, when used, a nonempty project ID.", "process.previous_team_scope_invalid");
        }
        ProcessRunRecordCursor? after;
        try {
            after = cursor is null ? null : ProcessRunRecordCursorCodec.Decode(cursor);
        } catch (ArgumentException) {
            return ApiEndpointResults.BadRequest("The previous-team page cursor is invalid.", "process.previous_team_cursor_invalid");
        }
        try {
            var authority = await ProcessesApi.ResolveOperatorAsync(context, authoritySource, projectId, token);
            var page = await history.ListAsync(new(definitionId), projectId, authority.ProjectAdmission, after, token);
            return Results.Ok(new ProcessPreviousTeamsApiResponse(page.Teams.Select(team =>
                new ProcessPreviousTeamApiView(team.RunId.Value, team.EndedAtUtc, team.Disposition.ToString())).ToArray(),
                page.NextCursor is { } next ? ProcessRunRecordCursorCodec.Encode(next) : null));
        } catch (Exception exception) when (exception is ProcessLaunchAuthorityRejectedException or ProjectWriteAdmissionRejectedException) {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
    }
}

[Description("Page of ended runs with agent assignments for the requested process definition and project scope, ordered from newest to oldest.")]
internal sealed record ProcessPreviousTeamsApiResponse(
    [property: Description("Eligible prior runs for this scope and definition, including their final disposition.")] IReadOnlyList<ProcessPreviousTeamApiView> Teams,
    [property: Description("Continuation cursor to repeat with the same scope and definition, or null on the last page.")] string? NextCursor);

[Description("An ended process run whose assigned team can be selected for a new launch of the same definition and scope.")]
internal sealed record ProcessPreviousTeamApiView(
    [property: Description("Supply this ID as previousTeamRunId to recheck the run's team for a new launch.")] Guid RunId,
    [property: Description("UTC time at which this run ended.")] DateTimeOffset EndedAtUtc,
    [property: Description("Recorded final disposition of this run.")] string Disposition);
