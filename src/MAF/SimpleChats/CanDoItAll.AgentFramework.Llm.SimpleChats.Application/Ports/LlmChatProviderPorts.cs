using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;

public sealed record LlmChatThinkingEffortOption(
    AgentThinkingEffortSupportStatus Status,
    AgentThinkingEffortControlMode ControlMode,
    IReadOnlyList<AgentReasoningEffortLevel> AllowedEfforts,
    AgentReasoningEffortLevel? ProviderDefault);

public sealed record LlmChatModelOption(
    string Model,
    LlmChatThinkingEffortOption ThinkingEffort) {
    public string DisplayName { get; init; } = Model;
    public bool IsSuggested { get; init; } = true;
}

public sealed record LlmChatProviderOption(
    Guid ProviderProfileId,
    string ProviderName,
    ProviderKind ProviderKind,
    IReadOnlyList<LlmChatModelOption> Models) {
    public IReadOnlyList<DecisionTarget> Decisions { get; init; } = [];
    public bool IsSourceManaged { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPublicOpenAi { get; init; }
}

public sealed record LlmChatResolvedProvider(
    Guid ProviderProfileId,
    string ProviderName,
    ProviderKind ProviderKind,
    string Model,
    ProviderModelThinkingEffortCapability ThinkingEffortCapability,
    AgentReasoningEffortLevel? ProviderDefaultThinkingEffort);

public interface ILlmChatProviderResolver
{
    Task<Result<LlmChatResolvedProvider>> ResolveAsync(
        Guid providerProfileId,
        string model,
        AgentReasoningEffortLevel? thinkingEffort,
        CancellationToken cancellationToken = default);

    Task<Result<LlmChatResolvedProvider>> ResolveDecisionAsync(DecisionTarget target, CancellationToken cancellationToken = default)
        => Task.FromResult(Result<LlmChatResolvedProvider>.Failure(Error.Validation(
            "Decision models are unavailable on this host.", Common.LlmChatErrorCodes.ModelNotSupported)));

    Task<bool> SupportsMicrophoneAsync(AgentVoiceRoute microphone, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<Result<IReadOnlyList<LlmChatProviderOption>>> ListOptionsAsync(
        CancellationToken cancellationToken = default);
}
