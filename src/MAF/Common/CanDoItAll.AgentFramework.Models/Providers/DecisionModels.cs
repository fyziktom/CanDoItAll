using System.ComponentModel;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

[Description("The approved provider operation. Ollama and OpenAI use native decisions. StructuredChat requires schema-constrained chat.")]
public enum DecisionProtocol { Ollama, OpenAI, StructuredChat }

[Description("Predicate estimates truth. Choice selects an option. Score rates an ordered zero-based scale.")]
public enum DecisionQuestionKind { Predicate, Choice, Score }

[Description("One named option, or one ordered level for a score question.")]
public sealed record DecisionOption(
    [property: Description("Unique option or level identifier.")] string Id,
    [property: Description("Meaning of this option or level.")] string Description);

[Description("An independently named decision over the supplied input.")]
public sealed record DecisionQuestion(
    [property: Description("Stable identifier, unique per request.")] string Id,
    [property: Description("Question or instructions to apply.")] string Text,
    [property: Description("Expected answer shape.")] DecisionQuestionKind Kind = DecisionQuestionKind.Predicate,
    [property: Description("Choice alternatives or ordered score levels. Omit for a predicate.")] IReadOnlyList<DecisionOption>? Options = null,
    [property: Description("Optional predicate criterion for true. Supply both criteria or neither.")] string? TrueCriteria = null,
    [property: Description("Optional predicate criterion for false.")] string? FalseCriteria = null);

[Description("An explicit model and operation enabled on an existing provider profile.")]
public sealed record DecisionTarget(
    [property: Description("Provider profile identifier.")] Guid ProviderProfileId,
    [property: Description("Exact approved model identifier.")] string Model,
    [property: JsonRequired, Description("Operation selected by the caller. No alternate protocol is tried.")] DecisionProtocol Protocol);

[Description("One decision. Only the value for the requested question kind is populated.")]
public sealed record DecisionAnswer(
    [property: Description("Original question identifier.")] string Id,
    [property: Description("Requested question type.")] DecisionQuestionKind Kind,
    [property: Description("Predicate probability of true, from zero to one.")] double? Probability = null,
    [property: Description("Selected option identifier.")] string? Choice = null,
    [property: Description("Probability-weighted zero-based level for a native score, or rating for structured chat.")] double? Score = null,
    [property: Description("Optional probabilities in the order of the supplied options or levels.")] IReadOnlyList<double>? Distribution = null);

public static class DecisionQuestionPolicy {
    public const int MaximumInputLength = 262144;
    public const int MaximumQuestions = 64;
    public const int MaximumText = 4096;
    public const int MaximumDefinition = 65536;

    public static void Validate(IReadOnlyList<DecisionQuestion> questions) {
        if (questions is not { Count: > 0 and <= MaximumQuestions }) {
            throw new ArgumentException("Supply between 1 and 64 decision questions.");
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var length = 0;
        foreach (var question in questions) {
            if (question is null || !ValidId(question.Id) || !ids.Add(question.Id) ||
                !ValidText(question.Text) || !Enum.IsDefined(question.Kind)) {
                throw new ArgumentException("Decision questions require a unique identifier, a valid type and nonempty instructions.");
            }
            length += question.Text.Length;
            if (question.Kind == DecisionQuestionKind.Predicate) {
                if (question.Options is not null ||
                    (question.TrueCriteria is not null || question.FalseCriteria is not null) &&
                    (!ValidText(question.TrueCriteria) || !ValidText(question.FalseCriteria))) {
                    throw new ArgumentException("A predicate takes either two criteria or none and no options.");
                }
                length += (question.TrueCriteria?.Length ?? 0) + (question.FalseCriteria?.Length ?? 0);
            } else {
                var maximum = question.Kind == DecisionQuestionKind.Choice ? 26 : 10;
                if (question.TrueCriteria is not null || question.FalseCriteria is not null ||
                    question.Options is not { Count: >= 2 } options || options.Count > maximum) {
                    throw new ArgumentException($"A {question.Kind} question requires 2 to {maximum} options and no predicate criteria.");
                }
                var optionIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var option in options) {
                    if (option is null || !ValidId(option.Id) || !optionIds.Add(option.Id) || !ValidText(option.Description)) {
                        throw new ArgumentException("Each option needs a unique identifier and a nonempty description.");
                    }
                    length += option.Description.Length;
                }
            }
            if (length > MaximumDefinition) {
                throw new ArgumentException("Combined decision instructions exceed the size limit.");
            }
        }
    }

    private static bool ValidId(string? value) => value is { Length: > 0 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');

    private static bool ValidText(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= MaximumText;
}
