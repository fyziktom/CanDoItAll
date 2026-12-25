using System.Diagnostics;
using System.Runtime.ExceptionServices;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.AgentFramework.Llm.ProviderRuntime;

public sealed class ProviderBackedDecisionInvocationAdapter(IProviderRuntimeProfileSource source,
    IProviderRuntimeDescriptorStore descriptors, IProviderRuntimePool pool, ILlmInvocationPort chat,
    ILogger<ProviderBackedDecisionInvocationAdapter> logger) : IDecisionInvocationPort {
    private enum Phase { Preparation, Revalidation, Dispatch }

    public ProviderBackedDecisionInvocationAdapter(IProviderRuntimeProfileSource source,
        IProviderRuntimeDescriptorStore descriptors, IProviderRuntimePool pool, ILlmInvocationPort chat)
        : this(source, descriptors, pool, chat, NullLogger<ProviderBackedDecisionInvocationAdapter>.Instance) { }

    public async Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default) {
        var started = Stopwatch.GetTimestamp();
        cancellationToken.ThrowIfCancellationRequested();
        request = Snapshot(request);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var token = timeout.Token;
        ExceptionDispatchInfo? admissionFailure = null;
        var phase = Phase.Preparation;
        var delivery = DecisionDelivery.NotSent;
        try {
            var provider = await RequiredProfileAsync(request, delivery, token).ConfigureAwait(false);
            var history = (request.History ?? HistoryInvocationContext.Create(request.Workload, request.Caller,
                correlationId: request.OperationId.ToString("N"))) with { CurrentTurn = null };
            async ValueTask ValidateAsync(CancellationToken ct, bool probe) {
                phase = Phase.Revalidation;
                await VerifyAsync(probe ? request.AuthorizeProbeAsync ?? request.RevalidateAsync : request.RevalidateAsync, ct);
                var current = await RequiredProfileAsync(request, delivery, ct).ConfigureAwait(false);
                if (current.Kind != provider.Kind || current.BaseUrl != provider.BaseUrl || current.Transport != provider.Transport ||
                    current.ConfigurationJson != provider.ConfigurationJson || current.ApiKeyEnvironmentVariable != provider.ApiKeyEnvironmentVariable ||
                    current.SharedMedia?.Revision != provider.SharedMedia?.Revision ||
                    current.CredentialBinding != provider.CredentialBinding || current.NetworkAccessPolicy != provider.NetworkAccessPolicy) {
                    throw new DecisionInvocationException(DecisionFailureKind.Unsupported, delivery);
                }
                await VerifyAsync(request.ConfirmPolicyAsync, ct);
                ct.ThrowIfCancellationRequested();
                if (probe) {
                    phase = Phase.Preparation;
                    return;
                }
                phase = Phase.Dispatch;
                delivery = DecisionDelivery.DeliveryUnknown;
            }
            async ValueTask VerifyAsync(Func<CancellationToken, ValueTask>? validate, CancellationToken ct) {
                if (validate is null) {
                    return;
                }
                try {
                    await validate(ct).ConfigureAwait(false);
                } catch (Exception error) when (error is not OperationCanceledException) {
                    admissionFailure = ExceptionDispatchInfo.Capture(error);
                    throw;
                }
            }
            var guarded = request with {
                RevalidateAsync = ct => ValidateAsync(ct, probe: false),
                AuthorizeProbeAsync = ct => ValidateAsync(ct, probe: true)
            };
            return await DispatchAsync(provider, guarded, history, started,
                () => delivery = DecisionDelivery.ResponseReceived, token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception failure) {
            var error = failure is LlmInvocationException { InnerException: { } cause } ? cause : failure;
            var kind = error switch {
                DecisionInvocationException decision => decision.Kind,
                ProviderDispatchCapacityException => DecisionFailureKind.Busy,
                OperationCanceledException or TimeoutException or ProviderFailureBoundaryException { IsTimeout: true } => DecisionFailureKind.TimedOut,
                ProviderDecisionResponseException { Refused: true } => DecisionFailureKind.Refused,
                ProviderDecisionResponseException or LlmInvocationException { Kind: LlmInvocationFailureKind.EmptyResponse }
                    => DecisionFailureKind.InvalidResponse,
                _ => DecisionFailureKind.ProviderFailure
            };
            var status = error switch {
                HttpRequestException http => (int?)http.StatusCode,
                ProviderFailureBoundaryException boundary => boundary.DiagnosticStatusCode,
                _ => null
            };
            logger.LogWarning(
                "Decision {OperationId} on provider {ProviderId} ({Protocol}, {Workload}) failed during {Phase}: {Kind}, {ErrorType}, HTTP {StatusCode}.",
                request.OperationId, request.Target.ProviderProfileId, request.Target.Protocol, request.Workload, phase, kind,
                error.GetType().Name, status is >= 100 and <= 599 ? status : null);
            if (failure is DecisionInvocationException) {
                throw;
            }
            admissionFailure?.Throw();
            throw new DecisionInvocationException(kind, delivery);
        }
    }

    private async Task<ProviderProfile> RequiredProfileAsync(DecisionRequest request, DecisionDelivery delivery, CancellationToken token) {
        var profile = await source.GetProviderAsync(request.Target.ProviderProfileId, token).ConfigureAwait(false);
        if (profile is null || DecisionModelPolicy.Resolve(profile, request.Target) is not { } binding ||
            request.ExpectedBinding is not null && request.ExpectedBinding != binding ||
            request.RequireLocal && !binding.LocalOnly || request.Attachments is { Count: > 0 } && !binding.SupportsImages) {
            throw new DecisionInvocationException(DecisionFailureKind.Unsupported, delivery);
        }
        return profile;
    }

    private async Task<DecisionResult> DispatchAsync(ProviderProfile provider, DecisionRequest request,
        HistoryInvocationContext history, long started, Action responseReceived, CancellationToken token) {
        var target = request.Target;
        var offset = history.Attempts.Count;
        var tariff = ProviderExecutionPricing.Freeze(provider.Id, target.Model, provider.ModelPrices,
            provider.PricingSourceRevision ?? "unversioned-runtime-profile");
        ProviderDecisionResult result;
        if (target.Protocol == DecisionProtocol.StructuredChat) {
            var call = StructuredChatDecision.Create(provider, request, history);
            var response = await chat.InvokeAsync(call, token).ConfigureAwait(false);
            responseReceived();
            result = StructuredChatDecision.Parse(request.Questions, response);
        } else {
            var handle = await pool.AcquireAsync(descriptors, provider, token).ConfigureAwait(false);
            var query = new ProviderDispatchQuery(provider, AgentProviderCapabilityKind.Decision, AgentProviderOperationKind.Decide, target.Model) {
                IsBackground = history.Workload == HistoryWorkload.Batch
            };
            var payload = new ProviderDecisionRequest(provider, target, request.Input, request.Questions, request.Instructions,
                (request.Attachments ?? []).Select(a => new ProviderChatAttachment(a.Name, a.ContentType, a.Bytes.ToArray())).ToArray(),
                history, request.RevalidateAsync) {
                OperationId = request.OperationId, AuthorizeProbeAsync = request.AuthorizeProbeAsync, ResponseReceived = responseReceived
            };
            result = await handle.DispatchAsync(new ProviderRuntimeDispatchRequest<ProviderDecisionRequest>(query, payload, request.OperationId),
                (context, ct) => {
                    ProviderBackedLlmInvocationAdapter.EnsureProviderKindMatches(context.Descriptor, context.Query.Provider);
                    return handle.ProviderFactory.Resolve<IProviderDecisionDriver>(provider.Kind).DecideAsync(context.Payload, ct);
                }, token).ConfigureAwait(false);
        }
        var price = history.Attempts.EvidenceSnapshot(offset).SingleOrDefault()?.Price;
        var estimate = price is null ? ProviderExecutionPricing.Evaluate(tariff, result.InputTokens, result.CachedInputTokens,
            result.CacheWriteTokens, result.OutputTokens, true) : null;
        return new(request.OperationId, target, result.Answers,
            new(result.InputTokens, result.OutputTokens, result.CachedInputTokens), Stopwatch.GetElapsedTime(started)) {
                Cost = price?.Amount ?? estimate?.Amount, Currency = price?.Currency ?? estimate?.Currency
            };
    }

    private static DecisionRequest Snapshot(DecisionRequest request) {
        if (request is null || request.OperationId == Guid.Empty || request.Target is not { } target ||
            target.ProviderProfileId == Guid.Empty || !Enum.IsDefined(target.Protocol) || !DecisionModelPolicy.ValidModel(target.Model) ||
            string.IsNullOrWhiteSpace(request.Input) || request.Input.Length > DecisionQuestionPolicy.MaximumInputLength ||
            request.Instructions?.Length > DecisionQuestionPolicy.MaximumText || request.Attachments?.Count > 4 ||
            request.Attachments?.Any(image => !ValidImage(image)) == true ||
            request.Attachments?.Sum(image => image.Bytes.Length) > 8 * 1024 * 1024) {
            throw new DecisionInvocationException(DecisionFailureKind.InvalidRequest, DecisionDelivery.NotSent);
        }
        try {
            DecisionQuestionPolicy.Validate(request.Questions);
        } catch (ArgumentException) {
            throw new DecisionInvocationException(DecisionFailureKind.InvalidRequest, DecisionDelivery.NotSent);
        }
        return request with {
            Questions = request.Questions.Select(q => q with { Options = q.Options?.ToArray() }).ToArray(),
            Attachments = request.Attachments?.ToArray()
        };
    }

    private static bool ValidImage(LlmAttachment image) {
        if (image is null || image.Bytes.Length > 4 * 1024 * 1024) {
            return false;
        }
        var bytes = image.Bytes.AsSpan();
        return image.ContentType switch {
            "image/png" => bytes.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]),
            "image/jpeg" => bytes.StartsWith((ReadOnlySpan<byte>)[255, 216, 255]),
            "image/webp" => bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8),
            _ => false
        };
    }
}
