using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Prompts.UI.Gallery;

public sealed class PromptPolicyEditor(PromptPolicy current) {
    public PromptPolicy Active { get; } = current;
    public List<PromptRule> Rules { get; } = [.. current.Rules];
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

    public PromptPolicyDraft Draft() => new(Active.Revision, Enabled, Reason.Trim(), Rules.ToArray());

    public void Restore(PromptPolicy revision) {
        Enabled = revision.Enabled;
        Reason = "";
        Rules.Clear();
        Rules.AddRange(revision.Rules);
        ResetReview();
    }

    public void Add(Action<IReadOnlyList<PromptRule>> validate) {
        var target = RequiresModel ? Targets.ElementAtOrDefault(Target) ??
            throw new PromptPolicyInvalid("Choose a configured local decision model.") : null;
        var rule = new PromptRule(Name.Trim(), [Channel], Mode, Detector, Low, High,
            Id(Agent), Id(Project), Id(Workflow), Id(Process), QuestionVersionId: RequiresModel ? Question : null,
            ProviderId: target?.ProviderId, Model: target?.Model, TimeoutMs: Timeout,
            ClassifierId: Detector is PromptDetector.Cascade or PromptDetector.Classifier ? Classifier : null);
        validate([.. Rules, rule]);
        Rules.Add(rule);
        Name = "";
        ResetReview();
    }

    public void Remove(PromptRule rule) {
        Rules.Remove(rule);
        ResetReview();
    }

    private void ResetReview() {
        Confirm = false;
        Preview = null;
    }

    public PromptInput Input() => new(Channel, Sample, Id(Agent), Id(Project), Id(Workflow), Id(Process), HasAttachments);

    private static Guid? Id(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return null;
        }
        return Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id : throw new PromptPolicyInvalid("Enter valid identifiers or leave optional scopes blank.");
    }
}
