using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Collaboration;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class SharedAgentWindowContent {
    private SharedAgentThread? exporting;
    private ReplyDocumentFormat format;
    private string documentName = string.Empty;
    private string documentText = string.Empty;
    private string? saveError;
    private string? savedDocument;
    private bool CanExport => !unsaved && session is not null && thread.Turns.Count > 0 &&
        Project?.EffectiveFeatures.HasFlag(SharedProjectUploads.Required) == true;

    private void OpenExport() {
        if (!CanExport || busy) {
            return;
        }
        exporting = thread;
        format = ReplyDocumentFormat.Markdown;
        documentName = $"Report-{thread.SessionId:N}-{thread.Turns.Count}";
        documentText = thread.Turns[^1].Answer;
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
