using System.ComponentModel;

namespace CanDoItAll.SharedKernel;

[Description("Trusted entry point selected by the application, including streaming equivalents.")]
public enum PromptChannel {
    AgentChatApi, AgentRunApi, AgentChat, SharedAgent, SharedProjectAgent, SharedAgentApi,
    SimpleChat, Workflow, WorkflowExternalResponse, WorkflowNode, Process, ProcessNode, ProviderRelay,
    ProviderTest, Decision, Experiment, WorkbenchTranscript, SpeechSynthesis
}

public enum PromptOutputMode { None, Observe, Enforce }

public sealed class PromptOutputReservation : IDisposable {
    public const int MaximumCharacters = 65536;
    private static readonly SemaphoreSlim Slots = new(32, 32);
    private int disposed;

    private PromptOutputReservation() { }

    public static PromptOutputReservation? TryAcquire() => Slots.Wait(0) ? new() : null;

    public void Dispose() {
        if (Interlocked.Exchange(ref disposed, 1) == 0) {
            Slots.Release();
        }
    }
}

[Description("The completed projection inspected before further use, or observed after streaming.")]
public enum PromptOutputKind { Text, Decision, SpeechText }

public readonly record struct PromptCredential(Guid Value);

[Description("Text and context to inspect. Simulation accepts explicit scope IDs. Live requests use the host's actual context.")]
public sealed record PromptInput(
    [property: Description("Entry point to simulate."), System.Text.Json.Serialization.JsonRequired] PromptChannel Channel,
    [property: Description("Synthetic text to inspect, up to 65536 characters.")] string Text,
    [property: Description("Agent whose rules should be matched.")] Guid? AgentId = null,
    [property: Description("Project whose rules should be matched.")] Guid? ProjectId = null,
    [property: Description("Workflow whose rules should be matched.")] Guid? WorkflowId = null,
    [property: Description("Process whose rules should be matched.")] Guid? ProcessId = null,
    [property: Description("Indicates the presence of attachments, without sending their content.")] bool HasAttachments = false) {
    public const int MaximumCharacters = 65536;

    [System.Text.Json.Serialization.JsonIgnore] public Guid? OperationId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public PromptCredential? Credential { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public Guid? ParentInspectionId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool Incomplete { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool IsBackground { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public Func<CancellationToken, ValueTask>? RevalidateAsync { get; init; }
}

public readonly record struct PromptAuthorization(PromptInspection Inspection,
    Func<CancellationToken, ValueTask>? VerifyRevisionAsync = null) {
    public Guid? InspectionId { get; init; }
    public int Revision { get; init; }
    public PromptOutputMode OutputMode { get; init; }

    public ValueTask RequireCurrentAsync(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (!Inspection.Allowed) {
            throw new UnauthorizedAccessException("The prompt was not authorized.");
        }
        return VerifyRevisionAsync?.Invoke(token) ?? ValueTask.CompletedTask;
    }
}

[Description("Result of a prompt inspection. No raw text is included.")]
public enum PromptVerdict { Bypassed, Clear, Uncertain, Unavailable, Capacity, Risk }

public readonly record struct PromptInspection(bool Allowed, PromptVerdict Verdict) {
    public static PromptInspection Bypassed => new(true, PromptVerdict.Bypassed);

    public string Code => Verdict switch {
        _ when Allowed => "prompts.firewall.allowed",
        PromptVerdict.Risk => "prompts.firewall.blocked",
        PromptVerdict.Uncertain => "prompts.firewall.uncertain",
        PromptVerdict.Capacity => "prompts.firewall.busy",
        PromptVerdict.Unavailable => "prompts.firewall.unavailable",
        _ => "prompts.firewall.unavailable"
    };

    public string Message => Verdict switch {
        _ when Allowed => "The input policy permits this request.",
        PromptVerdict.Risk => "The prompt was blocked by the active input policy.",
        PromptVerdict.Uncertain => "The prompt could not be cleared by the active input policy.",
        PromptVerdict.Capacity => "The prompt inspection capacity is exhausted. Try again later.",
        PromptVerdict.Unavailable => "A required prompt inspection could not be completed.",
        _ => "A required prompt inspection could not be completed."
    };

    public int StatusCode => Allowed ? 200 : Verdict switch {
        PromptVerdict.Capacity => 429,
        PromptVerdict.Unavailable => 503,
        _ => 422
    };
}

public interface IPromptFirewall {
    ValueTask<PromptAuthorization> BeginOutputAsync(PromptChannel channel, CancellationToken token = default) =>
        ValueTask.FromResult(new PromptAuthorization(PromptInspection.Bypassed));

    ValueTask<PromptOutputMode> OutputModeAsync(PromptChannel channel, int revision, CancellationToken token = default) =>
        ValueTask.FromResult(PromptOutputMode.None);

    ValueTask<PromptAuthorization> AuthorizeOutputAsync(PromptInput output, PromptOutputKind kind, int revision,
        CancellationToken token = default) => throw new NotSupportedException("The firewall cannot authorize output.");

    ValueTask RequireCurrentAsync(int revision, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This firewall cannot verify a persisted authorization.");

    async ValueTask<PromptAuthorization> AuthorizeAsync(PromptChannel channel,
        Func<CancellationToken, ValueTask<PromptInput>> createInput, CancellationToken cancellationToken = default) =>
        await AuthorizeAsync(await createInput(cancellationToken), cancellationToken);

    ValueTask<PromptAuthorization> AuthorizeAsync(PromptChannel channel, Func<PromptInput> createInput,
        CancellationToken cancellationToken = default) => AuthorizeAsync(createInput(), cancellationToken);

    async ValueTask<PromptAuthorization> AuthorizeAsync(PromptInput input, CancellationToken cancellationToken = default) =>
        new(await InspectAsync(input, cancellationToken));

    ValueTask<bool> AppliesAsync(PromptChannel channel, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

    ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default);
}
