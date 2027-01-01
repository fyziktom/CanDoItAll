using System.ComponentModel;
using System.Text.Json.Serialization;

namespace CanDoItAll.Web.Api;

[Description("A direct conversation or a group invitation request. The authenticated account is the creator.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConversationStartRequest(
    [property: Description("New nonempty identifier reused only for identical attempts by this account.")] Guid SubmissionId,
    [property: JsonRequired, Description("True to create a group with invitations. False for a direct conversation.")] bool Group,
    [property: Description("Required group name of up to 160 characters. Omit for a direct conversation.")] string? Title,
    [property: Description("Distinct active account identifiers. Supply one for a direct conversation and one to 49 for a group.")] Guid[]? Recipients);

[Description("Plain text sent by the authenticated active member. Attachments and author overrides are unsupported.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConversationPostRequest(
    [property: Description("Current membership incarnation from the inbox.")] Guid MembershipId,
    [property: Description("New nonempty identifier, stable across retries of the same message.")] Guid SubmissionId,
    [property: Description("The message text, at most 16000 UTF-16 code units.")] string? Text);

[Description("Observed message boundary for a personal, monotonic read acknowledgement.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConversationReadRequest(
    [property: Description("Current membership incarnation from the inbox.")] Guid MembershipId,
    [property: Description("Identifier of a message visible to this membership.")] Guid MessageId);

[Description("Personal archive state. Other members' inboxes remain unchanged.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConversationArchiveRequest(
    [property: Description("Current membership incarnation from the inbox.")] Guid MembershipId,
    [property: JsonRequired, Description("True to archive this conversation and false to restore it.")] bool Archived);

[Description("An invitation issued by the current group owner.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConversationInviteRequest(
    [property: Description("Current membership identifier of the group owner.")] Guid MembershipId,
    [property: Description("Active account to invite. The invitee cannot read messages before accepting.")] Guid UserId,
    [property: Description("After acceptance include the owner's visible history, including chat uploads. Requires conversation read access. Omit or send false for new messages only.")] bool IncludeHistory = false);

[Description("One entry in the authenticated account's inbox or archive.")]
internal sealed record ConversationInboxItem(
    [property: Description("Stable conversation identifier.")] Guid ConversationId,
    [property: Description("The caller's current membership identifier, replaced on reinvitation.")] Guid MembershipId,
    [property: Description("True for a group and false for a direct conversation.")] bool Group,
    [property: Description("Group title or the other person's display name.")] string Title,
    [property: Description("An invitation must be accepted before opening history.")] bool Invited,
    [property: Description("True for an outstanding invitation that includes earlier group messages after acceptance.")] bool InvitationIncludesHistory,
    [property: Description("True only for the owner of this group.")] bool IsOwner,
    [property: Description("Whether this account archived the conversation.")] bool Archived,
    [property: Description("Visible messages from others after the account's read boundary.")] int UnreadCount,
    [property: Description("Latest visible conversation activity or the time of the outstanding invitation.")] DateTimeOffset UpdatedAtUtc);

[Description("Current participants visible to the caller. Only owners see pending invitations and peer membership identifiers.")]
internal sealed record ConversationParticipant(
    [property: Description("Account identifier in this workspace.")] Guid UserId,
    [property: Description("Member's display name within this conversation.")] string DisplayName,
    [property: Description("Whether this person owns the group.")] bool IsOwner,
    [property: Description("Whether this membership is awaiting acceptance.")] bool Invited,
    [property: Description("True for a pending invitation with access to prior messages after acceptance. Only the owner sees pending participants.")] bool InvitationIncludesHistory,
    [property: Description("Membership incarnation for removal, exposed only to the owner.")] Guid? MembershipId);

[Description("Conversation header and the participants visible to this active membership.")]
internal sealed record ConversationHeader(
    [property: Description("Account-specific conversation metadata.")] ConversationInboxItem Summary,
    [property: Description("At most 50 visible members and invitations.")] ConversationParticipant[] Members);

[Description("Visible message without resource targets, attachment bytes, project metadata or private references.")]
internal sealed record ConversationText(
    [property: Description("Stable message identifier, also used for read acknowledgements.")] Guid MessageId,
    [property: Description("Increasing message position within this conversation.")] long Sequence,
    [property: Description("Person or agent display name at send time. Names need not be unique.")] string DisplayName,
    [property: Description("True for an agent reply. Never infer authorship from the display name.")] bool FromAgent,
    [property: Description("True for a chat upload. The text is its filename. File content remains in the application.")] bool HasAttachment,
    [property: Description("Visible message body or the filename of a chat upload. Link-only messages have empty text.")] string Text,
    [property: Description("Server-assigned UTC creation time.")] DateTimeOffset CreatedAtUtc,
    [property: Description("Tag labels attached to this visible message.")] IReadOnlyList<string> Tags);

[Description("A bounded chronological page belonging to one active membership.")]
internal sealed record ConversationHistoryPage(
    [property: Description("Current membership identifier for acknowledgements and event resumption.")] Guid MembershipId,
    [property: Description("Up to 50 messages, oldest first.")] ConversationText[] Items,
    [property: Description("More visible messages precede the first item.")] bool HasOlder,
    [property: Description("More visible messages follow the last item.")] bool HasNewer);

[Description("Identifier of a confirmed conversation or message, including an identical replay.")]
internal sealed record ConversationConfirmation(
    [property: Description("Conversation identifier for the confirmed operation.")] Guid ConversationId,
    [property: Description("Message identifier for a post, absent on creation.")] Guid? MessageId = null);

[Description("Confirmed results for this account and submission. A start and a post may use the same identifier.")]
internal sealed record ConversationOperation(
    [property: Description("Conversation created or reopened by the start operation.")] Guid? StartedConversationId,
    [property: Description("Destination conversation of a confirmed message.")] Guid? PostedConversationId,
    [property: Description("Posted message identifier in the visible membership.")] Guid? MessageId);

[Description("A page of durable message positions and current personal state. Contains no message bodies or actor details.")]
internal sealed record ConversationUpdates(
    [property: Description("Exclusive cursor for a subsequent poll or Last-Event-ID on the same membership.")] long Cursor,
    [property: Description("True when the cursor no longer matches available history. Fetch the latest history again.")] bool Gap,
    [property: Description("More positions follow the current page.")] bool HasMore,
    [property: Description("Personal read-through sequence at this observation.")] long ReadThrough,
    [property: Description("Current archive state for this account.")] bool Archived,
    [property: Description("Most recent activity in the conversation.")] DateTimeOffset UpdatedAtUtc,
    [property: Description("Up to 50 visible message IDs in increasing sequence order.")] Guid[] MessageIds);
