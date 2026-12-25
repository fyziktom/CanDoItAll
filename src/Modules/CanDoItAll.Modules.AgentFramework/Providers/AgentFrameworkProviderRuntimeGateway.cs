using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.AgentFramework;

using AgentFrameworkProviderProfile = CanDoItAll.AgentFramework.Models.ProviderProfile;

internal sealed class AgentFrameworkProviderRuntimeGateway(
    IProviderRuntimeAdministrationService providerAdministration,
    IProviderRuntimeProfileSource providerSource,
    IProviderRuntimeDescriptorStore descriptorStore,
    IProviderRuntimePool runtimePool,
    IProviderRuntimeHandleFactory handleFactory,
    IActivityStream activityStream,
    ILogger<AgentFrameworkProviderRuntimeGateway> logger) :
    IProviderHealthCheckService,
    IProviderPromptExecutionService,
    IProviderInferenceRelayRuntime
{
    public async Task<ProviderHealthCheckResult> CheckHealthAsync(
        Guid providerProfileId,
        CancellationToken cancellationToken = default)
    {
        AgentFrameworkProviderProfile? provider = null;
        try
        {
            provider = await providerSource.GetProviderAsync(
                providerProfileId,
                cancellationToken);
            if (provider is null)
            {
                return new ProviderHealthCheckResult(false, "Provider profile not found.");
            }

            var result = ProviderFailureDisclosurePolicy.SanitizeHealthResult(
                provider,
                await providerAdministration.TestProviderAsync(
                    providerProfileId,
                    cancellationToken));
            await activityStream.RecordAsync(
                new ActivityWriteRequest(
                    "providers",
                    "health-check",
                    $"Checked provider health for {provider.Name}",
                    result.Summary,
                    ArtifactKind: "provider-profile",
                    ArtifactId: provider.Id,
                    Route: "/agents?tab=providers"),
                cancellationToken);

            return new ProviderHealthCheckResult(result.Success, result.Summary);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (provider is null)
            {
                logger.LogWarning(
                    "Provider runtime profile lookup failed during {Operation}. FailureType={FailureType}.",
                    ProviderFailureOperation.HealthCheck,
                    exception.GetType().FullName);
            }

            return new ProviderHealthCheckResult(
                false,
                provider is null
                    ? ProviderFailureDisclosurePolicy
                        .SanitizedProfileLookupFailureMessage
                    : ProviderFailureDisclosurePolicy.SelectMessage(
                        provider,
                        ProviderFailureOperation.HealthCheck,
                        exception.Message));
        }
    }

    public async Task<Result<ProviderPromptExecutionResponse>> ExecuteAsync(
        ProviderPromptExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        AgentFrameworkProviderProfile? provider = null;
        try
        {
            provider = await providerSource.GetProviderAsync(
                request.ProviderProfileId,
                cancellationToken);
            if (provider is { IsEnabled: false })
            {
                provider = null;
            }
            if (provider is null)
            {
                return Result<ProviderPromptExecutionResponse>.Failure(
                    Error.Validation("Provider profile not found or disabled."));
            }

            var response = await providerAdministration.RunProviderTestChatAsync(
                request.ProviderProfileId,
                new ProviderTestChatRequest(
                    request.ModelOverride ?? provider.DefaultModel,
                    "You are executing a CanDoItAll provider request. Reply directly with the final content only.",
                    [],
                    request.Prompt) { RevalidateAsync = request.RevalidateAsync },
                cancellationToken);

            await activityStream.RecordAsync(
                new ActivityWriteRequest(
                    "providers",
                    "send",
                    $"Sent prompt through {provider.Name}",
                    $"Model: {response.Model}.",
                    ArtifactKind: "provider-profile",
                    ArtifactId: provider.Id,
                    Route: "/agents?tab=providers"),
                cancellationToken);

            return Result<ProviderPromptExecutionResponse>.Success(
                new ProviderPromptExecutionResponse(
                    provider.Name,
                    response.Model,
                    response.ResponseText,
                    request.OutputFormat,
                    request.ContainsSensitiveContent,
                    request.ContainsSensitiveContent
                        ? "Sensitive content was included in the outbound payload."
                        : null));
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (provider is null)
            {
                logger.LogWarning(
                    "Provider runtime profile lookup failed during {Operation}. FailureType={FailureType}.",
                    ProviderFailureOperation.RuntimeRequest,
                    exception.GetType().FullName);
            }

            var message = provider is null
                ? ProviderFailureDisclosurePolicy
                    .SanitizedProfileLookupFailureMessage
                : ProviderFailureDisclosurePolicy.SelectMessage(
                    provider,
                    ProviderFailureOperation.RuntimeRequest,
                    exception.Message);
            return Result<ProviderPromptExecutionResponse>.Failure(
                Error.Failure(message));
        }
    }

    public async Task<ProviderInferenceRelayTransportResponse> SendAsync(
        ProviderInferenceRelayRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.IsTargetCurrentAsync is null) {
            var standalone = handleFactory.Create(ProviderRuntimeDescriptor.FromProfile(request.Provider));
            try {
                return await DispatchAsync(standalone, request, cancellationToken);
            } finally {
                standalone.Retire();
            }
        }

        var canonical = await providerSource.GetProviderAsync(request.Provider.Id, cancellationToken);
        if (canonical is not { IsEnabled: true } || canonical.Kind != request.Provider.Kind ||
            canonical.Purpose != request.Provider.Purpose || canonical.ConnectorPluginKey != request.Provider.ConnectorPluginKey ||
            !Uri.TryCreate(canonical.BaseUrl, UriKind.Absolute, out var endpoint) ||
            endpoint.AbsoluteUri != request.Provider.BaseUrl ||
            (request.Operation == ProviderInferenceRelayOperation.ImageGenerations
                ? !InferenceServices.Allows(canonical, AgentProviderOperationKind.GenerateImage, request.Model)
                : !DecisionModelPolicy.SupportsChat(canonical, request.Model))) {
            throw new InvalidOperationException("The published provider is no longer eligible for the requested operation.");
        }
        var handle = await runtimePool.AcquireAsync(descriptorStore, canonical, cancellationToken);
        return await DispatchAsync(handle, request, cancellationToken);
    }

    private static Task<ProviderInferenceRelayTransportResponse> DispatchAsync(
        IProviderRuntimeHandle handle,
        ProviderInferenceRelayRequest request,
        CancellationToken cancellationToken) {
        var query = request.Operation == ProviderInferenceRelayOperation.ImageGenerations
            ? new ProviderDispatchQuery(
                request.Provider,
                AgentProviderCapabilityKind.ImageGeneration,
                AgentProviderOperationKind.GenerateImage,
                request.Model)
            : new ProviderDispatchQuery(
                request.Provider,
                AgentProviderCapabilityKind.ChatCompletion,
                AgentProviderOperationKind.CompleteChat,
                request.Model);
        return handle.DispatchAsync(
            new ProviderRuntimeDispatchRequest<ProviderInferenceRelayRequest>(
                query,
                request),
            async (context, token) =>
            {
                EnsureProviderKindMatches(
                    context.Descriptor,
                    context.Query.Provider);
                if (request.IsTargetCurrentAsync is { } isCurrent && !await isCurrent(token)) {
                    throw new InvalidOperationException("The published provider changed while awaiting dispatch.");
                }
                token.ThrowIfCancellationRequested();
                var driver = handle.ProviderFactory.Resolve<
                    IProviderInferenceRelayDriver>(
                    context.Query.Provider.Kind);
                return await driver.RelayAsync(
                    context.Payload,
                    token);
            },
            cancellationToken);
    }

    private static void EnsureProviderKindMatches(
        ProviderRuntimeDescriptor descriptor,
        AgentFrameworkProviderProfile provider)
    {
        if (descriptor.ProviderKind != provider.Kind)
        {
            throw new InvalidOperationException(
                "Provider runtime descriptor kind does not match the inference-relay provider kind.");
        }
    }
}
