using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Prompts;

public interface IPromptDecisionProbe {
    Task<double> InspectAsync(PromptRule rule, string question, string input, CancellationToken token);
}

public interface IPromptPolicyAccess {
    ValueTask<string> RequireAdministratorAsync(CancellationToken token);
}

public sealed class PromptFirewall(IDbContextFactory<PromptsDbContext> factory, IServiceScopeFactory scopes,
    IClock clock, ILogger<PromptFirewall> logger) : IPromptFirewall, IDisposable {
    private readonly SemaphoreSlim capacity = new(8);
    private readonly Lazy<PromptRiskModel> model = new(() => PromptRiskModel.Train(PromptSafetyCorpus.Samples().ToArray(), default));
    private PromptPolicy snapshot = PromptPolicy.Initial;

    public async ValueTask<bool> AppliesAsync(PromptChannel channel, CancellationToken cancellationToken = default) {
        var policy = await CurrentAsync(cancellationToken);
        return policy.Enabled && policy.Rules.Any(rule => rule.Channels.Contains(channel));
    }

    public async ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            var policy = await CurrentAsync(cancellationToken);
            if (!policy.Enabled) {
                return PromptInspection.Bypassed;
            }
            var observations = await EvaluateAsync(policy, input, cancellationToken);
            if (observations.Count == 0) {
                return PromptInspection.Bypassed;
            }

            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            foreach (var result in observations) {
                db.Add(new PromptInspectionRecord {
                    Revision = policy.Revision,
                    AtUtc = result.AtUtc,
                    Observation = JsonSerializer.Serialize(result)
                });
            }
            await db.SaveChangesAsync(cancellationToken);
            if (await RevisionAsync(db, cancellationToken) != policy.Revision) {
                return new(false, PromptVerdict.Unavailable);
            }
            return Decide(observations);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception error) {
            logger.LogError("Inspection or policy store unavailable for {Channel}, failure {FailureType}.", input.Channel, error.GetType().Name);
            return new(false, PromptVerdict.Unavailable);
        }
    }

    public static PromptInspection Decide(IReadOnlyList<PromptObservation> observations) {
        var worst = PromptVerdict.Bypassed;
        var enforced = PromptVerdict.Bypassed;
        foreach (var entry in observations) {
            if (entry.Verdict > worst) {
                worst = entry.Verdict;
            }
            if (entry.Mode == PromptProtection.Enforce && entry.Verdict > enforced) {
                enforced = entry.Verdict;
            }
        }
        return enforced > PromptVerdict.Clear ? new(false, enforced) : new(true, worst);
    }

    internal static async Task<int> RevisionAsync(PromptsDbContext db, CancellationToken token) =>
        await db.Set<PromptPolicyRecord>().Select(row => (int?)row.Revision).MaxAsync(token) ?? 0;

    internal async Task<PromptPolicy> CurrentAsync(CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        var revision = await RevisionAsync(db, token);
        var cached = Volatile.Read(ref snapshot);
        if (revision == cached.Revision) {
            return cached;
        }
        if (revision == 0) {
            throw new InvalidOperationException("A previously published policy disappeared.");
        }
        var row = await db.Set<PromptPolicyRecord>().AsNoTracking().SingleAsync(item => item.Revision == revision, token);
        var policy = Read(row);
        Volatile.Write(ref snapshot, policy);
        return policy;
    }

    internal static PromptPolicy Read(PromptPolicyRecord row) {
        var policy = JsonSerializer.Deserialize<PromptPolicy>(row.Definition) ?? throw new InvalidDataException();
        if (policy.Revision != row.Revision) {
            throw new InvalidDataException();
        }
        Validate(new(policy.Revision - 1, policy.Enabled, policy.Reason, policy.Rules), requireAvailable: false);
        return policy;
    }

    public static void Validate(PromptPolicyDraft draft) => Validate(draft, requireAvailable: true);

    private static void Validate(PromptPolicyDraft draft, bool requireAvailable) {
        if (draft.ExpectedRevision is < 0 or int.MaxValue || string.IsNullOrWhiteSpace(draft.Reason) ||
            draft.Reason.Length > 512 || draft.Rules is null or { Count: > 24 } || draft.Enabled && draft.Rules.Count == 0) {
            throw new PromptPolicyInvalid("Specify the current revision, a reason and up to 24 rules. Activation requires at least one rule.");
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in draft.Rules) {
            if (rule is null || string.IsNullOrWhiteSpace(rule.Name) || rule.Name.Length > 100 || !names.Add(rule.Name.Trim()) ||
                rule.Channels is null or { Count: 0 } || rule.Channels.Distinct().Count() != rule.Channels.Count ||
                rule.Channels.Any(channel => !Enum.IsDefined(channel)) || !Enum.IsDefined(rule.Mode) || !Enum.IsDefined(rule.Detector) ||
                !double.IsFinite(rule.Low) || !double.IsFinite(rule.High) || rule.Low < 0 || rule.Low >= rule.High || rule.High > 1 ||
                rule.TimeoutMs is < 50 or > 120000 || rule.AgentId == Guid.Empty || rule.ProjectId == Guid.Empty ||
                rule.WorkflowId == Guid.Empty || rule.ProcessId == Guid.Empty || rule.ClassifierId == Guid.Empty || rule.QuestionVersionId == Guid.Empty) {
                throw new PromptPolicyInvalid("Check rule names, channels, IDs, threshold ordering and timeout (50–120000 ms).");
            }
            if (requireAvailable && draft.Enabled && rule.Detector == PromptDetector.Semantic && !PromptSemanticDetector.IsAvailable) {
                throw new PromptPolicyInvalid("Semantic is unavailable in this host. Enable the semantic adapter before activating this policy.");
            }
            var decision = rule.Detector is PromptDetector.Decision or PromptDetector.Cascade;
            if (decision && (rule.ProviderId is null || rule.ProviderId == Guid.Empty || string.IsNullOrWhiteSpace(rule.Model) ||
                rule.Model.Length > 256) || !decision && (rule.ProviderId.HasValue || rule.Model is not null || rule.QuestionVersionId.HasValue) ||
                rule.ClassifierId.HasValue && rule.Detector is not (PromptDetector.Classifier or PromptDetector.Cascade)) {
                throw new PromptPolicyInvalid("Use a local provider and exact model for decision or cascade rules only. Check classifier and question references.");
            }
            foreach (var channel in rule.Channels) {
                if (rule.ProjectId.HasValue && channel is not (PromptChannel.SharedProjectAgent or PromptChannel.SharedAgentApi or
                    PromptChannel.Workflow or PromptChannel.WorkflowNode or PromptChannel.Process or PromptChannel.ProcessNode) ||
                    rule.AgentId.HasValue && channel is not (PromptChannel.AgentChatApi or PromptChannel.AgentRunApi or PromptChannel.AgentChat or
                    PromptChannel.SharedAgent or PromptChannel.SharedProjectAgent or PromptChannel.SharedAgentApi) ||
                    rule.WorkflowId.HasValue && channel is not (PromptChannel.Workflow or PromptChannel.WorkflowExternalResponse or PromptChannel.WorkflowNode) ||
                    rule.ProcessId.HasValue && channel is not (PromptChannel.Process or PromptChannel.ProcessNode)) {
                    throw new PromptPolicyInvalid("This entry point cannot establish one of the selected scope identifiers.");
                }
            }
        }
    }

    public static bool Matches(PromptRule rule, PromptInput input) =>
        rule.Channels.Contains(input.Channel) && (rule.AgentId is null || rule.AgentId == input.AgentId) &&
        (rule.ProjectId is null || rule.ProjectId == input.ProjectId) &&
        (rule.WorkflowId is null || rule.WorkflowId == input.WorkflowId) &&
        (rule.ProcessId is null || rule.ProcessId == input.ProcessId);

    internal async Task<IReadOnlyList<PromptObservation>> EvaluateAsync(PromptPolicy policy, PromptInput input, CancellationToken token,
        Func<ValueTask>? verifySimulation = null) {
        var id = Guid.CreateVersion7();
        var results = new List<PromptObservation>();
        foreach (var rule in policy.Rules) {
            token.ThrowIfCancellationRequested();
            if (!Matches(rule, input)) {
                continue;
            }
            if (verifySimulation is not null) {
                await verifySimulation();
            }
            var start = Stopwatch.GetTimestamp();
            var (score, verdict) = await EvaluateRuleAsync(rule, input, token);
            results.Add(new(id, policy.Revision, rule.Name, input.Channel, rule.Mode, verdict, score,
                (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds, clock.GetUtcNow()));
            if (rule.Mode == PromptProtection.Enforce && verdict == PromptVerdict.Risk) {
                break;
            }
        }
        return results;
    }

    public static PromptVerdict Classify(PromptRule rule, double score) =>
        !double.IsFinite(score) || score is < 0 or > 1 ? PromptVerdict.Unavailable :
        score >= rule.High ? PromptVerdict.Risk : score < rule.Low ? PromptVerdict.Clear : PromptVerdict.Uncertain;

    private async Task<(double?, PromptVerdict)> EvaluateRuleAsync(PromptRule rule, PromptInput input, CancellationToken token) {
        if (input.Text is null or { Length: > 65536 } || input.HasAttachments && rule.RequireAttachmentCoverage) {
            return (null, PromptVerdict.Unavailable);
        }
        if (!await capacity.WaitAsync(0, token)) {
            return (null, PromptVerdict.Capacity);
        }
        try {
            using var time = CancellationTokenSource.CreateLinkedTokenSource(token);
            time.CancelAfter(rule.TimeoutMs);
            if (rule.Detector == PromptDetector.Semantic) {
                var risk = await PromptSemanticDetector.EvaluateAsync(input.Text, time.Token);
                time.Token.ThrowIfCancellationRequested();
                return (risk, risk.HasValue ? Classify(rule, risk.Value) : PromptVerdict.Uncertain);
            }
            var score = rule.Detector switch {
                PromptDetector.Pattern => PromptRiskModel.Pattern(input.Text),
                PromptDetector.Similarity => PromptRiskModel.Similarity(input.Text),
                PromptDetector.Classifier or PromptDetector.Cascade => (await ModelAsync(rule.ClassifierId, time.Token)).Predict(input.Text),
                PromptDetector.Decision => await DecisionAsync(rule, input.Text, time.Token),
                _ => throw new InvalidDataException()
            };
            if (rule.Detector == PromptDetector.Cascade && Classify(rule, score) == PromptVerdict.Uncertain) {
                score = await DecisionAsync(rule, input.Text, time.Token);
            }
            time.Token.ThrowIfCancellationRequested();
            var verdict = Classify(rule, score);
            return (verdict == PromptVerdict.Unavailable ? null : score, verdict);
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw;
        } catch (Exception error) {
            logger.LogWarning("Prompt detector {Detector} unavailable on {Channel}, failure {FailureType}.",
                rule.Detector, input.Channel, error.GetType().Name);
            return (null, PromptVerdict.Unavailable);
        } finally {
            capacity.Release();
        }
    }

    internal async Task<PromptRiskModel> ModelAsync(Guid? id, CancellationToken token) {
        if (!id.HasValue) {
            return model.Value;
        }
        await using var db = await factory.CreateDbContextAsync(token);
        var json = await db.Set<PromptClassifierRecord>().Where(row => row.Id == id).Select(row => row.Model).SingleOrDefaultAsync(token);
        return json is null ? throw new PromptPolicyInvalid("The classifier does not exist.") :
            JsonSerializer.Deserialize<PromptRiskModel>(json) ?? throw new InvalidDataException();
    }

    internal async Task<string> QuestionAsync(Guid? id, CancellationToken token) {
        if (!id.HasValue) {
            return PromptSafetyCorpus.DefaultQuestion;
        }
        await using var db = await factory.CreateDbContextAsync(token);
        var content = await db.Set<PromptVersion>().Where(row => row.Id == id && row.KindSnapshot == PromptGalleryItemKind.FullPrompt)
            .Select(row => row.Content).SingleOrDefaultAsync(token);
        return !string.IsNullOrWhiteSpace(content) && content.Length <= PromptSafetyCorpus.MaximumQuestionLength
            ? content : throw new PromptPolicyInvalid("Pin a published full prompt within the decision question length limit.");
    }

    private async Task<double> DecisionAsync(PromptRule rule, string text, CancellationToken token) {
        var question = await QuestionAsync(rule.QuestionVersionId, token);
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPromptDecisionProbe>().InspectAsync(rule, question, text, token);
    }

    public void Dispose() => capacity.Dispose();
}
