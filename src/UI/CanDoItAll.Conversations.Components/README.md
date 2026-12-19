# CanDoItAll.Conversations.Components

## Purpose

Backend-neutral Blazor presentation components and immutable presentation contracts for conversation-oriented application UI.

## Project type

- SDK: `Microsoft.NET.Sdk.Razor`
- Target framework: `net11.0`
- Validation command:

```powershell
dotnet build src/UI/CanDoItAll.Conversations.Components/CanDoItAll.Conversations.Components.csproj
```

## Architecture notes

This project renders source-neutral presentation state and raises typed callbacks. It does not own persistence, provider/runtime execution, lifecycle orchestration, service discovery, or product-specific mapping.

Allowed dependencies are Blazor and the shared CanDoItAll component libraries required by rendered UI. AgentFramework, product modules, backend services, EF Core, persistence, and provider SDKs must not be referenced.

AgentAvatarActionButton is the shared service-free avatar/tooltip action used to open a conversation. It retains its existing CanDoItAll.AppComponents namespace for source compatibility; AppComponents references this assembly, and this assembly does not reference AppComponents.

Product owners adapt their domain/runtime state into the contracts in this project. Opaque keys are never interpreted here.

`ConversationFloatingWindow` accepts an optional avatar and provides per-window
`ConversationWindowHeaderSlots` through a fixed cascade. A retained chat can publish its
current status with Blazor `SectionContent` into `Status`; the window owns the matching
outlet. This keeps execution state with the chat and allows status updates while minimized.
The body also receives `ConversationWindowVisibility`. A hidden or minimized window
keeps its draft mounted while its owner stops microphone capture and audio playback.
Moving focus to another open chat leaves the first chat visible.
`ConversationHeader.ContextContent` places scope beside the title and actions, wrapping
according to the floating window's available width.

## Related docs

- Repository architecture: `docs/architecture/overview.md`
- Conversation components boundary: `docs/architecture/conversation-components-boundary.md`
