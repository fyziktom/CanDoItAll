using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.FileTools.FileInteraction.Spreadsheet;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;

namespace CanDoItAll.Web.Collaboration;

public sealed partial class ConversationProjectFiles {
    internal const int MaximumTaskFiles = ConversationRound.MaximumFiles;
    private const int MaximumEvidenceCharacters = 24000;

    internal static string? UnsupportedDocuments(ProviderProfile provider, IReadOnlyList<LlmAttachment> files) {
        if (provider.Kind == ProviderKind.Ollama && files.Any(file => file.ContentType is
            AgentPromptFile.Pdf or AgentPromptFile.Word or AgentPromptFile.Sheet or AgentPromptFile.Presentation)) {
            return "This Ollama agent cannot read the original document. Select a text extract or choose a document-capable agent.";
        }
        if (provider is { Kind: ProviderKind.OpenAi, Transport: ProviderTransportKind.ChatCompletions } &&
            files.Any(file => file.ContentType is AgentPromptFile.Word or AgentPromptFile.Sheet or AgentPromptFile.Presentation)) {
            return "For Office documents, use an agent configured for OpenAI Responses or attach a PDF instead.";
        }
        return null;
    }

    private static void CheckSelection(IReadOnlyList<ConversationTaskAsset> selected) {
        if (selected.Count is < 1 or > MaximumTaskFiles || selected.DistinctBy(file => file.MessageId).Count() != selected.Count) {
            throw new ConversationRejectedException("Select up to five files from distinct messages.");
        }
    }

    private async Task<(ConversationTaskAsset Asset, byte[] Content)> ReadAsync(ConversationMembershipKey source,
        Guid messageId, CancellationToken token, ConversationTaskAsset? expected = null) {
        if (source.State != ConversationMembership.Active) {
            throw new UnauthorizedAccessException();
        }
        ConversationReference? reference = null;
        if (expected is not { Reference: null }) {
            var detail = await conversations.OpenAsync(source.ConversationId, CollaborationMessageWindow.Around(messageId), token);
            if (detail?.Summary.MembershipKey != source ||
                detail.Messages.SingleOrDefault(entry => entry.MessageId == messageId) is not { } entry) {
                throw new UnauthorizedAccessException();
            }
            if (entry.Attachment is null) {
                reference = entry.Reference ?? throw new ConversationRejectedException("This message has no available file.");
            }
        }
        ConversationFile file;
        if (reference is null) {
            file = await attachments.ReadFileAsync(source, messageId, token) ?? throw new UnauthorizedAccessException();
        } else if (reference is { Kind: ConversationTargetKind.File, ProjectId: { } project, LifetimeId: { } lifetime } link) {
            try {
                var content = await projectFiles.ReadForModelAsync(project, lifetime, link.Id, token);
                file = new(content.File.Name, content.Content);
            } catch (UnauthorizedAccessException) {
                throw new ConversationRejectedException("This project file is unavailable for AI. Check file access and permission to send files to models.",
                    ConversationFailure.Unavailable);
            }
        } else {
            throw new ConversationRejectedException("This message has no available file.");
        }
        var asset = new ConversationTaskAsset(messageId, file.Name, Convert.ToHexString(SHA256.HashData(file.Content)), reference);
        if (expected is not null && asset != expected) {
            throw new ConversationRejectedException("A file changed. Review the files and confirm a new request.", ConversationFailure.Unavailable);
        }
        return (asset, file.Content);
    }

    internal async Task<ConversationEvidence> ReviewAsync(ConversationMembershipKey source, Guid messageId, CancellationToken token) {
        var (asset, bytes) = await ReadAsync(source, messageId, token);
        var (attachment, thumbnail) = await PrepareAsync(asset.Name, bytes, token);
        return new(asset, attachment.ContentType == AgentPromptFile.Text ? Encoding.UTF8.GetString(attachment.Bytes.AsSpan()) : null, thumbnail);
    }

    internal async Task<IReadOnlyList<LlmAttachment>> ForAgentAsync(ConversationMembershipKey source,
        IReadOnlyList<ConversationTaskAsset> selected, CancellationToken token) {
        CheckSelection(selected);
        var result = new List<LlmAttachment>();
        var total = 0;
        foreach (var item in selected) {
            var (_, bytes) = await ReadAsync(source, item.MessageId, token, item);
            var (attachment, _) = await PrepareAsync(item.Name, bytes, token);
            if (attachment.ContentType == AgentPromptFile.Text) {
                total += AgentPromptFile.TextPart(attachment.Name, attachment.Bytes.AsSpan()).Length;
                RequireBudget(total);
            }
            result.Add(attachment);
        }
        return result;
    }

