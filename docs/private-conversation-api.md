# Private conversation API

A shared workspace can expose each person's private inbox to an external client. The user signs in over HTTPS at `POST /api/access/login` and sends the returned bearer token in the Authorization header. Keep the token out of URLs, diagnostics and browser storage. A browser sign-in cookie alone does not authorize these calls.

The shared host maps this route family only when `Api:Enabled`, `Api:Authorization:Enabled` and `Api:UserAuthentication:Enabled` are all true. Personal hosts omit it. The browser conversation page and organization-wide threads retain their own access rules.

## Grants

Use the [account administration API](api-user-access.md) to assign each required grant. Only an active registered user session can use these grants. The administrator, machine credentials, broad `api` capability and workspace operator permissions confer no private API access.

| Exact scope | Access |
| --- | --- |
| `api.collaboration.read` | Inbox, header, messages, submission lookup, change feed and the private OpenAPI document |
| `api.collaboration.write` | Start a direct conversation, send text, acknowledge messages, archive, restore, accept or decline invitations and leave a group |
| `api.collaboration.members.manage` | Invite or remove members of a group the caller owns. Starting a group also requires write access. Including group history in an invitation also requires read access. |

Grant read as well as write when a client needs to discover its membership ID. An operation on one conversation never establishes membership of another. After a removal and reinvitation the client must obtain the new membership ID, accept again and start from the newly visible history.

With `Api:OpenApiEnabled=true`, read the family contract at `GET /api/collaboration/openapi/v1.json`. It requires the read grant and only includes this route family. General Swagger and OpenAPI routes remain unavailable in shared mode.

## Routes

All paths below are relative to `/api/collaboration`. Send JSON bodies with `Content-Type: application/json`. The HTTP body limit is 128 KiB. Unknown JSON properties are rejected. The server supplies the author identity.

Each message includes visible text, tags and two flags. Use `fromAgent` to distinguish an agent response from a human message and `hasAttachment` to distinguish a chat upload from plain text such as `review.xlsx`. An upload's text is its filename. The API omits file bytes, download URLs, resource references and private link targets. Use the [conversation review workflow in the application](architecture/conversations-api-readiness.md) to analyze file contents.

| Method and path | Behavior |
| --- | --- |
| `GET /conversations?archived=false&offset=0&take=50` | Read up to 50 summaries, including invitations. The maximum offset is 100000. Changes to activity can reorder pages. |
| `POST /conversations` | Supply a fresh `submissionId`, a `group` boolean and distinct `recipients` account IDs. A direct conversation takes one recipient. A group takes one to 49 and requires a `title` of up to 160 characters. |
| `GET /conversations/{id}` | Read the header and visible participants. Only the owner receives membership IDs for other participants. |
| `GET /conversations/{id}/messages` | Get the latest page, or choose one of `before`, `after` (exclusive sequence) or `around` (message ID). Set `take` from 1 to 50. Results are chronological. |
| `POST /conversations/{id}/messages` | Supply `membershipId`, a fresh `submissionId` and plain `text` of up to 16000 UTF-16 code units. |
| `PUT /conversations/{id}/read-state` | Supply `membershipId` and the last visible `messageId` observed. The read boundary only advances. A replaced membership returns 404 even when the new membership can see that message. |
| `PUT /conversations/{id}/archive-state` | Supply `membershipId` and `archived`. New messages restore inbox visibility. |
| `POST /conversations/{id}/members` | The owner supplies their own `membershipId` and the invitee's `userId`. Optional `includeHistory` defaults to false. |
| `POST /conversations/{id}/members/{membershipId}/accept` | The invited user joins. Earlier messages become visible only if the invitation included history. |
| `POST /conversations/{id}/members/{membershipId}/leave` | Leave as a non-owner. Use `?invited=true` to decline an invitation. |
| `DELETE /conversations/{id}/members/{membershipId}?ownerMembershipId={owner}` | The group owner ends this exact member's access or revokes the invitation. |
| `GET /operations/{submissionId}` | Find the caller's confirmed start and post identifiers while that membership remains visible. |
| `GET /changes` | Poll for visible message IDs and current read/archive state. |
| `GET /events` | Receive server-sent changes for one membership. |

Start and post requests are independently idempotent per author and submission ID. An identical retry returns the same ID. Reusing a key with different normalized content or destination returns 409. After a lost response, query the receipt and retry with the same request and key. A missing receipt cannot prove rollback. Setting the same read or archive state twice is safe.

## Inviting a member with history

Ask the group owner to confirm the recipient and the scope of sharing before sending `includeHistory: true`. After acceptance the recipient can read the owner's visible group history, including messages sent while the invitation was pending, and open the associated chat uploads in the application. This choice applies to one invitation. Omit the flag to share only messages sent after acceptance.

The recipient can check `invitationIncludesHistory` on their inbox entry. The owner sees the same flag on the pending participant in the conversation header. A pending invitation grants no message or event access. Once accepted, the flag returns to false. Determine the new member's visible history from their messages page.

## Resuming a subscription

Include both `conversationId` and `membershipId` query parameters for changes and events. Use `after=0` to begin at the membership's first visible message. To start with a recent snapshot, first read the latest message page and supply its last visible sequence. Keep each cursor with its originating conversation and membership.

A poll returns up to 50 `messageIds`, a numeric `cursor`, `hasMore`, `gap` and the observed personal state. While `hasMore` is true, request the next page with `after` equal to the returned cursor. The source is the stored message sequence. Personal state is a snapshot, so intermediate read and archive changes can coalesce.

Use an HTTPS streaming client that can set the Authorization header. An event frame contains the same page as a poll. Persist its numeric `id` after processing the complete frame. On reconnect supply that value as `Last-Event-ID` or `after`. Supplying both with different values returns 400.

| Event | Client action |
| --- | --- |
| `conversation.ready` | The current cursor has no pending messages. |
| `conversation.messages` | Load visible content as needed and save the processed cursor. |
| `conversation.state` | Refresh the personal state or conversation header. |
| `stream.gap` | The supplied sequence is outside the visible range or a page is discontinuous. Refresh history and reconnect with the new visible cursor. |

The server rechecks the session and active membership while polling and before publishing updates. It closes a stream after a gap, loss of membership, logout or session expiry. On disconnect check access before resuming. Never reuse a removed membership's cursor with a new invitation.

Malformed requests return 400, missing or expired credentials 401, insufficient grants 403, missing or inaccessible resources 404, conflicting submissions 409 and oversized payloads 413. Responses are not cacheable. This transport has no commands for deletion, archive file transfer, agent execution or process approval.
