using CanDoItAll.Modules.Workbench;
using CanDoItAll.Composition;
using CanDoItAll.Web.Infrastructure;

namespace CanDoItAll.Web.Collaboration;

internal static class PersonalSubmissionEndpoints {
    internal const string Route = "/team/proposals";
    internal const string WorkflowRoute = "/team/workflow-proposals";
    internal const string TemplateRoute = "/team/template-proposals";

    internal static void MapPersonalSubmissions(this WebApplication app) {
        app.MapGet(TemplateRoute + "/{kind}/{id:guid}", async (SharedSubmissionKind kind, Guid id, HttpContext http,
            LocalOperatorAuthenticationStateProvider local, PersonalTemplateSubmission exporter, CancellationToken token) => {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            if (!CanExport(http, local) || kind is not (SharedSubmissionKind.AgentTemplate or SharedSubmissionKind.Process)) {
                return Results.NotFound();
            }
            try {
                return Results.File(await exporter.CreateAsync(id, kind, token), "application/zip", $"{kind}-{id:N}.zip");
            } catch (TransferTicketException error) {
                return Results.Problem(error.Message, statusCode: StatusCodes.Status409Conflict);
            } catch (Exception error) when (error is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException or KeyNotFoundException) {
                return Results.Problem("This definition cannot be exported. Check its current bindings and version.", statusCode: StatusCodes.Status409Conflict);
            }
        });
        app.MapGet(Route + "/{id:guid}", async (Guid id, bool? includeAssignees, bool? requestCosts, HttpContext http, LocalOperatorAuthenticationStateProvider local,
            PersonalProjectSubmission exporter, CancellationToken token) => {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            if (!CanExport(http, local)) {
                return Results.NotFound();
            }
            try {
                var bytes = await exporter.CreateAsync(id, token, includeAssignees == true, requestCosts == true);
                return Results.File(bytes, "application/zip", $"project-{id:N}.zip");
            } catch (KeyNotFoundException) {
                return Results.NotFound();
            } catch (TransferTicketException error) {
                return Results.Problem(error.Message, statusCode: StatusCodes.Status409Conflict);
            } catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException or IOException or InvalidDataException) {
                return Results.Problem("The current project includes dependencies outside the basic project proposal or changed during export.",
                    statusCode: StatusCodes.Status409Conflict);
            }
        });
        app.MapGet(WorkflowRoute + "/{id:guid}", async (Guid id, HttpContext http, LocalOperatorAuthenticationStateProvider local,
            PersonalWorkflowSubmission exporter, ILogger<PersonalWorkflowSubmission> log, CancellationToken token) => {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            if (!CanExport(http, local)) {
                return Results.NotFound();
            }
            try {
                return Results.File(await exporter.CreateAsync(id, token), "application/zip", $"workflow-{id:N}.zip");
            } catch (KeyNotFoundException) {
                return Results.NotFound();
            } catch (Exception error) when (error is InvalidOperationException or InvalidDataException) {
                log.LogWarning(error, "The local workflow {WorkflowId} could not be prepared for review.", id);
                return Results.Problem("The workflow is unavailable for portable review.", statusCode: StatusCodes.Status409Conflict);
            }
        });
    }

    private static bool CanExport(HttpContext http, LocalOperatorAuthenticationStateProvider local) =>
        local.IsTrustedRequest(http) && http.User.Identity?.IsAuthenticated != true && http.Request.Headers["Sec-Fetch-Site"] != "cross-site";
}
