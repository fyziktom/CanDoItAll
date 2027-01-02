# Returning to conversation search

## Analysis and decision

The user compares similar matches, possibly several pages deep, opens an older message, checks
participants or files, then compares the next result. The selected conversation and message
are independent of what the user is searching for. A history entry must describe both.

* PrivateConversationSession currently resets its only picker in ResetSelection and on the
  first read of a changed membership. The same picker drives modal tools and sidebar search.
  That loses the query, its visible row and the other tab's page on the first preview.
  The five-second workspace poll also calls PopulateAsync for a completed search.
* The owner executes separate ordered, paged PostgreSQL projections for messages and grouped
  chats. All matches tags on the same message. Grouping just the visible messages would
  miss conversations. The inbox is limited to one folder and page. It cannot establish
  continued access to these results. A new invitation creates a new membership and may
  exclude earlier messages. Reusing a conversation ID alone could reveal old excerpts.
* The page uses an interactive server session, UrlStateBinding, and a typed location codec.
  Search calls the Collaboration owner directly. Conversation HTTP endpoints have separate
  operations. Dashboard snapshots and FileTools browse caches have different ownership and
  freshness rules. Adding an HTTP cache or a dependency between those modules would solve
  none of the picker or history lifetime problems. Use one bounded page store for both
  result shapes in the existing session. No distributed cache, browser storage of excerpts,
  schema change, or new public API is needed.
* The local Floating chats view also discards the loaded window, selected preview and
  position across categories. A probe with 23 Simple Chats returned to 20 after switching
  to Agents. Canceling a new conversation should resume the originating history.

## Architecture

1. Give the search sidebar a stable lifetime independent of dialogs and the transcript.
   Keep the list mounted on preview, mark the selected row and remember its scroll per
   query, tab and page. A chat opens the conversation, a message opens its exact anchor.
   Inbox, Archive or Close exits search intentionally. A canceled tool leaves search visible.
2. Extend ConversationLocationCodec with committed filter, match mode, active tab and both
   one-based page numbers. Use a protected actor-bound filter parameter for private labels,
   keeping drafts, excerpts and results out of URLs and logs. Validate before use. A foreign,
   malformed or expired-key filter cannot broaden a query. Preserve unrelated route keys.
   Push completed searches, tab/page changes and previews. Back and Forward restore state.
   No per-keystroke or poll history. A cold reload reads just the requested page. Page
   navigation here replaces a window, so returning to page four restores page four directly.
3. Cache by authenticated actor, complete normalized sorted tag set, All/Any, projection
   and offset. Retain multiple pages with bounded eviction and absolute expiry using
   TimeProvider. Do not extend freshness on a hit. Keep selection and scroll independent of
   data expiry. On poll and reuse, verify the distinct membership IDs projected with each
   page against the current actor in a single bounded owner read. Requery on revocation,
   expiry, explicit refresh or a relevant local write. Keep ordinary membership and message
   reads authoritative. Fail closed on identity change, error and disposal. Reject stale
   completions before publication. Changes from other sessions can lag until expiry, except
   revocations which are checked on reuse and poll.
4. Typed limits and policy live with Collaboration. Default to 90 seconds and 12 cached
   pages per session. Web binds validated configuration and composes an authorized
   Workspace settings panel with persistent override and reset. Shared administrators
   cannot open the private chat surface. Personal preferences are unsuitable for policy.
   Recheck write authority and invalidate active snapshots on policy change.

## Implementation order

1. Project membership proofs, implement the owner guard, and add typed policy/configuration,
   administrative persistence and permissions through the existing settings composition.
2. Add protected route state, bounded session storage, cancellation and refresh semantics.
   Separate sidebar and modal lifetime. Wire selection, active row, scrolling and history.
3. Resolve the adjacent floating history and cancel flows. Check transcript navigation,
   draft continuity, attachment and tag interactions on actual instances.

## Verification plan

* Unit tests cover URL round trips, bad inputs, exact combinations and tag order, actor
  isolation, independent page offsets, bounded expiry, policy updates, cancellation, explicit
  refresh and counts of owner search calls. Test administrative limits, reset and access.
* PostgreSQL tests check both projections, off-inbox hits, leave and reinvitation. Use the
  isolated fixture for destructive or synthetic scenarios. Inspect discovery before runs.
* Browser tests use multiple pages, an old anchor, repeated previews, both tabs, Back,
  Forward, reload, modal cancel, drafts, archive and local history. Compare selected rows,
  scroll position, exact transcript message and URL. Inspect desktop screenshots for
  overflow, visibility of selection, hierarchy, keyboard use and recovery after errors.
* Rebuild standard configurations serially. Verify the local and shared hosts, review the
  rendering register and run portability-static without baseline writes after review.
  Clean up owned test infrastructure and keep only useful evidence.

## Verification record

The session test `Four_pages_survive_previews_modal_close_and_back_without_repeating_search`
counts calls to the search owner. Four message pages and one chat page make five searches
in total, including the subsequent previews, modal close, poll and history navigation.
The access checks still run. The tests use a controlled clock for expiry and eviction.

The archived-history browser scenario compared the scrolled first page before and after
a tab change, reopened a second-page message using Back and a fresh tab, and checked the
anchor and draft when another message arrived. The draft and exact pixel offset belong to
the live view. The URL restores the applied filter, both page numbers, folder and selected
message independently of that view. A new view must read the requested page again.

On the shared installation a read-only pass compared an image and spreadsheet, navigated
through Chats, closed the search and returned using browser history. After reload the
selected message and its group were still identifiable. Opening the same location in a
clean browser, then signing in, restored the same five matches and exact anchor. A modified
filter was rejected and removed from the URL with no matches displayed. The six shortcut controls stayed
in one row at viewport widths of 1536, 1920 and 2560 CSS pixels. A separate local check
retained all 23 loaded Simple Chats and the list offset after category changes, returning
to history and canceling the wizard. No real conversation data is required in test fixtures.

The isolated browser tests also exercised administrator overrides and reset on both
host types, account-bound sharing, downloaded file contents, private agent review and
synthetic dictation. A live provider tagged a synthetic message range. The reviewed tags
produced two matches in All mode and three in Any mode.

The three-account scenario switched between a group and a direct chat, archived a match
and reopened it from Archived. A removed member lost the matching row without clicking
Refresh. Browser Back did not reveal its contents. A new invitation with history allowed
the member to preview a previously shared file again.

The focused run passed 287 distinct cases, including 46 integration cases and 13 Playwright
cases. The Web host built in Debug and Release. The rendering register and final tracked
portability check passed. The temporary PostgreSQL instance was removed after the run.
