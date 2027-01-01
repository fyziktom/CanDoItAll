using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Api.Streaming;
using Microsoft.AspNetCore.OpenApi;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Web.Api;

internal static partial class ConversationApi {
    internal sealed class Endpoint { }
    internal const string Path = "/api/collaboration";
    private const string Document = "v1";
    internal const int RequestLimit = 128 * 1024;
    private const string Inbox = "/conversations";
    private const string Conversation = Inbox + "/{id:guid}";
    private const string Messages = Conversation + "/messages";
    private const string Members = Conversation + "/members";
    private const string OwnMembership = Members + "/{membershipId:guid}";
    private const string ConversationParameter = "Conversation identifier from your inbox.";
    private const string MembershipParameter = "Your current membership identifier from the inbox. A new invitation creates a different identifier.";

    internal static IServiceCollection AddConversationApi(this IServiceCollection services) {
        services.PostConfigure<OpenApiOptions>(Document, options => options.ShouldInclude = description =>
            description.ActionDescriptor.EndpointMetadata.OfType<Endpoint>().Any());
        return services.AddScoped<ConversationFeed>();
    }

    internal static bool IsScope(string scope) =>
        scope is ReadConversations or WriteConversations or ManageConversationMembers;

    internal static bool Allowed(HttpContext http, string scope) =>
        http.Features.Get<ValidatedApiCredential>() is { Kind: ApiCredentialKind.UserSession,
            Session: { IsAdministrator: false, UserId: { } id } account } && id != Guid.Empty &&
        account.Scopes.Contains(scope, StringComparer.Ordinal) && ApiAuthorizationPolicies.HasScope(http.User, scope);

