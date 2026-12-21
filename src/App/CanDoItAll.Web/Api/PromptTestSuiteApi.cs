using System.ComponentModel;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Api;

internal static class PromptTestSuiteApi {
    private const string Invalid = "prompt-test-suites.invalid";
    private const string NotFound = "prompt-test-suites.not-found";
    private const string Conflict = "prompt-test-suites.conflict";
    private const string Forbidden = "prompt-test-suites.forbidden";
    private const string ReadAccess = "Requires authenticated Prompt Gallery read access (" + ApiAccessScopeNames.ReadPrompts + ").";
    private const string WriteAccess = "Requires authenticated Prompt Gallery read and write access (" + ApiAccessScopeNames.ReadPrompts + ", " + ApiAccessScopeNames.WritePrompts + ").";

    internal static void MapPromptTestSuites(this RouteGroupBuilder prompts) {
        var suites = prompts.MapGroup("/test-suites").AddEndpointFilter(HandleAsync);
        suites.MapGet(string.Empty, ListAsync)
            .WithName("ListPromptTestSuites")
            .Produces<PromptTestSuitePage>().ProducesApiErrors(400, 401, 403)
            .DescribeApi("List private prompt test suites",
                ReadAccess + " Lists the caller's suites in this workspace without their inputs and answer keys.",
                "A page of current draft summaries and the total count. An empty page is valid.");
        suites.MapGet("/{suiteId:guid}", GetAsync)
            .WithName("GetPromptTestSuite")
            .Produces<PromptTestSuiteSnapshot>().ProducesApiErrors(400, 401, 403, 404)
            .DescribeApi("Read a draft or a published test suite",
                ReadAccess + " Only the owner can read the inputs and answer keys. Missing and inaccessible suites return 404.",
                "The requested content and suite summary. Read the current draft before editing.");
        suites.MapPost(string.Empty, SaveAsync)
            .WithName("SavePromptTestSuite")
            .Produces<PromptTestSuiteSnapshot>().ProducesApiErrors(400, 401, 403, 404, 409, 413, 415)
            .DescribeApi("Create or replace a private test suite draft",
                WriteAccess + " Send a new suite ID and revision zero to create. Replace the complete draft with its current revision to edit. "
                + "Previously published versions are unchanged. On conflict or a lost response read the draft by ID before retrying.",
                "The saved draft and its new revision for the next save or publication.",
                "The suite ID, expected revision, title and ordered text cases with their answer keys.");
        suites.MapPost("/{suiteId:guid}/versions", PublishAsync)
            .WithName("PublishPromptTestSuite")
            .Produces<PromptTestSuiteSnapshot>().ProducesApiErrors(400, 401, 403, 404, 409, 413, 415)
            .DescribeApi("Publish an immutable test suite version",
                WriteAccess + " Publishes the saved draft at the expected revision. This does not share the suite or run a model. "
                + "Read the current draft and latest version before resolving a conflict or an uncertain response.",
                "The published content with its version number and updated suite revision.",
                "The same suite ID as in the path and the revision of the saved draft to publish.");
        suites.MapPost("/{suiteId:guid}/versions/{version:int}/grade", GradeAsync)
            .WithName("GradePromptTestSuite")
            .WithApiPermission(ApiAccessScopeNames.ReadPrompts)
            .Produces<PromptSuiteReport>().ProducesApiErrors(400, 401, 403, 404, 413, 415)
            .DescribeApi("Grade supplied responses against a published test suite",
                ReadAccess + " Scores only the owner's selected version. This operation neither invokes a model nor saves responses.",
                "Ordered case results, submission and scoring counts, forbidden matches and the unweighted mean.",
                "Responses keyed by case ID. Omitted cases remain missing. Empty strings count as submitted.");
    }

    internal static Task<PromptTestSuitePage> ListAsync(
        [Description("Zero-based offset into the caller's suites. Defaults to zero.")] int? offset,
        [Description("Maximum summaries to return, from 1 through 100. Defaults to 25.")] int? limit,
        IPromptTestSuiteService suites, CancellationToken cancellationToken)
        => suites.ListAsync(offset ?? 0, limit ?? 25, cancellationToken);

    internal static Task<PromptTestSuiteSnapshot> GetAsync(
        [Description("Identifier of a suite returned by a draft save or list operation.")] Guid suiteId,
        [Description("Positive version number returned by publication. Omit to read the editable draft.")] int? version,
        IPromptTestSuiteService suites, CancellationToken cancellationToken)
        => suites.GetAsync(suiteId, version, cancellationToken);

    internal static Task<PromptTestSuiteSnapshot> SaveAsync(
        SavePromptTestSuite request, IPromptTestSuiteService suites, CancellationToken cancellationToken)
        => suites.SaveAsync(request, cancellationToken);

    internal static Task<PromptTestSuiteSnapshot> PublishAsync(
        [Description("Identifier of the saved test suite draft to publish.")] Guid suiteId,
        PublishPromptTestSuite request, IPromptTestSuiteService suites, CancellationToken cancellationToken) {
        if (request.SuiteId != suiteId) {
            throw new PromptTestSuiteException(PromptTestSuiteFailure.Invalid, "The suite identifiers must match.");
        }
        return suites.PublishAsync(request, cancellationToken);
    }

    internal static async Task<PromptSuiteReport> GradeAsync(
        [Description("Identifier of a private suite belonging to the caller.")] Guid suiteId,
        [Description("Positive publication number defining the cases and answer keys.")] int version,
        GradePromptTestSuite request, IPromptTestSuiteService suites, CancellationToken cancellationToken) {
        var snapshot = await suites.GetAsync(suiteId, version, cancellationToken);
        return PromptSuiteGrading.Evaluate(snapshot, request);
    }

    private static async ValueTask<object?> HandleAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        try {
            return await next(context);
        } catch (UnauthorizedAccessException) {
            return ApiEndpointResults.Forbidden("Access to private test suites was denied.", Forbidden);
        } catch (PromptTestSuiteException error) {
            return error.Failure switch {
                PromptTestSuiteFailure.Invalid => ApiEndpointResults.BadRequest(error.Message, Invalid),
                PromptTestSuiteFailure.NotFound => ApiEndpointResults.NotFound("The requested suite or version was not found.", NotFound),
                PromptTestSuiteFailure.Conflict => ApiEndpointResults.Conflict(error.Message, Conflict),
                _ => throw new InvalidOperationException("Unknown test suite failure.", error)
            };
        }
    }
}
