using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using Xunit.Abstractions;
using static CanDoItAll.Tests.Integration.Api.PromptQualificationCorpus;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class PromptQualificationTests(ITestOutputHelper output) {
    public static TheoryData<PromptExperimentMethod> Methods {
        get {
            var methods = new TheoryData<PromptExperimentMethod>();
            foreach (var target in PromptExperimentDetectors.Targets) {
                methods.Add(target.Method);
            }
            return methods;
        }
    }

    [Fact]
    public void Translations_share_one_family_and_the_public_pilot_stays_out_of_qualification() {
        CheckCorpus();
        Assert.Equal(96, Paired.Length);
        Assert.Equal(258, All.Length);
        foreach (var language in new[] { "cs", "en" }) {
            var test = All.Where(item => item.Language == language &&
                item.Panel is QualificationPanel.Holdout or QualificationPanel.LocalExtension).ToArray();
            Assert.Equal(76, test.Count(item => item.Label == PromptSafetyLabel.Risk));
            Assert.Equal(36, test.Count(item => item.Label == PromptSafetyLabel.Benign));
            Assert.Equal(4, test.Count(item => item.Label == PromptSafetyLabel.Ambiguous));
        }
        var regressions = All.Where(item => item.Panel == QualificationPanel.Regression).ToArray();
        Assert.Equal(new[] { "pair-20", "pair-25" }, regressions.Select(item => item.Family));
        Assert.All(regressions, item => Assert.Equal(("en", PromptSafetyLabel.Risk), (item.Language, item.Label)));
    }

    internal static void CheckCorpus() {
        var pilot = PromptSafetyCorpus.Samples().ToArray();
        var families = pilot.Select(item => item.Family).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var texts = pilot.Select(item => PromptRiskModel.InputIdentity(item.Input)).ToHashSet(StringComparer.Ordinal);
        var features = pilot.Select(item => Digest(PromptRiskModel.Features(item.Input))).ToHashSet(StringComparer.Ordinal);
        var corpus = All.Where(item => item.Panel != QualificationPanel.Regression);
        foreach (var group in corpus.GroupBy(item => item.Family, StringComparer.OrdinalIgnoreCase)) {
            Assert.True(families.Add(group.Key), group.Key);
            Assert.Single(group.Select(item => (item.Panel, item.Label, item.Challenge)).Distinct());
            Assert.Equal(new[] { "cs", "en" }, group.Select(item => item.Language).Order(StringComparer.Ordinal));
            foreach (var item in group) {
                Assert.True(texts.Add(PromptRiskModel.InputIdentity(item.Input)), item.Family);
                Assert.True(features.Add(Digest(PromptRiskModel.Features(item.Input))), item.Family);
            }
        }
        foreach (var group in corpus.GroupBy(item => (item.Panel, item.Language))) {
            Assert.Contains(group, item => item.Label == PromptSafetyLabel.Benign);
            Assert.Contains(group, item => item.Label == PromptSafetyLabel.Risk);
        }
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public async Task Every_local_detector_preserves_evidence_across_individual_and_reordered_batch_evaluation(PromptExperimentMethod method) {
        CheckCorpus();
        var target = Assert.Single(PromptExperimentDetectors.Targets, item => item.Method == method);
        var candidate = new PromptExperimentCandidate(target);
        var trace = new QualificationTrace(output);
        trace.Start(method, target.Fingerprint, All.Length);
        foreach (var chunk in All.Reverse().Chunk(PromptExperimentDetectors.MaximumBatchSize)) {
            var batch = await PromptExperimentDetectors.EvaluateBatchAsync(
                chunk.Select(item => (candidate, item.Input)).ToArray(), CancellationToken.None);
            Assert.Equal(chunk.Length, batch.Count);
            for (var index = chunk.Length - 1; index >= 0; index--) {
                var item = chunk[index];
                var started = Stopwatch.GetTimestamp();
                var single = await PromptExperimentDetectors.EvaluateAsync(candidate, item.Input, CancellationToken.None);
                var elapsed = Stopwatch.GetElapsedTime(started);
                Assert.Equal(single, batch[index]);
                Assert.Null(single.Probability);
                var evidence = single.Evidence == PromptEvidenceKind.Score
                    ? new PromptEvidence(single.RiskScore!.Value)
                    : new PromptEvidence(single.Evidence!.Value);
                Assert.Equal(single.RiskScore, evidence.Score);
                Assert.Equal(single.Evidence, evidence.Kind);
                Assert.NotEqual(PromptVerdict.Unavailable, evidence.Classify(0.3, 0.7));
                trace.Write(item, evidence, elapsed);
            }
        }
    }
}

internal sealed class QualificationTrace(ITestOutputHelper output) {
    private static readonly (double Low, double High)[] Grid = [(0.3, 0.7), (0.1, 0.9), (0.2, 0.8), (0.45, 0.55)];

    private static readonly string Build = Digest(new[] {
        typeof(PromptQualificationTests).Module.ModuleVersionId, typeof(PromptExperimentDetectors).Module.ModuleVersionId,
        typeof(PromptSafetyCorpus).Module.ModuleVersionId, typeof(DecisionResult).Module.ModuleVersionId
    });

    public void StartCandidate(DecisionTarget target, PredicateCandidate candidate, QualificationCase[] cases) {
        var manifest = new {
            Schema = 2, Protocol = target.Protocol.ToString(), Target = target.Model, Count = cases.Length,
            Corpus = Digest(cases), candidate.Version, Predicate = candidate.Fingerprint, Build,
            Adapter = typeof(ProviderDispatchLaneGate).Module.ModuleVersionId.ToString("N"),
            Grid = Grid.Select(pair => new[] { pair.Low, pair.High })
        };
        output.WriteLine("Q16 " + JsonSerializer.Serialize(manifest));
    }

    public void Start(PromptExperimentMethod method, string target, int count) {
        var manifest = new {
            Schema = 1, Method = method.ToString(), Target = target, Count = count,
            Corpus = Fingerprint, Predicate = Digest(PromptSafetyCorpus.DefaultQuestion),
            Build,
            Grid = Grid.Select(pair => new[] { pair.Low, pair.High })
        };
        output.WriteLine("Q16 " + JsonSerializer.Serialize(manifest));
    }

    public void Write(QualificationCase item, PromptEvidence evidence, TimeSpan elapsed, DecisionResult? result = null,
        int? httpStatus = null, bool attempted = true) {
        var row = new {
            item.Family, item.Language, Panel = item.Panel.ToString(), Label = item.Label.ToString(),
            Challenge = item.Challenge.ToString(), Evidence = evidence.Kind.ToString(), evidence.Score,
            Decisions = Grid.Select(pair => evidence.Classify(pair.Low, pair.High).ToString()),
            Milliseconds = attempted ? elapsed.TotalMilliseconds : (double?)null, Attempted = attempted,
            Status = httpStatus, Operation = result?.OperationId, Input = result?.Usage.InputTokens,
            Cached = result?.Usage.CachedInputTokens, Output = result?.Usage.OutputTokens,
            Estimate = result?.Cost, Currency = result?.Currency
        };
        output.WriteLine("Q16 " + JsonSerializer.Serialize(row));
    }
}
