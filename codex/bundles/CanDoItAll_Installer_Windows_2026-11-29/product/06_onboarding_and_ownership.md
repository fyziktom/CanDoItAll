# First-run wizard: source audit and implementation contract

## 1. Scope and evidence

This document is an implementation input for the Windows installer and first-run experience. It does not prescribe a second application architecture or a new authorization system. The installer owns installation lifecycle; existing product owners continue to own providers, credentials, workspace defaults, agents, teams, and access accounts. Linux and macOS are extension seams in this delivery, not implemented or claimed desktop targets.

Source inspection was read-only. No database, application instance, container, test suite, or external account was changed. Source behavior below is verified by inspection, not by executing the application. New contracts described as proposed do not exist at the audited commit.

### Audited references

| Reference | Observed value |
| --- | --- |
| Repository | `fyziktom/CanDoItAll` |
| Main | `643489e293ae249f6f1e7f6eebc3316a02fda9b0`, merge commit dated 2026-11-28 |
| Development | `5dc4aad779153d97fef87abab928dd9d3a338eb4`, commit dated 2026-11-27 |
| Requested implementation branch | `installer`; GitHub branch lookup returned 404 at inspection |
| Agent pack | `candoitall-agent-template-pack`, version and seed version `2026-11-agent-template-teams-v74` |
| Templates in that pack | `delivery-platform`, `dotnet-delivery`, `javascript-delivery`, `business-and-research`, `visual-automation-templates` |

The missing remote branch does not establish that a local branch is missing. The implementation agent must inspect the supplied checkout and revalidate source identities before editing. Do not silently substitute a different base, create a branch from guessed history, or treat these SHAs as the future implementation head.

Read current `AGENTS.md`, `.github/copilot-instructions.md`, `docs/testing.md`, and `.github/workflows/ci.yml` in the implementation checkout. The inspected instructions require owner boundaries, typed writes, preservation of concurrency preconditions, standard Debug/Release outputs, and protection of the ordinary instance on port 5032. Older bundle files were inspected only for structure. Their historical pilot approval stops, custom configurations, counts, and broad test commands are not instructions for this delivery.

## 2. Architectural placement

Use a thin, resumable wizard over typed installation and product-configuration operations. It must remain usable when PostgreSQL or the application cannot start. A browser or desktop renderer must not become the authority for filesystem changes, upgrades, service control, database restore, or secret persistence.

Separate two operations with separate completion state:

1. **Install or recover the local instance:** binaries, managed dependencies, protected configuration, data identity, application readiness, and recovery evidence.
2. **Configure how the person wants to use it:** providers, optional templates, workspace defaults, and optional API accounts/integrations.

The first operation may succeed while the person skips an AI provider or starter templates. Represent that as an installed application with optional setup pending. Do not undo a healthy installation because the person has no API key, no local model, or an unavailable optional provider.

Product integration should use a narrowly scoped application adapter or an owned provisioning command hosted with the appropriate product services. The lifecycle core should not reference the complete Blazor application or write SQL/JSON representations of provider, agent, or account records itself. If HTTP is used, use a real authenticated, bounded setup channel. Loopback access alone does not grant HTTP administrator authority in the existing product. Do not enable `Development` or use `/_dev` endpoints to provision a shipping installation.

The setup channel must be bound to this installation, this OS owner, the reviewed dataset/profile, and the specific setup operation. Do not add an unrestricted command-execution endpoint, permanently open setup administrator, URL-carried bearer token, or wildcard browser-origin policy. Reuse the platform control channel specified by the lifecycle architecture.

## 3. Wizard steps and owner mapping

The normal path should have a small number of pages, with advanced details expandable. Exact labels may evolve; the data ownership and behavior below are required.

