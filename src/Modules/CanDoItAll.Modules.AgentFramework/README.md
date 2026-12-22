# CanDoItAll.Modules.AgentFramework

## Purpose

Product module that exposes AgentFramework catalog, provider, governed execution, agent chat, Simple
Chats presentation, shared provider-usage analytics, and technical-agent bridge capabilities to the app
runtime.

The Agent catalog owns the retained-policy recovery entry point even when its Agent no
longer exists. `AgentDecisionPolicyRecoverySession` validates the current workspace
around bounded browser reads and rejects a changed selection. The existing editor
session looks up the original receipt; the recovery dialog never dispatches a new save.
Cancellation and retirement prevent late reads from opening another workspace's editor.

## Project Type

- SDK: `Microsoft.NET.Sdk.Razor`
- Target framework(s): `net11.0`
- Validation command:

```powershell
dotnet build src/Modules/CanDoItAll.Modules.AgentFramework/CanDoItAll.Modules.AgentFramework.csproj
```

## Dependencies

The authoritative project and package dependency list is in [CanDoItAll.Modules.AgentFramework.csproj](CanDoItAll.Modules.AgentFramework.csproj). This README focuses on the project's purpose, boundaries, and validation.

## Architecture Notes

Floating agent operations use an application-owned execution scope. Browser refresh
and circuit disposal detach the view without cancelling the accepted run. The scope
also retains transient context while approval or continuation is pending. The scoped
recovery service projects only the verified owner's current-profile executions into
Active chats and reconnects their existing activity streams. Reopening uses the saved
safe module route; normal route publication and canonical authority checks still apply.
See [execution lifetime](../../../docs/architecture/agent-chat-execution-lifetime.md)
for boundaries, retention and server-restart limits.

The Workflows dashboard opens at `/agents/workflows`. Its Workflows tab provides the
searchable catalog. Select a definition to review its status, tags, validation and
publication action. **Open editor** opens the selected workflow at
`/agents/workflows/{id}` in its own application tab. History and Analytics follow
that definition. The dashboard's Analytics action covers the entire catalog.

The step editor keeps its local graph and original version while another open
definition is active. The Inspector toolbar button releases its column for the graph.
Closing the application tab or reloading the browser ends the draft lifetime.
**New workflow** opens `/agents/workflows/new`. The first accepted save gives that
workspace its durable ID. Existing links with `workflowId`, `projectId`, `runId`
and the run-detail dialog still resolve through the corresponding ownership checks.

Workflow catalog list, search and lookup project the current head's metadata without
loading its graph JSON. Six provenance and external-identity columns are populated by
the same version append as the complete immutable definition. The pre-beta chain backfills existing rows before baseline adoption. The graph remains authoritative. Selected definition/version reads still load the complete document.

The native catalog page uses bounded search pages and an exact selected-ID metadata
lookup. Committed definition create/content/status/delete changes publish dataset-scoped
hints. Quiet catalog reads revalidate current Workflow read access and retain the open
canvas definition, original version, filters, paging and expanded groups. Read failure
keeps the previous catalog with an explicit warning. Notifications never grant write
authority or replace the conditional head check. A lost hint cannot admit a stale save.

Workflow definition saves and lifecycle commands require the original version for existing
heads. Preserved-ID import accepts an explicit original version; null is create-only
absence. Delete takes `WorkflowDefinitionDeleteRequest` with its original head version;
the API requires `expectedVersionId` and returns409 for missing, empty, stale or retired
observations. Native delete/save races use the existing head concurrency token and one
transaction, preserving the winning history. Deletion retains runtime runs and components.

The [complete Agent editor renderer](../../UI/CanDoItAll.AgentFramework.Editor.UI/README.md)
owns the form shell, all ten sections, Memory/root child rendering and small confirmations. `AgentDetailsDialog` retains
the single editor session and whole-agent commands, all authority and reconciliation,
Memory eligibility, root binding resolution, AvatarPicker integration, native capability-definition operations and shared-provider refresh. Refresh
publication is fenced by both editor origin and provider selection revision, including
A→B→A. Verification uses native proof receipts independently of whole-agent Save and retains
the unsaved draft. The [A2 record](../../../docs/architecture/agent-editor-completion-a2.md) documents the
selected boundary and validation; it does not declare every AgentFramework surface complete.

