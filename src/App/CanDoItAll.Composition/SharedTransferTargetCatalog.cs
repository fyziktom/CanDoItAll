using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;

namespace CanDoItAll.Composition;

public sealed class SharedTransferTargetCatalog(SharedProjectPortfolio projects, PersistentWorkflowCatalogService workflows,
    ProcessDefinitionCatalogProjectionService processes, IProjectTransferPeople directory,
    IAgentFrameworkWorkspaceService agents, ISharedTransferSession session) : ISharedTransferTargetCatalog {
    public async Task<IReadOnlyList<SharedTransferCandidate>> FindAsync(SharedSubmissionManifest manifest, CancellationToken token) {
        IReadOnlyList<SharedTransferCandidate> roots = manifest.Kind switch {
            SharedSubmissionKind.AgentTemplate => await AgentMatchesAsync(manifest, token),
            SharedSubmissionKind.Project => (await projects.FindTransferCandidatesAsync(manifest.SourceId, manifest.Name, token))
                .Select(row => new SharedTransferCandidate(row.Id.ToString("D"), row.Name, row.Revision.ToString("D"), null)).ToArray(),
            SharedSubmissionKind.Workflow => (await workflows.FindTransferCandidatesAsync(manifest.SourceId, manifest.Name, token))
                .Select(row => new SharedTransferCandidate(row.Id.ToString("D"), row.Name, row.VersionId.ToString("D"), row.StoredDefinitionDigest)).ToArray(),
            SharedSubmissionKind.Process => (await processes.GetCompleteCatalogItemsAsync(ProcessWorkspaceShellScope.Global, manifest.Name, cancellationToken: token))
                .Where(row => string.Equals(row.Name, manifest.Name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(row => row.Key.Value, StringComparer.Ordinal).Take(101)
                .Select(row => new SharedTransferCandidate(row.Key.Value, row.Name,
                    Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(row))), null)).ToArray(),
            _ => throw new InvalidDataException("The submission has an unsupported root.")
        };
        if (manifest.People is not { Length: > 0 } people || !(await session.CurrentAsync(token)).CanAssignPeople) {
            return roots;
        }
        var result = roots.ToList();
        foreach (var proposed in people.OrderBy(person => person.Id)) {
            var matches = await directory.FindCandidatesAsync(proposed, token);
            if (matches.Count > 10) {
                throw new InvalidOperationException("Too many CRM records match this person. Resolve the ambiguity before approval.");
            }
            foreach (var match in matches) {
                var comparison = new SharedTransferPersonMatch(proposed, match, !string.Equals(proposed.PrimaryOrganization, match.PrimaryOrganization, StringComparison.OrdinalIgnoreCase));
                result.Add(new(match.Id.ToString("D"), match.Name, Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(comparison))), null, comparison));
            }
        }
        return result;
    }

    private async Task<IReadOnlyList<SharedTransferCandidate>> AgentMatchesAsync(SharedSubmissionManifest manifest, CancellationToken token) {
        if (!(await session.CurrentAsync(token)).Administrator) {
            return [];
        }
        var snapshot = await agents.LoadCatalogSnapshotAsync(token);
        return snapshot.Snapshot.Catalog.Agents.Where(item => item.Id == manifest.SourceId ||
                string.Equals(item.Name, manifest.Name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Id).Take(101)
            .Select(item => new SharedTransferCandidate(item.Id.ToString("D"), item.Name, item.UpdatedAtUtc.ToString("O"), null)).ToArray();
    }
}
