# Solution architecture and runtime responsibilities

This is a proposed design for the Windows implementation. Responsibility boundaries and safety outcomes matter more than exact names. The design should remain small enough to maintain inside CanDoItAll.

## 1. Projects inside the existing repository

Use separate projects in the existing repository and solution structure. A reasonable location is src/Installer; align with actual repository conventions. The following six projects are sufficient starting boundaries, not a demand to split every small implementation class.

| Proposed project | Responsibility | Dependency limits |
| --- | --- | --- |
| CanDoItAll.Installer.Core | Installation inventory, desired-state plan, capability rules, operation state machine, recovery decisions and typed outcomes | Plain net10.0. No MAUI, Windows registry, SQL provider, product startup or web server |
| CanDoItAll.Installer.Infrastructure | Verified artifact acquisition, safe extraction, durable operation store, subprocess adapters, PostgreSQL/Docker/component orchestration | Core; small reusable libraries. No ordinary product host startup |
| CanDoItAll.Installer.Windows | Windows user identity, ACLs, DPAPI protection, process/startup integration, native dependency and path handling | Core and narrow shared infrastructure; Windows target where required |
| CanDoItAll.Installer.Ui | Reusable Razor wizard, presentation state, localization resources, accessibility | Typed installer application boundary and small UI services; no direct migrations or shell execution |
| CanDoItAll.Installer.Desktop | Windows MAUI Blazor Hybrid host, native pickers, prerequisite error path and updater entry point | Ui, the chosen installer client and Windows shell integration |
| CanDoItAll.Installer.Cli | Self-contained launcher, status/plan/apply/resume, maintenance worker and recovery entry point | Core and relevant infrastructure/adapters; no dependency on MAUI/WebView2 |

Only introduce a separate Contracts project if it genuinely reduces dependency or protocol-version coupling. Similarly, a tiny Windows adapter can be folded into infrastructure initially if it remains explicitly isolated and the common build remains portable. Do not make one library per screen, table, dependency version or command.

Create an installer solution/build entry point, for example CanDoItAll.Installer.slnx, that includes these projects. Include portable projects in the normal solution where appropriate. Keep the Windows MAUI head out of Linux/server restore evaluation through a real solution projection or equivalent verified build boundary. This satisfies the user's separate-project requirement without making a server build require a GUI workload. Build=false alone is not reliable restore exclusion.

Tests belong in the repository's existing test structure. Avoid a new testing framework or per-bundle build configuration. Respect Debug/Release and the existing output-directory and concurrency rules.

### Product integration remains product-owned

Do not reference the complete CanDoItAll.Web project from the MAUI shell just to call a settings service. Add a narrow, versioned maintenance command surface at the existing product composition boundary. Reuse existing module services there.

A small product bridge project can be useful if that avoids a cyclic reference, but it must not duplicate workspace/provider/secret/agent business logic. The recovery executable must still inspect installation state and explain failures if the application payload or database is broken.

The previous tools/App/CanDoItAll.Manager is a development runner. It is not a suitable product recovery dependency. Reuse specific proven code only after identifying its proper owner; do not ship dotnet watch, Node.js or development MCP setup to ordinary users.

## 2. Runtime topology

The installer window is an ordinary user process. It renders trusted bundled Razor assets. The CLI worker is a separate process for operations that must survive closing the window. The main application remains its existing web host and opens in the system browser.

~~~mermaid
flowchart TD
    UI["MAUI wizard"] --> C["Installer application boundary"]
    CLI["CLI and recovery"] --> C
    C --> W["Durable operation worker"]
    W --> J["Installation journal"]
    W --> P["Versioned product maintenance bridge"]
    W --> D["Dependency drivers"]
    P --> O["Existing product owners"]
    D --> N["Native or owned Docker"]
    D --> E["External service checks"]
~~~

Use an authenticated, current-user local channel such as a restricted named pipe on Windows. The worker and UI exchange typed requests/results, operation IDs and structured progress. Version the protocol. Reject unrelated callers, unsupported versions, wrong installation IDs and stale plan revisions.

No long-lived HTTP setup service is needed to render a MAUI Blazor Hybrid wizard. If a test harness uses a web server, it is a test artifact with isolated adapters. Do not accidentally turn that harness into another production administration endpoint.