The [capability authoring renderer](../../UI/CanDoItAll.AgentFramework.CapabilityAuthoring.UI/README.md)
owns all wizard steps, details tabs, typed MCP/Skill/Tool fields, bounded upload, raw metadata
and setup-result presentation. Thin native dialogs retain setup effects, save fingerprints and
accepted identities; existing-agent assignment still saves the whole dirty agent draft.
Technical-team metadata, icon and member views use AgentFramework.UI. The catalog host and
coordinated owner retain exact-team/profile writes, membership preservation and postcommit
read recovery. Grouping grants no runtime or storage authority. See the
[CA1 record](../../../docs/architecture/agent-authoring-ui-ca1.md) for final independent and native proof.

The [AC1 boundary](../../../docs/architecture/agents-completion-ac1.md) adds the native
Agents shell, complete Usage detail family, runtime/log, context/close, attachment and
avatar renderers to the existing light UI. This module retains route/read/default-feed
orchestration, safe runtime projection, original dialog references, context leases,
durable approvals and cancellation. Usage queries retain their accepted UTC window and
opening profile/actor lifetime; a later read cannot publish into a successor view.
Voice and Floating Settings still use the canonical installation settings owner. Voice
playback and SimpleChat floating dialogs retire only their own activation. The
workflow settings value carries its original `UpdatedAtUtc` through reads and saves;
Voice retains that original through its form instead of authorizing an old form with a
new read. Native replacements use the existing timestamp column as an EF concurrency
token, with monotonic microsecond revisions and create-only absence. Native authoring
commits recheck a supplied UI admission after SQL and before transaction commit. Floating
chat has its own settings key and remains a separate authoring adoption checkpoint.
The
Simple Chat workspace composes the existing SimpleChats UI leaf's complete
Start/Rename/Archive forms while retaining authorization, revision pinning and persistence.
The
[current census](../../../docs/architecture/agents-renderer-census.csv) and
[asset closure](../../../docs/architecture/agents-renderer-assets.md) distinguish these
intentional adapters from renderers and retained unreachable public components.

This module owns product semantics for its bounded area. Keep business behavior here and expose it through typed services, Razor components, and module contracts. UI and transport adapters should call into these services instead of duplicating module logic.

The module adapts the generic activity/preparation contracts to the current database
profile:

- `AgentChatExecutionOrchestrator` admits an activity operation and returns its stream
  handle before awaiting context capture or execution.
- `CurrentProfileAgentExecutionActivityReader` authorizes database profile, generation,
  and organization workspace scope and cancels readers when that profile lifetime
  changes.
- `AgentChatPreparationPool` is circuit-scoped metadata preparation for active agent
  definitions only.
- `AgentExecutionPreparationCache` is scoped immutable execution preparation.
- `CanonicalProviderRuntimeProfileSnapshotService` is a singleton immutable provider
  projection fenced by database profile identity/generation and persistent provider
  concurrency revisions.

Provider database rows remain canonical. Save/delete commit observers update the
runtime projection after commit; a projection failure faults the snapshot explicitly
without hiding or reversing the canonical commit. Use-time revision probes either
confirm the immutable lease, refresh the changed provider, or fail closed.

Resolved secret values are not stored in the provider snapshot or preparation cache.
They are prepared for one execution dispatch, checked against the provider
configuration fingerprint, and cleared on scope disposal. Live MAF runtimes remain
per execution.

Execution source authority is composed from the registered
`IAgentExecutionSourceAuthorityProvider` implementations. Product-specific providers belong to their
owning Projects, Workbench, and Processes modules; this module supplies the registry and canonical
resolver, not hard-coded knowledge of those products. Persisted authority restoration and approval
continuation fail closed on malformed or mismatched authority, and on missing authority when the run
proves governed context admission. Detached or legacy runs without that evidence remain explicitly
ungoverned. Tool-policy evaluation returns the exact effective invocation context, and that same context
is used by the runtime tool provider.

Runtime-owned child-process leases are cleaned only through an effective workspace/profile scope. The
cleanup boundary re-reads durable terminal execution state and does not release leases for running or
waiting-on-tool executions.

