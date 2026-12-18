using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;

namespace CanDoItAll.Composition;

public sealed record PersonalTemplate(Guid Id, SharedSubmissionKind Kind, string Name);

public sealed class PersonalTemplateSubmission(IAgentFrameworkWorkspaceService agents, ICanonicalRuntimeDatabase database,
    ProcessDefinitionCatalogProjectionService catalog, IProcessAuthoringStore processes, ProcessAuthoringWorkspace authoring,
    ProcessExecutableDefinitionResolver resolver) {
    internal const string AgentFile = "agent.json";
    internal const string ProcessFile = "process.json";

    public async Task<IReadOnlyList<PersonalTemplate>> ListAsync(CancellationToken token) {
        var snapshot = await agents.LoadCatalogSnapshotAsync(token);
        var templates = RemoteAgentTemplateCatalog.List(snapshot.Snapshot.Catalog, database.Profile.Profile.Id)
            .Select(agent => new PersonalTemplate(agent.Id, SharedSubmissionKind.AgentTemplate, agent.Name)).ToList();
        var definitions = await catalog.GetCompleteCatalogItemsAsync(ProcessWorkspaceShellScope.Global, cancellationToken: token);
        templates.AddRange(definitions.Select(row => new PersonalTemplate(
            ProcessDefinitionCatalogProjectionService.CreateDefinitionId(row.Key).Value, SharedSubmissionKind.Process, row.Name)));
        return templates;
    }

    public async Task<byte[]> CreateAsync(Guid id, SharedSubmissionKind kind, CancellationToken token) {
        var profile = database.Profile.Profile.Id;
        var generation = database.Generation;
        string name;
        string path;
        byte[] data;
        switch (kind) {
            case SharedSubmissionKind.AgentTemplate:
                var snapshot = await agents.LoadCatalogSnapshotAsync(token);
                var agent = RemoteAgentTemplateCatalog.Find(snapshot.Snapshot.Catalog, profile, id)
                    ?? throw new TransferTicketException("Enable template sharing for the selected agent first.");
                name = agent.Name;
                path = AgentFile;
                data = JsonSerializer.SerializeToUtf8Bytes(agent with {
                    AvatarImageUrl = null, PreferredModel = null,
                    Capabilities = agent.Capabilities.Select(item => item with { InlineSkill = null }).ToArray()
                }, JsonSerializerOptions.Web);
                if (snapshot.Workspace != await agents.ReadAgentDecisionDataPolicyContextAsync(token)) {
                    throw new TransferTicketException("The agent workspace changed during export.");
                }
                break;
            case SharedSubmissionKind.Process:
                var items = await catalog.GetCompleteCatalogItemsAsync(ProcessWorkspaceShellScope.Global, cancellationToken: token);
                var row = items.SingleOrDefault(item => ProcessDefinitionCatalogProjectionService.CreateDefinitionId(item.Key).Value == id)
                    ?? throw new TransferTicketException("The global process is no longer available.");
                var head = await processes.ReadAsync(new(profile, Guid.Empty, Guid.Empty, row.Key.Value), token);
                if (head?.Lifecycle is ProcessAuthoringLifecycle.Archived or ProcessAuthoringLifecycle.Deleted) {
                    throw new TransferTicketException("Choose an active definition or a working draft.");
                }
                var process = head?.Content ?? authoring.ReadTemplate(row.Key.Value);
                name = process.Definition.DisplayName;
                path = ProcessFile;
                data = await ReviewedProcessTransfer.ExportAsync(process, resolver, token);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        if (database.Profile.Profile.Id != profile || database.Generation != generation) {
            throw new TransferTicketException("The source database changed during export.");
        }
        return await SharedSubmissionArchive.CreateAsync(kind, profile, id, Revision(data), name, [new(path, data)], token);
    }

    internal static Guid Revision(byte[] content) => new(SHA256.HashData(content).AsSpan(0, 16));
}