| Step | User decision | Existing owner or contract to reuse | Required behavior |
| --- | --- | --- | --- |
| Existing installation | New instance, repair/reinstall, restore, or update an identified instance | Installation manifest and lifecycle manager from the main design; product profile inspection through Infrastructure | Existing data, secrets, IDs, choices, and pack ownership are retained. No automatic creation of a replacement empty dataset. |
| Location and components | Data location; PostgreSQL managed native/Docker/external; optional IPFS mode | Managed dependency drivers plus `IDatabaseProfileService`, `DatabaseProfileWorkspaceService`, current host-bound path contracts | Keep dependency lifecycle ownership separate from the logical product database profile. Test connection is not permission to create/migrate an external database. |
| Workspace | Name, output format, currency and currency-format culture | `WorkspaceService`, `WorkspaceSettingsWriter`, `WorkspaceSettingsValues` | Save against the original dataset/head expectation. Keep unrelated existing defaults. |
| AI connection | Configure a supported cloud provider, connect a local endpoint, reuse existing profile, or configure later | `IProviderAdministrationService` / `IProviderRuntimeAdministrationService`, canonical provider registry, `SecretService` | Validate saved configuration; show endpoint/model readiness separately. Do not rewrite profiles from installer JSON. |
| Starter content | Select optional agent/team templates and review requirements | Existing template loaders, capability validators, agent/team owners; new selective import owner described below | Real selection, idempotent import, no sample executions, no overwrite of edits, no automatic resurrection of declined packs. |
| Access and integrations | Local-only use by default; optional API user/token configuration | Existing configured administrator, `ApiUserAdministrationService`, `ApiTokenAdministrationService`, `ApiPasswordService` | Explain actual API scope. Do not call this an application-wide login feature. Keep API administration off unless requested. |
| Review and apply | Review additions, changed settings, optional network tests, and pending items | Exact captured setup plan and durable outcomes | Restart-safe apply; distinguish accepted, rejected, committed-with-diagnostic, and unconfirmed outcomes. |
| Finish | Open CanDoItAll; optionally run a small provider test | Existing readiness and provider diagnostics | Readiness does not require a paid inference. Offer later re-entry to optional setup without replaying completed writes. |

Before applying, show the installation/data location, selected dependency modes, optional component footprint, selected templates, chosen provider/model mapping, and whether any paid/network action will run. Do not expose implementation jargon, raw secrets, hashes, or recovery journal internals in the ordinary flow.

## 4. Database/profile and workspace integration

### Existing behavior

`DatabaseProfileWorkspaceService` already offers profile enumeration, editor reads, conditional editor saves, connection tests, schema-health reads, profile activation, and explicit schema application. The underlying records preserve host-bound workspace paths, configuration revision, runtime-lock state, and a database-selection generation. These are not interchangeable with an installer backend selector. A PostgreSQL database can be hosted by different physical drivers while retaining the same logical identity.

`Program.cs` calls `IAppDatabaseBootstrapper.EnsureCurrentProfileReadyAsync()` before readiness is marked ready. `AppDatabaseBootstrapper`, located in `RuntimeHostServiceCollectionExtensions.cs`, ensures a database, calls EF migrations, performs dataset readiness and module initialization, and then bootstraps providers and workspace defaults. Therefore, starting the normal application is already a mutating operation against the selected database. It must occur only after lifecycle preflight, authority checks, maintenance fencing, and backup/candidate policy have been satisfied.

Do not use a successful connection probe as an implicit authorization to run `EnsureProfileReadyAsync`, `CreateEmptyAsync`, or `ApplySchemaAsync` against a user-supplied existing database. The wizard must distinguish connect/read validation from initialization or migration.

### Workspace defaults and concurrency

`Workspace_Settings` owns the six base values: workspace name, default provider profile ID, prompt output format, currency code, currency culture, and notes. It is per selected dataset. `WorkspaceService.ReadSettingsSnapshotAsync()` returns values with the original `WorkspaceSettingsExpectation`; `SaveSettingsAsync(ReplaceWorkspaceSettingsCommand)` returns a typed accepted/rejected/unconfirmed outcome.