The separate `CanDoItAll.AgentFramework.Llm.Conversations` library remains an opt-in ordinary LLM
conversation foundation and is not globally registered. The Simple Chats product composes it behind
profile-generation fencing, PostgreSQL persistence, retention, leases, and durable operations. This
module hosts the Simple Chats workspace, floating-shell contribution, Prompt Gallery composer action,
and usage projection; it does not route those conversations through agent execution. Web owns the
separate authorized HTTP/OpenAPI adapter.

## Agent decision tool

Enable a decision model on a provider, then open **Agents → Decisions** and select
one provider, model and protocol. The agent keeps its primary chat model.
**Runtime → Allow tool use** is also required. External targets require explicit
consent to transmit the text and question. Changing the target clears that consent.
Select **Disabled** to revoke access. The tool is disabled on existing agents.

`decision_evaluate` takes `prompt` and `question`. It returns the probability of
yes, a boolean with threshold 0.5, an operation ID and any reported charge.
The agent cannot override the route. The saved configuration pins the endpoint.
An unavailable provider or changed route stops the call. The tool requests
approval by default, masks both arguments in approval metadata and checks the
decision firewall when configured. A provider might still bill a call that
fails after dispatch. An uncertain result should be reviewed before retrying.

`AgentDecisionToolTests` uses an isolated agent catalog and a controlled decision
port. To exercise actual inference, select `AgentDecisionToolLiveTests` with
`CANDOITALL_RUN_LIVE_PROVIDER_TESTS=1` and set either
`CANDOITALL_LIVE_OLLAMA_DECISION_MODEL` or `CANDOITALL_LIVE_OPENAI_DECISION_MODEL`.
The OpenAI check needs `OPENAI_API_KEY`. It defaults to the native decision
protocol. For a general model with structured output, set
`CANDOITALL_LIVE_OPENAI_DECISION_PROTOCOL=StructuredChat`. Each enabled check
submits one positive and one negative synthetic example.

## Project-access deletion persistence

AgentProjectAccessDbContext maps only the existing project-access revocation record.
The complete model remains the sole schema and migration authority. Runtime factories
bind to the immutable canonical database profile. Preparation opens an explicit
enlisted owner context, saves the durable revocation in Projects' transaction, and
returns only the project/recovery identity. Postcommit recovery, status updates, and
history use ordinary independent owner contexts.

Recovery is keyed by project lifetime. Existing recovery IDs, status values and claim
fields are retained. Legacy records keep null profile/lifetime metadata and their
filtered unique ProjectId index; new records have a unique (ProjectId, ProjectLifetimeId)
index and paired profile/lifetime metadata. The canonical migration owns these additions. AttemptCount is also the durable claim generation: eligible claims compare
and increment the observed value, and renewal/completion/failure require that exact
generation, Processing status, and a live lease. Each transition locks its exact row
in a short owner transaction, then its conditional UPDATE samples PostgreSQL
clock_timestamp() once after the lock wait. UpdatedAtUtc renews ownership while LastAttemptAtUtc preserves attempt start. Fresh
Processing recoveries expose retry availability instead of apparent completion.
Failure persistence is bounded; ownership loss cancels workspace processing and cannot
rewrite a successor's recovery state.

Revocation matches the captured profile/project/lifetime inside the existing
cross-process catalog mutation. AllowedProjectIds remains the compatible projection;
allowedProjectLifetimes records exact bindings and normal metadata writes retain them
for selected IDs. Old cleanup cannot remove another bound lifetime. Legacy unbound
grants retain their explicit cleanup behavior. These guarantees require the grant
writer cutover before all bare-ID authority is fenced: durable creation reservations,
bootstrap binding, editor/import admission, runtime access enforcement and explicit
profile transfer/purge remain required dependent work. No external exactly-once claim
is made. All participating workers must use generation-aware finalization;
older binaries still use the legacy unguarded updates.

## Related Docs

