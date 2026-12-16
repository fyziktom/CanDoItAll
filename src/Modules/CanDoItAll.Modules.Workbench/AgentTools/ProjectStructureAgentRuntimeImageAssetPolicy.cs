using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Modules.Workbench;

// The policy checks an asset before any image analysis is requested, so each rejection is a no-effect failure.
internal static class ProjectStructureAgentRuntimeImageAssetPolicy {
    private const long MaxImageAnalysisBytes = 10 * 1024 * 1024;

    public static AgentImageAnalysisSource CreateAnalysisSource(
        ProjectStructureAssetBinaryContent content) {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Bytes.LongLength > MaxImageAnalysisBytes) {
            throw ProjectStructureAgentException.CreateAgentVisible(
                413,
                "AssetImageAnalysisTooLarge",
                $"Image asset '{content.Asset.NodeId}' exceeds the {MaxImageAnalysisBytes / (1024 * 1024)} MiB image-analysis limit.",
                canRetryWithCorrectedInput: false,
                effectState: AgentToolEffectState.None);
        }

        var detectedContentType = AgentImageFormat.DetectContentType(content.Bytes);
        if (detectedContentType is null) {
            var nextAction = ProjectStructureAgentRuntimeAssetTextReader.IsSupported(content.Asset)
                ? $" Use {ProjectStructureToolPolicy.ProjectStructureAssetTextGet} for textual assets such as SVG."
                : string.Empty;
            throw ProjectStructureAgentException.CreateAgentVisible(
                415,
                "AssetImageFormatUnsupported",
                $"Asset '{content.Asset.NodeId}' is not a supported PNG, JPEG, GIF, or WebP image.{nextAction}",
                canRetryWithCorrectedInput: false,
                effectState: AgentToolEffectState.None);
        }

        var declaredContentType = NormalizeRasterContentType(content.Asset.MediaContentType);
        if (declaredContentType is not null &&
            !declaredContentType.Equals(detectedContentType, StringComparison.OrdinalIgnoreCase)) {
            throw ProjectStructureAgentException.CreateAgentVisible(
                400,
                "AssetImageContentTypeMismatch",
                $"Asset '{content.Asset.NodeId}' declares '{content.Asset.MediaContentType}' but its bytes are '{detectedContentType}'.",
                canRetryWithCorrectedInput: false,
                effectState: AgentToolEffectState.None);
        }

        var fileName = Path.GetFileName(content.Asset.MediaOriginalFileName);
        if (string.IsNullOrWhiteSpace(fileName)) {
            fileName = "project-asset-image";
        }

        return new AgentImageAnalysisSource(fileName, detectedContentType, content.Bytes);
    }


    private static string? NormalizeRasterContentType(string contentType) {
        var normalized = (contentType ?? string.Empty)
            .Split(';', 2, StringSplitOptions.TrimEntries)[0]
            .ToLowerInvariant();
        return normalized switch {
            "image/png" => "image/png",
            "image/jpeg" or "image/jpg" => "image/jpeg",
            "image/gif" => "image/gif",
            "image/webp" => "image/webp",
            _ => null
        };
    }
}
