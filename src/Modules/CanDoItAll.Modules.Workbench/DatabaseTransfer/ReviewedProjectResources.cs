using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Workbench;

public sealed record ProjectPersonChoice(Guid Source, Guid Target);

internal sealed record PreparedTransferFile(ProjectSubmissionNode Node, ProjectObjectMediaPayload Media);

public sealed class ReviewedProjectResources(ISharedTransferScanner scanner, IStorageCatalogService storage,
    ProjectAssetStorageService assets, ProjectManagedStorageDeletionService deletion,
    ProjectManagedStoragePhysicalIdentityPolicy identity, ILogger<ReviewedProjectResources> logger) {
    internal async Task<IReadOnlyList<PreparedTransferFile>> PrepareAsync(ApprovedProject proposal, CancellationToken token) {
        if (proposal.Graph.Attachments is not { Count: > 0 } files) {
            return [];
        }
        var result = new List<PreparedTransferFile>();
        var nodes = proposal.Graph.Nodes.ToDictionary(item => item.Key, StringComparer.Ordinal);
        try {
            var target = await SharedProjectUploads.RequireStorageAsync(storage, token);
            if (!target.CapabilityMask.HasFlag(StorageCapability.Delete) || target.IsReadOnly) {
                throw new TransferTicketException("The default file store must support cleanup of incomplete transfers.");
            }
            foreach (var file in files) {
                var bytes = await SharedSubmissionArchive.ReadReviewedEntryAsync(proposal.Ticket.Archive, file.Path, token);
                var name = Path.GetFileName(file.Path);
                if (SharedSubmissionArchive.Classify(name, bytes) == SharedFileReview.ExecutableOrScript) {
                    throw new TransferTicketException("A submitted attachment appears to be executable. No files were copied.");
                }
                await SharedProjectUploads.ScanAsync(scanner, bytes, token);
                result.Add(new(nodes[file.NodeKey], new(name, SharedProjectUploads.ContentType(name), Convert.ToBase64String(bytes)) {
                    SharedStorageId = target.Id
                }));
            }
        } catch (SharedProjectUploads.RejectedException error) {
            throw new TransferTicketException(error.Message);
        }
        return result;
    }

    internal FileBatch Start(Guid ticket) => new(ticket, storage, assets, deletion, identity, logger);

    internal sealed class FileBatch(Guid ticket, IStorageCatalogService storage, ProjectAssetStorageService assets,
        ProjectManagedStorageDeletionService deletion, ProjectManagedStoragePhysicalIdentityPolicy identity,
        ILogger<ReviewedProjectResources> logger) : IAsyncDisposable {
        private readonly List<ProjectManagedStorageDeletionCandidate> pending = [];

        internal async Task<IReadOnlyDictionary<string, SavedMediaDescriptor>> WriteAsync(Guid project,
            IReadOnlyList<PreparedTransferFile> files, CancellationToken token) {
            var bindings = new Dictionary<string, SavedMediaDescriptor>(StringComparer.Ordinal);
            if (files.Count == 0) {
                return bindings;
            }
            var target = await SharedProjectUploads.RequireStorageAsync(storage, token);
            foreach (var file in files) {
                if (target.Id != file.Media.SharedStorageId) {
                    throw new TransferTicketException("Project storage changed. Review the transfer again.");
                }
                var node = file.Node;
                var media = await assets.SaveAsync(project, node.Type, node.Subtype, file.Media, token);
                if (media is null || !StorageJson.TryParseReference(media.StorageObjectReferenceJson, out var reference) ||
                        reference is null || reference.StorageId != target.Id ||
                        !ProjectManagedStorageProvenancePolicy.TryValidate(reference, media.RelativePath, out _)) {
                    throw new TransferTicketException("The destination storage could not verify file ownership.");
                }
                pending.Add(new(reference, ProjectManagedStorageOwnershipBasis.CreationProvenanceV2,
                    identity.ResolveObjectFingerprint(reference, target), media.RelativePath));
                bindings.Add(node.Key, media);
            }
            return bindings;
        }

        internal void Accept() => pending.Clear();

        public async ValueTask DisposeAsync() {
            foreach (var candidate in pending) {
                try {
                    await deletion.DeleteAsync([candidate], CancellationToken.None);
                } catch (Exception error) {
                    logger.LogError("Unconfirmed transfer {TicketId} retained a file in storage {StorageId}. Check committed bindings before cleanup. Failure {Failure}",
                        ticket, candidate.Reference.StorageId, error.GetType().Name);
                }
            }
        }
    }
}
