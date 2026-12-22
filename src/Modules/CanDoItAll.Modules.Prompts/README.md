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

PromptsDbContext maps the library, private test suites, experiments and change history. The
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

## Groups and change history

**Groups** organizes the active library by source, tag or phase. The database computes totals
and returns ten groups or ten members at a time. A prompt may belong to several tags.
Selecting a status reopens Gallery search. Selecting a group narrows the overview to
its members. Editors can inspect that item’s history in the editor or use the **Change history**
tab (`/prompt-gallery?tab=history`) to review changes across prompts. To inspect one private suite,
open **Change history** in its editor.

The additive migration `20261221142039_AddPromptChangeHistory` creates `Prompts_Changes`.
Each recorded change commits with its source write. History includes the UTC time,
target, action, version, actor type and identity when available. The prompt digest covers
the draft text. The suite digest covers the entire serialized draft, including the key.
No credential, prompt body or answer text is copied into the audit table. Earlier events
cannot be attributed retroactively. The history is application-managed and shares the
database's trust boundary. It does not protect against a database administrator.

Authenticated callers can page results by `offset` in groups of 25. Gallery history at
`GET /api/prompt-gallery/history` accepts an optional `promptId` and requires Gallery read
and write access. Suite history at `GET /api/prompt-gallery/test-suites/{suiteId}/history`
requires read access and is restricted to the current owner.

## Private test suites

**Experiments & results** (`/prompt-gallery?tab=experiments`) lists private suites. Choose a
published version to inspect its saved results or plan a new run. Opening the list or viewing
results does not submit requests to a model.

Select **Private test cases** (`/prompt-gallery?tab=test-cases`) to start with a blank draft, copy the 24
Czech and English examples or try the 600 provisional safety cases. Neither
template writes data on startup. Edit one case at a time, optionally pin a published
full prompt, add alternative answers and select how to compare text. Save the
draft before publishing. Publishing freezes a version for the current owner.
It grants no new access. **Check response** scores a transient sample. A published
version also shows how many samples were checked and scored and how many matched
forbidden alternatives. Switching versions or leaving the editor clears samples.

Use **Case and source** to declare the source, license, language, family, partition
and positive weight. Group translations and paraphrases under the same family.
The writer rejects a family or an identical prompt and file crossing a partition
boundary. It cannot identify unlabelled paraphrases. The provisional benchmark
uses 360 training, 120 calibration and 120 test cases. Ambiguous examples have
no reference answer. Independent human validation remains outstanding.

One UTF-8 text file, PNG or JPEG is supported per case. Each file is limited to
1 MiB, the total to 3 MiB and image dimensions to 16 megapixels. File bytes
and the SHA-256 digest belong to the frozen publication. The writer checks
text encoding or image headers, framing and dimensions. It does not decode
images or scan files for malware. File names and local paths are omitted.

In a published version open **Test models or responses**. Test cases are
preselected. Compare the full suite with the selection and review duplicates.
To grade offline, paste one response per line using the original case number
followed by a vertical bar or tab and the response. The report separates missing and
unscored cases. Select an outcome to review its cases. Responses and results last only
for the current offline run. Pasting and grading call no providers.

Export a publication as text JSON. The inputs option omits the answer key. Including
keys requires an explicit choice. **Training only with keys** excludes calibration
and test cases. Review the package before importing a new unsaved copy. Schema 2
includes file bytes and case metadata. Schema 1 remains readable. The size limit
is 8 MiB and the suite limit is 1000 cases. The checksum
detects accidental changes and provides no proof of authorship. The package contains
no local prompt links, owner, change history or run results.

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

### Private model experiments

Choose **Model experiments** to reopen recent runs or plan a new one. Compare
one to four ordinary chat, predicate and local detector configurations on the same publication.
Each candidate receives the prompt and its file, with optional chat instructions
or a required decision question. Text files are appended after two newlines.
Images require a compatible route. The server does not send keys, annotations
or provenance. A safety policy applicable to experiments may inspect or reject
the input. Avoid sending private samples to unapproved providers.

**Pattern**, **Similarity** and **Classifier** run locally without a provider
profile. These text-only methods use the same experiment permissions and
firewall policy as model calls. The latter two use the built-in training
partition. A local score is a risk estimate between zero and one. It is stored
separately from provider probabilities and can be rescored at a new threshold.
No tokens are attributed to these methods, and their direct provider cost is
zero. Additional configured firewall checks are a separate operation.

The optional [Semantic adapter](../../Integration/CanDoItAll.PromptSemantics/README.md)
is also available as a detector in the firewall. The base host has no direct
driver reference. A lost adapter makes a matching enforced rule deny requests
until the administrator explicitly changes the policy or restores the adapter.

Model experiments use the following routes below
`/api/prompt-gallery/test-suites/experiments`. Reads require access to the
caller's private suites. Mutations require Gallery write permission. Listing
targets, planning and dispatch additionally require model execution permission.

