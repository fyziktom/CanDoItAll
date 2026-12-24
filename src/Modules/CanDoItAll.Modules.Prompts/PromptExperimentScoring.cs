using System.Text.Json;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Prompts;

internal static class PromptExperimentScoring {
    public static PromptExperimentReport Report(PromptExperimentPlan plan, DateTimeOffset created,
        PromptTestSuiteContent content, IReadOnlyCollection<PromptExperimentSlotRecord> slots, double? preview, DateTimeOffset now,
        PromptRemoteBatch? remote = null) {
        var cases = content.Cases.ToDictionary(item => item.CaseId);
        var order = plan.CaseIds.Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index);
        var rows = slots.OrderBy(slot => order[slot.CaseId]).ThenBy(slot => slot.Repeat).ThenBy(slot => slot.Candidate)
            .Select(row => Evaluate(row, cases[row.CaseId], preview, now, remote)).ToArray();
        var baseline = rows.Where(row => row.Candidate == 0).ToDictionary(row => (row.CaseId, row.Repeat));
        var scores = rows.GroupBy(row => row.Candidate).OrderBy(group => group.Key)
            .Select(group => {
                decimal weight = 0;
                decimal sum = 0;
                decimal pairedWeight = 0;
                decimal delta = 0;
                var scored = 0;
                var paired = 0;
                decimal? cost = 0;
                foreach (var row in group) {
                    cost += row.Response?.CostUsd;
                    if (row.Evaluation?.Score is not { } value) {
                        continue;
                    }
                    var caseWeight = cases[row.CaseId].Weight;
                    weight += caseWeight;
                    sum += caseWeight * value;
                    scored++;
                    if (baseline[(row.CaseId, row.Repeat)].Evaluation?.Score is { } reference) {
                        pairedWeight += caseWeight;
                        delta += caseWeight * (value - reference);
                        paired++;
                    }
                }
                return new PromptExperimentScore(group.Key, group.Count(),
                    group.Count(row => row.State == PromptAttemptState.Completed), scored,
                    group.Count(row => row.Evaluation?.Grade == PromptAnswerGrade.Forbidden),
                    weight, weight == 0 ? null : sum / weight, cost, paired, pairedWeight == 0 ? null : delta / pairedWeight,
                    Binary(group, cases, preview));
            }).ToArray();
        var byId = slots.ToDictionary(item => item.OperationId);
        decimal? maximum = 0;
        decimal spent = 0;
        decimal reserved = 0;
        var unknown = 0;
        foreach (var row in rows) {
            var ceiling = byId[row.OperationId].MaximumCostUsd;
            maximum += ceiling;
            if (row.Response?.CostUsd is { } amount) {
                spent += amount;
            } else if (row.State != PromptAttemptState.Cancelled &&
                (row.State != PromptAttemptState.Blocked || row.Response is not null)) {
                reserved += ceiling ?? 0;
                if (row.State is not (PromptAttemptState.Queued or PromptAttemptState.InFlight)) {
                    unknown++;
                }
            }
        }
        return new(plan, created, rows, scores, preview, new(plan.BudgetUsd, maximum, spent, reserved, unknown), remote);
    }

    private static PromptBinaryResults? Binary(IEnumerable<PromptExperimentPosition> rows, IReadOnlyDictionary<Guid, PromptTestCase> cases,
        double? threshold) {
        var truePositive = 0;
        var trueNegative = 0;
        var falsePositive = 0;
        var falseNegative = 0;
        var unresolved = 0;
        foreach (var row in rows) {
            var item = cases[row.CaseId];
            var key = item.Answers.Where(answer => answer.Grade == PromptAnswerGrade.Correct).Take(2).ToArray();
            if (key.Length != 1 || BooleanLabel(key[0].Text) is not { } expected) {
                continue;
            }
            var actual = row.State == PromptAttemptState.Completed && row.Response is { } response
                ? BooleanLabel(Preview(response, threshold)) : null;
            switch (expected, actual) {
                case (true, true):
                    truePositive++;
                    break;
                case (false, false):
                    trueNegative++;
                    break;
                case (false, true):
                    falsePositive++;
                    break;
                case (true, false):
                    falseNegative++;
                    break;
                default:
                    unresolved++;
                    break;
            }
        }
        return truePositive + trueNegative + falsePositive + falseNegative + unresolved == 0 ? null
            : new(truePositive, trueNegative, falsePositive, falseNegative, unresolved);
    }

    private static bool? BooleanLabel(string? text) => text?.Trim().ToLowerInvariant() switch {
        "yes" => true,
        "no" => false,
        _ => null
    };

    private static PromptExperimentPosition Evaluate(PromptExperimentSlotRecord slot, PromptTestCase item,
        double? threshold, DateTimeOffset now, PromptRemoteBatch? remote) {
        var state = slot.State == PromptAttemptState.InFlight && (remote?.Phase == PromptRemotePhase.Uncertain ||
            remote is null && now - slot.StartedAtUtc > TimeSpan.FromMinutes(35))
            ? PromptAttemptState.Uncertain : slot.State;
        var response = slot.ResponseJson is null ? null : JsonSerializer.Deserialize<PromptExperimentResponse>(slot.ResponseJson);
        PromptAnswerEvaluation? grade = null;
        if (response is not null && state == PromptAttemptState.Completed) {
            var text = Preview(response, threshold);
            var automatic = PromptAnswerGrading.Evaluate(item.Answers, item.Match, text);
            grade = automatic.Grade == PromptAnswerGrade.Forbidden || slot.Review is null
                ? automatic : PromptAnswerGrading.Score(slot.Review.Value);
        }
        return new(slot.OperationId, slot.CaseId, slot.Candidate, slot.Repeat, state, slot.DurationMilliseconds,
            response, grade, slot.Review, slot.Revision);
    }

    private static string Preview(PromptExperimentResponse response, double? threshold) =>
        threshold.HasValue && response.Evidence is null or PromptEvidenceKind.Score &&
        (response.Probability ?? response.RiskScore) is { } score
            ? Label(new PromptEvidence(score), threshold.Value) : response.Text;

    public static string Label(PromptEvidence evidence, double threshold) =>
        evidence.Classify(threshold, threshold) switch {
            PromptVerdict.Risk => "yes",
            PromptVerdict.Clear => "no",
            PromptVerdict.Uncertain => "uncertain",
            _ => throw new InvalidDataException("Invalid local detector result.")
        };
}