Never put database passwords, API keys, passphrases or recovery keys in command-line arguments, URLs, telemetry or installer logs. Use protected current-user channels and the product's secret owners. A temporary secret file, if unavoidable for a tool, requires restrictive ACLs, a bounded lifetime and failure cleanup. Do not invent a guarantee that deleting such a file securely erases SSD storage.

### Separate UI state, desired state and observed state

The wizard holds user intent and a resumable draft. Inventory comes from actual resources. A captured plan identifies the observed source state, chosen target, expected identities, capabilities and actions. The durable worker records what it actually did.

A changed provider, profile, artifact manifest or dependency identity invalidates the relevant part of a preview. Recompute or refuse; do not silently redirect a captured plan to a different database. Password placeholders never imply a valid stored credential.

Use typed outcomes such as Completed, Refused, Pending, RecoveryRequired and Unconfirmed. Do not collapse these into bool or catch-all Success. An unconfirmed owner mutation must be reconciled through that owner's result/evidence contract.

## 3. Installation layout and ownership

The exact names are adjustable. The important separation is between replaceable binaries, lifecycle metadata, authoritative data, checkpoints and disposable caches.

| Root/category | Contains | Lifecycle rule |
| --- | --- | --- |
| Shell installation | MAUI window, binary updater and launch entry | Owned by the selected Windows packager; never holds authoritative data |
| Managed application releases | Immutable published CanDoItAll versions and required template assets | Owned by lifecycle manager; switch a verified selection, retain bounded recovery versions |
| Managed dependency binaries | Exact PostgreSQL/IPFS tool/runtime generations | Independent of data roots; no in-place replacement of a running generation |
| Lifecycle state | Installation identity, resource inventory, pending operation, last-good selection, non-secret outcomes | Durable and readable by independent recovery; unknown newer version fails without rewriting |
| Product data | Canonical DB profiles, control plane, workspace/files, vault and key-ring material | Product owner authority; no deletion during ordinary binary uninstall |
| Dependency data | PostgreSQL cluster, optional node repository and NodeControl state | Dedicated native root or identified owned volumes, with separate ownership metadata |
| Checkpoints/backups | Complete scoped recovery units, validation metadata, encrypted exports when supported | Retention never removes the last required recovery point or current operation's checkpoint |
| Logs/cache | Bounded redacted diagnostics, downloaded payload cache, WebView2 profile | Disposable only when not referenced by an active operation; never the only recovery copy |

Use the repository's purpose-root and host-binding contracts. Default per-user locations may be under LocalApplicationData, but do not assume every existing profile lives there. A user-selected data path must be validated for the chosen component. A portable filesystem path is not proof that PostgreSQL, encryption or atomic publication works on a network share or removable filesystem.

Keep the legacy WebApp installation path intact until adoption has proven its identities and ownership. Offer relocation only as a separate planned operation; do not mix it into the first adopter.

The ordinary shortcut launches the managed installation through the verified launcher, not an arbitrary app executable with stale command-line credentials. Additional installations require distinct IDs, ports, roots and ownership records. Detect collisions instead of relying on names such as postgres or candoitall.

## 4. Product maintenance bridge

The following operations describe semantics, not a final CLI syntax:

| Operation | Must do | Must not do implicitly |
| --- | --- | --- |
| InspectExisting | Read the exact existing profile, schema/bindings and readiness with existing-only key access | Create keys/profile, select a fallback DB, run migrations, normalize templates |
| Migrate | Run explicitly planned application migrations under maintenance with captured expectations | Start normal background workers or switch to a different profile |
| ApplyOnboarding | Invoke existing workspace/provider/secret/agent/API owners with durable intent and replay semantics | Write owner JSON/SQL tables directly or treat every API POST as idempotent |
| Validate | Prove compatibility, representative data access and decryptability for a scoped candidate | Run agents, paid inference, schedules, imports or external-effect recovery |
| ActivateOrReactivate | Use existing dataset/namespace/maintenance/fencing owners | Reset guard state to silence a mismatch |
| ExportOrRestoreProtectedState | Use secret/key owners with explicit backup protection scope | Copy DPAPI ciphertext and call it portable without a new-account restore proof |

