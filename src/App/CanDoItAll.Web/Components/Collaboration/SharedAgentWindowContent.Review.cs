using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class SharedAgentWindowContent {
    private SharedChatReview? review;

    private Task ApplyProposalAsync() => ActAsync(async () => {
        if (review is not { } proposal || session is null || unsaved) {
            return;
        }
        review = null;
        var token = lifetime.Token;
        var cs = proposal.Czech;
        Step(ExecutionState.Preparing, "Checking the conversation and current access");
        var observed = await History.ReadAsync(thread.AgentId, thread.SessionId, token);
        SharedActionReceipt result;
        try {
            if (thread.Revision is null || observed.Revision != thread.Revision) {
                throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
            }
            var current = await Assistant.RequireAgentAsync(thread.AgentId, token);
            Step(ExecutionState.Running, "Applying the reviewed proposal");
            result = await proposal.ApplyAsync(thread.SessionId, current, token);
        } catch (ProjectEditRefusedException rejected) {
            error = SharedChatActions.Explain(rejected.Reason, cs);
            Step(ExecutionState.Failed, error);
            return;
        } catch (ProjectStructureGanttMutationException rejected) {
            error = SharedChatActions.Explain(rejected.Code, cs);
            Step(ExecutionState.Failed, error);
            return;
        } catch (UnauthorizedAccessException) {
            error = cs ? "Oprávnění se změnila. Požádejte vedoucího nebo správce o kontrolu přístupu."
                : "Access changed. Ask your lead or administrator to review permissions.";
            Step(ExecutionState.Failed, error);
            await History.ReadAsync(thread.AgentId, thread.SessionId, token);
            return;
        } catch (Exception failure) when (!token.IsCancellationRequested) {
            Log.LogWarning("Cannot confirm action in thread {ThreadId} ({Failure}).", thread.SessionId, failure.GetType().Name);
            error = cs ? "Výsledek se nepodařilo ověřit. Před opakováním zkontrolujte aktuální stav."
                : "Could not confirm the outcome. Check the current state before trying again.";
            Step(ExecutionState.Failed, error);
            return;
        }

        var last = thread.Turns[^1];
        var usage = result.Usage is { } extra && last.Usage is { } first
            ? new SharedTurnUsage(first.Tokens + extra.Tokens, first.CostUsd + extra.CostUsd) : last.Usage;
        var receipt = last with { Answer = last.Answer + "\n\n" + result.Message, Usage = usage, WorkflowTest = result.WorkflowTest };
        thread = thread with { Turns = [.. thread.Turns.SkipLast(1), receipt] };
        unsaved = true;
        var now = DateTimeOffset.UtcNow;
        session = session with { UpdatedAtUtc = now, Messages = [..thread.Turns.SelectMany(turn => Messages(turn, now))] };
        try {
            thread = await History.SaveAsync(thread, token);
            unsaved = false;
            if (result.Succeeded) {
                Step(ExecutionState.Completed, "Action confirmed");
            } else {
                Step(ExecutionState.Failed, result.Message);
            }
        } catch (Exception failure) when (failure is not UnauthorizedAccessException && !token.IsCancellationRequested) {
            Log.LogWarning("Receipt not confirmed for thread {ThreadId} ({Failure}).", thread.SessionId, failure.GetType().Name);
            error = cs ? "Výsledek akce se nepodařilo uložit do historie. Před opakováním zkontrolujte aktuální stav."
                : "Saving the result to history failed. Check the current state before retrying.";
            Step(ExecutionState.Failed, error);
        }
    });

}
