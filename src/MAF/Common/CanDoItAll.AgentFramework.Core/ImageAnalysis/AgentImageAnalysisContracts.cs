using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Core;

public sealed record AgentImageAnalysisSource(
    string Name,
    string ContentType,
    byte[] Bytes);

public sealed record AgentImageAnalysisRequest(
    ProviderProfile Provider,
    string Model,
    string Prompt,
    IReadOnlyList<AgentImageAnalysisSource> Sources,
    string ModelParameterConfigurationJson = "") {
    [JsonIgnore] public HistoryInvocationContext History { get; init; } = HistoryInvocationContext.Create(currentTurn: new(Prompt, 0));
    [JsonIgnore] public Func<CancellationToken, ValueTask>? RevalidateAsync { get; init; }
}

public sealed record AgentImageAnalysisResult(
    string Model,
    string Analysis,
    int InputTokens,
    int OutputTokens);

public interface IAgentImageAnalysisService
{
    Task<AgentImageAnalysisResult> AnalyzeAsync(
        AgentImageAnalysisRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class UnavailableAgentImageAnalysisService : IAgentImageAnalysisService
{
    public Task<AgentImageAnalysisResult> AnalyzeAsync(
        AgentImageAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        throw new InvalidOperationException("Image analysis requires a provider-runtime image analysis service.");
    }
}
