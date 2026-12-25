namespace CanDoItAll.AgentFramework.Models;

public enum AgentProviderCapabilityKind
{
    ModelCatalog,
    ChatCompletion,
    ImageGeneration,
    SpeechToText,
    TextToSpeech,
    Health,
    ModelMaintenance,
    Decision,
    RemoteBatch
}

[System.ComponentModel.Description("Operation. 0 ListModels, 1 CompleteChat, 2 AnalyzeImage, 3 GenerateImage, 4 EditImage, 5 TranscribeSpeech, 6 SynthesizeSpeech, 7 TestHealth, 8 CreateOrUpdateModel, 9 Decide, 10 RemoteBatch, 11 TranscribeRealtimeSpeech, 12 SynthesizeRealtimeSpeech. Only inference operations are selectable.")]
public enum AgentProviderOperationKind
{
    ListModels,
    CompleteChat,
    AnalyzeImage,
    GenerateImage,
    EditImage,
    TranscribeSpeech,
    SynthesizeSpeech,
    TestHealth,
    CreateOrUpdateModel,
    Decide,
    RemoteBatch,
    TranscribeRealtimeSpeech,
    SynthesizeRealtimeSpeech
}

public sealed record ProviderDispatchQuery
{
    public ProviderDispatchQuery(
        ProviderProfile provider,
        AgentProviderCapabilityKind capability,
        AgentProviderOperationKind operation,
        string model)
    {
        ArgumentNullException.ThrowIfNull(provider);
        InferenceServices.EnsureAllowed(provider, operation, model);
        if (capability == AgentProviderCapabilityKind.ChatCompletion &&
            (operation == AgentProviderOperationKind.AnalyzeImage
                ? !DecisionModelPolicy.SupportsChat(DecisionModelPolicy.Read(provider.ConfigurationJson), model)
                : !DecisionModelPolicy.SupportsChat(provider, model))) {
            throw new ProviderModelSelectionException(provider.Id, model);
        }
        Provider = provider;
        Capability = capability;
        Operation = operation;
        Model = model;
    }

    public ProviderProfile Provider { get; }

    public AgentProviderCapabilityKind Capability { get; }

    public AgentProviderOperationKind Operation { get; }

    public string Model { get; }
    public bool IsBackground { get; init; }
}

public sealed record ProviderDispatchKey(
    Guid ProviderProfileId,
    ProviderKind ProviderKind,
    AgentProviderCapabilityKind Capability,
    AgentProviderOperationKind Operation,
    string SubdriverKind,
    string Model,
    string Discriminator = "")
{
    public static ProviderDispatchKey FromQuery(
        ProviderDispatchQuery query,
        string subdriverKind,
        string discriminator = "")
    {
        ArgumentNullException.ThrowIfNull(query);

        return new ProviderDispatchKey(
            query.Provider.Id,
            query.Provider.Kind,
            query.Capability,
            query.Operation,
            Normalize(subdriverKind),
            Normalize(query.Model),
            Normalize(discriminator));
    }

    private static string Normalize(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim();
    }
}

public sealed record ProviderDispatchLimits(
    bool SupportsBatching,
    int MaxBatchSize,
    int MaxInFlightBatches,
    int MaxQueueDepth,
    TimeSpan MaxQueueDelay,
    TimeSpan RequestTimeout)
{
    public bool SharesEndpointCapacity { get; init; }

    public static ProviderDispatchLimits Unbatched(
        TimeSpan? requestTimeout = null,
        int maxInFlightRequests = 1)
    {
        if (maxInFlightRequests < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxInFlightRequests), "At least one in-flight request must be allowed.");
        }

        return new ProviderDispatchLimits(
            SupportsBatching: false,
            MaxBatchSize: 1,
            MaxInFlightBatches: maxInFlightRequests,
            MaxQueueDepth: 0,
            MaxQueueDelay: TimeSpan.Zero,
            RequestTimeout: requestTimeout ?? TimeSpan.FromMinutes(2));
    }

    public static ProviderDispatchLimits Batched(
        int maxBatchSize,
        int maxInFlightBatches,
        int maxQueueDepth,
        TimeSpan maxQueueDelay,
        TimeSpan requestTimeout)
    {
        if (maxBatchSize < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBatchSize), "Batched dispatch requires a batch size greater than one.");
        }

        if (maxInFlightBatches < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxInFlightBatches), "At least one in-flight batch must be allowed.");
        }

        if (maxQueueDepth < maxBatchSize)
        {
            throw new ArgumentOutOfRangeException(nameof(maxQueueDepth), "Queue depth must be at least the max batch size.");
        }

        if (maxQueueDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxQueueDelay), "Queue delay cannot be negative.");
        }

        if (requestTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout), "Request timeout must be positive.");
        }

        return new ProviderDispatchLimits(
            SupportsBatching: true,
            MaxBatchSize: maxBatchSize,
            MaxInFlightBatches: maxInFlightBatches,
            MaxQueueDepth: maxQueueDepth,
            MaxQueueDelay: maxQueueDelay,
            RequestTimeout: requestTimeout);
    }
}
