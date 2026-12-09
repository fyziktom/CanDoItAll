using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.AgentFramework;

public sealed record WorkflowTransferCandidate(Guid Id, Guid VersionId, string Name, string StoredDefinitionDigest);

public sealed partial class PersistentWorkflowCatalogService {
    public async Task<string?> ReadTransferDigestAsync(Guid id, Guid version, CancellationToken token) {
        await using var context = await dbContextFactory.CreateDbContextAsync(token);
        var definition = await LatestDefinitionQuery(context).Where(row => row.WorkflowId == id && row.VersionId == version)
            .Select(row => row.DefinitionJson).SingleOrDefaultAsync(token);
        return definition is null ? null : NativeDefinitionDigest(definition);
    }

    public async Task<IReadOnlyList<WorkflowTransferCandidate>> FindTransferCandidatesAsync(Guid sourceId, string name, CancellationToken token) {
        var normalized = name.ToUpperInvariant();
        await using var context = await dbContextFactory.CreateDbContextAsync(token);
        var rows = await LatestDefinitionQuery(context).Where(row => row.WorkflowId == sourceId || row.Name.ToUpper() == normalized)
            .OrderBy(row => row.WorkflowId).Take(101)
            .Select(row => new { row.WorkflowId, row.VersionId, row.Name, row.DefinitionJson }).ToArrayAsync(token);
        return rows.Select(row => new WorkflowTransferCandidate(row.WorkflowId, row.VersionId, row.Name, NativeDefinitionDigest(row.DefinitionJson))).ToArray();
    }

    private static string NativeDefinitionDigest(string json) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
}
