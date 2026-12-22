using System.ComponentModel;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Api;

internal static class PromptHistoryApi {
    internal static void MapPromptHistory(this RouteGroupBuilder prompts) {
        prompts.MapGet("/history", GalleryAsync)
            .WithApiPermission(ApiAccessScopeNames.ReadPrompts)
            .WithName("GetPromptGalleryHistory")
            .Produces<PromptChangePage>().ProducesApiErrors(400, 401, 403)
            .DescribeApi("Inspect committed prompt changes",
                "Requires both Gallery read and write permissions. Filter by prompt ID or review all library changes. Private suites are excluded.",
                "Up to 25 changes with actor identity, time and text digests. No prompt bodies are returned.");
        prompts.MapGet("/test-suites/{suiteId:guid}/history", SuiteAsync)
            .WithName("GetPromptSuiteHistory")
            .Produces<PromptChangePage>().ProducesApiErrors(400, 401, 403)
            .DescribeApi("Inspect committed changes to a private suite",
                "Requires Gallery read permission. Only the caller's own suite history is visible. Unknown suites return an empty page.",
                "Up to 25 changes. Digests include the complete private content. No inputs or expected answers are returned.");
    }

    private static Task<IResult> GalleryAsync(
        [Description("Prompt identifier. Omit to read all library changes.")] Guid? promptId,
        [Description("Number of changes to skip, starting at zero.")] int? offset,
        HttpContext context, IPromptHistory history, CancellationToken token)
        => ReadAsync(context, promptId, offset, () => history.GalleryAsync(promptId, offset ?? 0, token));

    private static Task<IResult> SuiteAsync(
        [Description("Identifier of the caller's test suite.")] Guid suiteId,
        [Description("Number of changes to skip, starting at zero.")] int? offset,
        HttpContext context, IPromptHistory history, CancellationToken token)
        => ReadAsync(context, suiteId, offset, () => history.SuiteAsync(suiteId, offset ?? 0, token));

    private static async Task<IResult> ReadAsync(HttpContext context, Guid? id, int? offset, Func<Task<PromptChangePage>> read) {
        context.Response.Headers.CacheControl = "no-store";
        if (id == Guid.Empty || offset < 0) {
            return ApiEndpointResults.BadRequest("Check the item ID and page offset.", "prompt-history.invalid");
        }
        try {
            return Results.Ok(await read());
        } catch (UnauthorizedAccessException) {
            return ApiEndpointResults.Forbidden("Change history access denied.", "prompt-history.forbidden");
        }
    }
}
