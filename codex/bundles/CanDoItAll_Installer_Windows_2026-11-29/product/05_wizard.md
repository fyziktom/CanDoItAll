# Installer and first-run wizard

## 1. Product objective

A normal user should reach a working local application with a small number of understandable choices. Advanced users can select Native, Docker or External for each dependency and configure providers, templates and access deliberately.

Do not force the first installation to configure every feature. Installation completion, optional AI readiness and optional IPFS readiness are separate states. A user who chooses Configure later for AI still has a successful installation.

One wizard can expose new-install, adopt, repair/reinstall, modify, update, backup and restore modes. Reuse the same underlying operations in CLI. Existing installations show their current choices and data first; they do not return to a blank first-run form.

## 2. Two levels of choice

The recommended path selects a private native PostgreSQL instance, a validated local data location, loopback application access and optional starter definitions. IPFS is optional and defaults off until the user chooses a supported feature/purpose that needs it. The initial pack recommendations should be small and visible.

Advanced sections expose dependency backends, external connections, locations, ports, API access and maintenance policy. They do not alter the minimum data-safety rules.

Use progressive disclosure. A user choosing External PostgreSQL does not see native archive/service settings. An already working provider does not require retyping its key. A skipped optional component has a clear later-setup action. Keep the Review screen concrete enough to know what will be created, changed, downloaded and retained.

## 3. Screen and operation map

The table defines capabilities, not a mandatory count or ordering of screens. Combine related steps if it improves the experience.

| Area | Recommended experience | Advanced or maintenance experience | Owner and safety rule |
| --- | --- | --- | --- |
| Welcome / detected installation | New install or continue the detected setup | Select exact existing installation; adopt, update, repair, restore | Inventory is read-only; no empty replacement when existing data/keys are missing |
| Instance and data | Friendly instance name, default locations, local URL and available space | Custom roots and ports, multiple instance distinction, current-user startup | Separate binary/data/backup roots; validate actual component/filesystem constraints |
| PostgreSQL | Dedicated native managed cluster and generated private credentials | Local Docker engine or external PostgreSQL; show supported version/schema | Ownership determines available operations; external connection is not server ownership |
| Optional IPFS | Explain purpose and allow Skip | Own native/Docker node or external endpoint; show tested capabilities | Own CanDoItAll.IPFS, not Kubo; preserve peer identity and passphrase; no hidden GC |
| Workspace basics | Name and relevant existing defaults | Output format, currency/currency culture when supported | Save through workspace owner and captured concurrency expectation |
| Providers and models | Configure a supported provider or Configure later | Multiple profiles, local endpoint, proxy/TLS fields only where supported | Driver registry and provider/secret owners; no arbitrary plaintext installer settings |
| Agents and teams | Visible recommended packs with preview | Select individual supported packs/items, dependencies and model bindings | Persistent selection policy before first catalog read; preserve edits and history |
| Access and integrations | Current Windows user/local-only | Existing API accounts/tokens/scopes where requested | API authentication is not full browser UI login; no automatic LAN exposure |
| Runtime preferences | Start when Windows user signs in; open app now/later | Existing safe automation/policy choices; limited optional integrations | Do not install development tools or enable autonomous external effects implicitly |
| Updates and backups | Explain update review and recovery checkpoint; choose backup destination | Channel, check/download schedule, retention, encrypted export when proven | No forced major dependency upgrade; local checkpoint and portable export distinguished |
| Review and install | Plain-language changes, downloads, versions, locations and maintenance window | Show conflicts, unavailable capabilities and actions to resolve them | Plan has exact identities and revision; changed state invalidates relevant intent |
| Progress / recovery | Named stages and useful status | Logs without secrets, resume, safe cancel, restore/recovery guidance | Worker survives UI closure; ambiguous result is retained, not replayed blindly |
| Finish | Open verified local URL and show completed/deferred setup | Launch maintenance, backup, diagnostics or provider setup later | No claim of paid-inference, IPFS or portable-restore success without evidence |

## 4. Provider setup details

Populate provider types and capability fields from the actual registered product drivers. Avoid a static vendor/model list that ages independently of the application. The current repository owners and routes are mapped in 06_onboarding_and_ownership.md.

For each selected provider:

1. Collect a friendly name and driver-supported endpoint/auth options.
2. Save sensitive material with the existing vault/credential owner and retain its stable reference.
3. Offer model discovery where supported; otherwise allow a valid manually specified model and show its verification status.
4. Select the workspace default through the Workspace owner, not a new installer-only flag.
5. Distinguish configuration validity, network reachability, authentication, model existence and successful inference.

Connection checks may use remote APIs but must not silently perform billable generation, download a large local model or modify an Ollama model. A clearly labelled optional Test response action can perform inference after the user intentionally selects it; show possible provider charges. Do not describe every health endpoint as a free operation without checking its actual behavior.

A local endpoint may be configured even if it is temporarily unavailable, but the finish screen must show the unresolved state. A missing model is not the same as a broken installation. Do not install Ollama, a GPU stack or programming tools automatically in this delivery. Link to supported next steps when relevant.

Do not log secrets on failed HTTP calls. Do not copy provider keys into the setup journal, report archive, screenshot or example configuration. Re-entering the wizard preserves existing secrets and does not rotate credentials on repair.

## 5. Agent/team templates and starter content

The setup should let users see what each pack adds, its version/source, required providers/model capabilities, tools, optional dependencies and whether it includes schedules. Select a small useful starter set; do not assume every user wants development, business, research and visual automation teams.

The current repository has an agent-template pack with grouped teams. Selection must be real: today's first-load seed and normalization can create the entire pack again. Implement a persistent import/seed policy before the first catalog read and make normal startup respect it.

Distinguish:

