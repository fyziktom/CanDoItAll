# Repository evidence and change map

Reviewed on 2026-11-29 using source files and official documentation. This is a source audit, not a runtime validation report. No installer implementation, database migration, application tests, GitHub commits or public releases were performed while preparing this package.

## 1. Evidence identity

| Repository/ref | Observed identity | Interpretation |
| --- | --- | --- |
| CanDoItAll main | 643489e293ae249f6f1e7f6eebc3316a02fda9b0 | Primary source anchor |
| CanDoItAll development | 5dc4aad779153d97fef87abab928dd9d3a338eb4 | Same audited tree as main |
| Common tree | a0dd0f47212cafdb3934f718deab63f6b45000cd | Main/development source content aligned at audit |
| CanDoItAll installer | User reports creating it; remote branch lookup/list did not expose it | Inspect the supplied local/remote checkout; do not infer another base |
| CanDoItAll.IPFS main | 1869a78e45ea6591a7c5acb24ac83f7401685711 | Own node source reviewed separately |
| .NET SDK | 10.0.403, latestPatch, no prerelease | Current global.json, recheck chosen branch |

These identities anchor findings. They are not instructions to reset to these commits or to discard later user changes. Read the actual installer branch once before implementation.

## 2. Existing Windows installer: preserve useful behavior

The current [application script](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/tools/install/Install-CanDoItAllWebApp.ps1), [database script](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/tools/install/Install-CanDoItAllWebAppDatabase.ps1) and [installed-app guide](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/operations/installed-web-app.md) provide a significant foundation.

Observed behaviors include a per-user WebApp installation, source-based dotnet publish, self-contained application output, managed native/Docker PostgreSQL choices, DPAPI CurrentUser credentials, a dedicated non-superuser application role, loopback binding and ownership/partial-state checks. The database choice is persisted and must not silently change on rerun. Native payload acquisition verifies size and SHA; managed Docker pins image identity and uses separate owned storage.

The script protects against inappropriate rollback when migrations may already have started. Successful application installation does not leave a complete long-term coherent recovery unit: temporary previous application output is cleaned up and a full database/files/secret checkpoint is not automatic.

Consequences:

- Reuse and preserve these proven safety decisions.
- Replace customer-side source compilation with prebuilt release payloads.
- Build lifecycle orchestration and complete recovery around the existing contracts.
- Adoption is a real migration of installation metadata/ownership, not “run the old script again with defaults.”
- Inspect pending and legacy manifest state, not just a folder's existence.

## 3. Headless and cross-platform contracts remain distinct

[RuntimeDeploymentSupport.json](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Composition/RuntimeDeploymentSupport.json) currently describes a FrameworkDependent headless deployment profile. Windows and Linux x64 runtime evidence are marked validated; macOS x64/arm64 are explicitly unverified. Its prerequisite text still names PostgreSQL 16, while the newer installed/test path uses PostgreSQL 18.

[Installing instances](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/operations/installing-instances.md) defines existing headless purpose-root, host-binding and Unix deployment behavior. The Unix installer uses immutable application releases and selection concepts but does not provision PostgreSQL for a normal desktop user.

Consequences:

- Add a separate Windows desktop profile; do not silently mutate all existing server/Unix deployment contracts.
- Reconcile PostgreSQL prerequisite drift in the correct profile/policy rather than deleting compatibility history.
- Keep macOS installer readiness unclaimed.
- Reuse good release-selection concepts without assuming the existing Unix script is already a desktop installer.

## 4. Product startup is not a safe inspector

[Program.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Program.cs) uses the canonical bootstrap before normal application execution. [RuntimeHostServiceCollectionExtensions.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Composition/RuntimeHostServiceCollectionExtensions.cs) contains AppDatabaseBootstrapper and provider initialization policy.

[DatasetActivationCommand.cs](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Infrastructure/DatasetActivationCommand.cs) calls migrations for actions other than restore-previous. It therefore cannot be used as a supposedly read-only readiness command.

Use [ExistingDatabaseProfileReader](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Foundation/CanDoItAll.Infrastructure/ControlPlane/ExistingDatabaseProfileReader.cs), [ExistingDatabaseProfileSession](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Composition/ExistingDatabaseProfileSession.cs), existing-only key access and explicit expected identities for adoption/recovery. Avoid normal resolver fallback and secret/key creation during inspection.

Keep [DatasetActivationCoordinator](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Composition/DatasetActivationCoordinator.cs), restoration and finite-operation fencing as the canonical activation authority. Installer metadata coordinates these owners; it does not create a competing dataset activation protocol.

## 5. Durable storage and protected data already have owners

[DurableFileWriter](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Foundation/CanDoItAll.Infrastructure/FileSystem/DurableFileWriter.cs) includes durable publication, file coordination and Windows recovery handling. A new installer journal should reuse or narrowly extract those primitives with their tests.

