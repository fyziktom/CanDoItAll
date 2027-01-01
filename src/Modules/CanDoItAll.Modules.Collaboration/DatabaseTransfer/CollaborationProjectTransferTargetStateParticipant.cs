using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

internal sealed class CollaborationProjectTransferTargetStateParticipant(ProjectTransferTargetInspectionRunner inspections)
    : IProjectTransferTargetStateParticipant {
    public ProjectTransferTargetStateArea Area =>
        ProjectTransferTargetStateArea.Collaboration;

    public IReadOnlyCollection<Type> EntityTypesToLock { get; } =
    [
        typeof(CollaborationThreadRecord), typeof(PrivateMessage), typeof(PrivateTaskReceipt), typeof(PrivateReviewReceipt)
    ];

    public async Task<IReadOnlyList<ProjectTransferTargetStateResidue>> FindResiduesAsync(
        ProjectTransferTargetInspection request, CancellationToken cancellationToken) {
        var residues = new List<ProjectTransferTargetStateResidue>();
        if (await inspections.ReadOwnerAsync<CollaborationDbContext, bool>(request, static options => new(options),
                static (db, token) => db.Set<CollaborationThreadRecord>().AnyAsync(item => item.ProjectId.HasValue, token),
                cancellationToken)) {
            residues.Add(new("collaboration threads linked to projects"));
        }
        residues.AddRange(await inspections.ReadOwnerAsync<PrivateConversationDbContext, IReadOnlyList<ProjectTransferTargetStateResidue>>(
            request, static options => new(options), ReadPrivateResiduesAsync, cancellationToken));
        return residues;
    }

    private static async Task<IReadOnlyList<ProjectTransferTargetStateResidue>> ReadPrivateResiduesAsync(
        PrivateConversationDbContext db, CancellationToken token) {
        var residues = new List<ProjectTransferTargetStateResidue>();
        if (await db.Set<PrivateMessage>().AnyAsync(item =>
                item.TargetProjectId.HasValue || item.TargetKind == ConversationTargetKind.Project, token)) {
            residues.Add(new("private conversation project references"));
        }
        var tasks = db.Set<PrivateTaskReceipt>();
        if (await tasks.AnyAsync(item => item.TaskNodeId == null || item.LinkMessageId == null, token)) {
            residues.Add(new("unfinished private conversation task creation") { BlocksSourceTransfer = true });
        } else if (await tasks.AnyAsync(token)) {
            residues.Add(new("private conversation task receipts"));
        }
        var publications = db.Set<PrivateReviewReceipt>().Where(item => item.Kind == ConversationReviewKind.PublishBlock);
        if (await publications.AnyAsync(item => item.ResultId == null, token)) {
            residues.Add(new("unfinished private conversation project publication") { BlocksSourceTransfer = true });
        } else if (await publications.AnyAsync(token)) {
            residues.Add(new("private conversation project publication receipts"));
        }
        return residues;
    }
}
