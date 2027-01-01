using System.ComponentModel;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Api;

internal static partial class ConversationApi {
    private const string TakeParameter = "Maximum items from 1 to 50. Defaults to 50.";
    private const int PageSize = CollaborationMessageWindow.Size;

    private static ConversationInboxItem Item(ConversationSummary summary) => new(summary.ConversationId,
        summary.MembershipId, summary.Kind == ConversationKind.Group, summary.Title,
        summary.Membership == ConversationMembership.Invited, summary.InvitationIncludesHistory, summary.IsOwner,
        summary.Archived, summary.UnreadCount, summary.UpdatedAtUtc);

    private static async Task<IResult> ListAsync([Description("Select your archive instead of the inbox. Defaults to false.")] bool? archived,
        [Description("Number of entries to skip, from zero to 100000.")] int? offset, [Description(TakeParameter)] int? take,
        IPrivateConversations conversations, CancellationToken token) {
        if (offset is < 0 or > 100_000 || take is < 1 or > PageSize) {
            return Invalid();
        }
        var page = await conversations.ListAsync(archived ?? false, offset ?? 0, token);
        return Results.Ok(page.Take(take ?? PageSize).Select(Item).ToArray());
    }

    private static async Task<IResult> HeaderAsync([Description(ConversationParameter)] Guid id,
        IPrivateConversations conversations, CancellationToken token) {
        var detail = await conversations.OpenAsync(id, token: token);
        if (detail is null) {
            return Unavailable();
        }
        var members = detail.Members.Select(member => new ConversationParticipant(member.Person.UserId, member.Person.DisplayName,
            member.IsOwner, member.Membership == ConversationMembership.Invited, member.InvitationIncludesHistory, member.MembershipId)).ToArray();
        return Results.Ok(new ConversationHeader(Item(detail.Summary), members));
    }

    private static async Task<IResult> MessagesAsync([Description(ConversationParameter)] Guid id,
        [Description("Fetch messages strictly before this visible sequence.")] long? before,
        [Description("Fetch messages strictly after this visible sequence.")] long? after,
        [Description("Include the visible message with this identifier in a centered page.")] Guid? around,
        [Description(TakeParameter)] int? take, IPrivateConversations conversations, CancellationToken token) {
        if (before is <= 0 || after is <= 0 || around == Guid.Empty || take is < 1 or > PageSize ||
            before.HasValue && after.HasValue || around.HasValue && (before.HasValue || after.HasValue)) {
            return Invalid();
        }
        var window = (before, after, around) switch {
            ({ } upper, _, _) => CollaborationMessageWindow.Before(upper),
            (_, { } lower, _) => CollaborationMessageWindow.After(lower),
            (_, _, { } anchor) => CollaborationMessageWindow.Around(anchor),
            _ => CollaborationMessageWindow.Latest
        };
        var detail = await conversations.OpenAsync(id, window, token);
        if (detail is null) {
            return Unavailable();
        }
        var visible = detail.Messages;
        var count = take ?? PageSize;
        var last = Math.Max(0, visible.Count - count);
        var start = after.HasValue ? 0 : last;
        if (around.HasValue && last > 0) {
            var index = visible.TakeWhile(item => item.MessageId != around.Value).Count();
            start = Math.Clamp(index - count / 2, 0, last);
        }
        var items = visible.Skip(start).Take(count).Select(entry => new ConversationText(entry.MessageId, entry.Sequence,
            entry.Author.DisplayName, entry.AgentId.HasValue, entry.Attachment is not null, entry.Body, entry.CreatedAtUtc, entry.Tags)).ToArray();
        return Results.Ok(new ConversationHistoryPage(detail.Summary.MembershipId, items,
            detail.HasOlder || start > 0, detail.HasNewer || start + items.Length < visible.Count));
    }

    private static async Task<IResult> StartAsync(ConversationStartRequest request, HttpContext http,
        IPrivateConversations conversations, CancellationToken token) {
        if (request.Group && !Allowed(http, ApiAccessScopeNames.ManageConversationMembers)) {
            return ApiAccessEndpoints.Error(403, "Creating groups requires member management.", "collaboration.members-required");
        }
        if (request.Recipients is not { Length: > 0 and < ConversationLimits.Members } ||
            !request.Group && !string.IsNullOrWhiteSpace(request.Title)) {
            return Invalid();
        }
        var id = await conversations.StartAsync(new(request.SubmissionId, request.Group ? ConversationKind.Group : ConversationKind.Direct,
            request.Title ?? string.Empty, request.Recipients), token);
        return Results.Ok(new ConversationConfirmation(id));
    }

