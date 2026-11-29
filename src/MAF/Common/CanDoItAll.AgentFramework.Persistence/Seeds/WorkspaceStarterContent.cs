using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.FileSystem;

namespace CanDoItAll.AgentFramework.Persistence;

public sealed class WorkspaceStarterContent {
    private const string MarkerName = "starter-content.policy";
    private const string Marker = "explicit-import:v1";
    private static readonly SandboxWorkspaceDocument Empty = SandboxWorkspaceDocument.Empty with {
        Version = SandboxWorkspaceSeedBuilder.LatestVersion
    };

    internal WorkspaceStarterContent(string workspaceRoot) {
        IsExplicit = ReadMarker(workspaceRoot);
    }

    internal bool IsExplicit { get; }

    public static void EnableExplicitImports(string workspaceRoot, DurableFileWriter writer) {
        if (ReadMarker(workspaceRoot)) {
            return;
        }
        writer.EnsureDirectory(workspaceRoot, workspaceRoot, requirePrivateUnixMode: true);
        writer.WriteText(workspaceRoot, Path.Combine(workspaceRoot, MarkerName), Marker,
            DurableFileWriteOptions.CreateNew with { RequirePrivateUnixMode = true });
    }

    public static bool UsesExplicitImports(string workspaceRoot) => ReadMarker(workspaceRoot);

    private static bool ReadMarker(string workspaceRoot) {
        try {
            string path = Path.Combine(workspaceRoot, MarkerName);
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) {
                throw new InvalidDataException("The starter content policy must be a regular file.");
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(stream);
            if (stream.Length > 128 || reader.ReadToEnd() != Marker) {
                throw new InvalidDataException("The starter content policy is invalid.");
            }
            return true;
        } catch (FileNotFoundException) {
            return false;
        } catch (DirectoryNotFoundException) {
            return false;
        }
    }

    internal SandboxWorkspaceDocument Create() => IsExplicit ? Empty :
        SandboxWorkspaceSeedFactory.Normalize(SandboxWorkspaceSeedFactory.Create());

    internal SandboxWorkspaceCatalog NormalizeCatalog(SandboxWorkspaceCatalog catalog) =>
        IsExplicit ? catalog : SandboxWorkspaceSeedFactory.NormalizeCatalog(catalog);

    internal SandboxWorkspaceDocument NormalizeDocument(SandboxWorkspaceDocument document) =>
        IsExplicit ? SandboxWorkspaceDocument.Combine(document.ToCatalog(),
            SandboxWorkspaceSeedFactory.NormalizeExecutionState(document.ToExecutionState())) :
            SandboxWorkspaceSeedFactory.Normalize(document);

    internal CatalogReadSnapshot NormalizeRead(SandboxWorkspaceCatalog catalog) =>
        new(catalog, NormalizeCatalog(catalog), static () => true);

    public static async Task ImportAsync(FileSandboxWorkspaceStore store, IReadOnlyList<string> teamKeys,
        Guid? providerId, string model, CancellationToken cancellationToken = default) {
        if (!store.HasExplicitStarterPolicy) {
            throw new InvalidOperationException("Select explicit starter content before opening the workspace.");
        }
        if (teamKeys.Count == 0) {
            return;
        }
        var pack = new AgentTemplatePackLoader().Load();
        var selected = teamKeys.Distinct(StringComparer.Ordinal).Select(key =>
            pack.Teams.SingleOrDefault(team => team.Key == key) ??
            throw new InvalidDataException("The selected team does not belong to this release.")).ToArray();
        var definitions = SandboxWorkspaceSeedBuilder.Build(definitionsOnly: true);
        await store.UpdateCatalogAsync(catalog => {
            var receipts = catalog.StarterTeamImports?.ToList() ?? [];
            var teams = catalog.AgentTeams.ToList();
            var agents = catalog.Agents.ToList();
            foreach (var source in selected) {
                if (receipts.Any(item => item.TeamKey == source.Key)) {
                    continue;
                }
                var team = definitions.AgentTeams.Single(item =>
                    item.Id == SandboxWorkspaceSeedBuilder.CreateStableGuid(source.StableIdKey));
                if (teams.Any(item => item.Id == team.Id || item.Name.Equals(team.Name, StringComparison.OrdinalIgnoreCase))) {
                    throw new InvalidOperationException("An existing team uses the selected starter team's identity.");
                }
                foreach (var template in definitions.Agents.Where(item => team.AgentIds.Contains(item.Id))) {
                    if (agents.Any(item => item.Id == template.Id || item.TemplateKey == template.TemplateKey)) {
                        throw new InvalidOperationException("An existing agent uses a selected starter template's identity.");
                    }
                    agents.Add(template with {
                        IsTemplate = true, SharedTemplate = false, ApiAvailable = false, Status = AgentLifecycleStatus.Draft,
                        ProviderProfileId = providerId, Model = model, ConfigurationJson = "{}", Capabilities = [],
                        EnableBackgroundResponses = false, RequirePerServiceCallChatHistoryPersistence = false,
                        ChatHistoryMode = AgentChatHistoryMode.FrameworkManaged,
                        Permissions = new(CanUseTools: false, CanAskOtherAgents: false, CanEscalateToHuman: false,
                            CanObserveOtherAgents: false, CanScheduleWork: false, RequiresApprovalForExternalCalls: true)
                    });
                }
                teams.Add(team);
                receipts.Add(new(source.Key, pack.Manifest.Version, providerId, model));
            }
            return catalog with { Agents = agents, AgentTeams = teams, StarterTeamImports = receipts };
        }, cancellationToken);
    }
}
