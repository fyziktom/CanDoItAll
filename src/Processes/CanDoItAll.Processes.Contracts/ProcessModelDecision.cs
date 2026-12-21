using System.ComponentModel;

namespace CanDoItAll.Processes.Contracts;

[Description("Decision protocol explicitly enabled for the selected provider and model.")]
public enum ProcessDecisionProtocol { Ollama, OpenAI, StructuredChat }

[Description("A pure model decision. Only the explicit DecisionInput launch value may be disclosed to the selected model.")]
public sealed record ProcessModelDecision(
    [property: Description("Selected provider profile.")] Guid ProviderProfileId,
    [property: Description("Exact provider model identifier.")] string Model,
    [property: Description("Provider operation selected when authoring this step.")] ProcessDecisionProtocol Protocol,
    [property: Description("Immutable yes or no question saved with the step.")] string Question,
    [property: Description("Outcome key selected at or above the positive threshold.")] string Yes = "yes",
    [property: Description("Outcome key selected at or below the negative threshold.")] string No = "no",
    [property: Description("Outcome key for the open interval between both thresholds.")] string Uncertain = "uncertain",
    [property: Description("Inclusive upper bound for the negative outcome.")] double NoThrough = 0.25,
    [property: Description("Inclusive lower bound for the positive outcome.")] double YesFrom = 0.75) {
    public const string InputVariable = "DecisionInput";
    public const string ToolboxAction = "process-step.decision";

    public void RequireValid() {
        if (ProviderProfileId == Guid.Empty || string.IsNullOrWhiteSpace(Model) || !Enum.IsDefined(Protocol) ||
            string.IsNullOrWhiteSpace(Question) || Question.Length > 4096 || !(NoThrough >= 0 && NoThrough < YesFrom && YesFrom <= 1) ||
            new[] { Yes, No, Uncertain }.Any(key => string.IsNullOrWhiteSpace(key) || key != key.Trim()) ||
            new HashSet<string>([Yes, No, Uncertain], StringComparer.OrdinalIgnoreCase).Count != 3) {
            throw new InvalidOperationException("A model decision requires an explicit target, question, increasing thresholds and three distinct outcome keys.");
        }
    }

    public string Classify(double probability) {
        RequireValid();
        if (probability is not (>= 0 and <= 1)) {
            throw new InvalidOperationException("A model decision requires a finite probability in the interval 0–1.");
        }
        return probability >= YesFrom ? Yes : probability <= NoThrough ? No : Uncertain;
    }
}