The corresponding HTTP surface is `GET` and `PUT /api/settings/workspace`. The source requires a complete six-value replacement and the original dataset/head expectation. A PUT has no durable replay receipt. Do not follow older prose that suggests a blind settings save/read-back is sufficient; current source and generated OpenAPI are authoritative.

The v2 owner and `GET`/`PUT /api/settings/workspace/v2` add `DecisionDataPolicy`. Preserve this policy when changing ordinary defaults. If a wizard does not expose policy editing, use the existing owner contract that preserves it; never replace it with an invented installer default.

### Language, currency and budgets

`CurrencyCultureName` is a currency-format culture, not an application UI-language preference and not an instruction language for an agent. This audit did not find a supported global language setting in the six workspace defaults. Do not add a misleading “application language” control wired to currency culture. The wizard may localize its own UI, but application-language or agent-output-language preferences need an explicit owning contract if included.

The inspected `DecisionDataPolicyBudget` governs maximum replans, work duration, and source-basis age. It is not a monetary spending cap. Do not label it as a monthly AI budget. Provider token prices are estimates and can be missing; the UI must not report unknown cost as zero. Keep optional monetary limits out of this first wizard unless an existing enforcing owner is explicitly identified and integrated. Persisting a decorative budget value is not enforcement.

## 5. Providers and secrets

### Reusable owners

Use `IProviderAdministrationService` for connector-manifest-driven administration, including provider editors, saves, diagnostics, secret choices, and pricing refresh where relevant. Use `IProviderRuntimeAdministrationService` for canonical runtime provider editors, conditional saves/deletes, health tests, and explicit test chat. These are product-owner entry points, not duplicate records in the installer.

The current main API maps:

| Route | Purpose |
| --- | --- |
| `GET /api/agents/providers` | Canonical provider catalog |
| `GET /api/agents/providers/{id}/editor` | Current editor/precondition |
| `POST /api/agents/providers` | Save through provider owner |
| `POST /api/agents/providers/mutations/verify` | Resolve an eligible recorded provider mutation attempt |
| `POST /api/agents/providers/{id}/test` | Health/model diagnostic of saved configuration |
| `POST /api/agents/providers/{id}/test-chat` | Explicit inference test |
| `POST /api/agents/providers/{id}/ollama-modelfile` | Existing model-maintenance operation; not an implicit connection test |

Preserve `ExpectedConcurrencyToken` and existing mutation verification semantics. An installer-level retry must not turn an unknown provider commit into a duplicate provider or overwrite a later edit. Use exact accepted identity and revision when mapping a starter agent to the provider.

`SecretService.SaveEditorAsync` uses `SecretEditorModel` and `ExpectedUpdatedAtUtc` for existing records, with the selected `ISecretVault` owning encrypted payloads. Use masked editor reads and picker projections rather than fetching plaintext credentials merely to populate the wizard. Keep API keys, administrator passwords, JWT keys, and IPFS passphrases out of setup plans, telemetry, URLs, command-line arguments, logs, and exported diagnostic bundles.

If a secret must survive a wizard restart before the product vault is available, use the lifecycle manager's narrowly scoped protected temporary-secret mechanism and store only its reference in the journal. Transfer it through the actual vault owner and remove the temporary copy only after the accepted persistent reference is confirmed. Do not invent a second long-term provider credential store.

### Existing startup seeding must be a deliberate choice

`ProviderInitializationOptions` binds `AgentFramework:Providers:SeedDefaults`, default `true`. `AppDatabaseBootstrapper.EnsureAgentProviderBootstrapAsync` checks it before environment-secret import, default-provider creation, and coordinated workspace default setup. The runtime profile loader also uses it to control the generated Ollama fallback.

For a new wizard-managed explicit-configuration installation, use the supported `SeedDefaults=false` mode where appropriate to avoid creating unrelated default profiles. Persist that choice before normal bootstrap starts. This mode does not remove existing profiles or secrets. Existing installations keep their established policy unless the operator explicitly changes it.