- Required internal runtime definitions and reserved identities.
- Optional starter agent/team definitions.
- Demonstration sessions, metrics, memories and execution history.

A fresh normal installation must not look as if agents have already performed example work. Do not import demo execution history by default. During adoption, never delete records merely because they resemble historical demo data.

A selection plan includes dependency closure, stable definition identity and provenance. Shared capabilities are imported once. Missing required tooling/provider configuration is shown as Pending configuration; importing a template does not run it.

For repeat runs and pack updates, preserve edited instructions, names, selected models, team membership, user deletions and all real history. Use provenance/baseline comparison and explicit conflict outcomes. Avoid silently replacing a team wholesale. The existing replace-exact-version package import replaces history too and is not an acceptable general starter-pack updater.

Built-in assets still need to ship with the product, even when only selected items are activated. Turning off global template copying for a tiny installer project must not accidentally remove templates needed by the actual application.

The model may choose the simplest suitable owner-level implementation, but not a checkbox that only filters a preview. Test decline, restart, repair, update, user-edit and user-delete scenarios.

## 6. Users and security: describe the actual product

Three concepts must remain separate:

| Concept | Meaning in this delivery |
| --- | --- |
| Windows user | Identity under which local processes, DPAPI and files operate |
| CanDoItAll workspace/person records | Product data and preferences, not automatically a login identity |
| API administrator/users/tokens | Existing API authentication and access-management features with their actual scopes |

Default to a local-only installation under the current Windows user. Bind the application, database and node administration interfaces to the required loopback addresses. Do not add firewall rules or expose them to the LAN as part of the recommended path.

Per-user installation binds process ownership, files, credentials and installer IPC to the chosen Windows SID. The existing loopback product web UI remains a trusted local surface: loopback binding does not authenticate that Windows user and does not isolate the UI from other local accounts. Do not claim otherwise or silently introduce a full UI authentication redesign in this delivery.

API setup is advanced and optional. Reuse existing password hashing, token/signing-key and capability owners. Preserve IDs, password hashes, signing keys, registry state and tokens on reinstall. Do not make the configured API admin an implicit business superuser.

The current API login does not secure every SSR/Blazor route. The wizard must not promise “the whole application is password protected” after toggling JWT. Do not expose an all-interface listener as a shortcut to multi-user support. A full networked UI authentication system is separate product work, not a hidden prerequisite of this Windows installer.

Where API login requires secure transport, use the product's supported transport. Do not silently enable a development-only loopback-HTTP exception. If the secure API-account path is not available in the selected configuration, show it as deferred/unavailable with a precise reason.

## 7. Defaults, localization and automation

Use a normal localized wizard structure from the start, with English technical identifiers and localizable display strings. Czech and English are useful initial resources; follow existing product conventions where practical. The user's source-code comment rule remains English.

Do not confuse currency-format culture with UI language. Only persist settings that have real owners and observable effects. Similarly, the existing decision-data policy budget is not a hard financial spending limit; do not add a money-budget control unless the product can actually enforce it.

Template import must leave automation, schedules and external-effectful execution inactive unless the user explicitly selects an already supported activation action. Avoid granting broad filesystem or tool access merely because a development pack was imported. Surface supported permissions through their owners.

Launch-at-sign-in is optional per user. Closing the browser does not necessarily stop the host; closing the wizard does not silently terminate a maintenance worker. Provide a clear Stop/maintenance action and readable background status. Avoid introducing a permanent elevated Windows service as the default desktop operating model.

## 8. Backup and update UX

Explain backup protection without making a generic “backup succeeded” claim:

- A verified local recovery checkpoint protects the scoped operation, normally under the same Windows identity and key providers.
- A portable encrypted export is suitable for another machine/account only after the secret/key recovery contract and a real cross-identity restore have been proven.
- A backup stored on the same failing disk is not an independent disaster-recovery copy.

Offer a meaningful backup destination, available-space check and retention policy. Do not overwrite an existing export without explicit selection. Show which profiles, files, vault/key material and IPFS data are included or excluded. A partial backup must be called partial.

Updates may check and download in the background, but stateful migration waits for a controlled maintenance boundary. A downloaded update is not installed merely because the UI opened. Dependency major changes show their specific supported route and longer maintenance expectations.

Before a manual restore, show checkpoint date, affected profiles and the cutoff after which current changes will be replaced. Preserve the current recoverable state before applying an older one. Do not automatically restore old data after the user has resumed work.

## 9. Resumable interaction and accessibility

Persist only the safe portions of drafts; store sensitive inputs through protected references or request re-entry. A draft is not proof that an action completed.

A reopened wizard first checks pending operations and offers reconnection/recovery. It never creates a second installation because the first window disappeared. Use the same operation identity for replay and reconcile uncertain owner outcomes.

Provide keyboard navigation, focus/error summary behavior, accessible labels, readable contrast and usable progress at supported display scaling. Avoid color-only status. Use actual artifact sizes and component phases when available instead of a fake precise time estimate.

The final screen distinguishes Ready, Ready with optional setup pending, Recovery required and Failed before changes. It links to useful diagnostics and maintenance actions and opens only the verified local application URL.

## 10. Focused proof

Cover the recommended native path, advanced backend selection, configure-later provider path, selected/declined packs surviving restart, edit-preserving maintenance, unchanged API users/keys on reinstall, and UI exit/reconnect during a real worker operation.

Use component tests for form/plan behavior, a small web harness where useful, and actual Windows MAUI/WebView2/package smoke. Do not call a screenshot of a mock wizard an end-to-end installer test.

For exact owners, API mutation semantics, source permalinks and affected tests, read [06_onboarding_and_ownership.md](06_onboarding_and_ownership.md). For restoration semantics, read [04_lifecycle_recovery.md](../architecture/04_lifecycle_recovery.md).
