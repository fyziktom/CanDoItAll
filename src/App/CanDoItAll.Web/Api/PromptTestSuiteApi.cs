using System.ComponentModel;
using CanDoItAll.AgentFramework.Llm.Abstractions;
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
    private const string ExecutionAccess = WriteAccess + " Provider execution also requires " + ApiAccessScopeNames.ExecuteLlmChats + ".";

    internal static void MapPromptTestSuites(this RouteGroupBuilder prompts) {
        var suites = prompts.MapGroup("/test-suites").AddEndpointFilter(HandleAsync);
        MapExperiments(suites.MapGroup("/experiments"));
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

    private static void MapExperiments(RouteGroupBuilder runs) {
        runs.MapGet("/targets", (IPromptExperiments service, CancellationToken token) => service.TargetsAsync(token))
            .WithName("ListPromptExperimentTargets").WithApiPermission(ApiAccessScopeNames.ReadPrompts)
            .Produces<IReadOnlyList<PromptExperimentTarget>>().ProducesApiErrors(400, 401, 403)
            .DescribeApi("List targets for a private prompt experiment", ExecutionAccess + " Lists built-in detectors and configured profiles without running a model.",
                "Available detector and model routes with a fingerprint to pin in the plan.");
        runs.MapGet(string.Empty, ListExperimentsAsync)
            .WithName("ListPromptExperiments").WithApiPermission(ApiAccessScopeNames.ReadPrompts)
            .Produces<IReadOnlyList<PromptExperimentSummary>>().ProducesApiErrors(401, 403)
            .DescribeApi("List recent private experiments", ReadAccess + " Lists up to 25 runs for one publication.",
                "Newest runs first without answers or private keys.");
        runs.MapGet("/{runId:guid}", ReadExperimentAsync)
            .WithName("GetPromptExperiment").WithApiPermission(ApiAccessScopeNames.ReadPrompts)
            .Produces<PromptExperimentReport>().ProducesApiErrors(400, 401, 403, 404)
            .DescribeApi("Read or rescore a private prompt experiment", ReadAccess + " A preview threshold changes only this view and never invokes a model.",
                "Stored responses with effective grades and paired score differences.");
        runs.MapPost(string.Empty, (PromptExperimentPlan plan, IPromptExperiments service, CancellationToken token) =>
                service.PlanAsync(plan, token))
            .WithName("PlanPromptExperiment").WithApiPermission(ApiAccessScopeNames.WritePrompts)
            .Produces<PromptExperimentReport>().ProducesApiErrors(400, 401, 403, 404, 409, 413, 415)
            .DescribeApi("Prepare a durable private experiment", ExecutionAccess + " Saves all position IDs without sending any prompts.",
                "Immutable plan with queued positions.", "Publication, selected case IDs, target configurations, repetitions and concurrency.");
        runs.MapPost("/advance", (AdvancePromptExperiment request, IPromptExperiments service, CancellationToken token) =>
                service.AdvanceAsync(request, token))
            .WithName("AdvancePromptExperiment").WithApiPermission(ApiAccessScopeNames.WritePrompts)
            .Produces<PromptExperimentReport>().ProducesApiErrors(400, 401, 403, 404, 409, 413, 415)
            .DescribeApi("Advance pending cases or reconcile a remote batch", ExecutionAccess + " Starting sends selected inputs to providers and can incur charges. Confirm the whole remote batch once, then poll without consent. Read the report after interruption.",
                "Updated report. Uncertain attempts are never replayed.", "Run ID, explicit consent and upper bound on new calls.");
        runs.MapPost("/review", (ReviewPromptExperiment request, IPromptExperiments service, CancellationToken token) =>
                service.ReviewAsync(request, token))
            .WithName("ReviewPromptExperiment").WithApiPermission(ApiAccessScopeNames.WritePrompts)
            .Produces<PromptExperimentReport>().ProducesApiErrors(400, 401, 403, 404, 409, 413, 415)
            .DescribeApi("Review a completed response", WriteAccess + " Changes the private grade without overwriting the response. Forbidden matches retain priority.",
                "Updated report with the revised grade.", "Run ID, position operation ID, revision and review grade.");
        runs.MapPost("/{runId:guid}/cancel", CancelExperimentAsync)
            .WithName("CancelPromptExperiment").WithApiPermission(ApiAccessScopeNames.WritePrompts)
            .Produces<PromptExperimentReport>().ProducesApiErrors(401, 403, 404, 409)
            .DescribeApi("Cancel pending positions or request remote cancellation", WriteAccess + " Previously dispatched calls may still complete or be billed.",
                "Updated report. Poll until the remote job is terminal to collect partial results and remove files.");
    }

    private static Task<IReadOnlyList<PromptExperimentSummary>> ListExperimentsAsync(
        [Description("Owned suite ID.")] Guid suiteId, [Description("Published version number.")] int version,
        IPromptExperiments service, CancellationToken token) => service.ListAsync(suiteId, version, token);

    private static Task<PromptExperimentReport> ReadExperimentAsync(
        [Description("Run identifier returned by planning.")] Guid runId,
        [Description("Optional probability threshold from zero through one for an unsaved preview.")] double? threshold,
        IPromptExperiments service, CancellationToken token) => service.GetAsync(runId, threshold, token);

    private static Task<PromptExperimentReport> CancelExperimentAsync(
        [Description("Run identifier returned by planning.")] Guid runId,
        IPromptExperiments service, CancellationToken token) => service.CancelAsync(runId, token);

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
        } catch (PromptExperimentBlockedException) {
            return ApiEndpointResults.Forbidden("The experiment route or a selected input was blocked.", Forbidden);
        } catch (RemoteBatchException error) {
            return ApiEndpointResults.Conflict($"Cannot reconcile this batch ({error.Kind}). Read the stored status before continuing.", Conflict);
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