[DataProtectionKeyRingProtection](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Foundation/CanDoItAll.Infrastructure/ControlPlane/DataProtectionKeyRingProtection.cs), [secure configuration](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/secure-configuration.md) and [backup/restore operations](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/operations/backup-and-restore.md) identify protected material and recovery constraints.

A database dump alone is not a full backup. A copied DPAPI blob is not evidence of cross-user portability. The recovery unit must include the appropriate profile/control-plane state, workspace/file content, vault references/material, needed historical keys and optional node state.

Restored database rows can still reference host-bound physical paths in the original workspace. Rehearsal requires owner-controlled rebind/isolation, not simply a different database name.

## 6. Onboarding uses real existing services

Providers, workspace defaults, secrets and API accounts already have application owners. The detailed map and exact routes are in [06_onboarding_and_ownership.md](../product/06_onboarding_and_ownership.md).

Important distinctions:

- AgentFramework:Providers:SeedDefaults=false can suppress implicit provider/credential bootstrap for a new explicitly configured installation; it does not by itself disable agent-template seeding.
- Workspace_Settings.DefaultProviderProfileId is workspace-owned.
- Existing mutation preconditions and verification outcomes matter. A timed-out POST is not automatically safe to repeat.
- Local-only installation can finish with provider setup deferred.
- API administrator/accounts/tokens are not a complete SSR/Blazor login system.

## 7. Selective agent/team setup needs owner changes

The [agent template manifest](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/Templates/Agents/manifest.json) identifies the current pack and groups. [FileSandboxWorkspaceStore](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Storage/FileSandboxWorkspaceStore.cs), [SandboxWorkspaceSeedBuilder](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Seeds/SandboxWorkspaceSeedBuilder.cs) and [SandboxWorkspaceSeedNormalizer](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/MAF/Common/CanDoItAll.AgentFramework.Persistence/Seeds/SandboxWorkspaceSeedNormalizer.cs) show that current first-load/normalization behavior can materialize the whole pack and demo history.

The matching-team merge replaces a team with a seed definition while retaining limited identity/creation information. A safe starter-pack update must explicitly preserve customization and user intent.

The current import-package replace-exact-version semantics include history replacement. Do not use that route as an unqualified template updater.

Consequences: persistent selection/decline/provenance must be in effect before first catalog read; missing optional items must not reappear after restart; fresh production setup should not receive fake execution history; adoption must preserve existing records.

## 8. Build and CI integration

Read [Directory.Build.props](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/Directory.Build.props), [Directory.Build.targets](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/Directory.Build.targets), [solution](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/CanDoItAll.slnx) and [global.json](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/global.json).

The source-dependency build expects established Components/FileTools siblings. The common targets also copy repository Templates unless opted out. A small installer core/CLI should not accidentally inherit the whole product template graph, but the actual application payload must retain required assets. Scope any opt-out narrowly and verify package contents.

At the audited [CI workflow](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/.github/workflows/ci.yml), automatic pushes target main/development and PRs target those branches. workflow_dispatch accepts platform-scope split/full. Therefore a push to installer alone does not execute the requested final gate.

The existing CI pins Components commit 1c24e9d3f54d3961f2fdd31db185fcfbe4329839 and FileTools commit 4786d12c4557ce73d02699315ad0b419c604e535. Recheck current inputs; do not use this brief as permission to upgrade sibling dependencies.

[Testing instructions](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/testing.md) require portability-static closure for protected changes. The user's full-local-suite restriction does not remove that gate. Follow [08_validation_and_ci.md](../implementation/08_validation_and_ci.md) for affected local tests and final full GitHub CI.

## 9. Inspiration from historical bundles

The repository contains historical codex/bundles material, including [ConcurrentEditing scripts guidance](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/codex/bundles/CanDoItAll_ConcurrentEditing/scripts/README.md). Useful ideas retained here are explicit owner boundaries, isolated fixtures, recovery evidence and honest outcomes.

This package deliberately does not inherit a fixed old-model phase protocol, repeated approval loop, exhaustive local-suite ritual, fixed test counts or a dependency on a separately attached shared bundle. Repository engineering rules still apply where relevant; the user's current scope/testing instructions take precedence over older workflow preferences.

## 10. Own-IPFS is separate evidence and a separate implementation scope

The own-IPFS repo provides a custom .NET engine and NodeControl. It is not Kubo. Its native release scripts and container workflow have platform-specific output, so macOS node packages cannot be assumed.

Current migration/verification/unsupported-schema behaviors limit safe automatic upgrades. The precise findings and requested upstream contract are in [12_ipfs_dependency_handoff.md](12_ipfs_dependency_handoff.md). This brief does not authorize changing/publishing that repository's main branch.

## 11. Refresh policy

Before implementation, refresh only evidence whose selected-branch content changed or whose release/toolchain availability matters. Record the actual final implementation SHA and artifact versions. Do not keep rereading unchanged large bundles or running unrelated tests to recreate this audit.
