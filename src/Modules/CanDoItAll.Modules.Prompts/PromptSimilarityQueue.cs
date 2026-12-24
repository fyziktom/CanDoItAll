using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Prompts;

internal sealed class PromptSimilarityQueue(TaskScheduler scheduler) {
    private readonly Lock gate = new();
    private List<Row>? waiting;

    public async ValueTask<PromptEvidence> EvaluateAsync(PromptInput input, int revision, bool simulation, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (simulation || !CanShare(input)) {
            return PromptRiskModel.Similarity(input.Text, token);
        }
        var features = PromptRiskModel.Features(input.Text);
        token.ThrowIfCancellationRequested();
        if (features.Length == 0) {
            return new(PromptEvidenceKind.NoFeatures);
        }

        var row = new Row(new(revision, input.Channel, input.AgentId, input.ProjectId, input.WorkflowId, input.ProcessId,
            input.HasAttachments, input.IsBackground), features, token);
        lock (gate) {
            if (waiting is { } scheduled) {
                scheduled.Add(row);
            } else {
                waiting = [row];
                try {
                    using var suppression = ExecutionContext.IsFlowSuppressed() ? default : ExecutionContext.SuppressFlow();
                    _ = Task.Factory.StartNew(Drain, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler);
                } catch {
                    waiting = null;
                    throw;
                }
            }
        }
        using var cancellation = token.UnsafeRegister(_ => Cancel(row), null);
        return await row.Result.Task.ConfigureAwait(false);
    }

    private static bool CanShare(PromptInput input) => input.Channel switch {
        PromptChannel.AgentChat or PromptChannel.AgentChatApi or PromptChannel.AgentRunApi => input.AgentId is { } id && id != Guid.Empty,
        PromptChannel.Workflow or PromptChannel.WorkflowNode or PromptChannel.WorkflowExternalResponse => input.WorkflowId is { } id && id != Guid.Empty,
        PromptChannel.Process or PromptChannel.ProcessNode => input.ProcessId is { } id && id != Guid.Empty,
        PromptChannel.WorkbenchTranscript => input.ProjectId is { } id && id != Guid.Empty,
        _ => false
    };

    private void Cancel(Row row) {
        lock (gate) {
            if (waiting?.Remove(row) == true) {
                row.Result.TrySetCanceled(row.Token);
            }
        }
    }

    private void Drain() {
        List<Row> rows;
        lock (gate) {
            rows = waiting!;
            waiting = null;
        }
        foreach (var group in rows.GroupBy(row => row.Scope)) {
            var active = group.Where(row => !row.CancelIfRequested()).ToArray();
            if (active.Length == 0) {
                continue;
            }
            try {
                PromptEvidence[] scores = active.Length == 1
                    ? [PromptRiskModel.Similarity(active[0].Features, active[0].Token)]
                    : PromptRiskModel.SimilarityBatch(active.Length, index => active[index].Features, CancellationToken.None);
                for (var index = 0; index < active.Length; index++) {
                    if (!active[index].CancelIfRequested()) {
                        active[index].Result.TrySetResult(scores[index]);
                    }
                }
            } catch (Exception failure) {
                foreach (var row in active) {
                    if (!row.CancelIfRequested()) {
                        row.Result.TrySetException(failure);
                    }
                }
            }
        }
    }

    private readonly record struct Scope(int Revision, PromptChannel Channel, Guid? AgentId, Guid? ProjectId,
        Guid? WorkflowId, Guid? ProcessId, bool HasAttachments, bool Background);

    private sealed class Row(Scope scope, int[] features, CancellationToken token) {
        public Scope Scope { get; } = scope;
        public int[] Features { get; } = features;
        public CancellationToken Token { get; } = token;
        public TaskCompletionSource<PromptEvidence> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool CancelIfRequested() => Token.IsCancellationRequested && Result.TrySetCanceled(Token);
    }
}
