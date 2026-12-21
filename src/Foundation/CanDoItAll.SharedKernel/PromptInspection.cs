using System.ComponentModel;

namespace CanDoItAll.SharedKernel;

[Description("Trusted entry point selected by the application, including streaming equivalents.")]
public enum PromptChannel {
    AgentChatApi, AgentRunApi, AgentChat, SharedAgent, SharedProjectAgent, SharedAgentApi,
    SimpleChat, Workflow, WorkflowExternalResponse, WorkflowNode, Process, ProcessNode, ProviderRelay,
    ProviderTest, Decision, Experiment
}

public sealed record PromptInput(PromptChannel Channel, string Text, Guid? AgentId = null, Guid? ProjectId = null,
    Guid? WorkflowId = null, Guid? ProcessId = null, bool HasAttachments = false);

[Description("Result of a prompt inspection. No raw text is included.")]
public enum PromptVerdict { Bypassed, Clear, Uncertain, Unavailable, Capacity, Risk }

public readonly record struct PromptInspection(bool Allowed, PromptVerdict Verdict) {
    public static PromptInspection Bypassed => new(true, PromptVerdict.Bypassed);

    public string Code => Verdict switch {
        PromptVerdict.Risk => "prompts.firewall.blocked",
        PromptVerdict.Uncertain => "prompts.firewall.uncertain",
        PromptVerdict.Capacity => "prompts.firewall.busy",
        PromptVerdict.Unavailable => "prompts.firewall.unavailable",
        _ => "prompts.firewall.allowed"
    };

    public string Message => Verdict switch {
        PromptVerdict.Risk => "The prompt was blocked by the active input policy.",
        PromptVerdict.Uncertain => "The prompt could not be cleared by the active input policy.",
        PromptVerdict.Capacity => "The prompt inspection capacity is exhausted. Try again later.",
        PromptVerdict.Unavailable => "A required prompt inspection could not be completed.",
        _ => "The input policy permits this request."
    };

    public int StatusCode => Allowed ? 200 : Verdict switch {
        PromptVerdict.Capacity => 429,
        PromptVerdict.Unavailable => 503,
        _ => 422
    };
}

public interface IPromptFirewall {
    ValueTask<bool> AppliesAsync(PromptChannel channel, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

    ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default);
}
