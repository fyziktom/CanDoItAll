# CanDoItAll.Modules.Prompts

## Purpose

Product module for prompt library management and prompt assets used by users and agents.

## Project Type

- SDK: `Microsoft.NET.Sdk.Razor`
- Target framework(s): `net11.0`
- Validation command:

```powershell
dotnet build src/Modules/CanDoItAll.Modules.Prompts/CanDoItAll.Modules.Prompts.csproj
```

## Dependencies

The authoritative project and package dependency list is in [CanDoItAll.Modules.Prompts.csproj](CanDoItAll.Modules.Prompts.csproj). This README focuses on the project's purpose, boundaries, and validation.

## Architecture Notes

This module owns product semantics for its bounded area. Keep business behavior here and expose it through typed services, Razor components, and module contracts. UI and transport adapters should call into these services instead of duplicating module logic.

## Runtime persistence and integration

PromptsDbContext maps the ten library record types and two private test suite records. The
same artifact/version/tag/usage mappings and UpdatedAtUtc concurrency token are used
by the complete canonical migration model. Its pooled factory binds to the host's
immutable database profile; normal reads and writes never redirect through another
owner's ambient transaction.

PromptsService remains the library draft/version/import writer. Search, seed import
and projection reads use the same bounded owner model. SearchIndexPromptGalleryProjectionDriver
translates projection data for SearchProjectionStore, which owns the actual index
writes and retains the existing advisory-lock identity, bounded batches and atomic
rebuild. A canonical Prompt state check explicitly enlists and locks the source row
before an incremental index mutation, so a delayed projection cannot replace a
newer canonical state. Derived index and activity errors remain logged after commit.

## Private test suites

Open **Test suites** in Prompt Gallery to start with a blank draft or copy the 24
Czech and English examples. Edit one case at a time, optionally pin a published
full prompt, add alternative answers and select how to compare text. Save the
draft before publishing. Publishing freezes a version for the current owner.
It grants no new access. **Check response** scores a transient sample. A published
version also shows how many samples were checked and scored and how many matched
forbidden alternatives. Switching versions or leaving the editor clears samples.

`PromptTestSuiteService` owns `Prompts_TestSuites` and `Prompts_TestSuiteVersions`.
The additive PostgreSQL migration creates both tables without copying library data.
These records are excluded from Gallery search and project transfer. The Web host
binds access to the current operator, registered user, administrator, machine
credential or authenticated legacy subject. A new machine token has its own
collection, including when its subject matches an earlier token. A user's new
session retains access to the same account's collection.

The authenticated Gallery API exposes the operations below under
`/api/prompt-gallery/test-suites`. Read access is required throughout. Saving and
publishing also require write access.

| Operation | Behavior |
|---|---|
| GET collection | Page summaries by offset and limit, without cases or keys. |
| GET by suite ID | Return the current draft or the publication selected by the version query parameter. |
| POST collection | Supply a new suite ID and expected revision zero, or replace the draft at its current revision. |
| POST `{suiteId}/versions` | Publish the saved revision. A stale revision returns 409. After an uncertain write, read the suite before retrying. |
| POST `{suiteId}/versions/{version}/grade` | Submit responses by case ID. The result contains ordered grades, counts and an unweighted mean. No model is called and responses are not saved. |

Only submitted responses with an answer key count toward the mean. Correct,
acceptable and partial responses score 1, 0.8 and 0.5 respectively. Incorrect,
unrecognized and forbidden responses score zero. Missing responses have no
evaluation. An empty submitted string is a response. Without any scored cases
the mean is null. The example set is intended for checking the editor and scorer.
It has no independent validation as a security benchmark.

IPromptArtifactProjectionQueryService supplies project-scoped projection facts and
binding membership without exposing entities or a context. Independent reads and
explicitly enlisted mutation reads are separate methods. IPromptGalleryMutationService
stages creation through the same draft writer inside the caller's coordinated
transaction, returning a preparation with the original receipt and activity fields.
The caller must invoke CompleteDraftCreationAsync only after its commit and scope
release. Completion checks canonical existence and never reapplies the draft over
intervening edits. This preparation is an in-process transaction handoff, not a
durable retry intent or a separate writer.

Normal API payloads, version IDs, pinned Workflow content, tags, recommendations,
compatibility, archival/favorite behavior, seed provenance and curator operations
remain unchanged. Workbench's remaining direct Prompt reads/staged caller cutover,
project lifetime admission, the explicit global transfer-maintenance adapter and
product-specific tool policy in Core remain dependent boundaries.

## Prompt Gallery UI boundary

The public Gallery contracts live in [CanDoItAll.Modules.Prompts.Contracts](../CanDoItAll.Modules.Prompts.Contracts/README.md)
and the rendering surfaces in [CanDoItAll.Prompts.UI](../../UI/CanDoItAll.Prompts.UI/README.md).
This module keeps the effect owners: `PromptGallerySearchSession`/`PromptGallerySearchHost`,
`PromptGalleryEditorSession`/`PromptGalleryItemEditorHost`, `PromptGalleryPickerDialog`,
`PromptGalleryPickerButton`, `PromptGalleryChatComposerButton` and `PromptGalleryPage`.
See [Prompt Gallery UI boundary](../../../docs/architecture/prompt-gallery-ui-boundary.md).

`PromptGalleryPage` owns the `/prompt-gallery` URL through `PromptGalleryUrlCodec` (see
[navigation state](../../../docs/architecture/navigation-state.md)): `promptId` is the editor
overlay, and `q`, `tags`, `kind`, `status`, `provider`, `model`, `favorites`, `archived`,
`chatModel=false` and the one-based `page` are the committed search. The page passes the
requested search to `PromptGallerySearchHost` (`Request`) and writes what the session commits
(`Committed`): typed text replaces once the debounce elapses, explicit filters, clear and
paging push, and a page beyond the last one is corrected with Replace. Edit pushes the editor
and Close or Back closes it; a new item stays a local draft until its first save replaces the
location with its identity. Prompt content never enters the URL.

## Related Docs

- Repository overview: `README.md` at the repo root
- Current architecture: `docs/architecture/overview.md`
