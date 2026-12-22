using System.ComponentModel;
using System.Text;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Api;

internal sealed class WebPromptPolicyAccess(WebCurrentPrincipalResolver principals, IHttpContextAccessor http,
    PromptFirewallApiGate gate) : IPromptPolicyAccess, IPromptFirewallApiWindow {
    public bool Available => gate.Available;
    public DateTimeOffset? OpenUntilUtc => gate.OpenUntilUtc;

    public async ValueTask OpenAsync(CancellationToken token) => gate.Open(await OperatorAsync(token));
    public async ValueTask CloseAsync(CancellationToken token) => gate.Close(await OperatorAsync(token));

    private async ValueTask<string> OperatorAsync(CancellationToken token) {
        try {
            var principal = await principals.ResolveAsync(token);
            if (principal.IsLocalOperator) {
                return nameof(PromptActorKind.LocalOperator);
            }
            if (principal.Credential is { Kind: ApiCredentialKind.AdministratorSession } admin) {
                return $"{nameof(PromptActorKind.Administrator)}/{admin.Id:D}";
            }
        } catch (WebCurrentPrincipalDeniedException) {
            throw new UnauthorizedAccessException("A current administrator identity is required.");
        }
        throw new UnauthorizedAccessException("Firewall administration requires an administrator.");
    }

    public async ValueTask<string> RequireAdministratorAsync(CancellationToken token) {
        var context = http.HttpContext;
        if (context?.GetEndpoint()?.Metadata.GetMetadata<ApiPermissionMetadata>()?.Scope != ApiAccessScopeNames.ManagePromptFirewall) {
            return await OperatorAsync(token);
        }
        try {
            var principal = await principals.ResolveHttpAsync(token);
            if (gate.IsCurrent(context) && principal.Credential is { } credential) {
                if (credential.Kind == ApiCredentialKind.AdministratorSession) {
                    return $"{nameof(PromptActorKind.Administrator)}/{credential.Id:D}";
                }
                if (credential.Kind == ApiCredentialKind.Machine && credential.Scopes.Contains(ApiAccessScopeNames.ManagePromptFirewall)) {
                    return $"{nameof(PromptActorKind.Machine)}/{credential.Id:D}";
                }
            }
        } catch (WebCurrentPrincipalDeniedException) {
            throw new UnauthorizedAccessException("A current firewall credential is required.");
        }
        throw new UnauthorizedAccessException("The firewall management window or credential is no longer valid.");
    }
}

internal sealed class WebPromptDecisionProbe(IDecisionInvocationPort port) : IPromptDecisionProbe {
    public async Task<double> InspectAsync(PromptRule rule, string question, string input, CancellationToken token) {
        var target = new DecisionTarget(rule.ProviderId!.Value, rule.Model!, DecisionProtocol.Ollama);
        var result = await port.InvokeAsync(new(Guid.CreateVersion7(), target, input, [new("risk", question)]) {
            RequireLocal = true
        }, token);
        return result.Answers.Single().Probability ?? throw new InvalidDataException();
    }
}

[Description("One explicit decision invocation. Requires execution permission and a configured target.")]
internal sealed record DecisionApiRequest(
    [property: Description("Exact enabled model, provider and protocol.")] DecisionTarget Target,
    [property: Description("Content to assess.")] string Input,
    [property: Description("Named questions and their answer contracts.")] IReadOnlyList<DecisionQuestion> Questions,
    [property: Description("Optional instructions specific to this evaluation.")] string? Instructions = null,
    [property: Description("Explicit approval for data to leave the local host. Without it only attested local targets are eligible.")] bool AllowExternal = false);

[Description("An unpublished policy and a synthetic request to evaluate against it.")]
internal sealed record PromptSimulationRequest(
    [property: Description("Complete candidate policy using the current revision.")] PromptPolicyDraft Draft,
    [property: Description("Synthetic input with channel and optional scope identifiers.")] PromptInput Input);

[Description("Predicted outcome for the supplied rules. No policy or inspection history is saved.")]
internal sealed record PromptSimulationResult(
    [property: Description("Whether the supplied rules allow this sample.")] bool Allowed,
    [property: Description("Aggregate rule outcome, including bypass when no rule matched.")] PromptVerdict Verdict,
    [property: Description("Per-rule observations in evaluation order.")] IReadOnlyList<PromptObservation> Observations);

internal static class PromptProtectionApi {
    private const string Access = $"Requires an open firewall management window and an administrator session or a registered machine token with {ApiAccessScopeNames.ManagePromptFirewall}. ";