    private async Task<(LlmAttachment Attachment, byte[]? Thumbnail)> PrepareAsync(string name, byte[] content, CancellationToken token) {
        try {
            var thumbnail = await ConversationAttachmentSource.InspectAsync(scanner, new(name, content), token);
            if (thumbnail is not null) {
                return (new(name, SharedProjectUploads.ContentType(name), content), thumbnail);
            }
            var type = AgentPromptFile.Detect(name, content) ?? throw new ConversationRejectedException(AgentPromptFile.Guidance);
            if (type == AgentPromptFile.Sheet) {
                var text = ExtractWorkbook(name, content, token);
                return (new(Path.ChangeExtension(name, ".txt"), AgentPromptFile.Text, Encoding.UTF8.GetBytes(text)), null);
            }
            if (type == AgentPromptFile.Text) {
                RequireBudget(AgentPromptFile.TextPart(name, content).Length);
            }
            return (new(name, type, content), null);
        } catch (SharedProjectUploads.RejectedException error) {
            throw new ConversationRejectedException(error.Message);
        }
    }

    internal static string ExtractWorkbook(string name, byte[] content, CancellationToken token) {
        SpreadsheetWorkbookPreview book;
        try {
            book = new SpreadsheetWorkbookPreviewReader().Read(new(name, content, MaxRows: 500, MaxColumns: 64), token);
        } catch (Exception error) when (error is InvalidDataException or ArgumentException or FormatException or NotSupportedException) {
            throw new ConversationRejectedException("This workbook cannot be read. Attach a valid XLSX or export the relevant rows as CSV.");
        }
        if (book.IsTruncated) {
            throw new ConversationRejectedException("Limit the workbook to 20 sheets of 500 rows and 64 columns, or attach a smaller extract.");
        }
        var result = new StringBuilder().AppendLine(name);
        foreach (var sheet in book.Worksheets) {
            result.AppendLine($"{sheet.Name} · {sheet.UsedRangeAddress}");
            var rowNumber = sheet.FirstRowNumber;
            foreach (var row in sheet.Values) {
                token.ThrowIfCancellationRequested();
                result.Append(rowNumber++).Append(' ').AppendLine(JsonSerializer.Serialize(row));
                RequireBudget(result.Length);
            }
        }
        return result.ToString();
    }

    private static void RequireBudget(int length) {
        if (length > MaximumEvidenceCharacters) {
            throw new ConversationRejectedException("Selected text and workbook cells exceed 24,000 prompt characters. Attach a smaller extract.");
        }
    }

    internal async Task RevalidateAsync(ConversationMembershipKey source, IReadOnlyList<ConversationTaskAsset> selected,
        CancellationToken token) {
        CheckSelection(selected);
        foreach (var item in selected) {
            await ReadAsync(source, item.MessageId, token, item);
        }
    }

    internal async Task RequireDestinationAsync(ProjectWriteAdmission project, CancellationToken token) {
        var target = await projects.RequireProjectAsync(project.ProjectId, token);
        if (target.LifetimeId != project.LifetimeId || !target.EffectiveFeatures.HasFlag(SharedProjectUploads.Required)) {
            throw new ConversationRejectedException("Choose a project with file editing permission or clear the option to attach files.",
                ConversationFailure.Unavailable);
        }
    }

    internal async Task SaveAssetsAsync(ConversationMembershipKey source, ProjectWriteAdmission project, string taskNode,
        Guid taskId, Guid operationId, IReadOnlyList<ConversationTaskAsset> assets, Func<CancellationToken, ValueTask> authorize,
        CancellationToken token) {
        CheckSelection(assets);
        foreach (var item in assets) {
            var (_, content) = await ReadAsync(source, item.MessageId, token, item);
            var key = $"conversation-task-file:{operationId:N}:{taskId:N}:{item.MessageId:N}:{item.Revision}";
            var assetId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
            await uploads.AttachToTaskAsync(project, taskNode, taskId, assetId, item.Name, content, authorize, token);
            var saved = await projectFiles.DownloadAsync(project.ProjectId, project.LifetimeId, assetId, token);
            if (!saved.Content.AsSpan().SequenceEqual(content)) {
                throw new ConversationRejectedException("The task attachment has changed. Check the project.");
            }
        }
    }
}
