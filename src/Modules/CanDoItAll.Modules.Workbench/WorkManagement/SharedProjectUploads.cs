using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public sealed class SharedProjectUploads(SharedProjectPortfolio portfolio, ICanonicalRuntimeDatabase database,
    IStorageCatalogService storage, ISharedTransferScanner scanner, ProjectWorkbenchService workbench) {
    public const ProjectWorkspaceFeatures Required = ProjectWorkspaceFeatures.Files | ProjectWorkspaceFeatures.EditStructure;
    public const string AcceptedExtensions = ".txt,.md,.csv,.json,.log,.pdf,.xlsx,.docx,.png,.jpg,.jpeg,.webp";

    public sealed class RejectedException(string message) : InvalidOperationException(message);

    internal static bool CanAttach(string? subtype) => subtype is null or "" or "pdf" or "excel" or "docx" or "text" or "json" or "markdown" or "screenshot" or "log";

    public async Task<Guid> AttachAsync(Guid projectId, Guid lifetime, string name, byte[] bytes, CancellationToken token) {
        var admission = new ProjectWriteAdmission(database.Profile.Profile.Id, projectId, lifetime);
        var request = new ProjectObjectCreateRequest(ProjectObjectType.File, name, string.Empty, string.Empty,
            ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(projectId),
            Media: new(name, "application/octet-stream", Convert.ToBase64String(bytes))) { ExpectedProjectAdmission = admission };
        var prepared = await PrepareAsync(admission, request, token);
        var created = await workbench.CreateObjectAsync(projectId, prepared, token, t => RequireAsync(admission, t));
        return created.RecordId ?? throw new InvalidOperationException("The attachment was committed without a node identity.");
    }

    internal async ValueTask RequireAsync(ProjectWriteAdmission project, CancellationToken token) {
        await portfolio.RequireStructureAsync(project, true, token);
        await portfolio.RequireFeatureAsync(project, ProjectWorkspaceFeatures.Files, token);
    }

    internal async Task<ProjectObjectCreateRequest> PrepareAsync(ProjectWriteAdmission project, ProjectObjectCreateRequest request, CancellationToken token) {
        await RequireAsync(project, token);
        if (request.ExpectedProjectAdmission != project || request.ObjectType != ProjectObjectType.File ||
            !CanAttach(request.ObjectSubtype) || request.ExternalBinding is not null || request.Media is not { } media ||
            media.FileName.Length is 0 or > 200 || media.FileName.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)) ||
            !AcceptedExtensions.Split(',').Contains(Path.GetExtension(media.FileName), StringComparer.OrdinalIgnoreCase)) {
            throw new RejectedException($"Choose a project document or image ({AcceptedExtensions}).");
        }
        const int maximum = SharedProjectAttachments.MaximumContentBytes;
        if (media.Base64Data.Length > 4 * ((maximum + 2) / 3)) {
            throw new RejectedException("The attachment exceeds the 8 MiB limit.");
        }
        var bytes = Convert.FromBase64String(media.Base64Data);
        if (bytes.Length is 0 or > maximum) {
            throw new RejectedException("Choose a nonempty file up to 8 MiB.");
        }
        var verdict = await scanner.ScanAsync(bytes, token);
        if (verdict != TransferScanVerdict.Clean) {
            throw new RejectedException(verdict == TransferScanVerdict.Threat
                ? "The scanner rejected this file." : "File scanning is unavailable. Ask the administrator to check the scanner.");
        }
        var catalog = await storage.EnsureBootstrapFileSystemStorageAsync(token);
        if (catalog is not { IsEnabled: true, IsSystemDefault: true, ProviderKind: StorageProviderKind.FileSystem } ||
            !catalog.CapabilityMask.HasFlag(StorageCapability.Write | StorageCapability.Read | StorageCapability.Download)) {
            throw new RejectedException("The default project storage cannot accept shared attachments.");
        }
        await RequireAsync(project, token);
        var contentType = Path.GetExtension(media.FileName).ToLowerInvariant() switch {
            ".txt" or ".log" => "text/plain", ".md" => "text/markdown", ".json" => "application/json", ".csv" => "text/csv",
            ".pdf" => "application/pdf", ".png" => "image/png", ".jpeg" or ".jpg" => "image/jpeg", ".webp" => "image/webp",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => throw new RejectedException("Unsupported file type.")
        };
        return request with {
            ObjectSubtype = ProjectWorkbenchNodeMapper.FileSubtype(request.ObjectSubtype ?? string.Empty, media.FileName, contentType),
            Media = media with { SharedStorageId = catalog.Id, ContentType = contentType }
        };
    }
}
