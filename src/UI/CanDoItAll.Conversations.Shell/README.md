# CanDoItAll.Conversations.Shell

## Purpose

Backend-neutral floating conversation shell for conversation products. It owns the shell coordinator,
typed contributor contracts, host component, window state, and common shell actions while delegating
conversation content and lifecycle behavior to registered product contributors.

## Project Type

- SDK: `Microsoft.NET.Sdk.Razor`
- Target framework: `net10.0`
- Validation command:

```powershell
dotnet build src/UI/CanDoItAll.Conversations.Shell/CanDoItAll.Conversations.Shell.csproj
```

## Boundaries

The shell may depend on the backend-neutral conversation presentation project and shared CanDoItAll
component libraries. Contributors supply opaque conversation keys, labels, rendered content, and typed
commands; the shell does not interpret product identifiers.

It does not own transcripts, persistence, provider execution, API access, authorization policy, or
product-specific mapping. Agent Chat and Simple Chats remain separate contributors with independent
application/runtime boundaries.

## Floating windows

Opening an agent thread or a Simple Chat keeps the catalog, its search text, and every
other open window intact. Each contributor must use the same source and window key for
the lifetime of a conversation. Call `FocusWindow` to show or raise that window and
`ClearFocusedWindow` when hiding, stopping or retiring it, even if it no longer has
focus. `Snapshot().IsOpen(key)` reports visibility, including minimized windows.
`FocusedWindow` identifies the last activation request and does not describe all open
windows.

The host assigns independent placement and preserves user geometry. A contributor
retaining a hidden draft keeps its descriptor with `KeepContentMounted` enabled. A
retired descriptor must disappear from its snapshot to release the editor. Minimize
and restore keep the same editor instance.

## Related Docs

- [Conversation Presentation Components](../CanDoItAll.Conversations.Components/README.md)
- [LLM Chats Boundary And Integration Ownership](../../../docs/architecture/llm-chats-boundary-and-handoffs.md)
