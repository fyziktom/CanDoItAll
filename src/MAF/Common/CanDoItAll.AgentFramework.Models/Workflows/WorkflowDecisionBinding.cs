using System.ComponentModel;
using System.Text.Json;

namespace CanDoItAll.AgentFramework.Models;

[Description("An immutable predicate over a specific string in the admitted node input. The node supplies the question, provider and model.")]
public sealed record WorkflowDecisionBinding(
    [property: Description("Explicitly enabled provider operation.")] DecisionProtocol Protocol,
    [property: Description("Exact input path. Use $ for a string or $.field for a named string.")] string InputPath,
    [property: Description("Probability at or below which the answer is no.")] double NoThrough = 0.25,
    [property: Description("Probability at or above which the answer is yes.")] double YesFrom = 0.75) {
    public const string OutcomePath = "$.outcome";
    public const string Yes = "yes";
    public const string No = "no";
    public const string Uncertain = "uncertain";
    public const string QuestionId = "decision";
    public static WorkflowValueShape Output { get; } = new(WorkflowValueShapeKind.Json, string.Empty, "Decision outcome and probability");

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Enum.IsDefined(Protocol) && NoThrough >= 0 && NoThrough < YesFrom && YesFrom <= 1 &&
        (InputPath == "$" || InputPath is { Length: <= 256 } && InputPath.StartsWith("$.", StringComparison.Ordinal) &&
            InputPath[2..].Split('.') is { Length: <= 12 } parts && parts.All(part =>
                part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')));

    public string SelectInput(string json) {
        if (!IsValid) {
            throw new InvalidOperationException("Invalid decision protocol, input path or probability thresholds.");
        }
        using var document = JsonDocument.Parse(json);
        var value = document.RootElement;
        if (InputPath != "$") {
            foreach (var part in InputPath[2..].Split('.')) {
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(part, out var next) ||
                    value.EnumerateObject().Count(field => field.NameEquals(part)) != 1) {
                    throw new InvalidOperationException("Decision input must identify exactly one property.");
                }
                value = next;
            }
        }
        return value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidOperationException("Select a nonempty string as the decision input.");
    }

    public string Classify(double probability) {
        if (!IsValid || probability is not (>= 0 and <= 1)) {
            throw new InvalidOperationException("The decision did not yield a valid probability.");
        }
        return probability >= YesFrom ? Yes : probability <= NoThrough ? No : Uncertain;
    }
}
