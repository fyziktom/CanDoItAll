using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.Editing;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.AgentFramework;

internal sealed partial class ModelReviewService {
    public async Task<ModelRepairResult> ApplyAsync(ProviderEditingOpening parent, ModelReviewSnapshot original,
        IReadOnlyList<ModelRepairIntent> selected, CancellationToken token) {
        var plan = selected.ToArray();
        await ValidateAsync(parent, original.Grant, true, token);
        if (!EligibleSelection(original, plan) || !original.TryBegin()) {
            return new(ModelRepairState.Rejected, "This selection is no longer available. Run the review again.");
        }
        var result = await ApplyInOrderAsync(plan, intent => ApplyOneAsync(parent, original, intent, token));
        await ValidateAsync(parent, original.Grant, false, token);
        return result;
    }

    internal static bool EligibleSelection(ModelReviewSnapshot original, IReadOnlyList<ModelRepairIntent> plan) {
        if (plan.Count == 0 || plan.Count > original.Sources.Count || plan.DistinctBy(item => item.Key).Count() != plan.Count ||
            !original.Sources.TryGetValue(plan[0].Key, out var first) || first.Reference.ProviderId is not { } provider) {
            return false;
        }
        return plan.All(intent => intent.Model == plan[0].Model && intent.Key.Kind == ModelUseKind.AgentChat &&
            (intent.Reverses is null || plan.Count == 1 && original.Report.History.Any(entry => entry.CanRestore &&
                entry.Operation == intent.Reverses && entry.Key == intent.Key && entry.Previous == intent.Model)) &&
            original.Sources.TryGetValue(intent.Key, out var source) && source.Revision == first.Revision &&
            source.Reference.AgentRevision.HasValue && source.Reference.ProviderId == provider &&
            original.Report.Uses.Any(use => use.Key == intent.Key && use.Choices.Any(option => option.Id == intent.Model)));
    }

    internal static async Task<ModelRepairResult> ApplyInOrderAsync(IReadOnlyList<ModelRepairIntent> plan,
        Func<ModelRepairIntent, Task<ModelRepairResult>> apply) {
        var outcomes = new List<ModelRepairOutcome>(plan.Count);
        var state = ModelRepairState.Saved;
        foreach (var intent in plan) {
            if (state != ModelRepairState.Saved) {
                outcomes.Add(new(intent.Key, ModelRepairState.Skipped, "An earlier change needs review. No write was attempted."));
                continue;
            }
            var outcome = await apply(intent);
            state = outcome.State;
            outcomes.Add(new(intent.Key, state, outcome.Detail));
        }
        if (outcomes.Count == 1) {
            return new(state, outcomes[0].Detail);
        }
        var saved = outcomes.Count(item => item.State is ModelRepairState.Saved or ModelRepairState.SavedWithWarning);
        var summary = $"Verified {saved} of {outcomes.Count} selected agents.";
        return new(state, state == ModelRepairState.Saved ? summary :
            summary + " Review the results before making additional changes. Earlier saves remain in effect.", outcomes);
    }

