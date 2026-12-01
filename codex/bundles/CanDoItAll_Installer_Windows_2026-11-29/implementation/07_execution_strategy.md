# Implementation strategy for Codex

## 1. Working contract

Work autonomously through the authorized implementation on the user's existing installer branch. This bundle is one coherent brief. It does not require a new bundle, approval, checkpoint document or full test run after each internal stage.

Use normal engineering judgment to refine project names, implementation order and UI grouping. Retain the safety and product outcomes. Keep one concise final implementation note with material decisions, evidence and real remaining blockers. Do not create a parallel project-management system.

Read the actual checkout's AGENTS.md, applicable nested instructions, .github/copilot-instructions.md and referenced shared standards. Existing rules still govern protected resources, static checks and output directories. The user's instruction is specific: affected tests locally and the final full pipeline in GitHub CI.

## 2. Establish the actual starting point once

Inspect worktree changes and existing local/remote branches before switching. Use installer; do not reset/recreate it from the research SHA or switch implementation to main/development. If it is absent locally and remotely, report the precise branch/base issue rather than inventing the user's branch.

Compare the relevant audited paths with the selected branch. Reuse unchanged findings and update only differences. Verify SDK, solution layout, sibling dependency pins, test entry points and CI triggers from that checkout.

Current source mode expects CanDoItAll.Components and CanDoItAll.FileTools siblings in the established layout. Obtain the expected revisions using the repository's normal process. Do not update their packages or rewrite common build targets just to silence a missing dependency.

Identify an isolated Windows test instance before mutation. Do not use the user's ordinary app on port 5032, daily PostgreSQL databases, development Docker volumes or installed MCP tools as fixtures.

## 3. Build through useful vertical outcomes

The sequence below manages dependency risk. It is not a series of approval gates. Continue into later outcomes as soon as dependencies are clear.

### Outcome A: working published shell and independent CLI

Create the small project structure and a Windows MAUI Blazor Hybrid shell. Prove the actual unpackaged self-contained publish, bundled Razor assets, WebView2 prerequisite behavior and early Velopack startup integration.

The CLI can inspect an absent installation and return a typed plan without a database or GUI. Define the journal and local client/worker boundary. Preserve the normal Linux/product build entry point.

This early published smoke resolves the toolchain risk before implementing many screens. Do not spend the entire task producing an attractive UI backed by fake services.

### Outcome B: usable native install and safe adoption

Implement exact resource ownership, plan/apply/reconcile and a native PostgreSQL driver using the current scripts' proven choices. Install prebuilt application payloads; the customer does not build source.

Integrate explicit product initialization and a non-mutating maintenance inspection path. Before the first product catalog read, establish the minimal persistent pending/selected/skipped starter-content policy and the no-demo-history policy for new installations. Outcome D completes the UI and richer import behavior; it must not have to undo an earlier uncontrolled seed. Adopt existing script-created installations under the correct Windows identity, preserving manifests, engine choice, credentials, profile IDs, dataset bindings and real data roots.

The launcher starts only owned resources and refuses pending/unknown state. Repair/reinstall preserve authoritative data. Test this path from actual published artifacts.

### Outcome C: checkpoint, update and recovery

Implement complete scoped checkpoint inventory, durable publication, product migration mode, data/secret validation and safe release selection.

A supported update either completes coherently or recovers before writers resume. Include a process-kill/restart case; in-memory exception tests do not prove crash recovery. Respect Unconfirmed outcomes and the post-WritesEnabled rollback limit.

Handle a supported PostgreSQL same-major update and the bounded major-transition route relevant to the product's adopted installations. Unknown upgrade edges refuse before mutation. Do not silently claim generic migration support.

Recovery must still work after GUI or shell-updater failure. Keep the journal and required recovery artifacts outside replaceable shell/cache-only roots.

### Outcome D: complete useful wizard/onboarding

Wire real provider/workspace/secret owners, optional setup and meaningful readiness. Implement selective starter definitions and preserve-edits provenance at the actual seed/import owner before presenting selection controls as complete.

Offer optional API access with its truthful scope. Do not widen scope to a new networked UI authentication system.

Make repeat execution and uncertain outcomes safe. The UI can disconnect and reconnect to a worker. A real product limitation is clearly exposed and does not block unrelated completed setup.

### Outcome E: advanced dependency modes and maintenance

Add managed Docker and external PostgreSQL paths using the same operation core. Keep Docker engine/context, container, volume and mount identities explicit. Refuse unsupported backend switches rather than losing data.

Integrate optional own-IPFS only to the capability level supported by pinned artifacts and upstream contracts. Use the dedicated IPFS handoff for unsafe migration gaps. Complete normal Windows setup when IPFS is skipped.

Implement backup/restore, normal uninstall with data retention and deliberate data-deletion semantics. A portable export must prove secret/key portability or remain visibly unavailable; do not label same-account recovery as cross-machine backup.

### Outcome F: release candidate and final CI

Build reproducible Windows release artifacts, verify the published package and diagnostics/redaction, and close focused test gaps. Run the mandatory static closure.

Push the completed implementation to installer and execute the final full GitHub CI against its exact head. Current CI requires explicit dispatch with platform-scope=full for this branch. Inspect required job results and produced artifact identities.

Fix real failures and rerun the relevant checks, then ensure the final configured gate is green for the final head. Do not substitute a full local suite or a green run for an older commit.

A public release/merge is not required by this task. If production signing or a release feed is unavailable, produce an honest unsigned/internal candidate plus reproducible signing/publishing inputs; never manufacture credentials or a successful public distribution claim.

## 4. Parallel work that helps

Independent boundaries can be delegated: Windows host/publishing, portable lifecycle core, product onboarding owner changes, documentation and focused tests. Define file ownership and integration contracts first.

Avoid running shared-output builds concurrently; follow repository rules. Stateful tests need isolated ports, data, containers and leases. One agent should own changes to shared project/solution/build files at a time.

Review joins where bugs are costly: core-to-product bridge, profile/activation identity, secret export, seed policy before first read, and update selection after crash. A short focused review is useful; a new approval document for every class is not.

## 5. Adapt without widening the mission

Resolve routine choices directly. Material deviations should explain the changed assumption and how the user outcomes remain satisfied. Examples include choosing a simpler authenticated local protocol, combining a tiny library, or adjusting a supported PostgreSQL transition to match actual published payloads.

Do not spend the task implementing macOS packaging, Linux GUI, a generic installer DSL, new provider ecosystems, comprehensive SSO or automatic installation of developer tools. Keep the extension seams real and document the later work briefly.

Do not weaken existing ownership/security checks to make a demo pass. If an external artifact, missing source branch, unavailable credential or unsafe upstream migration prevents one capability, state the narrow blocker and continue the safe independent work.

Only CanDoItAll is the implementation repository here. Changes in CanDoItAll.IPFS or other siblings require authorization for that repository/branch; prepare a precise handoff rather than silently editing their main branches.

## 6. Practical completion report

Report in Czech, with English source-code comments. Include:

- What a Windows user can actually do and the produced artifact location.
- Projects/boundaries added and any material change from the proposal.
- Native, Docker, external, adoption, template/provider and recovery evidence.
- Backup portability and unsupported capability limitations.
- Focused tests and mandatory static outcomes.
- Exact installer head SHA and final GitHub CI run URL/conclusions.
- Signing/publication status and bounded remaining work.

No fixed prose length, screenshot count, test count or intermediate dossier is required. Keep evidence sufficient to assess the real result.
