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
        WorkflowInputPath.IsValid(InputPath);

    public string SelectInput(string json) {
        if (!IsValid) {
            throw new InvalidOperationException("Invalid decision protocol, input path or probability thresholds.");
        }
        return WorkflowInputPath.SelectString(json, InputPath);
    }

    public string Classify(double probability) {
        if (!IsValid || probability is not (>= 0 and <= 1)) {
            throw new InvalidOperationException("The decision did not yield a valid probability.");
        }
        return probability >= YesFrom ? Yes : probability <= NoThrough ? No : Uncertain;
    }
}

public static class WorkflowInputPath {
    public static bool IsValid(string path) =>
        (path == "$" || path is { Length: <= 256 } && path.StartsWith("$.", StringComparison.Ordinal) &&
            path[2..].Split('.') is { Length: <= 12 } parts && parts.All(part =>
                part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')));

    public static string SelectString(string json, string path) {
        if (!IsValid(path)) {
            throw new InvalidOperationException("Invalid workflow input path.");
        }
        using var document = JsonDocument.Parse(json);
        var value = document.RootElement;
        if (path != "$") {
            foreach (var part in path[2..].Split('.')) {
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(part, out var next) ||
                    value.EnumerateObject().Count(field => field.NameEquals(part)) != 1) {
                    throw new InvalidOperationException("The input path must identify exactly one property.");
                }
                value = next;
            }
        }
        return value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidOperationException("Select a nonempty string as the model input.");
    }
}
