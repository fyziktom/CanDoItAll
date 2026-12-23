using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Prompts;

public sealed record PromptProbeRequest(Guid OperationId, PromptRule Rule, string Question, string Input, bool IsBackground,
    Func<CancellationToken, ValueTask> RevalidateAsync);

public sealed record PromptProbeResult(double? Probability, PromptProbeEvidence Evidence);

public sealed class PromptProbeBusyException : InvalidOperationException;

public interface IPromptDecisionProbe {
    Task<PromptProbeResult> InspectAsync(PromptProbeRequest request, CancellationToken token);
}

public interface IPromptPolicyAccess {
    ValueTask<string> RequireAdministratorAsync(CancellationToken token);
    ValueTask<string> RequireIsolationAuthorityAsync(CancellationToken token) => throw new UnauthorizedAccessException();
}

public sealed class PromptFirewall(IDbContextFactory<PromptsDbContext> factory, IServiceScopeFactory scopes,
    IClock clock, ILogger<PromptFirewall> logger, PromptPolicyCoordinator policies) : IPromptFirewall, IDisposable {
    private readonly SemaphoreSlim capacity = new(8);
    private readonly PromptInspectionCapacity inspections = new();
    private readonly PromptSimilarityQueue similarities = new(TaskScheduler.Default);

    public async ValueTask<bool> AppliesAsync(PromptChannel channel, CancellationToken cancellationToken = default) {
        try {
            var policy = await CurrentAsync(cancellationToken);
            return policy.Enabled && policy.Rules.Any(rule => rule.Channels.Contains(channel));
        } catch (PromptPolicyUnavailableException) {
            // A negative answer skips inspection. Unknown authority must take the path returning Unavailable.
            return true;
        }
    }

    public async ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
        (await AuthorizeAsync(input, cancellationToken)).Inspection;

    public ValueTask<PromptAuthorization> AuthorizeAsync(PromptChannel channel, Func<PromptInput> createInput,
        CancellationToken cancellationToken = default) =>
        AuthorizeAsync(channel, _ => ValueTask.FromResult(createInput()), cancellationToken);

    public async ValueTask<PromptAuthorization> AuthorizeAsync(PromptChannel channel, Func<CancellationToken, ValueTask<PromptInput>> createInput,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        PromptPolicy policy;
        try {
            policy = await CurrentAsync(cancellationToken);
        } catch (PromptPolicyUnavailableException) {
            return new(new(false, PromptVerdict.Unavailable));
        }
        if (!policy.Enabled || !policy.Rules.Any(rule => rule.Channels.Contains(channel))) {
            var revision = policy.Revision;
            return new(PromptInspection.Bypassed, ct => RequireCurrentAsync(revision, ct)) { Revision = revision };
        }
        var input = await createInput(cancellationToken);
        if (input.Channel != channel) {
            throw new InvalidOperationException("The inspected channel must match the trusted entry point.");
        }
        return await AuthorizeAsync(input, cancellationToken);
    }

    public async ValueTask<PromptAuthorization> AuthorizeAsync(PromptInput input, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            var policy = await CurrentAsync(cancellationToken);
            var revision = policy.Revision;
            ValueTask VerifyAsync(CancellationToken token) => RequireCurrentAsync(revision, token);
            if (!policy.Enabled || !policy.Rules.Any(rule => Matches(rule, input))) {
                return new(PromptInspection.Bypassed, VerifyAsync) { Revision = revision };
            }
            var observations = await EvaluateAsync(policy, input, cancellationToken);
            using var persistence = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var db = await factory.CreateDbContextAsync(persistence.Token);
            foreach (var result in observations) {
                db.Add(new PromptInspectionRecord {
                    Revision = policy.Revision,
                    AtUtc = result.AtUtc,
                    Observation = JsonSerializer.Serialize(result)
                });
            }
            await db.SaveChangesAsync(persistence.Token);
            await VerifyAsync(cancellationToken);
            return new(Decide(observations), VerifyAsync) { InspectionId = observations[0].InspectionId, Revision = revision };
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception error) {
            logger.LogError("Inspection or policy store unavailable for {Channel}, failure {FailureType}.", input.Channel, error.GetType().Name);
            return new(new(false, PromptVerdict.Unavailable));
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

    internal ValueTask<PromptPolicy> CurrentAsync(CancellationToken token) =>
        ValueTask.FromResult(policies.Current(token));

    public ValueTask RequireCurrentAsync(int revision, CancellationToken cancellationToken = default) {
        if (policies.Current(cancellationToken).Revision != revision) {
            throw new PromptPolicyUnavailableException();
        }
        return ValueTask.CompletedTask;
    }

    internal static PromptPolicy Read(PromptPolicyRecord row) {
        var policy = JsonSerializer.Deserialize<PromptPolicy>(row.Definition) ?? throw new InvalidDataException();
        if (policy.Revision != row.Revision || policy.PublicationId != row.PublicationId) {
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
                    PromptChannel.Workflow or PromptChannel.WorkflowNode or PromptChannel.Process or PromptChannel.ProcessNode or PromptChannel.WorkbenchTranscript) ||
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
        var evidence = new PromptRuleEvidence(policy.Revision, verifySimulation is not null);
        var matching = policy.Rules.Where(rule => Matches(rule, input)).ToArray();
        using var reservation = inspections.TryReserve(input.Text?.Length ?? 0, input.IsBackground || verifySimulation is not null,
            matching.All(rule => rule.Mode == PromptProtection.Observe));
        Dictionary<(Guid? Provider, string? Model, Guid? Question, int Timeout), PromptProbeResult>? completed = null;
        foreach (var rule in matching) {
            token.ThrowIfCancellationRequested();
            if (verifySimulation is not null) {
                await verifySimulation();
            }
            var start = Stopwatch.GetTimestamp();
            PromptProbeEvidence? probe = null;
            var (score, verdict, kind) = reservation is null
                ? ((double?)null, PromptVerdict.Capacity, PromptEvidenceKind.Capacity)
                : await EvaluateRuleAsync(rule, input, token, evidence, DecisionAsync);
            results.Add(new(id, policy.Revision, rule.Name, input.Channel, rule.Mode, verdict, score,
                (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds, clock.GetUtcNow()) {
                OperationId = input.OperationId, Probe = probe, Evidence = kind,
                FirstStageEvidence = evidence.FirstStage?.Kind, FirstStageScore = evidence.FirstStage?.Score
            });
            if (rule.Mode == PromptProtection.Enforce && verdict == PromptVerdict.Risk) {
                results[^1] = results[^1] with { RemainingMatchedRules = matching.Length - results.Count };
                break;
            }

            async Task<double> DecisionAsync(PromptRule selected, string text, CancellationToken ct) {
                var key = (selected.ProviderId, selected.Model, selected.QuestionVersionId, selected.TimeoutMs);
                if (completed?.TryGetValue(key, out var previous) == true) {
                    await VerifyProbeAsync(ct);
                    probe = previous.Evidence;
                    return previous.Probability!.Value;
                }
                var question = await QuestionAsync(selected.QuestionVersionId, ct);
                var operation = Guid.CreateVersion7();
                var request = new PromptProbeRequest(operation, selected, question, text,
                    input.IsBackground || verifySimulation is not null, VerifyProbeAsync);
                var effect = new PromptEffect(id, operation, policy.Revision, input.Channel,
                    verifySimulation is null ? PromptEffectKind.Detector : PromptEffectKind.SimulatedDetector);
                var result = await InspectDecisionAsync(request, effect, ct);
                probe = result.Evidence;
                if (probe.Outcome == PromptProbeOutcome.Capacity) {
                    throw new PromptProbeBusyException();
                }
                if (probe.Outcome != PromptProbeOutcome.Completed || result.Probability is not { } score ||
                    !double.IsFinite(score) || score is < 0 or > 1) {
                    throw new InvalidDataException();
                }
                (completed ??= []).Add(key, result);
                return score;
            }
        }
        return results;

        async ValueTask VerifyProbeAsync(CancellationToken ct) {
            if (input.RevalidateAsync is not null) {
                await input.RevalidateAsync(ct);
            }
            if (verifySimulation is not null) {
                await verifySimulation();
            } else {
                await RequireCurrentAsync(policy.Revision, ct);
            }
            ct.ThrowIfCancellationRequested();
        }
    }

    public static PromptVerdict Classify(PromptRule rule, double score) => new PromptEvidence(score).Classify(rule.Low, rule.High);

    private async Task<(double?, PromptVerdict, PromptEvidenceKind)> EvaluateRuleAsync(PromptRule rule, PromptInput input,
        CancellationToken token, PromptRuleEvidence evidence, Func<PromptRule, string, CancellationToken, Task<double>> decisionAsync) {
        evidence.FirstStage = null;
        if (input.Text is null or { Length: > 65536 } || input.HasAttachments && rule.RequireAttachmentCoverage) {
            return (null, PromptVerdict.Unavailable, PromptEvidenceKind.UnsupportedInput);
        }
        using var time = CancellationTokenSource.CreateLinkedTokenSource(token);
        time.CancelAfter(rule.TimeoutMs);
        try {
            PromptEvidence result;
            if (rule.Detector == PromptDetector.Decision) {
                result = new(await decisionAsync(rule, input.Text, time.Token));
            } else {
                var detector = rule.Detector == PromptDetector.Cascade ? PromptDetector.Classifier : rule.Detector;
                result = await EvaluateLocalAsync(detector, rule.ClassifierId, input, evidence, time.Token);
                time.Token.ThrowIfCancellationRequested();
                if (rule.Detector == PromptDetector.Cascade && result.Classify(rule.Low, rule.High) == PromptVerdict.Uncertain) {
                    evidence.FirstStage = result;
                    result = new(await decisionAsync(rule, input.Text, time.Token));
                }
            }
            time.Token.ThrowIfCancellationRequested();
            return (result.Score, result.Classify(rule.Low, rule.High), result.Kind);
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw;
        } catch (OperationCanceledException) when (time.IsCancellationRequested) {
            return (null, PromptVerdict.Unavailable, PromptEvidenceKind.Timeout);
        } catch (PromptProbeBusyException) {
            return (null, PromptVerdict.Capacity, PromptEvidenceKind.Capacity);
        } catch (Exception error) {
            logger.LogWarning("Prompt detector {Detector} unavailable on {Channel}, revision {Revision}, simulation {Simulation}, failure {FailureType}.",
                rule.Detector, input.Channel, evidence.Revision, evidence.Simulation, error.GetType().Name);
            return (null, PromptVerdict.Unavailable, PromptEvidenceKind.Unavailable);
        }
    }

    private async ValueTask<PromptEvidence> EvaluateLocalAsync(PromptDetector detector, Guid? classifierId, PromptInput input,
        PromptRuleEvidence evidence, CancellationToken token) {
        if (evidence.TryGet(detector, classifierId, out var existing)) {
            return existing;
        }
        if (!await capacity.WaitAsync(0, token)) {
            return new(PromptEvidenceKind.Capacity);
        }
        try {
            var classifier = classifierId.HasValue ? await ModelAsync(classifierId, token) : null;
            var result = detector == PromptDetector.Similarity
                ? await similarities.EvaluateAsync(input, evidence.Revision, evidence.Simulation, token)
                : await PromptEvidence.ComputeAsync(detector, input.Text, classifier, token);
            token.ThrowIfCancellationRequested();
            evidence.Add(detector, classifierId, result);
            return result;
        } finally {
            capacity.Release();
        }
    }

    internal async Task<PromptRiskModel> ModelAsync(Guid? id, CancellationToken token) {
        if (!id.HasValue) {
            return PromptRiskModel.BuiltIn;
        }
        await using var db = await factory.CreateDbContextAsync(token);
        var artifact = await db.Set<PromptClassifierRecord>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, token);
        return artifact is null ? throw new PromptPolicyInvalid("The classifier does not exist.") : PromptRiskModel.ReadArtifact(artifact);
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

    private async Task<PromptProbeResult> InspectDecisionAsync(PromptProbeRequest request, PromptEffect effect, CancellationToken token) {
        await using var scope = scopes.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<PromptEffectAudit>();
        await audit.RecordAsync(effect, PromptEffectStage.Prepared, null, token);
        PromptProbeResult? result = null;
        try {
            result = await scope.ServiceProvider.GetRequiredService<IPromptDecisionProbe>().InspectAsync(request, token);
            if (result.Evidence.OperationId != request.OperationId) {
                result = null;
                throw new InvalidDataException();
            }
            return result;
        } finally {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await audit.RecordAsync(effect, PromptEffectStage.Settled,
                result?.Evidence ?? new(request.OperationId, PromptProbeOutcome.DeliveryUnknown), cleanup.Token);
        }
    }

    public void Dispose() => capacity.Dispose();
}
