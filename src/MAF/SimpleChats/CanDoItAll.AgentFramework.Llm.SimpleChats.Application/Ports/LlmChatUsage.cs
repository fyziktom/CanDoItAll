namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;

public readonly record struct LlmChatUsage(int Requests, long Tokens, decimal KnownUsd, int Unpriced);

public interface ILlmChatUsage {
    Task<LlmChatUsage> SummarizeAsync(Guid? owner, Guid? conversationId, DateTimeOffset since, CancellationToken token);
}
