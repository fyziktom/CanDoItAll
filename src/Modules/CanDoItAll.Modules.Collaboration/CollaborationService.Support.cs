using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class CollaborationService {
    private async Task RecordActivitySafeAsync(ActivityWriteRequest request, bool ownsCommit, CancellationToken cancellationToken) {
        if (!ownsCommit) {
            logger.LogInformation("Skipped collaboration activity {Action} for thread {ThreadId} because an ambient transaction is active.",
                request.Action, request.ArtifactId);
            return;
        }
        logger.LogInformation("Committed collaboration write {Action} for thread {ThreadId}.", request.Action, request.ArtifactId);
        try {
            await activityStream.RecordAsync(request, cancellationToken);
        } catch (Exception exception) {
            logger.LogWarning(
                exception,
                "Collaboration activity write failed for {Action} and artifact {ArtifactId}.",
                request.Action,
                request.ArtifactId);
        }
    }

    private void NotifyChanged() {
        foreach (EventHandler observer in Changed?.GetInvocationList() ?? []) {
            try {
                observer(this, EventArgs.Empty);
            } catch (Exception exception) {
                logger.LogWarning(exception, "Collaboration change observer {Observer} failed after the owner operation completed.", observer.Method.Name);
            }
        }
    }

    private static string BuildPreviewText(string body) {
        const int limit = 160;
        const string suffix = "...";
        var normalized = body.ReplaceLineEndings(" ");
        return normalized.Length <= limit
            ? normalized
            : TextBounds.Prefix(normalized, limit - suffix.Length) + suffix;
    }

    private static string BuildThreadRoute(Guid threadId) => $"/collaboration?threadId={threadId:D}";

    private static string NormalizeContextLabel(CollaborationContextKind contextKind, string contextLabel) {
        var normalized = NormalizeOptionalValue(contextLabel);
        if (normalized is not null) {
            return normalized;
        }

        return contextKind switch {
            CollaborationContextKind.ProcessRun => "Process run",
            CollaborationContextKind.ProcessLaunch => "Process launch",
            CollaborationContextKind.AutomationSignal => "Automation signal",
            CollaborationContextKind.Manual => "Manual thread",
            _ => throw new ArgumentOutOfRangeException(nameof(contextKind))
        };
    }

    private static string? NormalizeOptionalValue(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static CollaborationMessageAuthorKind ResolveAuthorKind(CollaborationParticipantKind participantKind) =>
        participantKind switch {
            CollaborationParticipantKind.User => CollaborationMessageAuthorKind.User,
            CollaborationParticipantKind.Agent => CollaborationMessageAuthorKind.Agent,
            CollaborationParticipantKind.Role => CollaborationMessageAuthorKind.Role,
            CollaborationParticipantKind.System => CollaborationMessageAuthorKind.System,
            _ => throw new ArgumentOutOfRangeException(nameof(participantKind))
        };

    private static CollaborationParticipantKind ResolveParticipantKind(CollaborationMessageAuthorKind authorKind) =>
        authorKind switch {
            CollaborationMessageAuthorKind.User => CollaborationParticipantKind.User,
            CollaborationMessageAuthorKind.Agent => CollaborationParticipantKind.Agent,
            CollaborationMessageAuthorKind.Role => CollaborationParticipantKind.Role,
            CollaborationMessageAuthorKind.System => CollaborationParticipantKind.System,
            _ => throw new ArgumentOutOfRangeException(nameof(authorKind))
        };

    public static CollaborationThreadCreateRequest CreateManualThreadRequest(CollaborationThreadEditorModel editor) {
        ArgumentNullException.ThrowIfNull(editor);

        return new CollaborationThreadCreateRequest(
            editor.Subject,
            editor.ContextKind,
            ContextId: null,
            ProjectId: null,
            editor.ContextLabel,
            editor.ContextRoute,
            editor.ItemKind,
            LocalOperatorKey,
            LocalOperatorName,
            CollaborationParticipantKind.User,
            editor.MessageBody,
            editor.ItemKind == CollaborationInboxItemKind.Escalation
                ? CollaborationMessageKind.Escalation
                : CollaborationMessageKind.Standard,
            MarkAsUnread: true);
    }

    public static CollaborationMessageWriteRequest CreateLocalReplyRequest(Guid threadId, CollaborationReplyEditorModel editor) {
        ArgumentNullException.ThrowIfNull(editor);

        return new CollaborationMessageWriteRequest(
            threadId,
            LocalOperatorKey,
            LocalOperatorName,
            CollaborationMessageAuthorKind.User,
            editor.MessageBody,
            editor.MessageKind,
            MarkAsUnread: false);
    }
}
