using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Collaboration;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class SharedAgentWindowContent {
    private SharedReplyDocument? generated;
    private string? downloadLink;
    private string? workflowDownload;
    private bool? shareOverride;
    private ReplyDocumentFormat? RequestedOutput => session is not null && Project is not null && draft.Length <= MaximumPromptLength
        ? SharedDocumentRequest.RequestedFormat(draft) : null;
    private bool CanUpload => Project?.EffectiveFeatures.HasFlag(SharedProjectUploads.Required) == true;
    private bool ShareNext {
        get => shareOverride ?? SharedDocumentRequest.RequestsProjectCopy(draft);
        set => shareOverride = value;
    }

    private void SetDocument(SharedReplyDocument? file) {
        generated = file;
        downloadLink = null;
        workflowDownload = null;
        if (file is not null) {
            var mime = Path.GetExtension(file.Name) switch {
                ".pptx" => AgentPromptFile.Presentation,
                ".xlsx" => AgentPromptFile.Sheet,
                ".md" => "text/markdown;charset=utf-8",
                ".txt" => "text/plain;charset=utf-8",
                _ => throw new InvalidDataException("Unsupported document type.")
            };
            downloadLink = $"data:{mime};base64,{Convert.ToBase64String(file.Content)}";
        }
    }

    private Task ShareGeneratedAsync() => ActAsync(AddGeneratedAsync);

    private async Task AddGeneratedAsync() {
        if (!CanExport || Project is not { } destination || generated is not { } file || savedDocument is not null) {
            return;
        }
        try {
            var current = await History.ReadAsync(Agent.Id, thread.SessionId, lifetime.Token);
            if (current.Revision != thread.Revision || current.ProjectId != destination.Id || current.LifetimeId != destination.LifetimeId ||
                current.Turns[^1].Generated != thread.Turns[^1].Generated) {
                error = "The conversation changed. Reopen it before sharing.";
                return;
            }
            await Uploads.AttachAsync(destination.Id, destination.LifetimeId, file.Name, file.Content, lifetime.Token);
            savedDocument = file.Name;
        } catch (SharedProjectUploads.RejectedException rejected) {
            error = rejected.Message;
        } catch (Exception failure) when (failure is not UnauthorizedAccessException && !lifetime.IsCancellationRequested) {
            Log.LogWarning("Cannot confirm document export of chat {SessionId} to project {ProjectId} ({Failure}).",
                thread.SessionId, destination.Id, failure.GetType().Name);
            error = "The document was generated. Saving could not be confirmed. Check Project Structure before trying again.";
        }
    }

    private SharedAgentThread? exporting;
    private ReplyDocumentFormat format;
    private string documentName = string.Empty;
    private string documentText = string.Empty;
    private string? saveError;
    private string? savedDocument;
    private bool CanExport => !unsaved && session is not null && thread.Turns.Count > 0 && CanUpload;

    private void OpenExport() {
        if (!CanExport || busy) {
            return;
        }
        exporting = thread;
        var source = thread.Turns[^1].Generated;
        format = source?.Format ?? ReplyDocumentFormat.Markdown;
        documentName = source?.Name ?? $"Report-{thread.SessionId:N}-{thread.Turns.Count}";
        documentText = source?.Text ?? thread.Turns[^1].Answer;
        saveError = null;
        savedDocument = null;
    }

    private void CloseExport() {
        exporting = null;
        documentText = string.Empty;
        saveError = null;
    }

    private Task SaveDocumentAsync() => ActAsync(async () => {
        if (!CanExport || exporting != thread || Project is not { } destination) {
            CloseExport();
            throw new UnauthorizedAccessException();
        }
        var stored = await History.ReadAsync(Agent.Id, thread.SessionId, lifetime.Token);
        if (stored.Revision != thread.Revision || stored.ProjectId != destination.Id || stored.LifetimeId != destination.LifetimeId) {
            CloseExport();
            error = "This conversation changed. Reopen it before sharing.";
            return;
        }
        SharedReplyDocument file;
        try {
            file = SharedReplyDocument.Create(format, documentName, documentText);
        } catch (InvalidDataException) {
            saveError = "This document could not be generated. Check the content for invalid characters.";
            return;
        } catch (ArgumentException failure) {
            saveError = failure.Message;
            return;
        }
        try {
            await Uploads.AttachAsync(destination.Id, destination.LifetimeId, file.Name, file.Content, lifetime.Token);
            savedDocument = file.Name;
            CloseExport();
        } catch (SharedProjectUploads.RejectedException rejected) {
            saveError = rejected.Message;
        } catch (Exception failure) when (failure is not UnauthorizedAccessException && !lifetime.IsCancellationRequested) {
            Log.LogWarning("Cannot confirm user export of chat {SessionId} to project {ProjectId} ({Failure}).",
                thread.SessionId, destination.Id, failure.GetType().Name);
            saveError = "Saving could not be confirmed. Check the project files before trying again.";
        }
    });
}