    private static async Task<IResult> SendAsync([Description(ConversationParameter)] Guid id, ConversationPostRequest request,
        IPrivateConversations conversations, CancellationToken token) {
        if (request.MembershipId == Guid.Empty || string.IsNullOrWhiteSpace(request.Text)) {
            return Invalid();
        }
        if (request.Text.Length > ConversationLimits.Body) {
            return ApiAccessEndpoints.Error(413, "The message exceeds the length limit.", "collaboration.message-too-large");
        }
        var message = await conversations.SendAsync(new(id, request.SubmissionId, request.Text, MembershipId: request.MembershipId), token);
        return Results.Ok(new ConversationConfirmation(id, message));
    }

    private static async Task<IResult> ReadAsync([Description(ConversationParameter)] Guid id, ConversationReadRequest request,
        IPrivateConversations conversations, CancellationToken token) {
        await conversations.MarkReadAsync(new(id, request.MembershipId, ConversationMembership.Active), request.MessageId, token);
        return Results.NoContent();
    }

    private static async Task<IResult> ArchiveAsync([Description(ConversationParameter)] Guid id, ConversationArchiveRequest request,
        IPrivateConversations conversations, CancellationToken token) {
        await conversations.ArchiveAsync(new(id, request.MembershipId, ConversationMembership.Active), request.Archived, token);
        return Results.NoContent();
    }

    private static async Task<IResult> AcceptAsync([Description(ConversationParameter)] Guid id,
        [Description(MembershipParameter)] Guid membershipId, IPrivateConversations conversations, CancellationToken token) {
        await conversations.ChangeMembershipAsync(new(id, membershipId, ConversationMembership.Invited),
            ConversationMembershipChange.Accept, token: token);
        return Results.NoContent();
    }

    private static async Task<IResult> LeaveAsync([Description(ConversationParameter)] Guid id,
        [Description(MembershipParameter)] Guid membershipId, [Description("True to decline an outstanding invitation. Defaults to false for leaving an active group.")] bool? invited,
        IPrivateConversations conversations, CancellationToken token) {
        var current = invited == true ? ConversationMembership.Invited : ConversationMembership.Active;
        await conversations.ChangeMembershipAsync(new(id, membershipId, current), ConversationMembershipChange.Leave, token: token);
        return Results.NoContent();
    }

    private static async Task<IResult> InviteAsync([Description(ConversationParameter)] Guid id, ConversationInviteRequest request, HttpContext http,
        IPrivateConversations conversations, CancellationToken token) {
        if (request.IncludeHistory && !Allowed(http, ApiAccessScopeNames.ReadConversations)) {
            return ApiAccessEndpoints.Error(403, "Sharing group history requires conversation read access.", "collaboration.history-read-required");
        }
        var detail = await conversations.OpenAsync(id, token: token);
        if (detail is null || detail.Summary.MembershipId != request.MembershipId) {
            return Unavailable();
        }
        if (!detail.Summary.IsOwner) {
            return Denied();
        }
        var change = request.IncludeHistory ? ConversationMembershipChange.InviteWithHistory : ConversationMembershipChange.Invite;
        await conversations.ChangeMembershipAsync(detail.Summary.MembershipKey, change, request.UserId, token: token);
        return Results.NoContent();
    }

    private static async Task<IResult> RemoveAsync([Description(ConversationParameter)] Guid id,
        [Description("Membership to remove, obtained from the owner view of group participants.")] Guid membershipId,
        [Description("Current membership ID of the caller who owns this group.")] Guid ownerMembershipId,
        IPrivateConversations conversations, CancellationToken token) {
        var detail = await conversations.OpenAsync(id, token: token);
        if (detail is null || detail.Summary.MembershipId != ownerMembershipId) {
            return Unavailable();
        }
        if (!detail.Summary.IsOwner) {
            return Denied();
        }
        var target = detail.Members.SingleOrDefault(member => !member.IsOwner && member.MembershipId == membershipId);
        if (target is null) {
            return Unavailable();
        }
        await conversations.ChangeMembershipAsync(detail.Summary.MembershipKey, ConversationMembershipChange.Remove,
            target.Person.UserId, membershipId, token);
        return Results.NoContent();
    }

    private static async Task<IResult> LookupAsync([Description("Original submission identifier supplied by this account.")] Guid submissionId,
        ConversationFeed feed, CancellationToken token) {
        var receipt = await feed.LookupAsync(submissionId, token);
        return receipt is null ? Unavailable() :
            Results.Ok(new ConversationOperation(receipt.StartedConversationId, receipt.PostedConversationId, receipt.MessageId));
    }
}
