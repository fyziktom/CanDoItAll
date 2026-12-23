using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Prompts.UI.Gallery;

public sealed class PromptPolicyEditor(PromptPolicy current) {
    public PromptPolicy Active { get; } = current;
    public List<PromptRule> Rules { get; } = [.. current.Rules];
    public List<PromptRule> OutputRules { get; } = [.. current.OutputRules ?? []];
    public bool InspectOutput {
        get;
        set {
            field = value;
            if (!ChannelAvailable(Channel)) {
                Channel = value ? PromptChannel.SimpleChat : PromptChannel.AgentChatApi;
            }
            if (value && !PromptOutputSupport.Supports(Detector)) {
                Detector = PromptDetector.Pattern;
            }
            Preview = null;
        }
    }
    public bool ChannelAvailable(PromptChannel channel) => InspectOutput
        ? PromptOutputSupport.DefaultKind(channel).HasValue : channel != PromptChannel.SpeechSynthesis;
    public PromptOutputKind? SimulationKind => InspectOutput ? PromptOutputSupport.DefaultKind(Channel) : null;
    public bool RemovingOutput => Active.OutputRules?.Any(rule => !OutputRules.Contains(rule)) == true;
    public bool ConfirmRemoval { get; set; }
    public bool ReadyToPublish => Confirm && (!RemovingOutput || ConfirmRemoval) && !string.IsNullOrWhiteSpace(Reason);
    public bool Enabled { get; set; } = current.Enabled;
    public string Reason { get; set; } = "";
    public string Sample { get; set; } = "";
    public bool HasAttachments { get; set; }
    public bool Confirm { get; set; }
    public string Name { get; set; } = "";
    public PromptChannel Channel { get; set; }
    public PromptDetector Detector { get; set; }
    public PromptProtection Mode { get; set; }
    public double Low { get; set; } = 0.3;
    public double High { get; set; } = 0.7;
    private int? timeout;
    public int Timeout {
        get => timeout ?? (RequiresModel ? 30000 : 5000);
        set => timeout = value;
    }
    public string? Agent { get; set; }
    public string? Project { get; set; }
    public string? Workflow { get; set; }
    public string? Process { get; set; }
    public Guid? Question { get; set; }
    public string? QuestionName { get; set; }
    public Guid? Classifier { get; set; }
    public int Target { get; set; } = -1;
    public bool RequiresModel => Detector is PromptDetector.Decision or PromptDetector.Cascade;
    public IReadOnlyList<PromptExperimentTarget> Targets { get; set; } = [];
    public IReadOnlyList<PromptTrainingReport> Reports { get; set; } = [];
    public IReadOnlyList<PromptPolicy> History { get; set; } = [];
    public IReadOnlyList<PromptObservation> Recent { get; set; } = [];
    public IReadOnlyList<PromptObservation>? Preview { get; set; }

    public PromptPolicyDraft Draft() => new(Active.Revision, Enabled, Reason.Trim(), Rules.ToArray()) {
        OutputRules = OutputRules.Count == 0 && Active.OutputRules is null ? null : OutputRules.ToArray()
    };

    public void Restore(PromptPolicy revision) {
        Enabled = revision.Enabled;
        Reason = "";
        Rules.Clear();
        Rules.AddRange(revision.Rules);
        OutputRules.Clear();
        OutputRules.AddRange(revision.OutputRules ?? []);
        ResetReview();
    }

    public void Add(Action<PromptPolicyDraft> validate) {
        var target = RequiresModel ? Targets.ElementAtOrDefault(Target) ??
            throw new PromptPolicyInvalid("Choose a configured local decision model.") : null;
        var input = Input();
        var rule = new PromptRule(Name.Trim(), [Channel], Mode, Detector, Low, High,
            input.AgentId, input.ProjectId, input.WorkflowId, input.ProcessId, QuestionVersionId: RequiresModel ? Question : null,
            ProviderId: target?.ProviderId, Model: target?.Model, TimeoutMs: Timeout,
            ClassifierId: Detector is PromptDetector.Cascade or PromptDetector.Classifier ? Classifier : null);
        var draft = Draft() with { Enabled = true, Reason = "Validation" };
        validate(InspectOutput ? draft with { OutputRules = [.. OutputRules, rule] } : draft with { Rules = [.. Rules, rule] });
        (InspectOutput ? OutputRules : Rules).Add(rule);
        Name = "";
        ResetReview();
    }

    public void Remove(PromptRule rule) {
        Rules.RemoveAll(item => ReferenceEquals(item, rule));
        OutputRules.RemoveAll(item => ReferenceEquals(item, rule));
        ResetReview();
    }

    private void ResetReview() {
        Confirm = false;
        ConfirmRemoval = false;
        Preview = null;
    }

    public PromptInput Input() => InspectOutput
        ? new(Channel, Sample)
        : new(Channel, Sample, Id(Agent), Id(Project), Id(Workflow), Id(Process), HasAttachments);

    private static Guid? Id(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return null;
        }
        return Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id : throw new PromptPolicyInvalid("Enter valid identifiers or leave optional scopes blank.");
    }
}