- Repository overview: `README.md` at the repo root
- Current architecture: `docs/architecture/overview.md`
- Agent execution activity and runtime snapshots: `docs/architecture/internal-communication.md`
- Reusable floating agent chats: `docs/architecture/internal-communication.md`
- Simple Chats product and API: `docs/llm-chats-api.md`
- Simple Chats integration ownership: `docs/architecture/llm-chats-boundary-and-handoffs.md`


Workflow persistence uses the explicit seventeen-record `WorkflowDbContext`: definition
versions and heads, components/settings, runs/events/artifacts/checkpoints, request and
response recovery, launch/executor claims, usage facts, backend checkpoint sessions and
payloads, and retained Structure output manifests. The canonical pooled factory binds
to the immutable database profile. The historical floating-chat settings key remains in
the shared Workflow settings table and uses this same owner factory.

The runtime model excludes Prompt Gallery entities while retaining the component
reference columns and both lookup indexes. The complete canonical migration model
retains both physical Prompt foreign keys. Definition-head `VersionId` concurrency is
separate from automatic GUID stamps on request boundaries and response operations;
request/operation versions and lease epochs retain their existing explicit protocols.
History projection, usage append and resume commit keep explicit owner/History
transaction enlistment. Ordinary factories remain independent. This cutover does not
move schema/migration authority, change saved payloads, or complete target-profile
transfer, producer authority or project lifetime admission.

The `AgentHistoryDbContext` owns history locators and private account conversations.
An assigned conversation is scoped to its hosting instance, active profile, account
and agent. The browser service rechecks the project lifetime and attachment version
before displaying or updating the thread. These private rows are separate from the
transferable provider history index. Provider history transfer locks both tables
in the owner model and copies only the locators. No legacy sessions acquire an owner.
Project transfer refuses a source or target containing project-linked private
conversations because the transfer cannot preserve their account and instance
bindings. Conversations without a project stay in place and do not block transfer.

Publication keeps
locator and History index changes in the same existing database transaction; file
acknowledgement remains after that commit. Project scope existence and GUID cursor
reads use the Projects-owned `ProjectIdentityQueryService`, with an explicit enlisted
method for publication and independent methods for normal reads.

Orphan reconciliation retains one fixed, parameterized PostgreSQL read joining the
owned locator table to the Project identity column. This read-only reporting dependency
keeps the missing-project predicate before ordering and the batch limit, in the same
statement and isolation level as before. It maps and tracks only owned locator rows;
the runtime model cannot construct, track or write a Project. The canonical migration
model remains the sole mapping/schema authority. Locator scope, evidence identity,
source version, tombstones and historical missing-project behavior are unchanged;
this path does not infer or grant a current Project lifetime.

Governed Process Workflow tools use the active background journal's approved proposal
as their admission identity. The owner validates the exact Workflow selection and
proposal before creating the run and Started event under the actual Process claim
and source fence. A saved proposal retains one child Workflow; a distinct proposal
is an intentional new launch. Receipt reconciliation and cached-result disclosure
read that exact child and require current original-source read access without
starting it again. Direct mapped Process Workflow assignments retain their separate
outcome-only contract.

Process-tool origins and independent saved output authorities have explicit versioned
JSON markers. Older binaries must reject these records; unchanged SQL columns do not
make a binary rollback safe. Existing interactive and legacy null-field serialization
remains unchanged. Legacy Process claims without saved project authority can launch a
plain Workflow, while Structure effects require original saved project authority.

Direct mapped Process Workflow launches have a separate versioned
`process-dispatch-assignment-v1` origin. Its immutable receipt binds the original
Process root/run/step, dispatch claim, prepared assignment fingerprint, outcome
contract, selected Workflow/version and canonical input. Claim renewal does not create
a second business intent. The Workflow owner checks vacancy by the exact projected
Process run/assignment pair under the coordinated Process fence and Serializable
transaction, then saves the run and Started event together. Save, transition and
resume updates cannot strip this receipt or historical mapped-origin evidence.

The nullable assignment projection and its pair index are migration-owned. Historical
`process-assignment` JSON remains readable and is factually projected without adding
authority; it blocks replacement admission for the same assignment. New mapped
admissions require the real Process dispatch policy. Older binaries cannot read the
new origin discriminator, and downgrade must retain or refuse all such evidence,
including pending launch-idempotency records and usage/completion history.
