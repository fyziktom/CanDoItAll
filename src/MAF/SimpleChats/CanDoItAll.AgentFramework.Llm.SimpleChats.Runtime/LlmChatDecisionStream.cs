using System.Runtime.CompilerServices;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Runtime;

internal sealed class LlmChatDecisionStream(IDecisionInvocationPort decisions, LlmConversationTurnAdmission admission,
    LlmChatDefinitionRevision revision, TimeProvider timeProvider) : ILlmStreamingInvocationPort {
    public IAsyncEnumerable<LlmStreamingUpdate> StreamAsync(LlmInvocationRequest request, CancellationToken cancellationToken = default) =>
        StreamAsync(request, request.RevalidateAsync, cancellationToken);

    internal async IAsyncEnumerable<LlmStreamingUpdate> StreamAsync(LlmInvocationRequest request,
        Func<CancellationToken, ValueTask>? authorizeProbeAsync,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        var preset = revision.Decision ?? throw new InvalidOperationException("A decision preset is required.");
        var target = new DecisionTarget(revision.ProviderProfileId, revision.Model, preset.Protocol);
        if (request.Model != revision.Model || request.Provider.Id != revision.ProviderProfileId ||
            request.Provider.Kind != revision.ProviderKind || !request.Attachments.IsEmpty ||
            admission.UserEntry.Role != LlmMessageRole.User || DecisionModelPolicy.Resolve(request.Provider, target) is not { } binding) {
            throw new LlmInvocationException(LlmInvocationFailureKind.InvalidRequest, request.Provider.Name,
                request.Model, request.CorrelationId);
        }
        var operationId = admission.UserEntry.TurnId;
        var input = new DecisionRequest(operationId, target, admission.UserEntry.Text,
            [new(LlmChatDecisionPreset.QuestionId, revision.SystemPrompt)]) {
            ExpectedBinding = binding,
            History = request.History,
            AuthorizeProbeAsync = authorizeProbeAsync,
            ConfirmPolicyAsync = authorizeProbeAsync,
            RevalidateAsync = request.RevalidateAsync
        };
        const LlmStreamingDeliveryMode delivery = LlmStreamingDeliveryMode.CompletedFallback;
        yield return new LlmStreamingAttemptStarted(1, request.Provider.Id, request.Provider.Kind,
            request.Model, delivery, timeProvider.GetUtcNow());
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (revision.Timeout is { } deadline) {
            lifetime.CancelAfter(deadline);
        }
        DecisionResult? result = null;
        LlmInvocationFailureKind? failure = null;
        try {
            result = await decisions.InvokeAsync(input, lifetime.Token).ConfigureAwait(false);
            lifetime.Token.ThrowIfCancellationRequested();
        } catch (OperationCanceledException) when (lifetime.IsCancellationRequested && !cancellationToken.IsCancellationRequested) {
            failure = LlmInvocationFailureKind.DeadlineExceeded;
        } catch (DecisionInvocationException error) {
            failure = error.Kind switch {
                DecisionFailureKind.TimedOut => LlmInvocationFailureKind.DeadlineExceeded,
                DecisionFailureKind.InvalidRequest => LlmInvocationFailureKind.InvalidRequest,
                _ => LlmInvocationFailureKind.ProviderFailure
            };
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (failure.HasValue || result is null || result.OperationId != operationId || result.Target != target ||
            result.Answers is not [{ Id: LlmChatDecisionPreset.QuestionId, Kind: DecisionQuestionKind.Predicate, Probability: { } probability }] ||
            !double.IsFinite(probability) || probability is < 0 or > 1) {
            yield return new LlmStreamingFailed(1, failure ?? LlmInvocationFailureKind.ProviderFailure,
                result?.Usage ?? LlmUsage.Zero, false, timeProvider.GetUtcNow());
            yield break;
        }

        var answer = probability >= preset.Threshold ? "Yes" : "No";
        yield return new LlmStreamingTextDelta(1,
            FormattableString.Invariant($"{answer} · P(yes) {probability:P2} · threshold {preset.Threshold:P2}"));
        yield return new LlmStreamingCompleted(1, request.Model, "stop", result.Usage, delivery, timeProvider.GetUtcNow());
    }
}