    internal static void MapPromptProtection(this RouteGroupBuilder api) {
        api.MapPost("/decisions", DecideAsync).WithName("InvokeDecision")
            .WithApiPermission(ApiAccessScopeNames.ExecuteLlmChats).RequireAuthorization(ApiAuthorizationPolicies.ExecuteLlmChats)
            .Produces<DecisionResult>().ProducesApiErrors(400, 401, 403, 413, 415, 422, 429, 503)
            .DescribeApiResponse(422, "The input policy rejected the request or the provider declined the decision.")
            .DescribeApiResponse(429, "The inspection or model queue is full. No additional request was scheduled.")
            .DescribeApi("Evaluate decision questions", "Requires model execution permission. An external target requires explicit data transfer consent. Each call is a new potentially billable operation.",
                "Validated answers in request order, model, usage and estimated charge if known.", "An explicit target, input and typed decision questions.");
        var policies = api.MapGroup("/prompt-firewall").WithTags("Prompt firewall")
            .RequireAuthorization(ApiAccessScopeNames.ManagePromptFirewall)
            .WithMetadata(new ApiPermissionMetadata(ApiAccessScopeNames.ManagePromptFirewall));
        policies.AddEndpointFilter(async (context, next) => {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            try {
                return await next(context);
            } catch (UnauthorizedAccessException) {
                return ApiEndpointResults.Forbidden("An open management window and firewall authority are required.", "prompts.firewall.denied");
            } catch (PromptPolicyInvalid error) {
                return ApiEndpointResults.BadRequest(error.Message, "prompts.firewall.invalid");
            } catch (PromptPolicyConflict error) {
                return Failure(409, "prompts.firewall.conflict", error.Message);
            } catch (ArgumentOutOfRangeException) {
                return ApiEndpointResults.BadRequest("Invalid page offset.", "prompts.firewall.offset");
            }
        });
        policies.MapGet("", (IPromptPolicyAdministration service, CancellationToken token) => service.CurrentAsync(token))
            .WithName("GetPromptPolicy").Produces<PromptPolicy>().ProducesApiErrors(401, 403)
            .DescribeApi("Read the active prompt firewall policy", Access + "A new profile starts disabled.", "The complete current policy and revision.");
        policies.MapGet("/history", ([Description("Number of newer revisions to skip.")] int? offset, IPromptPolicyAdministration service, CancellationToken token)
            => service.HistoryAsync(offset ?? 0, token))
            .WithName("ListPromptPolicies").Produces<IReadOnlyList<PromptPolicy>>().ProducesApiErrors(400, 401, 403)
            .DescribeApi("Review past firewall configurations", Access + "Newest revisions first.", "Up to 25 immutable revisions with their publishers.");
        policies.MapGet("/observations", ([Description("Number of earlier page entries to skip.")] int? offset, IPromptPolicyAdministration service, CancellationToken token)
            => service.RecentAsync(offset ?? 0, token))
            .WithName("ListPromptInspections").Produces<IReadOnlyList<PromptObservation>>().ProducesApiErrors(400, 401, 403)
            .DescribeApi("Review firewall outcomes", Access + "Unmatched requests create no evidence row.", "Up to 50 recent rule outcomes without prompt bodies.");
        policies.MapPost("", (PromptPolicyDraft draft, IPromptPolicyAdministration service, CancellationToken token) => service.PublishAsync(draft, token))
            .WithName("PublishPromptPolicy").Produces<PromptPolicy>().ProducesApiErrors(400, 401, 403, 409, 413, 415)
            .DescribeApi("Publish a prompt firewall revision", Access + "Replaces the entire policy. Use the returned revision on the next write.",
                "The new policy and publisher. A stale revision returns 409.", "Activation switch, reason, expected revision and all rules.");
        policies.MapPost("/simulate", async (PromptSimulationRequest request, IPromptPolicyAdministration service, CancellationToken token) => {
            if (request.Draft is null || request.Input is null) {
                throw new PromptPolicyInvalid("Supply a draft and a sample input.");
            }
            var observations = await service.SimulateAsync(request.Draft, request.Input, token);
            var decision = PromptFirewall.Decide(observations);
            return new PromptSimulationResult(decision.Allowed, decision.Verdict, observations);
        }).WithName("SimulatePromptPolicy").Produces<PromptSimulationResult>().ProducesApiErrors(400, 401, 403, 409, 413, 415)
            .DescribeApi("Simulate prompt firewall rules", Access + "Evaluates rules even for a disabled draft. Model calls may incur costs.",
                "Verdict and matching rules without publishing or writing to the inspection history.", "An entire draft and one synthetic request.");
        policies.MapPost("/classifiers", (PromptSafetySample[] samples, PromptTrainingService service, CancellationToken token) => service.TrainAsync(samples, token))
            .WithName("TrainPromptClassifier").Produces<PromptTrainingReport>().ProducesApiErrors(400, 401, 403, 413, 415)
            .DescribeApi("Train an isolated local text classifier", Access + "Training uses labelled training rows. No rule is changed.",
                "Immutable classifier ID and calibration and test counts.", "Unique labelled examples with disjoint families and explicit partitions.");
        policies.MapGet("/classifiers", (PromptTrainingService service, CancellationToken token) => service.RecentAsync(token))
            .WithName("ListPromptClassifiers").Produces<IReadOnlyList<PromptTrainingReport>>().ProducesApiErrors(401, 403)
            .DescribeApi("List trained classifiers", Access + "Latest artifacts first.", "At most 25 immutable classifier reports, excluding raw samples.");
    }