    internal static void MapConversationApi(this WebApplication app, bool openApi) {
        if (openApi) {
            app.MapOpenApi(Path + "/openapi/{documentName}.json").WithMetadata(new Endpoint())
                .RequireAuthorization(ReadConversations);
        }
        var group = app.MapGroup(Path).WithMetadata(new Endpoint()).WithTags("Private conversations")
            .WithApiSection(ReadConversations, WriteConversations)
            .AddEndpointFilter(HandleFailureAsync);

        group.MapGet(Inbox, ListAsync).Produces<ConversationInboxItem[]>()
            .Describe(ReadConversations, "ListPrivateConversations", "List your private conversations",
                "Read active conversations and outstanding invitations, ordered by latest activity. Offset paging is not a snapshot.",
                "At most 50 entries for this account and archive selection.");
        group.MapGet(Conversation, HeaderAsync).Produces<ConversationHeader>()
            .Describe(ReadConversations, "GetPrivateConversation", "Inspect a private conversation",
                "Only an active membership grants access. Group owners can see invited participants and their current membership IDs.",
                "The conversation header and visible participants.");
        group.MapGet(Messages, MessagesAsync).Produces<ConversationHistoryPage>()
            .Describe(ReadConversations, "ListPrivateMessages", "Read a page of visible messages",
                "Choose at most one of before, after and around. The latest page is the default. Chat uploads have a filename and hasAttachment flag. No file bytes, resource links or private targets are returned.",
                "A chronological message page bounded by the current membership.");
        group.MapPost(Inbox, StartAsync).Produces<ConversationConfirmation>()
            .Describe(WriteConversations, "StartPrivateConversation", "Start a direct conversation or invite a group",
                $"Direct pairs reuse their existing conversation. Groups additionally require {ManageConversationMembers}. Reusing a submission ID with different content returns 409.",
                "The original or newly confirmed conversation ID.", "A submission ID, direct or group selection, recipients and optional group name.");
        group.MapPost(Messages, SendAsync).Produces<ConversationConfirmation>()
            .Describe(WriteConversations, "SendPrivateMessage", "Post a private message",
                "The author comes from the active session. Reuse the same submission ID on retry. Conflicting text or destination returns 409.",
                "The original or newly confirmed message and conversation IDs.", "Current membership, submission ID and plain text.");
        group.MapPut(Conversation + "/read-state", ReadAsync).Produces(204)
            .Describe(WriteConversations, "MarkPrivateConversationRead", "Acknowledge a visible message",
                "The personal read boundary only advances. A repeated or older acknowledgement cannot move it backwards. An acknowledgement from a replaced membership returns 404.",
                "The observed boundary was applied or already covered.", "The membership and last observed message.");
        group.MapPut(Conversation + "/archive-state", ArchiveAsync).Produces(204)
            .Describe(WriteConversations, "SetPrivateConversationArchive", "Set your personal archive state",
                "Archiving is reversible and does not change the other members' inboxes. New activity can restore the conversation.",
                "The requested personal archive state is set.", "Current membership and desired archive state.");
        group.MapPost(Members, InviteAsync).Produces(204)
            .Describe(ManageConversationMembers, "InvitePrivateConversationMember", "Invite a group member",
                $"Only the group owner can invite another account. By default, prior messages are hidden. Setting includeHistory to true also requires {ReadConversations} and shares earlier messages and chat uploads after acceptance.",
                "The membership invitation was created.", "Owner membership, account to invite and optional history choice.");
        group.MapPost(OwnMembership + "/accept", AcceptAsync).Produces(204)
            .Describe(WriteConversations, "AcceptPrivateConversationInvitation", "Accept a group invitation",
                "Only the named invitee can join. Earlier messages are visible only if the invitation includes history.", "Membership is now active.");
        group.MapDelete(OwnMembership, RemoveAsync).Produces(204)
            .Describe(ManageConversationMembers, "RemovePrivateConversationMember", "End a member's group access",
                "Only group owners can remove another member or revoke a pending invitation. Removal targets this exact membership.",
                "The specified membership ended.");
        group.MapPost(OwnMembership + "/leave", LeaveAsync).Produces(204)
            .Describe(WriteConversations, "LeavePrivateConversation", "Leave a group or decline an invitation",
                "The current membership ends immediately. Group owners cannot leave their own group.", "The caller's membership ended.");
        group.MapGet("/operations/{submissionId:guid}", LookupAsync).Produces<ConversationOperation>()
            .Describe(ReadConversations, "GetPrivateConversationOperation", "Find a confirmed submission",
                "Returns only the caller's visible create and send receipts. A missing receipt cannot establish rollback. Retry using the same request and identifier.",
                "The confirmed identifiers still visible to the initial author.");
        group.MapGet("/changes", ChangesAsync).Produces<ConversationUpdates>()
            .Describe(ReadConversations, "GetPrivateConversationChanges", "Resume private message changes",
                "Supply the conversation, current membership and an optional exclusive sequence. If gap is true, refresh visible history before resuming.",
                "A bounded page of visible message identifiers and current personal state.");
        group.MapGet("/events", EventsAsync).Produces<string>(200, ServerSentEventResponseWriter.ContentType)
            .Describe(ReadConversations, "StreamPrivateConversationChanges", "Subscribe to private message events",
                "Send Last-Event-ID or after with the last processed sequence for the same conversation and membership. Events are conversation.ready, conversation.messages, conversation.state and stream.gap. Refresh visible history on a gap. Access is rechecked while streaming.",
                "Server-sent events with change pages and numeric cursors. No message content or participant names are streamed.");
    }

    private static void Describe(this RouteHandlerBuilder route, string scope, string name, string summary, string description,
        string result, string? input = null) {
        route.WithName(name).WithApiPermission(scope)
            .DescribeApi(summary, $"Requires an active shared user bearer session with {scope}. {description}", result, input)
            .ProducesApiErrors(400, 401, 403, 404, 409, 503);
        if (input is not null) {
            route.ProducesApiErrors(413, 415);
        }
    }

    private static async ValueTask<object?> HandleFailureAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next) {
        try {
            return await next(invocation);
        } catch (UnauthorizedAccessException) {
            return ApiAccessEndpoints.Error(401, "The current user session is unavailable.", "collaboration.session-expired");
        } catch (ConversationRejectedException error) {
            return error.Failure switch {
                ConversationFailure.Unavailable => Unavailable(),
                ConversationFailure.SubmissionConflict => ApiAccessEndpoints.Error(409, "The submission ID belongs to another request.", "collaboration.submission-conflict"),
                ConversationFailure.StateConflict => ApiAccessEndpoints.Error(409, "The conversation changed. Refresh before retrying.", "collaboration.state-conflict"),
                _ => Invalid()
            };
        }
    }

    private static IResult Invalid() => ApiAccessEndpoints.Error(400, "The request or cursor is invalid.", "collaboration.invalid");
    private static IResult Unavailable() => ApiAccessEndpoints.Error(404, "The requested resource is unavailable.", "collaboration.unavailable");
    private static IResult Denied() => ApiAccessEndpoints.Error(403, "This action requires group owner privileges.", "collaboration.forbidden");
}
