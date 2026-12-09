using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Workbench;

namespace CanDoItAll.Composition;

public sealed class PersonalWorkflowSubmission(RemoteWorkflowCatalog catalog, PersistentWorkflowCatalogService definitions,
    ICanonicalRuntimeDatabase database) {
    public const string DefinitionPath = "workflow.json";

    public async Task<IReadOnlyList<WorkflowCatalogItem>> ListAsync(CancellationToken token) =>
        (await definitions.ListDefinitionsAsync(token)).Where(row => row.Status is WorkflowLifecycleStatus.Draft or WorkflowLifecycleStatus.Active).ToArray();

    public async Task<byte[]> CreateAsync(Guid id, CancellationToken token) {
        var document = await catalog.PrepareForReviewAsync(id, token) ?? throw new KeyNotFoundException("The selected workflow version is unavailable.");
        var version = document.Row.VersionId!.Value;
        var native = await definitions.ReadTransferDigestAsync(id, version, token) ?? throw new InvalidOperationException("The workflow changed during export.");
        var json = JsonSerializer.SerializeToUtf8Bytes(document, JsonSerializerOptions.Web);
        return await SharedSubmissionArchive.CreateAsync(SharedSubmissionKind.Workflow, database.Profile.Profile.Id, id, version,
            document.Row.Name, [new(DefinitionPath, json)], token, nativeWorkflowDigest: native);
    }
}
