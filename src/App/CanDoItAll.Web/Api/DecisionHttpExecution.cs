using System.ComponentModel;
using System.Text;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Mvc;
using static CanDoItAll.Web.Api.PromptProtectionApi;

namespace CanDoItAll.Web.Api;

internal static class DecisionHttpExecution {
    private const string KeyHeader = "Idempotency-Key";
    private static readonly TimeSpan MaximumPending = TimeSpan.FromMinutes(35);

    internal static Task<IResult> DecideAsync(DecisionApiRequest request, HttpContext context,
        [Description("Optional nonempty UUID in hyphenated D format for a single decision intent. Reuse with the same credential returns HTTP 409 without another inference or response replay. Omit for independent calls.")]
        [FromHeader(Name = KeyHeader)] string? idempotencyKey, WebCurrentPrincipalResolver principals,
        IDecisionInvocationPort port, CancellationToken token) =>
        ExecuteRequestAsync(request, context, idempotencyKey, principals, port, token);

    internal static async Task<IResult> ExecuteRequestAsync(DecisionApiRequest request, HttpContext context,
        string? idempotencyKey, WebCurrentPrincipalResolver principals, IDecisionInvocationPort port,
        CancellationToken token, SharedDecisionApi.Admission? shared = null) {
        context.Response.Headers.CacheControl = "no-store";
        if (request.Target is null || request.Target.ProviderProfileId == Guid.Empty || !Enum.IsDefined(request.Target.Protocol) ||
            !DecisionModelPolicy.ValidModel(request.Target.Model) ||
            string.IsNullOrWhiteSpace(request.Input) || request.Input.Length > PromptTestSuiteLimits.MaximumInputLength ||
            request.Instructions?.Length > DecisionQuestionPolicy.MaximumText) {
            return ApiEndpointResults.BadRequest("Specify an enabled target and a bounded input.", "decisions.invalid");
        }
        try {
            DecisionQuestionPolicy.Validate(request.Questions);
            var principal = shared is null ? await principals.ResolveAsync(token) : await principals.ResolveHttpAsync(token);
            var profiles = context.RequestServices.GetRequiredService<IProviderRuntimeProfileSource>();
            var initial = shared is null ? await profiles.GetProviderAsync(request.Target.ProviderProfileId, token) : null;
            var runtime = Key(initial);
            var direct = initial is not null && (initial.IsSourceManaged || InferenceServices.Read(initial.ConfigurationJson) is not null);
            static ProviderRuntimeKey? Key(ProviderProfile? profile) => profile is null ? null :
                ProviderRuntimeDescriptor.FromProfile(profile, secretReferenceIdentity: profile.ApiKeyEnvironmentVariable).Key;

            async ValueTask RevalidateAsync(CancellationToken cancellation) {
                var current = shared is null ? await principals.ResolveAsync(cancellation) : await principals.ResolveHttpAsync(cancellation);
                if (current.Stamp != principal.Stamp) {
                    throw new UnauthorizedAccessException();
                }
                if (shared is null) {
                    await principals.RequireScopeAsync(current, ApiAuthorizationPolicies.ExecuteLlmChats, ApiAccessScopeNames.ExecuteLlmChats, cancellation);
                    if (direct) {
                        await principals.RequireScopeAsync(current, ApiAccessScopeNames.InvokeProviders, ApiAccessScopeNames.InvokeProviders, cancellation);
                    }
                    var profile = await profiles.GetProviderAsync(request.Target.ProviderProfileId, cancellation);
                    if (Key(profile) != runtime) {
                        throw new UnauthorizedAccessException();
                    }
                } else {
                    await shared.Revalidate(cancellation);
                }
            }
            await RevalidateAsync(token);
            var key = shared?.RequestId ?? Guid.Empty;
            if (shared is null && !context.Request.Headers.ContainsKey(KeyHeader)) {
                return await ExecuteAsync(Guid.CreateVersion7(), null);
            }
            if (shared is null && (context.Request.Headers[KeyHeader].Count != 1 || !Guid.TryParseExact(idempotencyKey, "D", out key)) ||
                key == Guid.Empty) {
                return ApiEndpointResults.BadRequest("Supply one nonempty operation UUID.", "decisions.invalid-key");
            }
            if (principal.Credential is not { } credential) {
                return ApiEndpointResults.Forbidden("A registered credential is required.", "decisions.denied");
            }
            var admissions = context.RequestServices.GetRequiredService<InferenceAdmissions>();
            var identity = new { Key = key, Owner = credential.Id, principal.Stamp,
                Channel = shared is null ? PromptChannel.Decision : PromptChannel.ProviderRelay, request };
            var (admission, acquired) = await admissions.ClaimAsync(key, credential.Id, PromptChannel.Decision,
                InferenceFingerprint.Protect(context, identity), token);
            if (!acquired) {
                await RevalidateAsync(token);
                if (!InferenceFingerprint.Matches(context, identity, admission.Fingerprint)) {
                    return Failure(409, "decisions.idempotency-conflict", "This key belongs to a different request or authority.");
                }
                return PriorOutcome(admission, context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow());
            }
            return await ExecuteAsync(admission.OperationId, new(admissions, admission));

            async Task<IResult> ExecuteAsync(Guid operationId, AdmissionCompletion? completion) {
                await using var finish = completion;
                if (completion is not null) {
                    await RevalidateAsync(token);
                }
                var caller = ProviderHistoryRequestContext.Caller(context);
                var firewall = context.RequestServices.GetRequiredService<IPromptFirewall>();
                PromptAuthorization? relay = null;
                if (shared is not null) {
                    var text = DecisionInput(request);
                    if (text.Length > PromptInput.MaximumCharacters) {
                        completion?.Record(InferenceAdmissionStatus.Denied, 0);
                        return Results.BadRequest();
                    }
                    relay = await firewall.AuthorizeAsync(PromptChannel.ProviderRelay, () => new(PromptChannel.ProviderRelay, text) {
                        OperationId = operationId, RevalidateAsync = RevalidateAsync, Credential = caller.ToPromptCredential()
                    }, token);
                    if (!relay.Value.Inspection.Allowed) {
                        var denied = relay.Value.Inspection;
                        completion?.Record(InferenceAdmissionStatus.Denied, relay.Value.Revision);
                        return Failure(denied.StatusCode, denied.Code, denied.Message);
                    }
                    await relay.Value.RequireCurrentAsync(token);
                }
                var authorization = await firewall.AuthorizeAsync(PromptChannel.Decision, () => new(PromptChannel.Decision, DecisionInput(request)) {
                    OperationId = operationId, RevalidateAsync = RevalidateAsync, Credential = caller.ToPromptCredential()
                }, token);
                if (!authorization.Inspection.Allowed) {
                    var denied = authorization.Inspection;
                    completion?.Record(InferenceAdmissionStatus.Denied, authorization.Revision);
                    return Failure(denied.StatusCode, denied.Code, denied.Message);
                }
                async ValueTask VerifyDispatchAsync(CancellationToken ct) {
                    await RevalidateAsync(ct);
                    if (relay is { } permission) {
                        await permission.RequireCurrentAsync(ct);
                    }
                    await authorization.RequireCurrentAsync(ct);
                }
                var call = new DecisionRequest(operationId, request.Target, request.Input, request.Questions, request.Instructions) {
                    RequireLocal = !request.AllowExternal, Caller = caller, ExpectedBinding = shared?.Binding,
                    RevalidateAsync = VerifyDispatchAsync, ConfirmPolicyAsync = VerifyDispatchAsync
                };
                try {
                    var result = await InvokeAuthorizedAsync(context, port, authorization, call, token, shared, relay);
                    completion?.Record(result is GuardedDecisionResponse
                        ? InferenceAdmissionStatus.Completed : InferenceAdmissionStatus.Denied, authorization.Revision);
                    return result;
                } catch (DecisionInvocationException failure) when (
                    failure.Delivery is DecisionDelivery.NotSent or DecisionDelivery.ResponseReceived) {
                    completion?.Record(InferenceAdmissionStatus.Denied, authorization.Revision);
                    throw;
                }
            }
        } catch (PromptAuditIncompleteException error) {
            context.RequestServices.GetRequiredService<ILogger<GuardedDecisionResponse>>().LogError(
                "Decision audit requires reconciliation for trace {TraceId}. Recording failed with {FailureType}.",
                context.TraceIdentifier, error.InnerException?.GetType().Name);
            return Failure(StatusCodes.Status409Conflict, "decisions.reconciliation-required",
                "The model may have processed the request. Verify its outcome before retrying.");
        } catch (PromptPolicyUnavailableException) {
            return Failure(503, "prompts.firewall.unavailable", "The current prompt policy could not be verified.");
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
            return failure.Delivery == DecisionDelivery.DeliveryUnknown && status == StatusCodes.Status503ServiceUnavailable
                ? Failure(status, "decisions.reconciliation-required", "Delivery is unconfirmed. Do not automatically retry.")
                : Failure(status, "decisions." + failure.Kind, "The decision could not be completed.");
        }
    }