    private async Task<ModelRepairResult> ApplyOneAsync(ProviderEditingOpening parent, ModelReviewSnapshot original,
        ModelRepairIntent intent, CancellationToken token) {
        var grant = original.Grant;
        await ValidateAsync(parent, grant, true, token);
        if (!original.Sources.TryGetValue(intent.Key, out var source) ||
            source.Reference is not { AgentRevision: { } expected, ProviderId: { } profileId, Key.Kind: ModelUseKind.AgentChat }) {
            return new(ModelRepairState.Rejected, "This selection is no longer available. Run the review again.");
        }

        var agentId = intent.Key.Owner;
        using var agentGrant = await access.OpenAsync(new(parent.Scope, EditingOwner.AgentDefinition, agentId), token);
        using var workflowGrant = await access.OpenAsync(new(parent.Scope, EditingOwner.WorkflowDefinition), token);
        using var scheduleGrant = await access.OpenAsync(new(parent.Scope, EditingOwner.ScheduledModelReview), token);
        if (agentGrant.PrincipalStamp != grant.PrincipalStamp || workflowGrant.PrincipalStamp != grant.PrincipalStamp ||
            scheduleGrant.PrincipalStamp != grant.PrincipalStamp) {
            throw new UnauthorizedAccessException();
        }

        async ValueTask Authorize(CancellationToken ct) {
            await ValidateAsync(parent, grant, true, ct);
            await access.ValidateAsync(agentGrant, true, ct);
            await access.ValidateAsync(workflowGrant, false, ct);
            await access.ValidateAsync(scheduleGrant, false, ct);
            var rules = lifecycle.Capture();
            if ((await providers.LoadRevisionAsync(profileId, ct))?.Value != source.Revision ||
                rules.ConfigurationError is not null || rules.Revision != original.Report.Revision) {
                throw new ModelReviewConflictException();
            }
        }

        var operation = Guid.NewGuid();
        var submitted = false;
        try {
            await Authorize(token);
            var current = await providers.LoadAsync(profileId, token);
            var agent = (await AgentsAsync(parent, token)).SingleOrDefault(item => item.Id == agentId);
            if (current is null || current.ConfigurationRevision?.Value != source.Revision || agent is null ||
                agent.UpdatedAtUtc != expected || agent.ProviderProfileId != profileId || agent.Model != source.Reference.Stored) {
                return Conflict();
            }
            var inventory = await inspector.InspectAsync(profileId, source.Revision, Authorize, token);
            var rules = lifecycle.Capture();
            var use = ModelReviewPolicy.Evaluate(source.Reference, current.Profile, inventory, rules,
                DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
            var before = source.Inventory.Models.SingleOrDefault(item => item.Id == intent.Model);
            var after = inventory.Models.SingleOrDefault(item => item.Id == intent.Model);
            if (before is null || before != after || rules.Revision != original.Report.Revision ||
                !use.Choices.Any(option => option.Id == intent.Model)) {
                return Conflict();
            }
            var expectedUses = original.Report.Uses.Where(item => item.Dependency == intent.Key)
                .Select(item => item.Key).ToHashSet();
            var agents = new Dictionary<Guid, ModelReference> { [agentId] = source.Reference };
            var dependents = (await ReadWorkflowsAsync(agents, token))
                .Concat(await ReadSchedulesAsync(parent.Scope.Id, agents, token));
            if (!expectedUses.SetEquals(dependents.Where(item => item.Dependency == intent.Key).Select(item => item.Key))) {
                return Conflict();
            }

            var request = AgentEditorModel.FromDefinition(agent, current.Profile.Kind);
            request.OriginalModelForReplacement = agent.Model;
            request.Model = intent.Model;
            var previous = inventory.Models.SingleOrDefault(item => item.Id == agent.Model);
            var attempt = new ModelRepairAttempt(operation, clock.GetUtcNow(), agentId, profileId, source.Revision,
                expected, agent.Model, intent.Model, rules.Revision, previous, before, intent.Reverses);
            var journal = Journal(grant);
            await journal.BeginAsync(attempt, Authorize, token);

            async ValueTask CheckRead(CancellationToken ct) {
                await ValidateAsync(parent, grant, false, ct);
                await access.ValidateAsync(agentGrant, false, ct);
            }
            async Task<ModelRepairResult> FinishAsync(ModelRepairResult outcome, DateTimeOffset? acceptedRevision = null) {
                try {
                    await journal.CompleteAsync(attempt, outcome.State, acceptedRevision, clock.GetUtcNow(), CheckRead, token);
                    return outcome;
                } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                    throw;
                } catch (UnauthorizedAccessException) {
                    throw;
                } catch (Exception failure) {
                    logger.LogWarning("Agent model operation {OperationId} could not record its result ({FailureType})",
                        operation, failure.GetType().Name);
                    return new(acceptedRevision.HasValue ? ModelRepairState.SavedWithWarning : outcome.State,
                        outcome.Detail + " The result could not be recorded. Verify the agent manually before continuing.");
                }
            }

            await Authorize(token);
            using var admission = writes.Enter(parent.Scope, new(parent.EditorId, operation), Authorize);
            submitted = true;
            var result = await commands.SaveAsync(request, token);
            await CheckRead(token);
            if (result is AgentEditorSaveOutcome.Rejected rejected) {
                return await FinishAsync(rejected.IsConflict ? Conflict() :
                    new(ModelRepairState.Rejected, "The editor did not accept this change. Review permissions, model settings and limits in the agent editor."));
            }
            if (result is not AgentEditorSaveOutcome.Committed { Accepted: { } accepted } committed ||
                accepted.Id != agentId || accepted.Model != intent.Model || accepted.UpdatedAtUtc == expected) {
                return await FinishAsync(Unconfirmed());
            }

            var saved = (await AgentsAsync(parent, token)).SingleOrDefault(item => item.Id == agentId);
            await CheckRead(token);
            if (saved is null || saved.UpdatedAtUtc != accepted.UpdatedAtUtc || saved.ProviderProfileId != profileId ||
                saved.Model != intent.Model || (await providers.LoadRevisionAsync(profileId, token))?.Value != source.Revision) {
                return await FinishAsync(Unconfirmed());
            }
            logger.LogInformation("Verified model replacement for agent {AgentId}, operation {OperationId}", agentId, operation);
            return await FinishAsync(new(committed.Warning is null ? ModelRepairState.Saved : ModelRepairState.SavedWithWarning, committed.Warning is null
                ? "The new chat model was saved and verified against the accepted agent revision."
                : "The new chat model was saved and verified. A follow-up refresh failed. Reopen the agent to check its directory entry."), accepted.UpdatedAtUtc);
        } catch (ModelReviewConflictException) {
            return Conflict();
        } catch (UnauthorizedAccessException) {
            throw;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw;
        } catch (Exception failure) {
            logger.LogWarning("Agent model replacement {OperationId} failed for {AgentId} ({FailureType}), submitted: {Submitted}",
                operation, agentId, failure.GetType().Name, submitted);
            return submitted ? Unconfirmed() : new(ModelRepairState.Rejected,
                "The configuration, catalog or protected change history could not be verified. Nothing was submitted. Run the review again.");
        }

        static ModelRepairResult Conflict() => new(ModelRepairState.Conflict,
            "The agent, provider, model, or lifecycle rules changed. Run the review again before saving.");
        static ModelRepairResult Unconfirmed() => new(ModelRepairState.Unconfirmed,
            "The accepted revision could not be verified. Check the saved agent before making another change.");
    }

    private sealed class ModelReviewConflictException : Exception;
}
