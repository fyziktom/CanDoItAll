using System.ComponentModel;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Api.Streaming;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Api;

internal static partial class ConversationApi {
    private const string AfterParameter = "Exclusive nonnegative message sequence for this membership. Omit or use zero to start at its first visible message.";

    private static ConversationUpdates Updates(ConversationCatchUp page) =>
        new(page.Cursor, page.Gap, page.HasMore, page.ReadThrough, page.Archived, page.UpdatedAtUtc,
            page.Messages.Select(message => message.MessageId).ToArray());

    private static async Task<IResult> ChangesAsync([Description(ConversationParameter)] Guid conversationId,
        [Description(MembershipParameter)] Guid membershipId, [Description(AfterParameter)] long? after,
        ConversationFeed feed, CancellationToken token) {
        if (after is < 0) {
            return Invalid();
        }
        var page = await feed.ReadAsync(conversationId, membershipId, after ?? 0, token);
        return page is null ? Unavailable() : Results.Ok(Updates(page));
    }

    private static async Task<IResult> EventsAsync([Description(ConversationParameter)] Guid conversationId,
        [Description(MembershipParameter)] Guid membershipId, [Description(AfterParameter)] string? after,
        [FromHeader(Name = ServerSentEventCursor.LastEventIdHeaderName), Description("Last processed event ID. Must agree with after when both are supplied.")] string? lastEventId,
        ConversationFeed feed, HttpContext http, IHostApplicationLifetime host, IOptions<ApiAccessOptions> options, TimeProvider clock) {
        if (after is "" || lastEventId is "" || !ServerSentEventCursor.TryResolve(http.Request, out var cursor, out _)) {
            return Invalid();
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, host.ApplicationStopping);
        var token = lifetime.Token;
        var page = await feed.ReadAsync(conversationId, membershipId, cursor, token);
        if (page is null) {
            return Unavailable();
        }
        ServerSentEventResponseWriter.Prepare(http.Response);
        var heartbeat = options.Value.ServerSentEvents.HeartbeatInterval;
        var nextHeartbeat = clock.GetUtcNow() + heartbeat;
        ConversationCatchUp? previous = null;
        try {
            while (!token.IsCancellationRequested && page is not null) {
                var name = page.Gap ? ServerSentEventResponseWriter.GapEventName :
                    page.Messages.Count > 0 ? "conversation.messages" :
                    previous is null ? "conversation.ready" :
                    previous.Archived != page.Archived || previous.ReadThrough != page.ReadThrough || previous.UpdatedAtUtc != page.UpdatedAtUtc
                        ? "conversation.state" : null;
                if (name is not null) {
                    await ServerSentEventResponseWriter.WriteEventAsync(http.Response, page.Cursor, name, Updates(page), http.RequestAborted);
                    nextHeartbeat = clock.GetUtcNow() + heartbeat;
                } else if (clock.GetUtcNow() >= nextHeartbeat) {
                    await ServerSentEventResponseWriter.WriteHeartbeatAsync(http.Response, http.RequestAborted);
                    nextHeartbeat = clock.GetUtcNow() + heartbeat;
                }
                if (page.Gap) {
                    break;
                }
                if (!page.HasMore) {
                    await Task.Delay(TimeSpan.FromSeconds(1), clock, token);
                }
                previous = page;
                page = await feed.ReadAsync(conversationId, membershipId, page.Cursor, token);
            }
        } catch (UnauthorizedAccessException) when (http.Response.HasStarted) {
            // End the existing stream without publishing any further data.
        } catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested || host.ApplicationStopping.IsCancellationRequested) {
        }
        return Results.Empty;
    }
}
