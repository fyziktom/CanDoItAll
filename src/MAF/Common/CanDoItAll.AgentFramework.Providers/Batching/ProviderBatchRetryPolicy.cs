namespace CanDoItAll.AgentFramework.Providers;

public sealed class ProviderBatchNotSentException()
    : InvalidOperationException("The dispatcher confirmed no request was sent.");

internal static class ProviderBatchRetryPolicy {
    public const string NotSent = "ProviderBatch.NotSent";
    public const string Busy = "ProviderBatch.Busy";
    public const string Unknown = "ProviderBatch.DeliveryUnknown";

    public static (string Code, string Message) Classify(Exception exception) => exception switch {
        ProviderBatchNotSentException => (NotSent, "The dispatcher confirmed no request was sent."),
        ProviderDispatchCapacityException => (Busy, "The provider dispatch queue is full."),
        _ => (Unknown, "The provider request failed. Delivery could not be confirmed.")
    };
}