    private static string DecisionInput(DecisionApiRequest request) {
        var text = new StringBuilder(request.Input);
        if (request.Instructions is { } instructions) {
            text.Append('\n').Append(instructions);
        }
        foreach (var question in request.Questions) {
            text.Append('\n').Append(question.Id).Append('\n').Append(question.Text);
            if (question.TrueCriteria is not null) {
                text.Append('\n').Append(question.TrueCriteria).Append('\n').Append(question.FalseCriteria);
            }
            foreach (var option in question.Options ?? []) {
                text.Append('\n').Append(option.Id).Append('\n').Append(option.Description);
            }
        }
        return text.ToString();
    }

    private static IResult PriorOutcome(InferenceAdmission admission, DateTimeOffset now) =>
        admission.Status switch {
            InferenceAdmissionStatus.Inspecting when now - admission.CreatedAtUtc < MaximumPending =>
                Failure(409, "decisions.in-progress", "The original operation is in progress. No additional work was scheduled."),
            InferenceAdmissionStatus.Completed =>
                Failure(409, "decisions.already-completed", "The original operation completed. Its response is not retained for replay."),
            InferenceAdmissionStatus.Denied =>
                Failure(409, "decisions.result-withheld", "The original request or result was not released."),
            _ => Failure(409, "decisions.reconciliation-required", "Delivery is unconfirmed. Check the original operation before retrying.")
        };

    private sealed class AdmissionCompletion(InferenceAdmissions admissions, InferenceAdmission admission) : IAsyncDisposable {
        private InferenceAdmissionStatus status = InferenceAdmissionStatus.Uncertain;
        private int? revision;

        public void Record(InferenceAdmissionStatus outcome, int policyRevision) {
            status = outcome;
            revision = policyRevision;
        }

        public async ValueTask DisposeAsync() {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try {
                await admissions.FinishAsync(admission, status, revision, cleanup.Token);
            } catch (Exception error) {
                throw new PromptAuditIncompleteException(error);
            }
        }
    }
}