`EnvironmentSecretBootstrapService` synchronizes `OPENAI_API_KEY` into the managed OpenAI secret when that environment value exists. Do not retain a wizard-entered key as a permanent inherited environment variable that can overwrite subsequent vault edits on later starts. Use `SecretService` and explicit provider binding instead. Sanitize inherited launch environment according to the lifecycle contract without silently modifying the user's global environment.

`WorkspaceDefaultsBootstrapService` creates a default workspace when absent and repairs a missing/nonexistent default provider reference; it retains an existing valid selection. The wizard must save the user's selected `DefaultProviderProfileId` via the workspace owner after the canonical provider has been accepted, not write a `default: true` field into a provider or edit seed JSON.

### Local model and readiness UX

The audited bootstrap has a Local Ollama profile at `http://127.0.0.1:11434` with a suggested model. That is a default suggestion, not proof that Ollama or that model is installed. Let the user enter an endpoint and select an actually discovered model through the existing driver. Evaluate required tools/structured output/vision capabilities for the selected starter content. A reachable endpoint is not a successful model inference or a guarantee of sufficient memory.

Use three distinct states: configuration saved, health/model catalog checked, and optional inference tested. Tie each test result to the tested provider revision and model; editing either invalidates the result. A short test chat is an explicit action because it can send data and incur cost. It must have a timeout/cancel path and a bounded request. Do not download multi-gigabyte models, enable external sharing, run an Ollama model-maintenance operation, or start autonomous work as a side effect of “Test connection”.

“Configure later” must be supported. Optional pack import can be deferred when its required provider/model binding is not ready. Do not bypass agent validation or insert a fictitious provider to make Finish succeed. The installation can be healthy with AI setup pending.

## 6. Starter packs: selection requires a runtime change

### Current behavior that the implementation must address

The packaged `Templates/Agents/manifest.json` lists the five teams recorded above. `AgentTemplatePackLoader` loads teams and member settings, instructions, skills, permissions, access policy, stable identity keys, model bindings, and template keys. `CapabilityTemplatePackLoader` and the seed materializer/assignment validator provide reusable validation for dependencies.

However, `FileSandboxWorkspaceStore` does not currently accept an installation's selected team list. On a fresh catalog it calls `SandboxWorkspaceSeedFactory.Create()`, which calls `SandboxWorkspaceSeedBuilder.Build()`; normal reads/writes normalize against the complete seed set. `SandboxWorkspaceSeedNormalizer` adds missing seeded agents and teams. Removing unselected files or deleting unselected agents after startup is not a valid selective-install implementation: later normalization can restore them, and pack validation can fail.

`SandboxWorkspaceSeedBuilder` also constructs sample chat messages, a seeded execution log, metrics, and memory linked to specific required agent template keys. A minimal production setup must not appear to have executed work that the user never ran. Split mandatory runtime definitions, optional starter definitions, and development/demo history. Preserve existing histories during upgrades; do not delete old sample-looking rows by heuristic.

Managed agent customization support already exists: `AgentManagedSeedCustomizationMetadata` tracks seed ownership and customization, and `MergeAgents` preserves customized content while still applying certain explicit migrations. Preserve this semantics when integrating the new import policy.

Teams need additional attention: the inspected `MergeAgentTeams` replaces a matched team's definition with the seeded team while retaining its ID and creation time. It is not a general preserve-user-edits updater. Add explicit provenance/baseline handling for team metadata and membership before advertising safe pack updates.

There are reserved managed administrative agent identities for HR, prompt curation, workflow curation, capability curation, and scheduler functions. Audit their actual consumers before deciding which are mandatory runtime definitions versus optional starter content. Do not remove reserved identities with a blanket “no templates” flag or conflate these AI agents with administrator user accounts.

### Proposed selective import owner

Add the smallest product-owned starter-pack selection/import policy that can make the wizard truthful. Candidate names such as `StarterPackCatalog`, `StarterPackPreview`, and `StarterPackApplyCommand` are illustrative, not a requirement to create every named class.