    internal static string ProviderInput(string? system, IReadOnlyList<ProviderTestChatMessage>? history, string? prompt) =>
        string.Join("\n", (history ?? []).Select(message => message?.Content).Prepend(system).Append(prompt));

    private static string DecisionInput(DecisionApiRequest request) {
        var text = new StringBuilder(request.Input);
        if (request.Instructions is { } instructions) {
            text.AppendLine().Append(instructions);
        }
        foreach (var question in request.Questions) {
            text.AppendLine().Append(question.Id).AppendLine().Append(question.Text);
            if (question.TrueCriteria is not null) {
                text.AppendLine().Append(question.TrueCriteria).AppendLine().Append(question.FalseCriteria);
            }
            foreach (var option in question.Options ?? []) {
                text.AppendLine().Append(option.Id).AppendLine().Append(option.Description);
            }
        }
        return text.ToString();
    }

    internal static IResult Failure(int status, string code, string message) =>
        Results.Json(new ApiErrorResponse([new ApiErrorItem(code, message, ErrorSeverity.Error)]), statusCode: status);

    internal static async Task<IResult?> CheckAsync(HttpContext context, PromptInput input) {
        var result = await context.RequestServices.GetRequiredService<IPromptFirewall>().InspectAsync(input, context.RequestAborted);
        if (result.Allowed) {
            return null;
        }
        return input.AgentId.HasValue
            ? ApiEndpointResults.AgentFailure(context, result.StatusCode, result.Message, result.Code, input.AgentId)
            : Failure(result.StatusCode, result.Code, result.Message);
    }

    private static async Task<IResult> DecideAsync(DecisionApiRequest request, HttpContext context, WebCurrentPrincipalResolver principals,
        IDecisionInvocationPort port, CancellationToken token) {
        context.Response.Headers.CacheControl = "no-store";
        if (request.Target is null || request.Target.ProviderProfileId == Guid.Empty || !Enum.IsDefined(request.Target.Protocol) ||
            !DecisionModelPolicy.ValidModel(request.Target.Model) ||
            string.IsNullOrWhiteSpace(request.Input) || request.Input.Length > PromptTestSuiteLimits.MaximumInputLength ||
            request.Instructions?.Length > DecisionQuestionPolicy.MaximumText) {
            return ApiEndpointResults.BadRequest("Specify an enabled target and a bounded input.", "decisions.invalid");
        }
        try {
            DecisionQuestionPolicy.Validate(request.Questions);
            var principal = await principals.ResolveAsync(token);
            async ValueTask RevalidateAsync(CancellationToken cancellation) {
                var current = await principals.ResolveAsync(cancellation);
                if (current.Stamp != principal.Stamp) {
                    throw new UnauthorizedAccessException();
                }
                await principals.RequireScopeAsync(current, ApiAuthorizationPolicies.ExecuteLlmChats, ApiAccessScopeNames.ExecuteLlmChats, cancellation);
            }
            await RevalidateAsync(token);
            if (await CheckAsync(context, new(PromptChannel.Decision, DecisionInput(request))) is { } denied) {
                return denied;
            }
            var caller = ProviderHistoryRequestContext.Caller(context);
            var result = await port.InvokeAsync(new(Guid.CreateVersion7(), request.Target, request.Input, request.Questions, request.Instructions) {
                RequireLocal = !request.AllowExternal, Caller = caller, RevalidateAsync = RevalidateAsync
            }, token);
            return Results.Ok(result);
        } catch (Exception error) when (error is WebCurrentPrincipalDeniedException or UnauthorizedAccessException) {
            return ApiEndpointResults.Forbidden("Current execution authority is required.", "decisions.denied");
        } catch (ArgumentException) {
            return ApiEndpointResults.BadRequest("Check the decision request.", "decisions.invalid");
        } catch (DecisionInvocationException failure) {
            var status = failure.Kind switch {
                DecisionFailureKind.InvalidRequest or DecisionFailureKind.Unsupported => 400,
                DecisionFailureKind.Busy => 429,
                DecisionFailureKind.Refused => 422,
                _ => 503
            };
            return Failure(status, "decisions." + failure.Kind, "The decision could not be completed.");
        }
    }
}
