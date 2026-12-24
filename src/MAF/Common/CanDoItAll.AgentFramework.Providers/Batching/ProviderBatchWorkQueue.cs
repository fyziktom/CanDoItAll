using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

internal sealed class ProviderBatchWorkQueue {
    private readonly Queue<Lane> ready = [];
    private readonly Dictionary<string, Lane> lanes;

    public ProviderBatchWorkQueue(ProviderBatchDispatchPlan plan, IReadOnlySet<Guid> completed) {
        lanes = plan.Lanes.ToDictionary(lane => lane.LaneKey, lane => new Lane(lane.PlannedParallelism));
        foreach (var item in plan.Assignments) {
            if (completed.Contains(item.InputId)) {
                continue;
            }
            var lane = lanes[item.LaneKey];
            if (lane.Pending.Count == 0) {
                ready.Enqueue(lane);
            }
            lane.Pending.Enqueue(item);
        }
    }

    public bool TryTake(out ProviderBatchDispatchAssignment item) {
        if (!ready.TryDequeue(out var lane)) {
            item = default!;
            return false;
        }
        item = lane.Pending.Dequeue();
        lane.Running++;
        if (lane.Running < lane.Limit && lane.Pending.Count > 0) {
            ready.Enqueue(lane);
        }
        return true;
    }

    public void Release(ProviderBatchDispatchAssignment item) {
        var lane = lanes[item.LaneKey];
        if (lane.Running == lane.Limit && lane.Pending.Count > 0) {
            ready.Enqueue(lane);
        }
        lane.Running--;
    }

    private sealed class Lane(int limit) {
        public int Limit { get; } = limit;
        public Queue<ProviderBatchDispatchAssignment> Pending { get; } = [];
        public int Running { get; set; }
    }
}