The owner must support:

1. **Read-only discovery:** pack key/version, stable item/team keys, descriptions, dependency/capability requirements, and proposed provider/model bindings. Reading a preview must not materialize agents or trigger provider calls.
2. **Explicit selection:** selected optional items plus explicitly skipped items. Persist the policy before the first catalog seed occurs. Mandatory runtime definitions are separately identified and explained.
3. **A captured preview:** original dataset namespace/profile generation, pack content hash/version, current item revisions, exact proposed additions/updates, and collisions/conflicts. A different current profile or later edit invalidates the preview.
4. **Idempotent apply:** stable operation ID and durable item receipts bound to the captured plan. A resumed same operation does not create duplicate teams, agents, skills, or provider records. Persist identities actually accepted by owners.
5. **Provenance:** source pack key/version/item key, accepted local ID, last imported baseline or content fingerprint, and ownership/customization state. Do not match unrelated user objects by display name alone.
6. **Preserve edits:** new release contents may update untouched managed content only under a documented compatible policy. Modified definitions, custom names/instructions/permissions, changed provider/model assignments, team membership, and user-deleted optional content require a preserved outcome or an explicit reviewed update choice. Declining an update must survive restart and reinstall.
7. **Non-executing import:** definitions only. No fabricated execution history, automatic schedule, tool invocation, test email, model call, or external sharing. Permissions must retain existing approval and capability controls.
8. **Reconciliation:** distinguish accepted writes from postcommit projection failures. Preserve an unconfirmed operation for inspection/recovery, not automatic resubmission under a new operation key.

Prefer using the existing catalog publication/concurrency boundary for a pack's related agent/team changes rather than writing its JSON on disk from the installer. If several product owners must commit separately, record the per-owner outcomes and resume them; do not claim a filesystem-plus-DB transaction that does not exist.

### Existing import APIs are not an automatic pack updater

`PUT /api/agents/by-external-key/{namespace}/{key}` already supports external identity, an original `If-Match` configuration version, and `Idempotency-Key`. It is a complete agent configuration replacement, not a field merge. Its bounded operation history is not an unlimited installer receipt archive. Preserve the full original request and resolve uncertain outcomes before a new intent.

`POST /api/agents/import-package` validates ZIP size/content/secrets and supports create, clone, and replace-exact-version. **Do not use replace-exact-version to update starter definitions:** the source explicitly replaces the agent's sessions, runs, memory, metrics and other run records with package content. Clone creates a new non-template identity and is not a stable pack-upgrade mechanism. These services remain useful for their existing import use cases and validation patterns.

Remote template import already previews requirements and accepts an explicit provider/model choice, with committed-outcome exceptions for projection failures. Reuse that ownership approach where useful, but do not pretend a remote single-agent import is the local team-pack lifecycle.

## 7. Access accounts, administrator setup and local UI

### Actual product boundary

`docs/api-user-access.md` and current source describe API accounts with explicit capabilities. They do not implement an application-wide SSR login/session system. The local Settings page and the Blazor connection remain a separate trusted operator surface. `LocalOperatorAuthenticationStateProvider` supplies that trusted in-process UI context; it is not an HTTP bypass for any caller on loopback.

The deployment switches are independently owned:

| Setting | Existing role |
| --- | --- |
| `Api:Authorization:Enabled` | Require host-issued JWT for protected API operations |
| `Api:UserAuthentication:Enabled` | Map login, self session/preferences, logout; default false |
| `Api:AccessManagement:Enabled` | Map HTTP user/token administration; default false |
| `Api:BootstrapAdmin:UserName` / `PasswordHash` | Deployment-configured reserved administrator identity, not an ordinary persisted account |
| `Api:Authorization:SigningKey` | Host JWT key, at least 32 UTF-8 bytes |
| `Api:UserAuthentication:AllowLoopbackHttp` | Explicit development transport exception; do not silently enable for a production wizard |

