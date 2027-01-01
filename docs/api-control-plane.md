# API Control Plane

The web-hosted HTTP API is the supported external automation boundary for CanDoItAll. Request and response schemas come from the running OpenAPI document; this page records the durable route families and operating rules.

## Start And Discover

The following discovery addresses apply to the personal host. Shared workspaces expose a
separate [private conversation API and protected contract](private-conversation-api.md)
for explicitly authorized user sessions.

From the repository root:

```powershell
dotnet run --project src/App/CanDoItAll.Web/CanDoItAll.Web.csproj
```

The default development profile listens on `http://localhost:5032`.

| Endpoint | Purpose |
| --- | --- |
| `GET /_dev/runtime` | Local runtime readiness and diagnostics. |
| `GET /api/access/status` | API enablement and authorization status. This endpoint is anonymous. |
| `GET /openapi/v1.json` | OpenAPI document when `Api:OpenApiEnabled` is enabled. |
| `GET /swagger/v1/swagger.json` | Swagger-compatible alias for the same document. |

The OpenAPI documents and Swagger UI are available without a token when enabled, including
when API authorization is enabled. `Api:SwaggerUiEnabled=false` disables the interactive
page; `Api:OpenApiEnabled=false` disables both the documents and the page.

When user authentication is enabled, the Swagger route redirects HTTP requests to the
configured HTTPS port, even when host-wide HTTPS redirection is disabled. In a container,
set `ASPNETCORE_HTTPS_PORT` to the published HTTPS port, which may differ from Kestrel's
internal listening port. The HTTPS listener or trusted TLS proxy must already be configured;
the redirect setting does not create one. Without a resolvable HTTPS port, ASP.NET Core logs
a warning and leaves documentation reachable over HTTP. Direct API requests still follow
HTTPS enforcement and the explicit direct-loopback exception; they are not redirected.

To call protected operations from Swagger, open `/swagger` on the host's HTTPS address,
select **Authorize**, and paste a JWT into **Bearer** without the `Bearer ` prefix. Swagger
adds the authorization header to protected operations when you use **Try it out**.
Obtain a session token from `POST /api/access/login` when user authentication is enabled,
or use a scoped token issued by an administrator. The API still validates the token and
the scopes required by each operation. **Logout** in the authorization dialog clears the
token from Swagger; use `POST /api/access/logout` to revoke a user session.

The operation, parameter and schema descriptions in that document come from the C# XML documentation
of the route handlers and serialized types, with explicit endpoint metadata and `Description` attributes for the new access and process-authoring contracts; [HTTP API documentation](architecture/api-documentation.md)
describes that pipeline, its authoring conventions and the coverage gates.

## Access Configuration