Normal Program startup currently calls database and provider initialization. Do not use that full startup path for inspection or validation. Add explicit managed-installation admission so the ordinary product does not bypass a pending migration or maintenance operation.

Keep the existing development/server startup contract unless a necessary shared change is deliberately tested. A server admin should not suddenly need the desktop supervisor to start an existing container deployment.

Use the selected application release's maintenance executable/schema contract, verify its identity and protocol, and understand which previous recovery tool can interpret a failed operation. Product validation may require a functioning candidate database; installation status/recovery diagnosis must not.

## 5. Dependency drivers and capabilities

A driver describes what is actually supported for one component/backend. Avoid a generic method named ReinstallEverything.

Suggested capability dimensions include inspect, create, start, stop, snapshot, restore, migrate, verify, remove-owned-resources and change-backend. Derive UI actions from these capabilities and the current state.

| Backend | Installer ownership | Expected behavior |
| --- | --- | --- |
| Native managed PostgreSQL | Exact cluster, dedicated binaries, credentials and process identity | Full supported lifecycle with checkpoints; loopback and non-superuser application role |
| Docker managed PostgreSQL | Selected local Linux engine, owned container/volume/network identities | Same data guarantees, exact image digest, explicit mount/version contract |
| External PostgreSQL | Connection/profile; app schema only when explicitly allowed | Check compatibility; never reinstall server, change global roles or delete shared storage |
| Native/Docker own-IPFS | Only verified CanDoItAll.IPFS artifacts and format transitions | Capabilities depend on upstream contract; preserve identity, keys, pins and NodeControl data |
| External IPFS | Endpoint/credentials and verified required API capabilities | Do not restart, upgrade or garbage-collect another owner's node |
| Disabled IPFS | No new node | Only valid if selected product behavior does not require it or existing referenced content |

Native/Docker are component-level choices, so mixed setups can be valid. Do not multiply the architecture into a separate installer for each combination. Keep persisted choice stable on repair; discovering Docker later is not permission to move an existing native database.

Backend migration is an explicit data-transfer operation with a checkpoint, compatibility validation and cutover. A first-version UI may refuse a not-yet-supported topology change with a clear explanation. It must never implement that change by initializing an empty replacement.

## 6. Shell updates versus product updates

Use one owner per replaceable directory. In this proposal Velopack owns the shell package; the lifecycle manager owns application/dependency generations and their selections.

A shell update can replace only shell-owned content. It must wait for or hand off a running worker according to a verified compatibility contract. The journal and at least one usable recovery executable/artifact remain outside disposable updater cache and cannot be removed while still needed.

Product updates use the durable lifecycle protocol. Never run database migration in a Velopack fast callback. Disable automatic shell application at startup until lifecycle safety is checked. A single larger signed release envelope can describe shell, app and dependency versions, but the two update responsibilities stay explicit.

Pin compatible versions in a verified manifest; do not independently advance PostgreSQL/IPFS to latest. Compatibility includes data schemas, required extensions, secret/key formats, journal/bridge protocol and installed template policy, not just HTTP endpoint availability.

## 7. Platform boundaries and later reuse

Prepare interfaces only at actual substitution boundaries: user paths/identity, credential protection, process lifetime, startup integration, local IPC, artifact trust, native dependency packaging and folder/browser UX.

Windows implements them now. macOS later supplies Keychain/encryption policy, launchd/user-process behavior, signed helpers, Mac Catalyst integration and notarized packaging. Linux can start with CLI adapters and administrator-managed dependencies. Unsupported capabilities return an explicit reason; no placeholder Success.

Another application should be able to copy the Core/Infrastructure/Ui/host pattern and substitute its product maintenance bridge and component policy. Keep CanDoItAll-specific provider/templates/database-profile logic in clearly named product integration code. Do not introduce an abstract product-description language, remote plugin loader, arbitrary custom scripts or a new repository to achieve hypothetical reuse.

## Sources and implementation references

See [repository evidence](../reference/10_repository_evidence.md), [source catalog](../reference/11_sources.md), [Windows distribution](03_windows_distribution.md), [lifecycle/recovery](04_lifecycle_recovery.md) and [onboarding owners](../product/06_onboarding_and_ownership.md). Existing owner names and startup behavior are source observations; the project split, IPC and layout above are architectural proposals.