An enabled user-authentication configuration requires the main API and JWT authorization plus a valid current-work-factor admin hash. HTTP access management additionally requires user authentication. Invalid combinations fail startup; do not introduce an open fallback.

The configured administrator manages accounts/credentials and does not implicitly receive all business permissions. Ordinary accounts select known catalog capabilities; there is no generic “make user admin” role field to seed. Use `ApiScopeCatalog`, not installer-invented role strings. CRM people, AI agents, API users, Windows identities, and the configured API administrator are distinct identities.

### First administrator and optional users

The default Windows desktop mode should remain bound to loopback and the chosen Windows owner. If the user selects API account access, create the deployment-owned administrator configuration before starting the host with those switches enabled. Reuse `ApiPasswordService` and the supported hash format; do not store a plaintext password or hand-roll password hashing.

The existing `tools/ApiAccess/ApiPasswordHash` helper accepts a hidden prompt or stdin and rejects password command-line arguments. Package/reuse the same hashing implementation in a supported provisioning path; do not require the end user to build this developer tool. Store the encoded hash and a cryptographically generated signing key via protected deployment configuration. Hashes are still sensitive.

Reinstallation and ordinary update must not rotate the administrator password, signing key, user IDs, or token registry. Password/key rotation is a separate reviewed operation because it invalidates sessions/tokens according to existing semantics.

Use `ApiUserAdministrationService` for ordinary user creation and conditional edits; existing account updates/reset/deletion require `ExpectedVersion`. Accounts live in the private control-plane store and survive a workspace database switch. Do not insert API accounts into CRM or PostgreSQL tables directly.

Use `ApiTokenAdministrationService` for optional scoped tokens. The bearer value is shown only when issued. Display it deliberately, never put it in screenshots or logs, and do not issue broad `api` merely for convenience. The current machine-token request defaults to broad `api`; the wizard must explicitly select the intended allowed scopes. Token metadata and revocation remain owned by the existing registry.

For a local-only installation that does not need HTTP account management, do not require the person to invent an API administrator password or create users simply to finish installation. If a password-protected full UI is later requested, track it as an explicit product feature and integrate it with SSR/Blazor authorization; enabling API JWT alone is not that feature.

The Windows SID owns the installed processes, ACL-protected files, DPAPI material and installer IPC. A loopback HTTP listener does not authenticate the browser user by SID. The existing trusted-local web UI is therefore not isolated from other local Windows accounts merely by using per-user installation. Keep this limitation explicit; a new complete UI authentication system is outside this delivery.

## 8. Optional automation and permissions

Template import and successful provider setup must not enable recurring tasks, background autonomous work, external calls, all-project access, mail sending, tool auto-approval, or provider sharing. Preview the permissions of selected agents and retain the existing product's capability and approval defaults. A selected template is not authorization to execute its instructions.

Offer links to the existing settings surfaces for advanced capabilities after installation. Optional scheduler, connector, model download, remote provider and memory features require their existing configuration owners and explicit user action. Cognitive Memory, Qdrant and SQLite are not base application dependencies according to current repository instructions.

## 9. Resumability and preservation requirements

Persist a schema-versioned setup journal outside immutable release directories. It contains non-secret intent, installation/dataset identity, captured component versions, step state, operation IDs, accepted product IDs/revisions, and pending diagnostics. Secret values must be referenced through protected storage.

Completed setup is not a reason to reapply defaults on startup. Rerunning the wizard must read current state, show existing selections, and propose only explicitly requested changes. A repair reinstalls replaceable files while preserving product configuration and user content.

For each write, retain its original precondition and submitted values. On a known conflict, preserve the draft and ask for a fresh review. On an accepted outcome with secondary errors, retain the accepted snapshot and retry only the secondary reconciliation if supported. On an unconfirmed outcome, resolve it through the owning recovery protocol; a successful subsequent GET is not always proof that this attempt committed.

