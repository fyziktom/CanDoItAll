using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Collaboration;

internal static class CollaborationWriteValidation {
    public static List<Error> Validate(CollaborationThreadCreateRequest request) {
        ArgumentNullException.ThrowIfNull(request);
        var errors = ValidateMessage(request.SubmissionId, request.MessageKind, request.MessageBody);
        if (string.IsNullOrWhiteSpace(request.Subject)) {
            errors.Add(Error.Validation("Thread subject is required.", "collaboration.subject-required"));
        }
        if (string.IsNullOrWhiteSpace(request.ParticipantKey) || string.IsNullOrWhiteSpace(request.ParticipantName)) {
            errors.Add(Error.Validation("A participant identity is required.", "collaboration.participant-required"));
        }
        if (!Enum.IsDefined(request.ContextKind) || !Enum.IsDefined(request.ItemKind) || !Enum.IsDefined(request.ParticipantKind)) {
            errors.Add(Error.Validation("Choose a valid context, item and participant kind.", "collaboration.invalid-thread-kind"));
        }
        CheckText(errors, "Subject", request.Subject, CollaborationTextLimits.Subject);
        CheckText(errors, "Context label", request.ContextLabel, CollaborationTextLimits.ContextLabel);
        CheckText(errors, "Context route", request.ContextRoute, CollaborationTextLimits.Route);
        CheckIdentity(errors, request.ParticipantKey, request.ParticipantName);
        return errors;
    }

    public static List<Error> Validate(CollaborationMessageWriteRequest request) {
        ArgumentNullException.ThrowIfNull(request);
        var errors = ValidateMessage(request.SubmissionId, request.MessageKind, request.MessageBody);
        if (request.ThreadId == Guid.Empty) {
            errors.Add(Error.Validation("A thread id is required.", "collaboration.thread-required"));
        }
        if (string.IsNullOrWhiteSpace(request.AuthorKey) || string.IsNullOrWhiteSpace(request.AuthorName)) {
            errors.Add(Error.Validation("The message author is required.", "collaboration.author-required"));
        }
        if (!Enum.IsDefined(request.AuthorKind)) {
            errors.Add(Error.Validation("Choose a valid author kind.", "collaboration.invalid-author-kind"));
        }
        CheckIdentity(errors, request.AuthorKey, request.AuthorName);
        return errors;
    }

    private static List<Error> ValidateMessage(Guid? submissionId, CollaborationMessageKind kind, string body) {
        var errors = new List<Error>();
        if (submissionId == Guid.Empty) {
            errors.Add(Error.Validation("The submission id cannot be empty.", "collaboration.invalid-submission-id"));
        }
        if (!Enum.IsDefined(kind)) {
            errors.Add(Error.Validation("Choose a valid message kind.", "collaboration.invalid-message-kind"));
        }
        if (string.IsNullOrWhiteSpace(body)) {
            errors.Add(Error.Validation("The message body is required.", "collaboration.message-required"));
        }
        CheckText(errors, "Message", body);
        return errors;
    }

    private static void CheckIdentity(List<Error> errors, string key, string name) {
        CheckText(errors, "Participant key", key, CollaborationTextLimits.ParticipantKey);
        CheckText(errors, "Display name", name, CollaborationTextLimits.DisplayName);
    }

    private static void CheckText(List<Error> errors, string field, string? value, int maximumLength = int.MaxValue) {
        var text = value.AsSpan().Trim();
        if (text.Length > maximumLength) {
            errors.Add(Error.Validation($"{field} cannot exceed {maximumLength} characters.", "collaboration.text-too-long"));
        } else if (text.Contains('\0')) {
            errors.Add(Error.Validation($"{field} cannot contain a null character.", "collaboration.invalid-text"));
        }
    }
}
