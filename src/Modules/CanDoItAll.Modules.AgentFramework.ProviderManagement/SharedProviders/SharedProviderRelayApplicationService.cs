using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Security;
using CanDoItAll.Security.Abstractions;
using CanDoItAll.SharedKernel;
using CanDoItAll.SharedProviders.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

public sealed class SharedProviderRelayApplicationService(
    ISharedProviderRelayRequestPolicy requestPolicy,
    ISharedProviderRoutingResolver routingResolver,
    IDbContextFactory<ProvidersDbContext> dbContextFactory,
    SecretReferenceQuery secretReferences,
    IProviderManifestCatalog providerManifestCatalog,
    SharedProviderPublicationEligibilityPolicy eligibilityPolicy,
    ISharedProviderRelaySupportCatalog relaySupportCatalog,
    ISecretRuntimeResolver secretRuntimeResolver,
    SharedProviderInvocationAuditService invocationAuditService,
    ISharedProviderRelayDispatcher dispatcher,
    IClock clock,
    ILogger<SharedProviderRelayApplicationService> logger, IPromptFirewall? firewall = null) :
    ISharedProviderRelayApplicationService
{
    private static readonly SharedProviderRelaySupportDescriptor RoutingLookupSupport = new(
        new HashSet<SharedProviderRelayOperation>
        {
            SharedProviderRelayOperation.ChatCompletions,
            SharedProviderRelayOperation.Responses,
            SharedProviderRelayOperation.ImageGenerations
        },
        SharedProviderStreamingMode.ServerSentEvents,
        supportsFunctionTools: true,
        supportsParallelFunctionTools: true,
        supportsStructuredOutput: true,
        supportsVisionInput: true,
        supportsBase64Images: true,
        SharedProviderRelaySupportDescriptor.MaximumAllowedRequestBytes,
        SharedProviderRelaySupportDescriptor.MaximumAllowedOutputTokens,
        SharedProviderRelaySupportDescriptor.MaximumAllowedImageCount);

    private static PromptInput RelayPrompt(ReadOnlyMemory<byte> payload) {
        using var document = JsonDocument.Parse(payload);
        var text = new StringBuilder();
        var media = false;
        foreach (var field in document.RootElement.EnumerateObject()) {
            if (!field.NameEquals("model")) {
                Visit(field.Value, field.Name is "messages" or "input");
            }
        }
        return new(PromptChannel.ProviderRelay, text.ToString(), HasAttachments: media);

        void Visit(JsonElement item, bool inMessages) {
            switch (item.ValueKind) {
                case JsonValueKind.Object:
                    foreach (var property in item.EnumerateObject()) {
                        if (inMessages && (property.NameEquals("role") || property.NameEquals("type"))) {
                            continue;
                        }
                        if (inMessages && property.NameEquals("image_url")) {
                            media = true;
                            continue;
                        }
                        Visit(property.Value, inMessages);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var child in item.EnumerateArray()) {
                        Visit(child, inMessages);
                    }
                    break;
                case JsonValueKind.String:
                    if (text.Length > 0) {
                        text.Append('\n');
                    }
                    text.Append(item.GetString());
                    break;
            }
        }
    }

    public async ValueTask<SharedProviderRelayDispatchResult> InvokeAsync(
        SharedProviderRelayApplicationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var lookupResult = requestPolicy.Normalize(
            request.Operation,
            request.PayloadUtf8,
            RoutingLookupSupport);
        if (lookupResult is SharedProviderRelayRequestPolicyResult.Rejected lookupRejection)
        {
            return new SharedProviderRelayDispatchResult.Failed(lookupRejection.Failure);
        }

        var lookupRequest = ((SharedProviderRelayRequestPolicyResult.Accepted)lookupResult).Request;
        var route = await routingResolver.ResolveAsync(
            lookupRequest.RoutingModelId,
            cancellationToken);
        if (route is null)
        {
            return Failed(SharedProviderRelayFailures.ModelNotFound);
        }

        var persisted = await ResolvePersistedTargetAsync(route, cancellationToken);
        if (persisted is null)
        {
            return Failed(SharedProviderRelayFailures.ModelNotFound);
        }

        if (!SupportsOperation(persisted, request.Operation))
        {
            return Failed(SharedProviderRelayFailures.OperationMismatch);
        }

        var exactResult = requestPolicy.Normalize(
            request.Operation,
            request.PayloadUtf8,
            persisted.Support);
        if (exactResult is SharedProviderRelayRequestPolicyResult.Rejected exactRejection)
        {
            return new SharedProviderRelayDispatchResult.Failed(exactRejection.Failure);
        }

        var normalizedRequest = ((SharedProviderRelayRequestPolicyResult.Accepted)exactResult).Request;
        if (normalizedRequest.RoutingModelId != lookupRequest.RoutingModelId ||
            normalizedRequest.RequiredCapabilities.Any(capability =>
                !persisted.Model.Capabilities.Contains(capability)))
        {
            return Failed(SharedProviderRelayFailures.CapabilityNotSupported);
        }

        var authorization = new PromptAuthorization(PromptInspection.Bypassed);
        if (firewall is not null) {
            authorization = await firewall.AuthorizeAsync(PromptChannel.ProviderRelay,
                () => RelayPrompt(normalizedRequest.CanonicalPayloadUtf8) with {
                    RevalidateAsync = request.RevalidateAsync,
                    Credential = SharedProviderCallerHistoryMapper.Map(request.Context.CallerIdentity,
                        request.Context.AuthenticatedSubject).ToPromptCredential()
                }, cancellationToken);
            var inspection = authorization.Inspection;
            if (!inspection.Allowed) {
                var category = inspection.Verdict switch {
                    PromptVerdict.Risk or PromptVerdict.Uncertain => SharedProviderFailureCategory.Validation,
                    PromptVerdict.Capacity => SharedProviderFailureCategory.RateLimited,
                    _ => SharedProviderFailureCategory.Unavailable
                };
                return Failed(new SharedProviderFailure(category,
                    new SharedProviderFailureCode(ProviderFailureDisclosurePolicy.SharedPromptRejectionCode), inspection.Message));
            }
        }

        var targetResult = await CreateTargetAsync(
            route,
            persisted,
            normalizedRequest.RoutingModelId,
            authorization,
            request.RevalidateAsync,
            cancellationToken);
        if (targetResult.Failure is not null)
        {
            return new SharedProviderRelayDispatchResult.Failed(targetResult.Failure);
        }

        var target = targetResult.Target!;
        var pricing = SharedProviderExecutionPricingResolver.Freeze(persisted.Profile, persisted.Model.UpstreamModelId);
        var finalizer = new SharedProviderInvocationAuditFinalizer(
            request.Context.RequestId,
            normalizedRequest.Operation,
            pricing,
            invocationAuditService,
            clock,
            logger);
        try
        {
            await invocationAuditService.BeginAsync(
                new SharedProviderInvocationStartRequest(
                    request.Context.RequestId,
                    target.PublicationId,
                    target.ProviderProfileId,
                    request.Context.AuthenticatedSubject,
                    request.Context.AccessContextReference,
                    request.Context.TraceId,
                    request.Context.CorrelationId,
                    normalizedRequest.Operation,
                    target.PublicModelId,
                    target.UpstreamModelId,
                    RetainUntilUtc: null) {
                        PricingSnapshot = pricing,
                        CallerIdentity = request.Context.CallerIdentity,
                        AccessContextReferenceType = request.Context.AccessContextReferenceType
                    },
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            logger.LogWarning(
                "Shared-provider invocation audit could not start for request {RequestId} and publication {PublicationId}.",
                request.Context.RequestId,
                target.PublicationId);
            return Failed(SharedProviderRelayFailures.AuditUnavailable);
        }

        SharedProviderRelayDispatchResult dispatchResult;
        try
        {
            dispatchResult = await dispatcher.DispatchAsync(
                new SharedProviderRelayDispatchRequest(target, normalizedRequest) { Context = request.Context },
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await finalizer.CancelledAsync(SharedProviderRelayUsage.Unavailable);
            throw;
        }
        catch (OperationCanceledException)
        {
            await finalizer.FailedAsync(
                SharedProviderRelayFailures.UpstreamTimeout,
                SharedProviderRelayUsage.Unavailable);
            return Failed(SharedProviderRelayFailures.UpstreamTimeout);
        }
        catch (TimeoutException)
        {
            await finalizer.FailedAsync(
                SharedProviderRelayFailures.UpstreamTimeout,
                SharedProviderRelayUsage.Unavailable);
            return Failed(SharedProviderRelayFailures.UpstreamTimeout);
        }
        catch (Exception exception) {
            logger.LogWarning(
                "Shared-provider upstream dispatch failed for request {RequestId} and publication {PublicationId}. FailureType={FailureType}.",
                request.Context.RequestId,
                target.PublicationId,
                exception.GetType().FullName);
            await finalizer.FailedAsync(
                SharedProviderRelayFailures.UpstreamFailure,
                SharedProviderRelayUsage.Unavailable);
            return Failed(SharedProviderRelayFailures.UpstreamFailure);
        }

        return dispatchResult switch
        {
            SharedProviderRelayDispatchResult.Buffered buffered when !normalizedRequest.Stream =>
                await CompleteBufferedAsync(buffered, finalizer),
            SharedProviderRelayDispatchResult.Streaming streaming when normalizedRequest.Stream =>
                new SharedProviderRelayDispatchResult.Streaming(
                    new SharedProviderAuditedRelayStream(streaming.Stream, finalizer)),
            SharedProviderRelayDispatchResult.Failed failure =>
                await CompleteFailureAsync(failure, finalizer),
            SharedProviderRelayDispatchResult.Streaming streaming =>
                await RejectUnexpectedStreamingAsync(streaming, finalizer),
            _ => await RejectUnexpectedBufferedAsync(finalizer)
        };
    }

    private async Task<PersistedRelayTarget?> ResolvePersistedTargetAsync(
        SharedProviderRoutingTarget route,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var row = await (
            from publication in dbContext.Set<ProviderSharePublication>().AsNoTracking()
            join profile in dbContext.Set<ProviderProfile>().AsNoTracking()
                on publication.ProviderProfileId equals profile.Id
            where publication.IsPublished &&
                publication.PublicId == route.PublicationId &&
                publication.ProviderProfileId == route.ProviderProfileId
            select new PersistedRelayRow(publication, profile))
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var requiredSecretExists = row.Profile.ApiKeySecretId is { } secretId &&
            (await secretReferences.GetExistingIdsAsync([secretId], cancellationToken)).Contains(secretId);
        var manifest = providerManifestCatalog.ResolveManifest(
            row.Profile.ConnectorPluginKey,
            row.Profile.ProviderKind);
        var eligibility = eligibilityPolicy.Evaluate(
            row.Profile,
            manifest,
            requiredSecretExists);
        if (!eligibility.IsEligible ||
            eligibility.Purpose != route.Purpose ||
            eligibility.Purpose is not { } purpose ||
            !relaySupportCatalog.TryGet(
                row.Profile.ConnectorPluginKey,
                purpose,
                out var relayDescriptor) ||
            relayDescriptor.Classification != SharedProviderRelayAdapterClassification.Production)
        {
            return null;
        }

        var model = eligibility.Models.SingleOrDefault(candidate =>
            string.Equals(
                candidate.UpstreamModelId,
                route.UpstreamModelId,
                StringComparison.Ordinal));
        if (model is null || !route.Capabilities.All(model.Capabilities.Contains))
        {
            return null;
        }

        var expectedModelId = SharedProviderRoutingModelIdCodec.Create(
            row.Publication.PublicId,
            model.UpstreamModelId);

        return new PersistedRelayTarget(
            row.Publication,
            row.Profile,
            model,
            purpose,
            relayDescriptor.Support,
            expectedModelId);
    }

    private async Task<TargetCreationResult> CreateTargetAsync(
        SharedProviderRoutingTarget route,
        PersistedRelayTarget persisted,
        SharedProviderRoutingModelId requestedModelId,
        PromptAuthorization authorization,
        Func<CancellationToken, ValueTask>? revalidateAsync,
        CancellationToken cancellationToken)
    {
        if (requestedModelId != persisted.PublicModelId ||
            !Uri.TryCreate(persisted.Profile.BaseUrl, UriKind.Absolute, out var baseUri))
        {
            return new(null, SharedProviderRelayFailures.ModelNotFound);
        }

        SharedProviderRelayCredential? credential = null;
        SecretRuntimeRequest? secretRequest = null;
        if (persisted.Profile.ApiKeySecretId is { } secretId)
        {
            string? value;
            try
            {
                secretRequest = new SecretRuntimeRequest(
                    secretId,
                    SecretRuntimePurposes.AgentProviderApiKey,
                    [secretId],
                    ConsumerType: SecretRuntimeConsumerTypes.ProviderProfile,
                    ConsumerId: SecretRuntimeConsumerIds.ProviderProfile(persisted.Profile.Id));
                value = await secretRuntimeResolver.ResolveValueAsync(secretRequest, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                logger.LogWarning(
                    "Shared-provider credential could not be resolved for provider profile {ProviderProfileId}.",
                    persisted.Profile.Id);
                return new(null, SharedProviderRelayFailures.TargetUnavailable);
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                return new(null, SharedProviderRelayFailures.TargetUnavailable);
            }

            try
            {
                credential = new SharedProviderRelayCredential(value);
            }
            catch (ArgumentException)
            {
                return new(null, SharedProviderRelayFailures.TargetUnavailable);
            }
        }

        try
        {
            return new(
                new SharedProviderRelayTarget(
                    persisted.Publication.PublicId,
                    persisted.Profile.Id,
                    persisted.Profile.ConnectorPluginKey,
                    persisted.Purpose,
                    baseUri,
                    persisted.Model.UpstreamModelId,
                    persisted.PublicModelId,
                    TimeSpan.FromSeconds(persisted.Profile.TimeoutSeconds),
                    ProviderMetadata.BuildConfigurationJson(persisted.Profile),
                    credential,
                    persisted.Support) {
                    IsTargetCurrentAsync = async token => {
                        if (!await IsTargetCurrentAsync(token)) {
                            return false;
                        }
                        if (revalidateAsync is not null) {
                            await revalidateAsync(token);
                        }
                        await authorization.RequireCurrentAsync(token);
                        return true;
                    },
                    Thinking = SharedProviderThinkingCapabilityMapper.ToCatalog(
                        SharedProviderThinkingCapabilityMapper.CreateSourceProvider(persisted.Profile),
                        persisted.Model.UpstreamModelId)
                },
                null);
        }
        catch (ArgumentException)
        {
            return new(null, SharedProviderRelayFailures.TargetUnavailable);
        }

        async ValueTask<bool> IsTargetCurrentAsync(CancellationToken token) {
            var current = await ResolvePersistedTargetAsync(route, token);
            if (current is null || current.Publication.ConcurrencyToken != persisted.Publication.ConcurrencyToken ||
                current.Profile.ConcurrencyToken != persisted.Profile.ConcurrencyToken ||
                current.Profile.ApiKeySecretId != persisted.Profile.ApiKeySecretId) {
                return false;
            }
            if (secretRequest is null) {
                return credential is null;
            }
            var value = await secretRuntimeResolver.ResolveValueAsync(secretRequest, token);
            return credential?.UseValue(previous => string.Equals(previous, value, StringComparison.Ordinal)) == true;
        }
    }

    private static async ValueTask<SharedProviderRelayDispatchResult> CompleteBufferedAsync(
        SharedProviderRelayDispatchResult.Buffered buffered,
        SharedProviderInvocationAuditFinalizer finalizer)
    {
        await finalizer.SucceededAsync(buffered.Usage);
        return buffered;
    }

    private static async ValueTask<SharedProviderRelayDispatchResult> CompleteFailureAsync(
        SharedProviderRelayDispatchResult.Failed failure,
        SharedProviderInvocationAuditFinalizer finalizer)
    {
        if (failure.Failure.Category == SharedProviderFailureCategory.Cancelled)
        {
            await finalizer.CancelledAsync(SharedProviderRelayUsage.Unavailable);
        }
        else
        {
            await finalizer.FailedAsync(failure.Failure, SharedProviderRelayUsage.Unavailable);
        }

        return failure;
    }

    private static async ValueTask<SharedProviderRelayDispatchResult> RejectUnexpectedStreamingAsync(
        SharedProviderRelayDispatchResult.Streaming streaming,
        SharedProviderInvocationAuditFinalizer finalizer)
    {
        try
        {
            await streaming.Stream.DisposeAsync();
        }
        finally
        {
            await finalizer.FailedAsync(
                SharedProviderRelayFailures.UpstreamFailure,
                SharedProviderRelayUsage.Unavailable);
        }

        return Failed(SharedProviderRelayFailures.UpstreamFailure);
    }

    private static async ValueTask<SharedProviderRelayDispatchResult> RejectUnexpectedBufferedAsync(
        SharedProviderInvocationAuditFinalizer finalizer)
    {
        await finalizer.FailedAsync(
            SharedProviderRelayFailures.UpstreamFailure,
            SharedProviderRelayUsage.Unavailable);
        return Failed(SharedProviderRelayFailures.UpstreamFailure);
    }

    private static SharedProviderRelayDispatchResult.Failed Failed(SharedProviderFailure failure)
        => new(failure);

    private static bool SupportsOperation(
        PersistedRelayTarget persisted,
        SharedProviderRelayOperation operation)
    {
        var operationCapability = operation switch
        {
            SharedProviderRelayOperation.ChatCompletions =>
                SharedProviderCapability.ChatCompletions,
            SharedProviderRelayOperation.Responses =>
                SharedProviderCapability.Responses,
            SharedProviderRelayOperation.ImageGenerations =>
                SharedProviderCapability.ImageGenerations,
            _ => (SharedProviderCapability?)null
        };
        return operationCapability.HasValue &&
            persisted.Support.Operations.Contains(operation) &&
            persisted.Model.Capabilities.Contains(operationCapability.Value);
    }

    private sealed record PersistedRelayRow(
        ProviderSharePublication Publication,
        ProviderProfile Profile);

    private sealed record PersistedRelayTarget(
        ProviderSharePublication Publication,
        ProviderProfile Profile,
        SharedProviderEligibleModel Model,
        SharedProviderPurpose Purpose,
        SharedProviderRelaySupportDescriptor Support,
        SharedProviderRoutingModelId PublicModelId);

    private sealed record TargetCreationResult(
        SharedProviderRelayTarget? Target,
        SharedProviderFailure? Failure);
}

internal static class SharedProviderRelayFailures
{
    public static SharedProviderFailure ModelNotFound { get; } = Create(
        SharedProviderFailureCategory.NotFound,
        "shared_provider_model_not_found",
        "The requested shared-provider model was not found.",
        "model");

    public static SharedProviderFailure CapabilityNotSupported { get; } = Create(
        SharedProviderFailureCategory.Validation,
        "shared_provider_capability_not_supported",
        "The resolved provider does not support the requested capability.");

    public static SharedProviderFailure OperationMismatch { get; } = Create(
        SharedProviderFailureCategory.Conflict,
        "shared_provider_operation_mismatch",
        "The published model does not support this operation.");

    public static SharedProviderFailure TargetUnavailable { get; } = Create(
        SharedProviderFailureCategory.Unavailable,
        "shared_provider_target_unavailable",
        "The resolved shared-provider target is unavailable.");

    public static SharedProviderFailure AuditUnavailable { get; } = Create(
        SharedProviderFailureCategory.Unavailable,
        "shared_provider_audit_unavailable",
        "The shared-provider invocation could not be recorded.");

    public static SharedProviderFailure UpstreamFailure { get; } = Create(
        SharedProviderFailureCategory.UpstreamFailure,
        "shared_provider_upstream_failure",
        "The upstream provider request failed.");

    public static SharedProviderFailure UpstreamTimeout { get; } = Create(
        SharedProviderFailureCategory.Timeout,
        "shared_provider_upstream_timeout",
        "The upstream provider request timed out.");

    private static SharedProviderFailure Create(
        SharedProviderFailureCategory category,
        string code,
        string message,
        string? parameter = null)
        => new(category, new SharedProviderFailureCode(code), message, parameter);
}