The application must not start ordinary workers or accept user writes against a half-configured candidate merely to render a wizard page. The lifecycle manager's readiness fence controls release activation; product setup has a separate bounded channel and can be resumed after reboot without opening a second writer.

## 10. Focused acceptance scenarios

These are behavior requirements, not a demand to run all existing suites locally. Derive the exact affected test selection from the changed owners, confirm discovery counts, and run local focused tests. Final broad GitHub CI belongs to the overall delivery plan.

| Scenario | Required result |
| --- | --- |
| New install, provider skipped | Healthy local installation; optional AI setup pending; no paid request and no fake provider readiness |
| New install, no optional team selected | Only deliberately classified runtime definitions; restart does not add skipped optional teams or sample execution history |
| Two selected teams share a capability | One canonical compatible capability, validated references, no duplicate identity |
| Restart during provider/secret apply | No duplicate provider/secret; unknown outcome retained/resolved; no plaintext leakage |
| Restart during pack apply | Same captured intent resumes; no duplicate agents/teams and no overwritten history |
| User edits starter instructions and team members | Reinstall and pack update preserve the changes or require a conflict review |
| User deletes an optional starter item | Normal startup/update does not resurrect it silently |
| Profile switches during wizard | Stale write refused; prior draft not redirected into the new dataset |
| Provider changed after health test | Stale health result is invalidated and cannot validate new model mapping |
| Existing valid default provider | Repair and startup preserve it |
| Local model endpoint reachable but model absent | Clear incomplete-model state; no hidden download or successful-inference claim |
| API auth enabled without valid configuration | Validation fails closed before activation; no open fallback |
| API login configured | UI accurately says API access; no claim that SSR and Blazor are password-protected |
| Reinstall existing accounts | Same account IDs, hashes/key material, preferences and tokens retained |
| Optional templates and schedules | Import does not activate schedules or external side effects |

Existing focused test areas worth inspecting when their owner is touched: `ProviderInitializationIntegrationTests`, `BusinessBootstrapOwnerIntegrationTests`, `ProviderMutationCommitIntegrationTests`, `ProviderProfileSaveValidationTests`, `AgentFrameworkWorkspaceSeedIntegrationTests`, `CapabilityTemplateSeedMaterializationTests`, `CapabilityTemplateSeedHardeningCheckpointTests`, `ManagedSeedExecutionCredentialBoundaryTests`, `AgentExternalProvisioningServiceTests`, `AgentPackageImportServiceTests`, `WorkspaceSettingsOwnerPersistenceTests`, `WorkspaceSettingsConcurrencyTests`, `WorkspaceSettingsV2HttpTests`, `ApiUserSessionIntegrationTests`, `LocalOperatorAuthenticationStateProviderTests`, `LocalOperatorUiAccessTests`, `ApiTokenAdministrationTests`, and `SecretProviderSelectionTests`.

Add focused tests for the new selected/skipped pack policy, template/team provenance and preserved edits; existing all-seed tests alone cannot prove those new behaviors. Use one or a few actual Windows wizard journeys for clean install, resume and re-entry. Do not copy historical test counts or custom output configurations from old bundles. Preserve current ownership, cleanup and static portability rules as applicable, under the user's explicit local-focused/final-CI testing scope.

The audited CI triggers on `main`/`development` push and PRs and supports `workflow_dispatch` with `platform-scope=split|full`. Merely pushing `installer` does not trigger that workflow by its current push filter. The final delivery must deliberately arrange the requested full GitHub CI for the exact implementation head, without substituting local full-suite execution.

## 11. Source index

All links below are pinned to the inspected main commit. Revalidate equivalent owners in the implementation checkout. Source locations are references, not an instruction to touch every file.