Defaults are defined in [`appsettings.json`](../src/App/CanDoItAll.Web/appsettings.json) and the typed [API options](../src/Modules/CanDoItAll.Modules.Workspace/ApiAccess/ApiAccess.cs). See [API users and deployment access](api-user-access.md) for the configuration truth table, administrator hash helper, account lifecycle, transport and proxy setup.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Api:Enabled` | `true` | Maps the main `/api` route families. |
| `Api:OpenApiEnabled` | `true` | Serves the OpenAPI documents anonymously; disabling it also disables Swagger UI. |
| `Api:SwaggerUiEnabled` | `true` | Serves the interactive `/swagger` page anonymously when OpenAPI is enabled. |
| `Api:Authorization:Enabled` | `false` | Requires bearer authorization for the API groups when enabled. |
| `Api:Authorization:Issuer` | `CanDoItAll.Api` | JWT issuer. |
| `Api:Authorization:Audience` | `CanDoItAll.Api` | JWT audience. |
| `Api:Authorization:SigningKey` | empty | HS256 key; at least 32 UTF-8 bytes when authorization is enabled. |
| `Api:Authorization:DefaultTokenLifetimeMinutes` | `480` | Default issued-token lifetime. |
| `Api:Authorization:MaxTokenLifetimeMinutes` | `1440` | Maximum issued-token lifetime. |

The Project Structure API is mapped separately from `Api:Enabled`, but it applies the same authorization switch. The development default of open access is not suitable for a remotely reachable deployment. Keep signing keys and bearer tokens out of tracked files and logs.

When authorization is enabled on an interactive host profile, an anonymous Blazor
circuit receives narrowly scoped local-operator access for in-process FileTools and
Simple Chats only when both the original and effective connection addresses are
loopback. This circuit identity is not installed in `HttpContext.User` and never
authenticates HTTP API or authorized-file routes; those boundaries still require a
valid bearer token.

HTTP account and token administration, including `/api/access/tokens`, is absent unless
`Api:AccessManagement:Enabled` is true. It requires a registered configured-administrator
session; neither broad `api` nor old `api.tokens.issue` is sufficient.
`Api:UserAuthentication:Enabled` independently enables login/me/logout and requires secure
JWT configuration. Both new switches default to false. Memory-provider routes accept the existing umbrella `api`
scope or the narrower `api.memory-providers.read`, `api.memory-providers.write`, and
`api.memory-providers.query` scopes for their respective operations.
Workflow HITL response submission and operation-status reads require the exact
`api.workflows.respond` scope; the broad `api` scope does not authorize this boundary.

## Agent decision policy recovery

`GET /api/agents/{agentId}/decision-data-policy` returns the original workspace and
catalog expectation. Revisions and profile generations are decimal strings. Submit
that expectation, a new operation ID and a complete policy override envelope to the
corresponding `PUT`. A conflict needs explicit comparison; an uncertain response must
not be retried automatically.

`POST /api/agents/{agentId}/decision-data-policy/lookup` accepts that complete original
submission under current Agent read permission. It returns the historical accepted
snapshot and time when retained evidence matches. This is a read-only operation; it
does not invoke PUT or compare against the current policy. A new active generation
of the same profile/scope may look up an old receipt, but cannot dispatch the old write.
An absent or expired receipt returns `NotObserved`, not proof of no effect. Conflicting
intent, changed context and unavailable storage have distinct outcomes. All bodies are
bounded to 8 KiB; responses disable caching and omit private failure details.

The file owner commits policy and receipt together, retains receipts for 30 days and
refuses policy writes at 1,024 unexpired receipts per catalog. Ordinary Agent/catalog
updates and deletion preserve this history. Deploy updated file writers together under
maintenance exclusion; mixed old/new catalog writers are unsupported.

The native policy dialog retains the original submission in the current browser before
dispatch. After reopening, Check retained save uses historical lookup without resending.
Historical acceptance preserves later draft edits and requires an explicit current read
and reconciliation before another save. An unsent Prepared record can be discarded;
a dispatched unresolved record remains blocked. See [native recovery proof and limits](../codex/bundles/concurrent-mutations/validation/2026-10-19-agent-policy-native-recovery.md).

## Shared definitions

Enable API authorization on the publisher and grant each catalog's read scope separately.
Each agent, Simple Chat and workflow editor has two independent settings under **Sharing**.
**Available through the API** governs ordinary API discovery, definition reads and new
operations. Turning it off takes effect for authorized clients as well. Existing
admitted operations keep their status and recovery paths. **Share as a template**
publishes the eligible definition through the scoped read-only endpoints below.
Withdrawing publication removes the template from discovery and direct template reads.
Existing definitions retain their previous API availability and publication on upgrade.

| Method | Route | Result |
| --- | --- | --- |
| GET | `/api/shared-agent-templates/v1/templates` | Selectable summaries with public publisher identity and catalog revision |
| GET | `/api/shared-agent-templates/v1/templates/{id}` | Definition, inline skill content and local capability requirements |
| GET | `/api/shared-agent-templates/v1/templates/{id}/avatar` | Embedded raster for the listed revision |
| GET | `/api/shared-simple-chats/v1/templates` | Published Simple Chat summaries and revision identities |
| GET | `/api/shared-simple-chats/v1/templates/{id}` | Instructions, tags, avatar, output format and portable model settings |
| GET | `/api/shared-simple-chats/v1/templates/{id}/avatar` | Embedded raster for the listed revision |
| GET | `/api/shared-workflows/v1/templates` | Published workflow summaries and graph revisions |
| GET | `/api/shared-workflows/v1/templates/{id}` | Portable graph, inputs, component definitions and model requirements |

The respective scopes are `api.shared-agent-templates.read`, `api.shared-simple-chats.read`
and `api.shared-workflows.read`. A model hint may contain a public routing ID for a
published provider. The consumer resolves it against providers it imported from that
publisher, then creates a draft with its own configuration. For the operator steps,
see [remote instance connections and shared definitions](architecture/remote-instance-connections.md).

## Shared providers and history

The five [shared-provider operations](shared-providers.md#http-surface) expose a
versioned catalog and a bounded OpenAI-compatible inference subset. With authorization
enabled, catalog/model reads accept `api.shared-providers.catalog.read` or the existing
`api` umbrella; inference accepts `api.shared-providers.invoke` or `api`.
The operation schema documents the supported properties, nested shapes and limits.
Source/import/publication administration remains an in-process application/UI boundary.

Request history metadata, content and management use separate exact authorities:
`api.provider-history.read`, `api.provider-history.content.read` and
`api.provider-history.manage`. These are not general history HTTP routes.
[Request history](provider-request-history.md) describes caller identity, canonical
ownership, Light/Detailed privacy and retention. Opaque correlation references do not
grant access.

## Project Structure Live Updates

The Structure canvas opens **Structure updates** when another editor session commits a
node or relationship change. Own-session changes stay quiet. **Updates** reopens the
window, **Refresh structure** reads the current graph without document navigation, and
choosing an item refreshes and selects its surviving changed nodes. Deleted or moved
nodes are reported explicitly. Notifications preserve open editor drafts; an active
composer retains its normal modal interaction boundary. A successful refresh removes
the update rows it covers; updates received during that read remain pending. A failed
refresh keeps its rows available for retry.

External clients use the same bounded notification feed:

| Command | Behavior |
| --- | --- |
| `GET /api/project-structure/projects/{projectId}/changes` | Poll changes belonging to this exact project in the active database profile. Omit `after` for an empty initial page with a current cursor; `take` defaults to 100 and accepts 1–100. |
| `GET /api/project-structure/projects/{projectId}/changes/stream` | Follow changes with SSE; `Last-Event-ID` or `after` resumes from a previous cursor. |

The JSON response carries `cursor`, `changes`, and `requiresRefresh`. Encode `after` as
the cursor's `streamId` GUID without hyphens, a colon, and its decimal `sequence`, for
example `0123456789abcdef0123456789abcdef:42`. Save the returned cursor after processing
the entire page. SSE uses the same token as its `id`; conflicting header/query cursors
and malformed or repeated cursors return 400. Unknown projects return 404. Both routes
use the existing Project Structure API authorization policy and require no write lease.

SSE events are `project.structure.ready`, `project.structure.changed`,
`project.structure.gap`, and `stream.heartbeat`, all carrying the polling response.
The initial ready event can contain replayed changes. Idle heartbeats recheck the
profile every 15 seconds; a profile switch emits a gap and closes the connection.
Both transports expose node keys, labels, change kinds, editor session or execution identities,
actor labels, and UTC timestamps. Change kinds are JSON integers: Created=0,
Updated=1, Deleted=2, RelationshipChanged=3.

Agent node commits use this feed. Project-scoped process lifecycle and step progress
publish hints for the run node after projection, using the run's current project
lifetime. The floating chat can refresh its own changes in place when Structure has
no active editor or write. Other changes appear in Structure updates.

The feed retains the latest 512 committed batches in one Web process. View-state saves
and projection reads do not publish notifications. It is a refresh feed rather than a
durable audit history: restart, expired replay, or a future cursor sets
`requiresRefresh`; refresh the authoritative structure and continue from the new cursor.
For a hierarchy, monitor each relevant project; the Blazor observer monitors all loaded
project admissions. Separate Web processes have separate feeds.

## Current Route Families

The canonical family registration is in [`ApiEndpointRouteBuilderExtensions.cs`](../src/App/CanDoItAll.Web/Api/ApiEndpointRouteBuilderExtensions.cs); Project Structure is registered from [`Program.cs`](../src/App/CanDoItAll.Web/Program.cs).

| Base path | Responsibility | Source |
| --- | --- | --- |
| `/api/access` | API status and token issue. | [`ApiEndpointRouteBuilderExtensions.cs`](../src/App/CanDoItAll.Web/Api/ApiEndpointRouteBuilderExtensions.cs) |
| `/api/projects` | Project records, [stable external identity](project-external-identity.md), access items, hierarchy, subproject relationships, and durable deletion-cleanup recovery. | [`ProjectsApi.cs`](../src/App/CanDoItAll.Web/Api/ProjectsApi.cs) |
| `/api/project-structure` | Structure reads and focused mutations, node copy, tasks, process/workflow node operations, assets, imports, leases, deletion-cleanup readback, knowledge, and analytics. | [`ProjectStructureAgentApi.cs`](../src/App/CanDoItAll.Web/ProjectStructureAgentApi.cs) |
| `/api/agents` | Agent, provider, capability, memory, chat, execution, per-proposal approval, artifact, receipt, checkpoint, log, aggregate usage, metric, and runtime-snapshot operations. `GET /usage` provides bounded Agent/Chat usage with rolling periods; see [its contract and rollout](architecture/agents-overview-usage-window.md#public-api). | [`AgentsApi.cs`](../src/App/CanDoItAll.Web/Api/AgentsApi.cs) |
| `/api/agents/voice` | Bounded audio transcription and speech synthesis using workspace settings; requires execute authority. See [voice input, errors and cancellation](agent-voice-api.md). | [`AgentVoiceApi.cs`](../src/App/CanDoItAll.Web/Api/AgentVoiceApi.cs) |
| `/api/agent-recruiting` | Candidate interviews, attempts, human reviews, interview history, and readiness. | [`AgentRecruitingApi.cs`](../src/App/CanDoItAll.Web/Api/AgentRecruitingApi.cs) |
| `/api/prompt-gallery` | Prompt Gallery search, artifacts, versions, review, and application. | [`PromptGalleryApi.cs`](../src/App/CanDoItAll.Web/Api/PromptGalleryApi.cs) |
| `/api/workflows` | Workflow settings, templates and draft creation, definitions, versions, runs, external requests, evidence, and analytics. | [`WorkflowsApi.cs`](../src/App/CanDoItAll.Web/Api/WorkflowsApi.cs) |
| `/api/processes` | Process launch, dispatch, operator actions, live projections, durable run records, graphs, and analytics. | [`ProcessesApi.cs`](../src/App/CanDoItAll.Web/Api/ProcessesApi.cs) |
| `/api/memory-providers` | Experimental provider profiles, context queries, and owned operation status. | [`MemoryProvidersApi.cs`](../src/App/CanDoItAll.Web/Api/MemoryProvidersApi.cs) |
| `/api/plugins` | Plugin catalog, configuration, and runtime operations. | [`PluginsApi.cs`](../src/App/CanDoItAll.Web/Api/PluginsApi.cs) |
| `/api/crm-hr` | CRM, workforce, recruiting, capacity, and relationship operations. | [`CrmHrApi.cs`](../src/App/CanDoItAll.Web/Api/CrmHrApi.cs) |
| `/api/llm-chats` | Simple Chat definition catalog, lifecycle, provider/model options, and conversation creation. | [`LlmChatDefinitionEndpoints.cs`](../src/App/CanDoItAll.Web/Api/LlmChatDefinitionEndpoints.cs) |
| `/api/llm-conversations` | Conversation paging, transcript reads, rename/archive, turn admission, and explicit recovery. | [`LlmChatConversationEndpoints.cs`](../src/App/CanDoItAll.Web/Api/LlmChatConversationEndpoints.cs) |
| `/api/llm-chat-operations` | Durable turn status, replayable SSE, cancellation, and evidence-based reconciliation. | [`LlmChatOperationsApi.cs`](../src/App/CanDoItAll.Web/Api/LlmChatOperationsApi.cs) |
| `/api/settings/workspace` | Workspace business defaults with separate read/write capabilities. | [`WorkspaceSettingsApi.cs`](../src/App/CanDoItAll.Web/Api/WorkspaceSettingsApi.cs) |
| `/api/runtime` | Host capability and bounded operation-readiness snapshots; `api.runtime.read` or compatible broad `api` is required when API authorization is enabled. | [`RuntimeEndpoints.cs`](../src/App/CanDoItAll.Web/RuntimeEndpoints.cs) |

Use OpenAPI for exact methods and schemas. Do not copy a complete generated endpoint inventory into maintained documentation.

## Workflow Human-In-The-Loop Responses

Read the current request from `GET /api/workflows/runs/{runId}/pending-requests` or the
run-detail projection before submitting a response. Each pending item includes its identity,
kind, node, version, state, a bounded/redacted `prompt`, and a `responseContract`. The
contract contains schema identity/version, maximum response bytes, and a parsed `schema`
when its validated schema is within the public projection bound; `schemaAvailable` is false
when the schema is deliberately omitted. Clients must not derive presentation from artifact
file-name conventions. The allowlist never returns the request's prior-node `context`, raw
`RequestJson`, authorization policy, executor arguments, or checkpoint material.

Submit a response to the existing command route with one `Idempotency-Key` header and a
typed JSON body:

```json
{
  "expectedRequestVersion": 3,
  "response": {
    "approved": true,
    "message": "Reviewed and approved."
  }
}
```

The route is `POST /api/workflows/external-requests/{requestId}/response`. The `response`
member is a JSON value, not a JSON string containing encoded JSON. The server rejects
unknown body members, ambiguous duplicate properties, invalid or over-limit JSON, and
missing, repeated, empty, or over-limit idempotency keys before workflow mutation.

Read a previously accepted attempt at
`GET /api/workflows/external-response-operations/{operationId}`. Both routes apply the
same authenticated actor, current database profile, persisted workspace scope, and
response-capability checks. They return allowlisted status projections; raw request and
response JSON, event payloads, checkpoint references and hashes, artifact storage paths,
protected keys, leases, and internal authorization material are never part of the HTTP
contract. A disabled global API-authentication switch does not manufacture an anonymous
workflow-response actor: anonymous submission still receives `401` from the application
boundary.

Completed, waiting-again, and denied outcomes return `200`; active resumption returns
`202`. Invalid input returns `400`, authentication and authorization failures return
`401`/`403`, missing resources return `404`, stale or conflicting attempts return `409`,
cancelled or superseded attempts return `410`, incompatible durable state returns `422`,
retryable infrastructure failures return `503`, and unclassified terminal failures use a
redacted `500`. The workflow response boundary never uses `502`.

## Process Contract

`GET /api/processes/contract` returns the current process route contract. The source-backed routes are:

| Method | Route | Use |
| --- | --- | --- |
| `GET` | `/api/processes/contract` | Discover the route contract. |
| `GET` | `/api/processes/definitions` | Search current global definition catalog projections. |
| `GET` | `/api/processes/definitions/{definitionKey}` | Read the definition overview. |
| `GET` | `/api/processes/definitions/{definitionKey}/roles` | Read role and staffing projections. |
| `GET` | `/api/processes/definitions/{definitionKey}/steps` | Read step contracts and bindings. |
| `POST` | `/api/processes/launch/check` | Validate launch readiness without creating a run. |
| `POST` | `/api/processes/launch` | Accept a prepared launch and optionally queue its durable run. |
| `GET` | `/api/processes/launch/{admissionId}` | Observe the original preparation, accepted run and delivery state without executing it. |
| `POST` | `/api/processes/runs/{runId}/dispatch` | Execute ready steps within the request until none is ready or the run is blocked, cancel-requested or finished (at most 200 passes). |
| `POST` | `/api/processes/runs/{runId}/cancel` | Request cancellation. |
| `POST` | `/api/processes/runs/{runId}/steps/{stepInstanceId}/rework` | Request focused step rework. |
| `GET` | `/api/processes/live` | Read live run projections. |
| `GET` | `/api/processes/runs` | Search durable run records. |
| `GET` | `/api/processes/runs/analytics` | Aggregate durable run records. |
| `GET` | `/api/processes/runs/{runId}` | Read the live/detail projection. |
| `GET` | `/api/processes/runs/{runId}/summary` | Read durable facts and the bounded narrative summary. |
| `GET` | `/api/processes/runs/{runId}/graph` | Read a paged run graph. |
| `GET` | `/api/processes/runs/{runId}/history` | Read timeline history. |
| `GET` | `/api/processes/events/stream` | Subscribe to bounded all-run lifecycle signals. |
| `GET` | `/api/processes/runs/{runId}/events/stream` | Subscribe to bounded exact-run lifecycle signals. |

`launch/check` persists a reviewable preparation but does not create or dispatch a run. Retain its `callerIntentId` and returned admission identity for the subsequent launch and retry. The optional `callerIntentId` and `preparedAdmissionId` fields reuse the original plan and source; changed input conflicts. Callers omitting these identities retain intentional-repeat behavior and cannot safely infer whether an unacknowledged call created a run. `launch` persists the run when readiness permits; `execute: false` prevents immediate queueing but still accepts the run. Its `observation` distinguishes acceptance, continuation and Structure delivery. See the [operator runbook](process-agent-operator-runbook.md) for recovery and configuration.

The live list's `windowMinutes` limits finished runs. Active runs and runs needing attention remain eligible regardless of age, subject to `take`. Timeline history keeps its requested time range. The Live Processes UI also pins an explicitly selected run outside the recent list or its size limit, while enforcing its project lifetime. A launch URL shows the selected run's current status; `processStarted=1` is only a pending projection hint.

## Agent Approval And Usage Contract

Approval continuation accepts an additive `decisions` array whose entries contain `approvalId` and
`approved`. New clients should read the run's current approvals immediately before posting and send
exactly one decision for each pending approval. The server rejects duplicate, unknown, missing, or stale
decision sets with `agents.approval-decision-mismatch`. The required legacy `approved` field remains a
backward-compatible uniform decision when `decisions` is absent or empty.

Agent execution detail uses transport-owned response DTOs rather than exposing persisted runtime
records. Its `usageTotals` object reports observation counts, known/unknown usage counts, token and tool
call totals, known/unknown cost counts, and known cost. Raw internal provider-usage observation enums are
not an HTTP contract. After continuation or execution, read back run detail and evidence; do not treat a
successful transport response as proof that restored authority or tool policy remained valid.

## Experimental Memory Provider API

The provider API is a thin adapter over provider-neutral Memory application services.
It does not expose provider-native administration or persistence.

- List, read, and save provider profiles through `/api/memory-providers`.
- For replacement, copy the `configurationRevision` from the profile read into `expectedRevision` on `PUT /api/memory-providers/{providerId}`. A stale or missing revision on an existing profile returns HTTP 409. Omit the revision when creating a profile.
- Dispatch context queries to one explicitly selected provider.
- Read operation status only through the original API caller's ownership scope.
- Use OpenAPI for the exact methods and request/response contracts.

The main host has no `/api/cognitive-memory` route family. Native Cognitive Memory
remains unpublished work in progress in its standalone repository and can be used only
through the explicitly configured native-remote provider adapter.

See [Memory providers](memory-providers/README.md) for the current boundary.

## Plugin grants and connections

Grant and connection reads return a `concurrencyToken`. Send it as `expectedConcurrencyToken` when replacing a grant with `PUT /api/plugins/{pluginId}/grants` or an existing connection with `POST /api/plugins/{pluginId}/connections`. An absent grant or connection can be created without a token. HTTP 409 means the original state changed. Read and review the current values before submitting another write.

## HTTP APIs Versus Runtime Tools

An HTTP route is not automatically available as an in-agent tool. Runtime tools are attached through MAF built-ins, capability descriptors, MCP/A2A integrations, provider-native tools, or one of the registered `IAgentRuntimeToolProvider` implementations. The current first-party providers cover Memory, Project Structure, Image Generation, Workflow, Prompt Gallery, Prompts Curator, Workflow Curator, Capability Curator, HR, and Scheduler.

Attachment remains subject to execution purpose, agent permissions, assigned capabilities, project/process scope, and invocation policy. See [Agent runtime tool surface](agent-runtime-tool-surface.md).

For supported durably admitted Agent runs, `POST /api/agents/execution-runs/{executionRunId}/recover` resumes the original run and provider segment under current authority. It does not start a replacement conversation or issue a new business intent. Pending approvals use the existing pending-approvals endpoint. `POST /api/agents/execution-runs/{executionRunId}/reconcile-cancellation` only reads approved owner receipts and retains confirmed effects; a missing receipt remains uncertain while an earlier owner transaction could still commit. Both requests accept an optional `activityOperationId` and expose the activity operation header. When HTTP authorization is enabled, both require the general `api` scope. Reconciliation projects effect identity and uncertainty without exposing the internal receipt protocol. See the [HR definition adapter contract](../src/Integration/CanDoItAll.Agents.SimpleChats/README.md) for recovery limits.

## Operator Skills

Reusable `candoitall-api-*` skills are maintained in the canonical [CanDoItAll.SharedInfo skill source](https://github.com/fyziktom/CanDoItAll.SharedInfo/tree/main/codex/skills). No product-repository source copy is maintained.

For every mutation:

1. Inspect OpenAPI for the exact request type.
2. Make the smallest focused call.
3. Read back the affected resource, run record, artifact, or receipt.
4. Treat a transport success without durable readback as incomplete evidence.

## Validation

For documentation-only changes:

```powershell
git diff --check
```

For API behavior changes, add focused route and application-service tests, then use the stable repository gate in [Testing](testing.md).

## Capability verification and recovery

`POST /api/agents/{agentId}/capabilities/{capabilityId}/verify` retains its successful `ApiAck` response. Invalid agent, capability, attachment, or required provider identity returns HTTP 400 with `outcome: Rejected`. Infrastructure unavailable before diagnostic dispatch returns HTTP 409 with `outcome: InfrastructureUnavailable`; other non-completed outcomes also return 409. Typed failure responses include the target identities, available proof receipt identity/time, and `automaticReplaySafe: false`. They contain no internal exception detail. Do not automatically retry this diagnostic POST.

Agent `UpdatedAtUtc` is the concurrency revision of accepted configuration writes. Saves, provisioning, archiving and verification publication advance it past the previous value even when the wall clock repeats or moves backwards; a catalog change that binds project access lifetimes stamps the current time instead, so compare revisions for equality, not order. Keep sending the authoritative expected revision from the latest read when updating an agent: a verification advances it, so read `GET /api/agents/{agentId}` again afterwards. The proof itself is read from the agent's `capabilities` entry in `GET /api/agents`. Proof `LastVerifiedAtUtc` retains the actual observation time independently of that revision.

The capabilities workspace keeps unresolved operations within the circuit. Retained assignment submissions and proof receipts use canonical reads for recovery, without replaying a write or diagnostic. If a diagnostic returns no correlatable receipt, explicit acknowledgement releases only the circuit block and does not prove rollback. Unknown Curator creation likewise requires inspecting managed chats and acknowledging uncertainty; it neither deletes a chat nor launches another. A subsequent diagnostic or launch is a new explicit user action. Recovery is not durable across a new circuit or process restart.
