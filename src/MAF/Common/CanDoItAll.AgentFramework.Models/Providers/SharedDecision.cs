using System.ComponentModel;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

[Description("One text-only decision using an assigned version two routing identifier. No upstream profile, attachments or URLs are accepted.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SharedDecisionRequest(
    [property: Description("A nonempty UUID for this single intent. Reuse by the same credential is rejected without replay.")] Guid RequestId,
    [property: Description("Opaque decision model identifier matching the model header.")] string Model,
    [property: Description("Approved native protocol. 0 Ollama, 1 OpenAI.")] DecisionProtocol Protocol,
    [property: Description("Text to evaluate, at most 32768 characters.")] string Input,
    [property: Description("Up to 64 named questions. The entire inspected text must fit in 65536 characters.")] IReadOnlyList<DecisionQuestion> Questions,
    [property: Description("Optional instructions for this decision.")] string? Instructions = null) {
    public const int MaximumBytes = 1024 * 1024;
    public const int MaximumInput = 32768;
}

[Description("Validated answers and token usage for a shared decision. Publisher profile and upstream identifiers are omitted.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SharedDecisionResponse(
    [property: Description("The UUID from the submitted decision.")] Guid RequestId,
    [property: Description("The submitted opaque decision model identifier.")] string Model,
    [property: Description("One answer per question, in request order.")] IReadOnlyList<DecisionAnswer> Answers,
    [property: Description("Reported input token count.")] int InputTokens,
    [property: Description("Reported output token count.")] int OutputTokens,
    [property: Description("Input tokens read from cache, included in the input count.")] int CachedInputTokens);
