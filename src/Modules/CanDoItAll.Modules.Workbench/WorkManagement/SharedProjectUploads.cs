using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public sealed class SharedProjectUploads(SharedProjectPortfolio portfolio, ICanonicalRuntimeDatabase database,
    IStorageCatalogService storage, ISharedTransferScanner scanner, ProjectWorkbenchService workbench) {
    public const ProjectWorkspaceFeatures Required = ProjectWorkspaceAccess.ChangeFileContent;
    public const string AcceptedExtensions = ".txt,.md,.mmd,.mermaid,.csv,.json,.log,.pdf,.xlsx,.docx,.pptx,.png,.jpg,.jpeg,.webp";

    public sealed class RejectedException(string message) : InvalidOperationException(message);

    public static async Task ScanAsync(ISharedTransferScanner scanner, byte[] bytes, CancellationToken token) {
        if (bytes.Length is 0 or > SharedProjectAttachments.MaximumContentBytes) {
            throw new RejectedException("Choose a nonempty file up to 8 MiB.");
        }
        var verdict = await scanner.ScanAsync(bytes, token);
        if (verdict != TransferScanVerdict.Clean) {
            throw new RejectedException(verdict == TransferScanVerdict.Threat
                ? "The scanner rejected this file." : "File scanning is unavailable. Ask the administrator to check the scanner.");
        }
    }

    internal static bool CanAttach(string? subtype) => subtype is null or "" or "pdf" or "excel" or "docx" or "text" or "json" or "markdown" or "mermaid" or "screenshot" or "log";

    internal static bool CanImport(ProjectObjectType type, string subtype, string name) {
        if (name.Length is 0 or > 200 || name != name.Trim() || name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))) {
            return false;
        }
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return type switch {
            ProjectObjectType.File => CanAttach(subtype) && AcceptedExtensions.Split(',').Contains(extension),
            ProjectObjectType.ImageAsset => extension is ".jpg" or ".jpeg" or ".webp" or ".png",
            _ => false
        };
    }

    public Task<Guid> AttachAsync(Guid projectId, Guid lifetime, string name, byte[] bytes, CancellationToken token) =>
        AttachAsync(new(database.Profile.Profile.Id, projectId, lifetime), name, bytes, null, null, token);

    public Task<Guid> AttachAsync(Guid projectId, Guid lifetime, string name, byte[] bytes,
        Func<CancellationToken, ValueTask> authorize, CancellationToken token) =>
        AttachAsync(new(database.Profile.Profile.Id, projectId, lifetime), name, bytes, null, authorize, token);

    public Task<Guid> AttachToTaskAsync(ProjectWriteAdmission project, string taskNode, Guid taskId, Guid assetId,
        string name, byte[] content, Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        if (project.DatabaseProfileId != database.Profile.Profile.Id || string.IsNullOrWhiteSpace(taskNode) ||
            taskId == Guid.Empty || assetId == Guid.Empty) {
            throw new UnauthorizedAccessException();
        }
        return AttachAsync(project, name, content, null, authorize, token, new(taskNode, taskId, assetId));
    }

    public Task<Guid> AttachForAgentAsync(ProjectWriteAdmission project, AgentDefinition agent, string name, byte[] bytes,
        Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        if (project.DatabaseProfileId != database.Profile.Profile.Id || !agent.Permissions.CanUseTools ||
            agent.IsTemplate || agent.Status != AgentLifecycleStatus.Active) {
            throw new UnauthorizedAccessException();
        }
        var policy = AgentProjectStructureAccessMetadata.Read(agent.ConfigurationJson);
        var admission = new ProjectAgentMutationAdmission(agent.Id, project.DatabaseProfileId, policy, null,
            ProjectAgentMutationDomain.NonTaskStructure, null, project);
        return AttachAsync(project, name, bytes, admission, authorize, token);
    }

    private async Task<Guid> AttachAsync(ProjectWriteAdmission admission, string name, byte[] bytes,
        ProjectAgentMutationAdmission? agent, Func<CancellationToken, ValueTask>? authorize, CancellationToken token,
        ProjectTaskAssetTarget? target = null) {
        var projectId = admission.ProjectId;
        var request = new ProjectObjectCreateRequest(ProjectObjectType.File, name, string.Empty, string.Empty,
            target?.ParentKey ?? ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(projectId),
            Media: new(name, "application/octet-stream", Convert.ToBase64String(bytes)),
            PlacementIntent: target is null ? ProjectObjectPlacementIntent.CallerControlled : ProjectObjectPlacementIntent.AutomaticAroundParent) {
            TaskAsset = target,
            ExpectedProjectAdmission = admission,
            AgentMutationAdmission = agent
        };
        var prepared = await PrepareAsync(admission, request, token);
        var created = await workbench.CreateObjectAsync(projectId, prepared, token, async current => {
            if (authorize is not null) {
                await authorize(current);
            }
            await RequireAsync(admission, current);
        });
        return created.RecordId ?? throw new InvalidOperationException("The attachment was committed without a node identity.");
    }

    internal async ValueTask RequireAsync(ProjectWriteAdmission project, CancellationToken token) {
        await portfolio.RequireStructureAsync(project, true, token);
        await portfolio.RequireFeatureAsync(project, ProjectWorkspaceFeatures.Files, token);
    }

    internal async Task<ProjectObjectCreateRequest> PrepareAsync(ProjectWriteAdmission project, ProjectObjectCreateRequest request, CancellationToken token) {
        await RequireAsync(project, token);
        if (request.ExpectedProjectAdmission != project || request.ObjectType != ProjectObjectType.File ||
            request.ExternalBinding is not null || request.Media is not { } media ||
            !CanImport(request.ObjectType, request.ObjectSubtype ?? string.Empty, media.FileName)) {
            throw new RejectedException($"Choose a project document or image ({AcceptedExtensions}).");
        }
        const int maximum = SharedProjectAttachments.MaximumContentBytes;
        if (media.Base64Data.Length > 4 * ((maximum + 2) / 3)) {
            throw new RejectedException("The attachment exceeds the 8 MiB limit.");
        }
        var bytes = Convert.FromBase64String(media.Base64Data);
        await ScanAsync(scanner, bytes, token);
        var catalog = await RequireStorageAsync(storage, token);
        await RequireAsync(project, token);
        var contentType = ContentType(media.FileName);
        return request with {
            ObjectSubtype = ResolveUploadSubtype(request.ObjectSubtype ?? string.Empty, media.FileName, contentType),
            Media = media with { SharedStorageId = catalog.Id, ContentType = contentType }
        };
    }

    internal static async Task<StorageDriverInput> RequireStorageAsync(IStorageCatalogService storage, CancellationToken token) {
        var catalog = await storage.EnsureBootstrapFileSystemStorageAsync(token);
        if (catalog is not { IsEnabled: true, IsSystemDefault: true, ProviderKind: StorageProviderKind.FileSystem } ||
            !catalog.CapabilityMask.HasFlag(StorageCapability.Write | StorageCapability.Read | StorageCapability.Download)) {
            throw new RejectedException("The default project storage cannot accept shared attachments.");
        }
        return catalog;
    }

    public static string ContentType(string name) => Path.GetExtension(name).ToLowerInvariant() switch {
            ".txt" or ".log" or ".mmd" or ".mermaid" => "text/plain",
            ".md" => "text/markdown", ".json" => "application/json", ".csv" => "text/csv",
            ".pdf" => "application/pdf", ".png" => "image/png", ".jpeg" or ".jpg" => "image/jpeg", ".webp" => "image/webp",
            ".xlsx" => ProjectStructureFileInteractionPolicy.XlsxMediaType,
            ".pptx" => ProjectStructureFileInteractionPolicy.PptxMediaType,
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => throw new RejectedException("Unsupported file type.")
        };

    private static string ResolveUploadSubtype(string subtype, string name, string contentType) {
        if (!string.IsNullOrWhiteSpace(subtype) || string.IsNullOrWhiteSpace(name)) {
            return subtype;
        }
        var kind = ProjectObjectMetadataSerializer.InferFileSubtype(subtype, name, contentType);
        return kind == ProjectFileSubtype.Unknown ? subtype : kind.ToString().ToLowerInvariant();
    }
}