| Operation | Behavior |
|---|---|
| GET `/targets` | List enabled profile, model and protocol combinations with their configuration fingerprints. |
| POST collection | Plan up to 1000 positions using selected case IDs, 1–10 repetitions and 1–4 concurrent calls. Saves the plan without inference. |
| GET collection | Supply `suiteId` and `version` to list the 25 most recent private runs for a publication. |
| GET `/{runId}` | Read outcomes and scores. An optional `threshold` previews different binary decisions without changing stored responses or contacting a provider. |
| POST `/advance` | Confirm up to 16 managed calls or 128 local positions. Confirm a remote batch in full. Poll a submitted batch with confirmTransferAndCost false. |
| POST `/{runId}/cancel` | Cancel queued positions or request remote cancellation. Poll until terminal. Sent calls may still be billed. |
| POST `/review` | Submit operation ID, run ID, position revision, grade and reason. A null grade restores automatic evaluation. |

The service stores the plan and position IDs before dispatch. A concurrency
token prevents duplicate claims. No automatic replay occurs after an interrupted
call. An ordinary in-flight position older than 35 minutes appears as uncertain until a
final result is known. After disconnection or a restart read the saved report
before deciding whether to release more queued positions. **Run all pending**
advances in bounded steps while the workspace remains open.

A plan may select Managed (0), LocalBatch (1) or OpenAiBatch (2). Local batches
share work for identical texts and use the detector-specific implementation.
[OpenAI Batch](../../MAF/Common/CanDoItAll.AgentFramework.Llm.ProviderRuntime/remote-batches.md)
requires one eligible direct text chat target, no files, and a USD cap. A batch is
uploaded before submission. Checkpoints preserve the private provider handles.
An uncertain submission blocks replay. Terminal results are persisted by operation
ID before remote file cleanup. Advance again if cleanup is pending.

The optional budgetUsd is a limit for one experiment. Planning reserves each
eligible call at the frozen maximum. Bounded chat uses the full context window
as the input ceiling and a maxOutputTokens limit of 16–4096. Unknown prices
prevent admission under a cap. Missing usage after dispatch keeps the unknown
amount reserved. The limit excludes independent firewall calls, taxes, currency
conversion and other runs. It assumes the documented provider schedule. Use
provider-side spending controls in addition to these limits.

An attempt may store up to 8192 characters of response text. Treat the database
and its backups as sensitive. Manual reviews preserve the original response,
actor identity when available, time, rationale and revision. A matched forbidden
answer retains priority. Weighted scores exclude ungraded positions. The
difference from candidate one uses only pairs with both grades. A missing price
or outcome makes a total unknown. Binary counts depend on a unique correct
yes/no label and exclude unresolved responses from rate denominators. The
Wilson intervals are descriptive when repetitions or families are correlated.

## Prompt firewall

Manage access rules, simulation, enforcement and policy history in **Settings → Prompt firewall**
(`/settings?tab=prompt-firewall`). Prompt Gallery remains the source of versioned prompt text.

The application supplies the trusted input channel and verified scope IDs. An initial
profile has no active rules. Publication requires a verified publisher, the current
revision and an audit reason. The administrator
can simulate the draft, compare recent checks and copy an earlier revision before
publication. Model rules select an explicit local decision binding and optionally
pin a published full-prompt version. Editing that prompt leaves the pinned version
unchanged.

### Temporary HTTP administration

HTTP management starts closed. The **Prompt firewall** API group requires JWT authorization
even on loopback. Without JWT the routes are absent. The general `api` grant, gallery
permissions and the account management switch cannot open this group.

1. In **Settings → Prompt firewall**, choose **Open for 15 minutes** on the server to configure.
   Use the configured administrator session or grant a registered machine token only
   `api.prompt-firewall.manage`. Use a short lifetime and a separate credential per agent.
2. Confirm `promptFirewallManagementEnabled` and `promptFirewallManagementUntilUtc` at
   `GET /api/access/status`. Read the current policy at `GET /api/prompt-firewall`.
3. Simulate the complete draft and a synthetic input with `POST /api/prompt-firewall/simulate`.
   Simulation evaluates matching rules even for disabled drafts and may call a model. It
   saves neither a revision nor inspection history. Publish the reviewed draft with
   `POST /api/prompt-firewall`. Read it back and reconcile conflicts before retrying.
4. **Close now** on each server. Confirm closure in status and HTTP 403 for a valid
   administrator session. Revoke delegated tokens separately to prevent use in a future
   window. Published rules continue to run. The window also covers reads of `/history`
   and `/observations` and reads and training under `/classifiers`.

The window belongs to one running host. For unattended setup configure
`Api__PromptFirewallManagement__EnabledUntilUtc` with a UTC timestamp ending in `Z`
at most one hour after startup. Remove the setting after setup. Restarting with a
still-future deadline reopens access until that deadline. No HTTP operation can open
the window.

The independent inference route `POST /api/decisions` requires model execution permission. Its default
is local execution. See the [validation record](../../../docs/architecture/decision-models-prompt-firewall/10-decisions-validation.md)
for channel coverage, the cold-start budget, evidence retention boundaries and
the limitations of the starter corpus.

## Projection and mutation boundaries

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
