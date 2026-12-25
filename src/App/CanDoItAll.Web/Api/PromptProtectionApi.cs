using System.ComponentModel;
using System.Text;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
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

    public ValueTask<string> RequireAdministratorAsync(CancellationToken token) => ResolveAuthorityAsync(false, token);

    public ValueTask<string> RequireIsolationAuthorityAsync(CancellationToken token) => ResolveAuthorityAsync(true, token);

    private async ValueTask<string> ResolveAuthorityAsync(bool requireHuman, CancellationToken token) {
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
                if (!requireHuman && credential.Kind == ApiCredentialKind.Machine && credential.Scopes.Contains(ApiAccessScopeNames.ManagePromptFirewall)) {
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
    public async Task<PromptProbeResult> InspectAsync(PromptProbeRequest request, CancellationToken token) {
        var rule = request.Rule;
        var target = new DecisionTarget(rule.ProviderId!.Value, rule.Model!, DecisionProtocol.Ollama);
        DecisionQuestion[] questions = [new("risk", request.Question)];
        try {
            var result = await port.InvokeAsync(new(request.OperationId, target, request.Input, questions) {
                RequireLocal = true, RevalidateAsync = request.RevalidateAsync, ConfirmPolicyAsync = request.RevalidateAsync,
                Caller = request.Credential is { } credential && credential.Value != Guid.Empty
                    ? new HistoryCaller(HistoryAuthenticationKind.ManagedCredential, new(credential.Value))
                    : null,
                Workload = request.IsBackground ? HistoryWorkload.Batch : HistoryWorkload.Direct
            }, token);
            if (result is null || result.OperationId != request.OperationId || result.Target != target || !result.HasValidUsage()) {
                return new(null, new(request.OperationId, PromptProbeOutcome.InvalidResponse));
            }
            var usage = Usage(result);
            return result.HasValidAnswers(questions)
                ? new(result.Answers[0].Probability, usage)
                : new(null, usage with { Outcome = PromptProbeOutcome.InvalidResponse });
        } catch (DecisionInvocationException failure) {
            return new(null, Failure(request.OperationId, failure));
        }
    }

    internal static PromptProbeEvidence Usage(DecisionResult result) =>
        new(result.OperationId, PromptProbeOutcome.Completed, result.Usage.InputTokens, result.Usage.CachedInputTokens,
            result.Usage.OutputTokens, result.Cost, result.Currency);

    internal static PromptProbeEvidence Failure(Guid operationId, DecisionInvocationException failure) =>
        new(operationId, failure.Delivery switch {
            DecisionDelivery.NotSent when failure.Kind == DecisionFailureKind.Busy => PromptProbeOutcome.Capacity,
            DecisionDelivery.NotSent => PromptProbeOutcome.NotSent,
            DecisionDelivery.ResponseReceived => PromptProbeOutcome.InvalidResponse,
            _ => PromptProbeOutcome.DeliveryUnknown
        });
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
    [property: Description("Synthetic input with channel and optional scope identifiers.")] PromptInput Input,
    [property: Description("Select an output projection to simulate output rules instead of input rules.")] PromptOutputKind? OutputKind = null);

[Description("Predicted outcome for the supplied rules. No policy or inspection history is saved.")]
internal sealed record PromptSimulationResult(
    [property: Description("Whether the supplied rules allow this sample.")] bool Allowed,
    [property: Description("Aggregate rule outcome, including bypass when no rule matched.")] PromptVerdict Verdict,
    [property: Description("Per-rule observations in evaluation order.")] IReadOnlyList<PromptObservation> Observations);

internal static class PromptProtectionApi {
    private const string Access = $"Requires an open firewall management window and an administrator session or a registered machine token with {ApiAccessScopeNames.ManagePromptFirewall}. ";

    internal static void MapPromptProtection(this RouteGroupBuilder api) {
        api.MapPost("/decisions", DecisionHttpExecution.DecideAsync).WithName("InvokeDecision")
            .WithApiPermission(ApiAccessScopeNames.ExecuteLlmChats).RequireAuthorization(ApiAuthorizationPolicies.ExecuteLlmChats)
            .Produces<DecisionResult>().ProducesApiErrors(400, 401, 403, 409, 413, 415, 422, 429, 503)
            .DescribeApiResponse(409, "Check the error code. Result withheld, reconciliation required, operation in progress, prior completion or conflicting key. Do not automatically retry or change the key.")
            .DescribeApiResponse(422, "The input policy rejected the request or the provider declined the decision.")
            .DescribeApiResponse(429, "The inspection or model queue is full. No additional request was scheduled.")
            .DescribeApi("Evaluate decision questions", "Requires api.llm-chats.execute. Profiles with explicit services and imported decisions also require api.providers.invoke. An external target requires explicit data transfer consent. Without Idempotency-Key each call is independently billable. " +
                "A registered credential may send one nonempty UUID (D format) per intended operation. Reuse that key after an uncertain outcome. " +
                "An existing key returns 409 with a status code and never runs another inspection or replays content. The key is scoped to the credential and dataset. " +
                "A changed body or authorization context conflicts. A failed provider request may already be billable. Never retry automatically.",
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
            } catch (PromptPolicyUnavailableException error) {
                return Failure(503, "prompts.firewall.unavailable", error.Message);
            } catch (ArgumentOutOfRangeException) {
                return ApiEndpointResults.BadRequest("Invalid page offset.", "prompts.firewall.offset");
            }
        });
        policies.MapGet("/observations/{inspectionId:guid}/effects", (
            [Description("Inspection identifier from a rule observation or a simulation.")] Guid inspectionId,
            IPromptPolicyAdministration service, CancellationToken token) => service.EffectsAsync(inspectionId, token))
            .WithName("ListPromptInspectionEffects").Produces<PromptEffectHistory>().ProducesApiErrors(401, 403, 503)
            .DescribeApi("Review model operations for an inspection", Access + "Includes local decision detectors and direct decision requests.",
                "Metadata only. A prepared operation without a result has unknown delivery and cost. A server write does not prove client receipt.");
        policies.MapGet("/expired-hosts", (IPromptPolicyAdministration service, CancellationToken token) => service.ExpiredHostsAsync(token))
            .WithName("ListExpiredPromptPolicyHosts").Produces<IReadOnlyList<PromptExpiredHost>>().ProducesApiErrors(401, 403, 503)
            .DescribeApi("List expired firewall host leases", Access + "Requires a human administrator. Verify process termination or complete isolation externally before retirement.",
                "Expired host identities and exact renewal sequences. Expiration alone is insufficient to retire a host.");
        policies.MapGet("", (IPromptPolicyAdministration service, CancellationToken token) => service.CurrentAsync(token))
            .WithName("GetPromptPolicy").Produces<PromptPolicy>().ProducesApiErrors(401, 403, 503)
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
            .WithName("PublishPromptPolicy").Produces<PromptPolicy>().ProducesApiErrors(400, 401, 403, 409, 413, 415, 503)
            .DescribeApiResponse(503, "The policy transition is unconfirmed. Check history or retry with the same publication ID.")
            .DescribeApi("Publish a prompt firewall revision", Access + "Replaces the entire policy. Use the returned revision on the next write.",
                "The new policy and publisher. A stale revision returns 409.", "Activation switch, reason, expected revision and all rules.");
        policies.MapPost("/simulate", async (PromptSimulationRequest request, IPromptPolicyAdministration service, HttpContext context, CancellationToken token) => {
            if (request.Draft is null || request.Input is null) {
                throw new PromptPolicyInvalid("Supply a draft and a sample input.");
            }
            var input = request.Input with { Credential = ProviderHistoryRequestContext.Caller(context).ToPromptCredential() };
            var observations = await service.SimulateAsync(request.Draft, input, token, request.OutputKind);
            var decision = PromptFirewall.Decide(observations);
            return new PromptSimulationResult(decision.Allowed, decision.Verdict, observations);
        }).WithName("SimulatePromptPolicy").Produces<PromptSimulationResult>().ProducesApiErrors(400, 401, 403, 409, 413, 415, 503)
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

    internal static string ProviderInput(ProviderTestChatRequest request) {
        var text = new StringBuilder(request.EffectiveSystemPrompt);
        foreach (var message in request.Messages) {
            text.Append('\n').Append(message.Role).Append(": ").Append(message.Content);
        }
        if (!string.IsNullOrWhiteSpace(request.Prompt)) {
            text.Append('\n').Append(ChatMessageRole.User).Append(": ").Append(request.Prompt);
        }
        return text.ToString();
    }

    internal static async Task<(ProviderTestChatRequest? Request, IResult? Failure)> AuthorizeProviderAsync(
        HttpContext context, ProviderTestChatRequest request, Guid operationId, ProviderProfile? profile = null) {
        Func<CancellationToken, ValueTask>? recheck = null;
        if (profile is not null && InferenceServices.Read(profile.ConfigurationJson) is not null) {
            try {
                if (!profile.IsSourceManaged || profile.SharedMedia is not null) {
                    recheck = await InferenceApi.AuthorityAsync(context, ApiAccessScopeNames.InvokeProviders, context.RequestAborted);
                    await recheck(context.RequestAborted);
                }
                var model = string.IsNullOrWhiteSpace(request.Model) ? profile.DefaultModel : request.Model;
                if (profile.IsEnabled && !InferenceServices.Allows(profile, AgentProviderOperationKind.CompleteChat, model)) {
                    return (null, Results.StatusCode(403));
                }
            } catch (Exception error) when (error is UnauthorizedAccessException or WebCurrentPrincipalDeniedException) {
                return (null, Results.StatusCode(403));
            }
        }
        if (request.Messages?.Any(message => message is null || message.Content is null) == true) {
            return (null, ApiEndpointResults.BadRequest("Each previous message requires text.", "agents.provider-message-invalid"));
        }
        var snapshot = ProviderHistoryRequestContext.WithCaller(request, context) with {
            AuthorizedConfiguration = profile is null ? null : ProviderConfigurationFingerprintFactory.Create(profile),
            Messages = ProviderTestChatMessage.Ordered(request.Messages ?? []).ToArray(),
            Prompt = request.Prompt?.Trim() ?? string.Empty
        };
        var firewall = context.RequestServices.GetRequiredService<IPromptFirewall>();
        var authorization = await firewall.AuthorizeAsync(PromptChannel.ProviderTest,
            () => new(PromptChannel.ProviderTest, ProviderInput(snapshot)) {
                OperationId = operationId, RevalidateAsync = VerifyCallerAsync,
                Credential = snapshot.History?.Caller.ToPromptCredential()
            }, context.RequestAborted);
        var decision = authorization.Inspection;
        if (!decision.Allowed) {
            return (null, Failure(decision.StatusCode, decision.Code, decision.Message));
        }
        return (snapshot with { RevalidateAsync = RevalidateAsync }, null);

        async ValueTask VerifyCallerAsync(CancellationToken token) {
            await ApiStreamAuthorization.EnsureActiveAsync(context, token);
            if (recheck is not null) {
                await recheck(token);
            }
        }

        async ValueTask RevalidateAsync(CancellationToken token) {
            await VerifyCallerAsync(token);
            await authorization.RequireCurrentAsync(token);
        }
    }

    internal static IResult Failure(int status, string code, string message) =>
        Results.Json(new ApiErrorResponse([new ApiErrorItem(code, message, ErrorSeverity.Error)]), statusCode: status);

    internal static async ValueTask<(PromptAuthorization Authorization, IResult? Failure)> AuthorizeAgentRunAsync(
        HttpContext context, IAgentFrameworkWorkspaceService workspace, ExecutionRunRequest request) {
        try {
            var authorization = await AuthorizeAgentAsync(context, workspace, PromptChannel.AgentRunApi, request.AgentId,
                request.InitialActivityOperationId, request.Prompt, request.InputAttachmentPaths, request.JsonSchemaOutput);
            return (authorization, null);
        } catch (AgentJsonSchemaOutputContractException exception) {
            return (default, AgentSchemaFailure(context, exception, request.AgentId, request.ChatSessionId));
        }
    }

    internal static IResult AgentSchemaFailure(HttpContext context, AgentJsonSchemaOutputContractException exception,
        Guid? agentId, Guid? chatSessionId, Guid? executionRunId = null) =>
        ApiEndpointResults.AgentValidationFailure(context, "The structured output contract is invalid or unsupported.",
            exception.Code, agentId, executionRunId, chatSessionId);

    private static string AgentInput(string prompt, AgentJsonSchemaOutputContract? contract) {
        if (contract is null) {
            return prompt.Trim();
        }
        try {
            AgentJsonSchemaOutputValidator.ValidateContract(contract);
            var text = new StringBuilder(prompt.Trim()).Append('\n').Append(contract.Name.Trim());
            AgentJsonSchemaOutputValidator.AppendSchemaText(text, contract.Schema);
            return text.ToString();
        } catch (InvalidOperationException exception) when (exception is not AgentJsonSchemaOutputContractException) {
            throw new AgentJsonSchemaOutputContractException("agents.structured-output-schema-invalid",
                "Structured output schema contains invalid JSON text.");
        }
    }

    internal static async ValueTask<PromptAuthorization> AuthorizeAgentAsync(HttpContext context,
        IAgentFrameworkWorkspaceService workspace, PromptChannel channel, Guid agentId, AgentExecutionOperationId operationId,
        string prompt, IReadOnlyList<string>? attachments, AgentJsonSchemaOutputContract? contract = null) {
        async ValueTask VerifyAccessAsync(CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if (await workspace.FindAgentApiAvailabilityAsync(agentId, token) != true) {
                throw new UnauthorizedAccessException("The agent is no longer available.");
            }
            await ApiStreamAuthorization.EnsureActiveAsync(context, token);
            token.ThrowIfCancellationRequested();
        }

        var authorization = await context.RequestServices.GetRequiredService<IPromptFirewall>().AuthorizeAsync(channel,
            () => new(channel, AgentInput(prompt, contract), agentId, HasAttachments: attachments is { Count: > 0 }) {
                OperationId = operationId.Value, RevalidateAsync = VerifyAccessAsync,
                Credential = ProviderHistoryRequestContext.Caller(context).ToPromptCredential()
            }, context.RequestAborted);
        return authorization with { VerifyRevisionAsync = VerifyAsync };

        async ValueTask VerifyAsync(CancellationToken token) {
            await VerifyAccessAsync(token);
            await authorization.RequireCurrentAsync(token);
        }
    }

    internal static async ValueTask<IResult?> CheckAgentAsync(HttpContext context, Guid? agentId, PromptAuthorization authorization) {
        var result = authorization.Inspection;
        if (result.Allowed) {
            try {
                await authorization.RequireCurrentAsync(context.RequestAborted);
                context.RequestAborted.ThrowIfCancellationRequested();
                return null;
            } catch (UnauthorizedAccessException) {
                return AgentApiAvailability.NotFound();
            } catch (PromptPolicyUnavailableException) {
                result = new(false, PromptVerdict.Unavailable);
            }
        }
        return ApiEndpointResults.AgentFailure(context, result.StatusCode, result.Message, result.Code, agentId);
    }

    private static IResult Withheld() => Failure(StatusCodes.Status409Conflict, "decisions.result-withheld",
        "The model completed but its result could not be released. Do not retry automatically.");

    internal static async Task<IResult> InvokeAuthorizedAsync(HttpContext context, IDecisionInvocationPort port,
        PromptAuthorization authorization, DecisionRequest call, CancellationToken token,
        SharedDecisionApi.Admission? shared = null, PromptAuthorization? relay = null) {
        if ((shared is null) != (relay is null)) {
            throw new UnauthorizedAccessException();
        }
        var enforce = authorization.OutputMode == PromptOutputMode.Enforce || relay?.OutputMode == PromptOutputMode.Enforce;
        using var reservation = enforce ? PromptOutputReservation.TryAcquire() : null;
        if (enforce && reservation is null) {
            return Failure(429, "prompts.firewall.busy", "Output inspection capacity is exhausted.");
        }
        var audit = authorization.InspectionId.HasValue ? context.RequestServices.GetRequiredService<PromptEffectAudit>() : null;
        var effect = new PromptEffect(authorization.InspectionId.GetValueOrDefault(), call.OperationId, authorization.Revision,
            PromptChannel.Decision, PromptEffectKind.DecisionTarget);
        if (audit is not null) {
            await audit.RecordAsync(effect, PromptEffectStage.Prepared, null, token);
        }
        var stage = PromptEffectStage.Suppressed;
        var usage = new PromptProbeEvidence(call.OperationId, PromptProbeOutcome.DeliveryUnknown);
        try {
            var result = await port.InvokeAsync(call, token);
            if (result is null || result.OperationId != call.OperationId || result.Target != call.Target || !result.HasValidUsage()) {
                throw new DecisionInvocationException(DecisionFailureKind.InvalidResponse, DecisionDelivery.ResponseReceived);
            }
            usage = WebPromptDecisionProbe.Usage(result);
            if (!result.HasValidAnswers(call.Questions)) {
                usage = usage with { Outcome = PromptProbeOutcome.InvalidResponse };
                return Withheld();
            }
            result = result with {
                Answers = result.Answers.Select(answer => answer with { Distribution = answer.Distribution?.ToArray() }).ToArray()
            };
            try {
                await call.RevalidateAsync!(token);
                if (!await ReleaseAsync(PromptChannel.Decision, authorization) ||
                    relay is { } permission && !await ReleaseAsync(PromptChannel.ProviderRelay, permission)) {
                    return Withheld();
                }

                async ValueTask<bool> ReleaseAsync(PromptChannel channel, PromptAuthorization permission) {
                    if (permission.OutputMode == PromptOutputMode.None) {
                        return true;
                    }
                    var output = new PromptInput(channel, System.Text.Json.JsonSerializer.Serialize(result.Answers)) {
                        OperationId = call.OperationId, ParentInspectionId = permission.InspectionId,
                        Credential = call.Caller.ToPromptCredential(),
                        RevalidateAsync = call.RevalidateAsync
                    };
                    var release = await context.RequestServices.GetRequiredService<IPromptFirewall>()
                        .AuthorizeOutputAsync(output, PromptOutputKind.Decision, permission.Revision, token);
                    if (!release.Inspection.Allowed || release.OutputMode != permission.OutputMode) {
                        return false;
                    }
                    await release.RequireCurrentAsync(token);
                    return true;
                }
            } catch (Exception error) when (error is PromptPolicyUnavailableException or WebCurrentPrincipalDeniedException or UnauthorizedAccessException) {
                return Withheld();
            }
            stage = PromptEffectStage.ReleaseAuthorized;
            return new GuardedDecisionResponse(result, effect, audit, call.RevalidateAsync!, shared);
        } catch (DecisionInvocationException failure) {
            usage = WebPromptDecisionProbe.Failure(call.OperationId, failure);
            throw;
        } finally {
            if (audit is not null) {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try {
                    await audit.RecordAsync(effect, stage, usage, cleanup.Token);
                } catch (Exception error) when (error is PromptPolicyUnavailableException or OperationCanceledException) {
                    throw new PromptAuditIncompleteException(error);
                }
            }
        }
    }

    internal sealed class PromptAuditIncompleteException(Exception cause) : Exception("Could not finalize decision evidence.", cause);

    internal sealed class GuardedDecisionResponse(DecisionResult result, PromptEffect effect, PromptEffectAudit? audit,
        Func<CancellationToken, ValueTask> verify, SharedDecisionApi.Admission? shared = null) : IResult {
        public async Task ExecuteAsync(HttpContext context) {
            var stage = PromptEffectStage.ReleaseWithdrawn;
            try {
                try {
                    await verify(context.RequestAborted);
                } catch (Exception error) when (error is PromptPolicyUnavailableException or WebCurrentPrincipalDeniedException or UnauthorizedAccessException) {
                    await Withheld().ExecuteAsync(context);
                    return;
                }
                stage = PromptEffectStage.WriteInterrupted;
                if (shared is null) {
                    await Results.Ok(result).ExecuteAsync(context);
                } else {
                    await Results.Ok(new SharedDecisionResponse(shared.RequestId, shared.PublishedModel, result.Answers,
                        result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.CachedInputTokens)).ExecuteAsync(context);
                }
                stage = PromptEffectStage.ResponseWritten;
            } finally {
                if (audit is not null) {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    try {
                        await audit.RecordAsync(effect, stage, null, cleanup.Token);
                    } catch (Exception error) {
                        context.RequestServices.GetRequiredService<ILogger<GuardedDecisionResponse>>().LogError(
                            "Decision {OperationId} requires reconciliation after {Stage}. Recording failed with {FailureType}.",
                            effect.OperationId, stage, error.GetType().Name);
                    }
                }
            }
        }
    }
}
