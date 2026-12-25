using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Providers;

internal static class DecisionProtocolCodec {
    private const double DistributionTolerance = 0.002;

    public static JsonObject Encode(ProviderDecisionRequest request) {
        var body = new JsonObject { ["model"] = request.Target.Model };
        if (request.Target.Protocol == DecisionProtocol.Ollama) {
            body["state"] = request.Input;
            var map = new JsonObject();
            foreach (var question in request.Questions) {
                var item = new JsonObject {
                    ["type"] = TypeName(question.Kind, true),
                    ["instructions"] = Instructions(question, request.Instructions)
                };
                if (question.Kind == DecisionQuestionKind.Score) {
                    item["criteria"] = JsonSerializer.SerializeToNode(question.Options!.Select(option => option.Description));
                } else if (question.Kind == DecisionQuestionKind.Choice) {
                    item["criteria"] = JsonSerializer.SerializeToNode(question.Options!.ToDictionary(option => option.Id, option => option.Description));
                } else if (question.TrueCriteria is not null) {
                    item["criteria"] = new JsonObject { ["true"] = question.TrueCriteria, ["false"] = question.FalseCriteria };
                }
                map.Add(question.Id, item);
            }
            body["questions"] = map;
            if (request.Images.Count > 0) {
                body["images"] = JsonSerializer.SerializeToNode(request.Images.Select(image => Convert.ToBase64String(image.Bytes)));
            }
            return body;
        }

        var questions = new JsonArray();
        foreach (var question in request.Questions) {
            var instructions = Instructions(question, request.Instructions);
            if (question.TrueCriteria is not null) {
                instructions += $"\nTrue: {question.TrueCriteria}\nFalse: {question.FalseCriteria}";
            }
            var item = new JsonObject {
                ["type"] = TypeName(question.Kind, false),
                ["name"] = question.Id,
                ["instructions"] = instructions
            };
            if (question.Kind == DecisionQuestionKind.Choice) {
                item["choices"] = JsonSerializer.SerializeToNode(question.Options!.Select(option => new {
                    value = option.Id, description = option.Description
                }));
            } else if (question.Kind == DecisionQuestionKind.Score) {
                item["levels"] = JsonSerializer.SerializeToNode(question.Options!.Select(option => new {
                    label = option.Id, description = option.Description
                }));
            }
            questions.Add(item);
        }
        body["questions"] = questions;
        if (request.Images.Count == 0) {
            body["input"] = request.Input;
        } else {
            var content = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = request.Input });
            foreach (var image in request.Images) {
                content.Add(new JsonObject {
                    ["type"] = "input_image",
                    ["image_url"] = $"data:{image.ContentType};base64,{Convert.ToBase64String(image.Bytes)}"
                });
            }
            body["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = content });
        }
        return body;
    }

    private static string Instructions(DecisionQuestion question, string? instructions) =>
        string.IsNullOrWhiteSpace(instructions) ? question.Text : $"{instructions}\n{question.Text}";

    private static string TypeName(DecisionQuestionKind kind, bool ollama) => kind switch {
        DecisionQuestionKind.Predicate => ollama ? "noul" : "predicate",
        DecisionQuestionKind.Choice => "choice",
        DecisionQuestionKind.Score => "score",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static ProviderDecisionResult Decode(ProviderDecisionRequest request, ReadOnlyMemory<byte> json) {
        try {
            using var document = JsonDocument.Parse(json, new() { AllowDuplicateProperties = false, MaxDepth = 16 });
            var root = document.RootElement;
            var ollama = request.Target.Protocol == DecisionProtocol.Ollama;
            var usage = root.GetProperty("usage");
            var input = usage.GetProperty("input_tokens").GetInt32();
            var output = usage.GetProperty("output_tokens").GetInt32();
            var cached = 0;
            var written = 0;
            if (usage.TryGetProperty("input_tokens_details", out var details)) {
                cached = details.TryGetProperty("cached_tokens", out var read) ? read.GetInt32() : 0;
                written = details.TryGetProperty("cache_write_tokens", out var write) ? write.GetInt32() : 0;
            }
            if (input < 0 || output < 0 || cached < 0 || written < 0 || (long)cached + written > input) {
                throw new ProviderDecisionResponseException();
            }
            request.ConfirmUsage?.Invoke(new(HistoryUsageState.Complete, input, output, cached, written));
            var answers = root.GetProperty("answers");
            var byId = ollama
                ? answers.EnumerateObject().ToDictionary(item => item.Name, item => item.Value, StringComparer.Ordinal)
                : answers.EnumerateArray().ToDictionary(item => item.GetProperty("name").GetString()!, StringComparer.Ordinal);
            if (byId.Count != request.Questions.Count) {
                throw new ProviderDecisionResponseException();
            }
            var decoded = request.Questions.Select(question => DecodeAnswer(question, byId[question.Id], ollama)).ToArray();
            return new(decoded, input, output, cached, written);
        } catch (Exception failure) when (failure is JsonException or KeyNotFoundException or ArgumentException or
            InvalidOperationException or FormatException or OverflowException) {
            throw new ProviderDecisionResponseException();
        }
    }

    private static DecisionAnswer DecodeAnswer(DecisionQuestion question, JsonElement item, bool ollama) {
        var type = item.GetProperty("type").GetString();
        if (type != TypeName(question.Kind, ollama)) {
            throw new ProviderDecisionResponseException(type == "refusal");
        }
        if (question.Kind == DecisionQuestionKind.Predicate) {
            return new(question.Id, question.Kind, Probability: Probability(item.GetProperty(ollama ? "noul" : "probability")));
        }
        var options = question.Options!;
        var choices = question.Kind == DecisionQuestionKind.Choice;
        var probabilities = item.GetProperty("probabilities");
        var distribution = ollama
            ? probabilities.EnumerateObject().ToDictionary(p => p.Name, p => Probability(p.Value), StringComparer.Ordinal)
            : probabilities.EnumerateArray().ToDictionary(p => choices
                    ? p.GetProperty("value").GetString()!
                    : ScoreId(p, options),
                p => Probability(p.GetProperty("probability")), StringComparer.Ordinal);
        if (distribution.Count != options.Count) {
            throw new ProviderDecisionResponseException();
        }
        var values = options.Select((option, index) => distribution[choices ? option.Id : index.ToString(CultureInfo.InvariantCulture)]).ToArray();
        var answer = choices
            ? new DecisionAnswer(question.Id, question.Kind, Choice: item.GetProperty("choice").GetString(), Distribution: values)
            : new DecisionAnswer(question.Id, question.Kind, Score: item.GetProperty("score").GetDouble(), Distribution: values);
        ValidateNativeAnswer(question, answer);
        return answer;
    }

    internal static void ValidateNativeAnswer(DecisionQuestion question, DecisionAnswer? answer) {
        if (answer is null || question.Id != answer.Id || question.Kind != answer.Kind) {
            throw new ProviderDecisionResponseException();
        }
        if (question.Kind == DecisionQuestionKind.Predicate) {
            if (answer is not { Probability: >= 0 and <= 1, Choice: null, Score: null, Distribution: null }) {
                throw new ProviderDecisionResponseException();
            }
            return;
        }
        if (answer.Probability is not null || question.Options is not { } options || answer.Distribution is not { } values ||
            values.Count != options.Count || values.Any(value => value is not (>= 0 and <= 1)) ||
            Math.Abs(values.Sum() - 1) > DistributionTolerance) {
            throw new ProviderDecisionResponseException();
        }
        if (question.Kind == DecisionQuestionKind.Choice) {
            var maximum = values.Max();
            if (answer.Score is not null || !options.Where((option, index) =>
                option.Id == answer.Choice && values[index] >= maximum - 1e-6).Any()) {
                throw new ProviderDecisionResponseException();
            }
            return;
        }
        var weighted = values.Select((p, index) => p * index).Sum();
        if (answer.Choice is not null || answer.Score is not { } score || !double.IsFinite(score) ||
            score < 0 || score > options.Count - 1 || Math.Abs(score - weighted) > DistributionTolerance) {
            throw new ProviderDecisionResponseException();
        }
    }

    private static string ScoreId(JsonElement item, IReadOnlyList<DecisionOption> options) {
        var index = item.GetProperty("value").GetInt32();
        if (index < 0 || index >= options.Count || item.GetProperty("label").GetString() != options[index].Id) {
            throw new ProviderDecisionResponseException();
        }
        return index.ToString(CultureInfo.InvariantCulture);
    }

    private static double Probability(JsonElement item) {
        var value = item.GetDouble();
        return value is >= 0 and <= 1 ? value : throw new ProviderDecisionResponseException();
    }
}
