using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using CanDoItAll.SharedKernel.Streaming;

namespace CanDoItAll.Web.Api;

internal static class AgentPromptAdmission {
    internal const string PendingCode = "agents.execution-operation-pending";
    internal const string ConflictCode = "agents.execution-operation-conflict";
    internal const string UncertainCode = "agents.execution-operation-reconciliation-required";
    private static readonly TimeSpan PendingWindow = TimeSpan.FromMinutes(35);

    public static ValueTask<(PromptAuthorization Authorization, IResult? Failure)> ChatAsync(
        HttpContext context, IAgentFrameworkWorkspaceService workspace, Guid agentId, AgentChatApiRequest request,
        AgentExecutionOperationId id, IReadOnlyList<string>? attachments) =>
        AuthorizeAsync(context, workspace, new(agentId, request.Prompt, id, request.ChatSessionId,
            InputAttachmentPaths: attachments), request.ActivityOperationId.HasValue, PromptChannel.AgentChatApi);

    public static ValueTask<(PromptAuthorization Authorization, IResult? Failure)> RunAsync(
        HttpContext context, IAgentFrameworkWorkspaceService workspace, ExecutionRunRequest request, bool suppliedId) =>
        AuthorizeAsync(context, workspace, request, suppliedId, PromptChannel.AgentRunApi);

    private static async ValueTask<(PromptAuthorization Authorization, IResult? Failure)> AuthorizeAsync(
        HttpContext context, IAgentFrameworkWorkspaceService workspace, ExecutionRunRequest request, bool suppliedId,
        PromptChannel channel) {
        var id = request.InitialActivityOperationId;
        if (!suppliedId) {
            return await InspectAsync();
        }
        var token = context.RequestAborted;
        token.ThrowIfCancellationRequested();
        if (request.JsonSchemaOutput is { Schema.ValueKind: System.Text.Json.JsonValueKind.Undefined }) {
            return (default, PromptProtectionApi.AgentSchemaFailure(context,
                new AgentJsonSchemaOutputContractException("agents.structured-output-schema-invalid",
                    "A structured output schema is required."), request.AgentId, request.ChatSessionId));
        }
        var services = context.RequestServices;
        var caller = ProviderHistoryRequestContext.Caller(context);
        var payload = new {
            Channel = channel, RequestKey = id.Value, caller.Kind, caller.CredentialId, caller.Issuer, caller.Subject,
            request.AgentId, request.ChatSessionId, request.Prompt, request.InputAttachmentPaths,
            Context = request.Context ?? ExecutionInvocationContext.Empty,
            request.AutoApprovePendingToolCalls, request.JsonSchemaOutput
        };
        var admissions = services.GetRequiredService<InferenceAdmissions>();
        // Chat and runs share one activity stream namespace, across both HTTP and SSE.
        var (claim, acquired) = await admissions.ClaimAsync(id.Value, Guid.Empty, PromptChannel.AgentChatApi,
            InferenceFingerprint.Protect(context, payload), token);
        if (!acquired) {
            await ApiStreamAuthorization.EnsureActiveAsync(context, token);
            if (!InferenceFingerprint.Matches(context, payload, claim.Fingerprint)) {
                return Reject(ConflictCode, "The activity identifier cannot be used for this request.");
            }
            var age = services.GetRequiredService<TimeProvider>().GetUtcNow() - claim.CreatedAtUtc;
            return claim.Status switch {
                InferenceAdmissionStatus.Inspecting when age < PendingWindow =>
                    Reject(PendingCode, "Admission is pending. Wait for the original request."),
                InferenceAdmissionStatus.Inspecting or InferenceAdmissionStatus.Uncertain =>
                    Reconcile(),
                _ => Reject(AgentActivityApiResults.DuplicateOperationCode, "The activity identifier was already used.")
            };
        }

        var status = InferenceAdmissionStatus.Uncertain;
        int? revision = null;
        try {
            var reader = services.GetRequiredService<ICurrentProfileAgentExecutionActivityReader>();
            await using (var stream = reader.OpenReader(id, StreamSequence.Beginning)) {
                var previous = await stream.ReadAsync(token);
                if (previous is not SequencedStreamUnknown<AgentExecutionActivity>) {
                    status = InferenceAdmissionStatus.Denied;
                    return previous is SequencedStreamEvicted<AgentExecutionActivity>
                        ? Reject(AgentActivityApiResults.EvictedOperationCode, "The operation stream was evicted.", StatusCodes.Status410Gone)
                        : Reject(AgentActivityApiResults.DuplicateOperationCode, "The activity identifier was already used.");
                }
            }
            var result = await InspectAsync();
            token.ThrowIfCancellationRequested();
            revision = result.Failure is null ? result.Authorization.Revision : null;
            status = result.Failure is null && result.Authorization.Inspection.Allowed
                ? InferenceAdmissionStatus.Completed : InferenceAdmissionStatus.Denied;
            return result;
        } catch (Exception error) when (error is not UnauthorizedAccessException && !token.IsCancellationRequested) {
            LogFailure(error);
            return Reconcile();
        } finally {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try {
                await admissions.FinishAsync(claim, status, revision, timeout.Token);
            } catch (Exception error) when (status == InferenceAdmissionStatus.Uncertain) {
                LogFailure(error);
            }
        }

        async ValueTask<(PromptAuthorization Authorization, IResult? Failure)> InspectAsync() {
            if (channel == PromptChannel.AgentRunApi) {
                return await PromptProtectionApi.AuthorizeAgentRunAsync(context, workspace, request);
            }
            return (await PromptProtectionApi.AuthorizeAgentAsync(context, workspace, channel, request.AgentId,
                id, request.Prompt, request.InputAttachmentPaths), null);
        }

        void LogFailure(Exception error) =>
            services.GetRequiredService<ILogger<InferenceAdmissions>>().LogWarning(
                "Agent admission {OperationId} needs reconciliation after {FailureType}.", id.Value, error.GetType().Name);

        (PromptAuthorization, IResult?) Reconcile() => Reject(UncertainCode,
            "The admission outcome is unknown. Reconcile the original activity before submitting another.");

        (PromptAuthorization, IResult?) Reject(string code, string message, int statusCode = StatusCodes.Status409Conflict) {
            AgentActivityApiResults.SetOperationIdHeader(context.Response, id);
            return (default, ApiEndpointResults.AgentFailure(context, statusCode, message, code, request.AgentId,
                chatSessionId: request.ChatSessionId));
        }
    }
}