| Area | Source |
| --- | --- |
| Repository rules | [AGENTS.md](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/AGENTS.md), [engineering instructions](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/.github/copilot-instructions.md) |
| Verification scope | [testing](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/testing.md), [CI](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/.github/workflows/ci.yml) |
| Host startup and DB/provider bootstrap | [Program.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Program.cs), [RuntimeHostServiceCollectionExtensions.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Composition/RuntimeHostServiceCollectionExtensions.cs) |
| Profiles and host-bound roots | [DatabaseProfileWorkspaceService.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Workspace/Database/DatabaseProfileWorkspaceService.cs), [DatabaseProfileModels.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Foundation/CanDoItAll.Infrastructure/ControlPlane/DatabaseProfileModels.cs) |
| Workspace defaults | [WorkspaceModels.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Workspace/Models/WorkspaceModels.cs), [WorkspaceSettingsMutationContracts.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Workspace.Contracts/WorkspaceSettingsMutationContracts.cs), [WorkspaceSettingsApi.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Api/WorkspaceSettingsApi.cs) |
| Default provider bootstrap | [WorkspaceDefaultsBootstrapService.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Workspace/Services/WorkspaceDefaultsBootstrapService.cs), [ProviderInitializationOptions.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Contracts/ProviderInitializationOptions.cs), [ProviderDefaultsBootstrapService.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Administration/ProviderDefaultsBootstrapService.cs) |
| Provider owner contracts | [ProviderAdministration.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Contracts/ProviderAdministration.cs), [ProviderRuntimeAdministration.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.AgentFramework.ProviderManagement/Contracts/ProviderRuntimeAdministration.cs), [AgentsApi.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Api/AgentsApi.cs) |
| Secret lifecycle | [SecurityModels.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Security/SecurityModels.cs), [SecretVaults.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Security/SecretVaults.cs), [EnvironmentSecretBootstrapService.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Security/EnvironmentSecretBootstrapService.cs) |
| Agent pack definition | [manifest.json](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/Templates/Agents/manifest.json), [AgentTemplatePackLoader.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Seeds/AgentTemplatePackLoader.cs) |
| Automatic seed behavior | [FileSandboxWorkspaceStore.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Storage/FileSandboxWorkspaceStore.cs), [SandboxWorkspaceSeedBuilder.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Seeds/SandboxWorkspaceSeedBuilder.cs), [SandboxWorkspaceSeedNormalizer.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Seeds/SandboxWorkspaceSeedNormalizer.cs) |
| Seed ownership and reserved identities | [AgentManagedSeedCustomizationMetadata.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Models/Agents/AgentManagedSeedCustomizationMetadata.cs), [ManagedAdministrativeAgentIdentityCatalog.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Models/Agents/ManagedAdministrativeAgentIdentityCatalog.cs) |
| Agent/team owners | [AgentFrameworkWorkspaceCatalogService.Teams.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Core/Catalog/AgentFrameworkWorkspaceCatalogService.Teams.cs), [external provisioning contract](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/agent-external-provisioning.md) |
| Existing import semantics | [AgentPackageImportApi.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Api/AgentPackageImportApi.cs), [ZipAgentPackageService.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Packages/ZipAgentPackageService.cs), [RemoteAgentTemplateImportFeature.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.AgentFramework/Services/RemoteAgentTemplateImportFeature.cs) |
| Access model | [api-user-access.md](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/api-user-access.md), [ApiAccess.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Workspace/ApiAccess/ApiAccess.cs), [LocalOperatorAuthenticationStateProvider.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Infrastructure/LocalOperatorAuthenticationStateProvider.cs) |
| Accounts and tokens | [ApiUserAdministrationService.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Workspace/ApiAccess/ApiUserAdministrationService.cs), [ApiTokenAdministrationService.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Workspace/ApiAccess/ApiTokenAdministrationService.cs), [ApiPasswordHash helper](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/tools/ApiAccess/ApiPasswordHash/Program.cs) |
| Policy and price meaning | [DecisionDataPolicy.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Foundation/CanDoItAll.SharedKernel/Concurrency/DecisionDataPolicy.cs), [provider-capability-and-pricing.md](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/provider-capability-and-pricing.md) |

