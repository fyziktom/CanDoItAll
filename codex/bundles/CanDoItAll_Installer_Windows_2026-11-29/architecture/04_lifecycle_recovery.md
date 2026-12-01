# Lifecycle, Recovery, Data Ownership, and Safe Adoption

## Purpose and scope

Implement usable Windows installation, start/stop, update, repair, reinstall, backup, restore, and uninstall flows for CanDoItAll. Support a dedicated native PostgreSQL backend, a dedicated PostgreSQL container on an available Docker Linux engine, and explicitly configured external PostgreSQL profiles. Own-IPFS is optional and must have an honest capability status when its upstream recovery contract is insufficient.

This is an implementation contract, not a requirement to reproduce the example names or create a large generic deployment framework. Reuse existing repository services and owner boundaries. Keep lifecycle logic independent of the Windows UI and of the ordinary Web application startup.

Only the CanDoItAll repository is the implementation scope of this bundle. Inspect sibling packages as needed, but do not modify or publish CanDoItAll.IPFS or other repositories without explicit authorization covering that repository. An upstream blocker must result in a precise change request and a visible unavailable capability, not a local fork, hidden source copy, or fabricated success.

### Verified source baseline

On 2026-11-29:

- CanDoItAll main: 643489e293ae249f6f1e7f6eebc3316a02fda9b0.
- CanDoItAll development: 5dc4aad779153d97fef87abab928dd9d3a338eb4.
- Both resolve to tree a0dd0f47212cafdb3934f718deab63f6b45000cd.
- CanDoItAll.IPFS main: 1869a78e45ea6591a7c5acb24ac83f7401685711.

Re-read the actual installer branch before implementation. These identities are research evidence, not permission to reset, create, or replace a branch. Adapt to legitimate later changes and record the actual implementation commit.

## 1. Preserve and extend existing authorities

| Existing owner/surface | Required integration |
| --- | --- |
| tools/install/Install-CanDoItAllWebApp.ps1 and Install-CanDoItAllWebAppDatabase.ps1 | Preserve their installed-state and adoption safety. Do not merely invoke their mutating first-install path to discover an installation. |
| DatabaseProfileControlPlaneService and DatabaseProfileModels | Reuse canonical profile IDs, active-profile selection, credentials, storage bindings, and change contracts. Do not create a competing catalog. |
| ExistingDatabaseProfileReader and ExistingDatabaseProfileSession | Prefer their explicit, existing-only read contract for adoption/recovery; retain identity/fingerprint checks across a plan. |
| AppDatabaseBootstrapper in RuntimeHostServiceCollectionExtensions.cs | Separate explicit migrations and initialization from a non-mutating validation path. Ordinary startup currently invokes MigrateAsync and other initialization. |
| DatasetActivationCoordinator, DatasetActivationService, finite-operation pools | Retain canonical SQL/file binding, namespace, maintenance, and pool-fencing semantics. The installation journal coordinates these owners; it does not replace them. |
| DatasetActivationRestorationCommand | Respect Restored, Refused, Unconfirmed, and cleanup/diagnostic qualifications. Restoring a selection is not restoring database or file contents. |
| DurableFileWriter and physical filesystem path policies | Reuse durable publication, locking, safe-path checks, private files, and pending-publication refusal. Do not add a second unguarded JSON writer. If referencing Infrastructure would pull the product runtime into the independent lifecycle executable, extract the existing narrow neutral primitives at their proper owner boundary with preserved tests. |
| Secret vault, Data Protection, SecretMigrationCoordinator | Keep decryption, rewrapping, export/import, continuity checks, and reference preservation with their owners. Generic record transfer is not full-installation recovery. |

Important current behavior: dataset-activation actions other than restore-previous call MigrateAsync before activation. They are not read-only compatibility probes. Startup profile resolution can select a fallback/default and can mutate legacy catalogs; it is not suitable for discovering the exact original recovery target.

## 2. Model ownership and identity explicitly

Keep distinct identities for installation, immutable application release, data generation, operation/checkpoint, database profile, and managed dependency instance. A database profile describes a database connection and its application storage. It does not prove ownership of the entire PostgreSQL server.

Store non-secret, versioned lifecycle metadata with:

- Installation ID, Windows user SID/security context, canonical owned roots, and manifest generation.
- Selected release identity and artifact hashes; exact dependency versions/digests and supported data-format ranges.
- Canonical profile ID and verified physical database identity, plus application dataset binding where available.
- Native process identity, executable path, cluster root, PG major, or Docker context/daemon identity, container ID, labels, volume identity, and mount layout.
- Data-root and secret-provider references; never plaintext credentials.
- Last verified checkpoint, pending operation, explicit completed/uncertain state, and recovery instructions.

Resource ownership must be revalidated before a mutation. Names, ports, paths, a successful TCP connection, or a matching PostgreSQL username are not sufficient. A resource with the expected name but wrong identity is a conflict, not something to delete or adopt automatically.

For Docker, identify the actual selected daemon/context. The desktop managed mode must not silently manage a remote daemon or reinterpret a host-side path on a remote machine. Either support that topology explicitly with a tested contract or classify it as externally managed.

### Multiple PostgreSQL profiles

Show all known profiles with separate connection, schema, ownership, and backup capabilities. Do not collapse these into a single healthy/unhealthy bit. Useful outcomes include Reachable, Unavailable, CredentialsUnavailable, RequiresMigration, UnsupportedSchema, BackupUnavailable, and ExternalServer.

Keep a mapping from canonical profile IDs to dependency ownership records. More than one profile may use one owned cluster; more than one installation may refer to an external server. A server-level action must enumerate affected databases/profiles and refuse unknown consumers.

An application update must account for inactive profiles too. Either migrate selected profiles under their own checkpointed operations or leave them unchanged and require an explicit safe migration before activation. Never let selecting an old profile invoke an unplanned startup migration. Unreachable external profiles remain listed and unavailable; they are not replaced with local empty databases.

Workspace/control-plane/vault roots may be shared across profiles. Detect that sharing before defining a recovery unit. Do not snapshot one database and later restore shared control-plane/vault files over unrelated profiles. Use an installation-wide consistent checkpoint for coupled state, or use documented owner-specific selective recovery; report the selected scope in the plan.

## 3. Independent lifecycle executable and launch contract

Provide a self-contained Windows lifecycle/recovery entry point that does not depend on MAUI, WebView2, a working Web host, a live database, or an installed .NET SDK merely to inspect state and explain recovery. The UI calls the same application services/commands. Do not bury the only repair path in the UI process or in application DI that starts hosted workers. Prefer a versioned maintenance CLI/process bridge for product-owned operations over referencing the entire Web/product composition graph from the desktop executable.

The CLI must support non-mutating status/diagnostics and plan/preview, and explicit execution/resume for relevant install, update, repair, backup, restore, reinstall, and removal operations. Use typed/versioned request and result documents or equivalent stable contracts. Define exit codes distinguishing completed, refused, resumable, and unconfirmed outcomes. Never output passwords or full secret-bearing configuration.

The launcher:

- Resolves one explicit installation and selected canonical profile; it never chooses a database by scanning open ports.
- Checks an unfinished lifecycle operation before starting the app.
- Validates release/data compatibility, ownership, and required secrets before allowing runtime writers.
- Preserves established host-binding IDs and roots, except during an explicit verified restore/rebind flow.
- Starts only owned dependencies. External services are checked, not created or restarted.
- Does not overwrite profile selection through a permanent hidden connection-string override that makes multiple profiles unusable.
- Remains able to launch the prior verified release after a UI/updater failure.

The existing installer uses explicit Database__Provider/Database__ConnectionString overrides. Adoption must reconcile that legacy contract deliberately with canonical profile identity; simply removing those overrides or keeping them forever is not a correct migration.

If WebView2 is missing or UI initialization fails, retain the operation journal and offer the independent recovery/status path. If setup is still before mutation, an actionable UI-prerequisite failure is sufficient. A failed UI must never trigger a second installation attempt against different defaults.

## 4. Single writer and maintenance boundary

Use an OS-backed lock for lifecycle mutation and a durable operation identity. An in-process SemaphoreSlim is insufficient. Coordinate across separate launcher/UI/CLI processes and Windows sessions for the same installation. Reuse the existing file coordination facilities, with a documented lock ordering relative to profile, activation, and dependency locks.

An abandoned process/lock does not prove that child processes stopped or a previous mutation failed. On resume, inspect the journal and actual resources before deciding what to do. Never delete lock or pending files simply because a PID no longer exists.

Do not kill a process merely because it owns the configured port. Match the recorded PID with start time, executable location, and instance identity. Prefer graceful stop; forced termination is a bounded recovery action for a verified owned process. Preserve the ordinary instance on port 5032 and all unrelated resources.

Before capturing or replacing authoritative data:

1. Deny new app mutation admissions for the selected recovery unit.
2. Disable automatic relaunch and background scheduling for the maintenance period.
3. Drain or safely pause current operations, agents, imports, dispatchers, and external-effect producers.
4. Confirm the stopped/drained condition and record the boundary.
5. Stop services needed for a cold filesystem copy, while leaving PostgreSQL available only as needed for a logical dump.

--writers-stopped is an acknowledgement required by existing commands, not proof that every writer has stopped. The installer must establish the condition for its owned processes. For external/shared databases it must use a supported maintenance/exclusion contract and explicit operator coordination; if it cannot establish a safe boundary, refuse the destructive update or offer a non-mutating diagnosis.

A local lock cannot exclude a writer on another machine. Do not claim transactional recovery of external shared data from a local lock alone.

## 5. Durable operation state and commit boundary

Use a bounded, versioned operation record and immutable evidence references. Recommended logical stages:

| Stage | Observable requirement |
| --- | --- |
| Planned | Exact source/target identities, affected profiles, capabilities, space/time estimate, and cancellation meaning are known. |
| Staged | All selected payloads are downloaded, signature/hash verified, and safely extracted without changing active data. |
| MaintenanceEstablished | Writers and external-effect producers are stopped/drained; relaunch is inhibited. |
| CheckpointVerified | Matching database/files/secrets metadata is captured and a usable restore target is proven for the required change. |
| CandidatePrepared | The new immutable release and a recoverable data plan are ready. Major PostgreSQL changes use a new cluster by default. For app-schema/file changes, use a separate candidate or a verified checkpoint plus controlled in-place migration and compensating restore under maintenance. |
| Migrated | Explicit versioned migrations and owner validations succeeded. |
| Validated | Candidate passes representative application/data checks in validation mode, without ordinary scheduling or external effects. |
| SelectionCommitted | A durable selection identifies one coherent release, profiles, dependency/data generation, and activation outcome. |
| WritesEnabled | Normal operation is allowed; automatic data rollback is no longer promised. |
| Completed / RecoveryRequired | Cleanup/retention status is explicit; uncertain outcomes retain evidence and block conflicting actions. |

Persist intent before each irreversible or externally observable step, then reconcile actual postconditions before recording completion. Retrying a command after a crash must not create a second cluster, repeat a migration blindly, or rotate keys again. Preserve the last recoverable copy throughout; do not require a full second workspace or database clone for every ordinary application update when the verified checkpoint path provides the same stated recovery guarantee.

Publish journal/selection files using the existing durable writer: same-filesystem temporary write, flush, safe publication, and preserved previous/pending state. Honor DurableFilePublicationRecoveryException. A successful rename or a missing final journal entry alone is not proof of overall success.

There is no single filesystem/SQL/Docker transaction. The durable selection and maintenance admission gate must prevent the normal app from observing a mixed state while child owners complete. A crash after selection publication but before the final record requires reconciliation, not an unconditional rollback.

Treat cancellation by stage. Before maintenance, discard owned staging. During migration/restore, stop at a safe boundary or enter RecoveryRequired; never kill the worker and present cancellation as a clean pre-operation state.

### Fallback semantics

- Before WritesEnabled: automatic fallback may restore the entire matching prior recovery unit after verified failure.
- After WritesEnabled: an application-only rollback may keep current data only when the prior release is explicitly compatible with the current schemas/formats.
- Restoring an earlier data checkpoint after new writes is an explicit time-bounded data restore. Show its cutoff and preserve the current state before proceeding.
- A failed health check after normal operation began is not permission to silently discard new data.

An old database snapshot can also reintroduce pending jobs whose real-world effects already happened. Restoring data cannot undo email, provider calls, remote writes, or other external effects. Reuse dataset reactivation/epoch fencing and owner recovery rules, and keep external-effect dispatch disabled until recovery resolves uncertain work. Do not promise exactly-once behavior merely because a local backup exists.

## 6. Explicit migrations, validation, and dataset activation

Provide a versioned app maintenance/migrator entry point with an explicit profile, expected source schema/binding, target release/schema, and operation identity. Keep it separate from a non-mutating inspection command and from ordinary host startup. Reuse the canonical PostgreSQL migration assembly and owner initialization boundaries.

Make the managed-installation startup mode explicit. Preserve the documented development and administrator-owned server startup contracts unless a necessary shared change is deliberately scoped and tested. Windows installation work must not silently change Linux/macOS host behavior or make existing server deployments depend on the desktop supervisor.

Validation must not register/start normal hosted dispatchers, process recovery, provider seeding, scheduler work, imports, or automatic migrations. Validate credentials without creating replacement keys, read representative projects and files, verify expected schema/version/activation, and test relevant decryptability. Any deliberate validation write belongs only to a disposable candidate/test namespace and must not trigger external effects.

An isolated restored database can still contain host-bound physical paths, workspace aliases, and storage catalog bindings pointing to the original installation. Remap or explicitly sandbox those bindings through their owners before validation, and verify resolved access stays inside the intended restored roots. A different DB name/port is not sufficient isolation. Refuse ambiguous rebindings rather than reading or writing the original workspace during a restore rehearsal.

Integrate the existing dataset-activation actions according to their real semantics:

- Bootstrap only a genuinely new installation/dataset.
- Attach only the explicitly selected existing SQL dataset.
- Resume the exact existing prepared plan.
- Reactivate a restored earlier dataset only through the canonical namespace/maintenance and finite-pool rules.
- RestorePrevious repairs a prior activation selection; it is not a substitute for restoring database/files.

Retain exact profile ID, expected namespace, expected plan ID, maintenance ID, and installed-pool checks. Do not synthesize a new identity to silence a mismatch, reset activation JSON, bypass epoch guards, or rerun historical initialization as a generic repair.

## 7. PostgreSQL lifecycle

### Native managed backend

Use a dedicated per-user cluster with explicit loopback binding, owned binary/data/log locations, and private credentials. Do not modify machine-global PostgreSQL installations, PATH, services, or unrelated clusters. Validate platform support, local path/length constraints, existing PG_VERSION, expected ownership, usable credentials, ports, and disk space before initialization.

Separate replaceable binary generations from cluster data. Initialization is allowed only for a proven new target. Existing, empty-but-recorded, partial, unknown-major, or conflicting data directories must enter a specific recovery/refusal path.

For a PostgreSQL patch/minor release within the same major, use the documented compatible binary replacement and restart procedure, plus any release-specific requirements. Keep the previous binary artifact and verify the cluster after restart.

For a supported major change, the conservative baseline is a logical dump/restore into a new cluster with explicit roles/extensions/configuration. Validate before cutover. Implement an explicit tested upgrade-edge registry, starting from the repository's known PostgreSQL 16-to-18 preservation path where the selected native/container packages support it. Do not market support for arbitrary major upgrades; unknown source/target edges fail closed with precise guidance. A future pg_upgrade path may use copy mode; clone is conditional on the supported platform/filesystem. Do not use link or swap modes for the default recoverable desktop flow.

Pin a tested PostgreSQL release and supported upgrade edges in the product manifest. Do not move users automatically to the current upstream major. Existing tests and deployment policy currently use PostgreSQL 18; support claims must match the chosen manifest and evidence.

### Managed Docker backend

Require a reachable Linux container engine and identify its context. Missing or unavailable Docker must yield an actionable choice, not a silent move from an existing database to native or to a fresh volume.

Use exact owned container IDs, labels, volume names/identity, digest, PGDATA/mount, published loopback endpoint, and resource policies. Reuse the existing installer safety checks. Existing containers/volumes with a conflicting definition must not be force-recreated.

Changing an image tag is not a major database upgrade. Restore/migrate to a new owned volume, validate, then switch the selected dependency. Preserve the original volume until retention policy permits removal. Verify the actual PGDATA layout; official PG18+ images changed the version-specific directory/mount contract.

Never run global prune, remove arbitrary stopped containers, restart Docker Desktop, or use down --volumes on a retained installation. Docker installation/upgrade itself is outside the application's automatic dependency lifecycle unless separately and explicitly requested.

### External PostgreSQL

Connecting a profile grants neither PostgreSQL server ownership nor permission to stop, recreate, upgrade, or delete it. Keep server lifecycle external. Distinguish existing-database attachment from explicit creation of a new application database.

Application schema migration requires the selected profile, sufficient privileges, a safe writer boundary, an agreed backup/recovery capability, and explicit plan scope. Lack of CREATE DATABASE privileges need not prevent using an already prepared compatible database. Never broaden permissions or replace credentials silently to make setup pass.

Offer accurate capability results for connection tests, schema inspection, app-schema migration, backup, restore-to-new-database, and server lifecycle. If restore cannot be safely supported for that target, do not advertise automatic rollback for it. Preserve full ordinary use of a compatible external profile and provide an actionable administrator-prepared migration path.

## 8. Legacy installation adoption

Adoption is a first-class flow, not a fresh install over an old directory.

1. Find a user-selected or known legacy root without modifying it. Record what was observed and the exact read permissions.
2. Inspect database-manifest.json, database-engine.pending, launcher configuration, protected credentials, installed binaries, and backend resources. Unknown schema or inconsistent pending/final state requires diagnosis.
3. Resolve actual application-purpose roots and profile storage bindings. The legacy WebApp folder is not the entire dataset: workspace, control-plane, state, logs, Data Protection keys, vault payloads, and custom roots may be elsewhere.
4. Read canonical profile state through existing-only readers and preserve IDs, dataset bindings, runtime overrides, and host bindings. Detect shared roots and unrelated profiles.
5. Verify DPAPI credentials under the original Windows user. An elevated process under another account is not a valid substitute. Do not rotate a database password merely because a copied DPAPI file cannot decrypt.
6. Verify native cluster or Docker identity against the legacy manifest. Keep the recorded backend even if a different one has become available.
7. Resolve incomplete initial setup using its recorded parameters and supported recovery contract. Do not call a current first-install path that reselects a backend.
8. Preview adoption, capture the required checkpoint, and disable only the verified legacy launcher/autostart path that would race the new supervisor.
9. Commit ownership and launcher/profile association only after the existing data is readable and secret continuity is proven.
10. Preserve the legacy release and rollback instructions until a restart succeeds. Data relocation or native-to-Docker conversion is a separate explicit migration.

Repair and reinstall preserve canonical IDs, credentials, cluster data, pins, and authoritative roots. Repair may replace verified immutable files and repair owned launch registration. It may not call initdb, drop/recreate a database, delete a volume, reset profiles, generate replacement encryption keys, or downgrade data as a hidden convenience.

Uninstall defaults to preserving data and checkpoints. Both wizard and Windows Settings/package uninstall must coordinate with any active operation, inhibit relaunch, stop only verified exclusively owned runtime processes/dependencies and disable their owned startup/restart policies before removing shell binaries. Leave external/shared services running under their owners. Do not kill a migrating worker or depend on a long Velopack callback; use the lifecycle entry point and retain recovery on incomplete cleanup. Permanent deletion is a separate previewed action limited to proven owned resources, with shared/external dependencies excluded. Do not delete all of %LOCALAPPDATA%\CanDoItAll merely because one installation is removed.

## 9. Backups and portable recovery

Define a recovery-unit manifest listing exact versions, source profile/dataset identities, file roots, secret-protection providers, dependency state, required extensions, checksum/size inventory, capture boundary, and restore prerequisites. Classify authoritative files, rebuildable caches, logs, external references, and excluded content. Make exclusions visible.

A logical PostgreSQL dump is a database snapshot, not a simultaneous snapshot of files. Keep all relevant writers quiesced across DB and filesystem capture. Capture required global roles/privileges using the owned-cluster policy; a single pg_dump does not include cluster-global objects. Do not export unrelated databases or secrets from an external server.

Restore into new empty owned targets. Validate archive integrity, target identities, schema and representative data/file/credential access before any active selection changes. A dump exit code, pg_restore list output, or HTTP /health alone is insufficient.

For overlapping roots, avoid inconsistent duplicate copies and accidental recursive inclusion of the backup destination. Treat reparse points and external paths explicitly; do not follow them into unrelated user files. Record required external storage that cannot be captured and limit the recovery claim accordingly.

### Two distinct protection contracts

1. Same-account recovery checkpoint: preserves original DPAPI files/key material and is valid only while the original Windows user/machine protection remains usable.
2. Portable encrypted backup: can restore on a different Windows account/machine using an explicit recovery secret or key supplied by the user.

Encrypting a ZIP containing opaque DPAPI blobs does not make those blobs portable.

Portable export must inventory and handle at least:

- Installer database credentials protected by DPAPI.
- Canonical control-plane encrypted database-profile passwords.
- ASP.NET Core Data Protection key ring, including historical keys needed by retained ciphertext and the stable application/purpose contracts.
- Workspace vault contents and stable record/reference mappings.
- Any provider-history or other retained encrypted content that depends on those keys.
- Optional own-IPFS passphrase, encrypted identity/key store, configuration, pins, and node data.

Use a reviewed authenticated encryption format/library with an explicit KDF policy, authenticated metadata, bounded resource usage, and tested versioning. Keep plaintext out of archives, logs, command lines, and retained temporary files. Perform key export/rewrapping/import through owner-controlled code under the source user's security context; do not hand-edit opaque protected records.

After import, re-protect appropriate secrets for the destination user while preserving decryptability and stable references. Preserve required historical Data Protection keys or re-encrypt all affected owned payloads through a complete supported migration; creating a new key ring alone loses access to existing ciphertext.

Do not label a backup Portable or Verified until the implementation has proved the intended restore boundary. If a provider cannot export, report the exact limitation before completing the plan. A same-user checkpoint may still be valid, but it must not be presented as disaster recovery after loss of that Windows profile.

Retain at least the most recent verified pre-update checkpoint until post-update acceptance and a newer independent backup exist. Store durable backups outside replaceable release/staging roots. Purge only checkpoint-owned resources according to explicit retention; insufficient disk space must not trigger deletion of the only known-good copy.

## 10. Package authenticity and safe extraction

Release artifacts need an authenticated, versioned manifest containing product/channel, release ID, OS/architecture, app/dependency versions and hashes, data/schema compatibility, supported upgrade edges, migrator identity, package sizes, and minimum lifecycle/recovery protocol.

Verify using an established pinned trust root or documented signing chain. A checksum downloaded beside an unsigned archive is not independent authenticity. Separate release-manifest verification from Windows Authenticode/OS trust; implement and report both according to the distribution design. Unknown signers, invalid signatures, corrupted packages, wrong product/architecture, unsupported protocol, and unexpected downgrade must fail before active-state mutation. Development signing must be an explicit isolated test channel, not a production bypass.

Extract only to a new owned staging root. Validate both manifest and archive entries; reject absolute/drive/UNC/device paths, traversal, alternate data streams, reserved Windows names, case-insensitive duplicate destinations, trailing-dot/space aliases, symlink/hardlink/reparse-point escapes, unlisted executable content, and excessive count/size/compression expansion. Recheck destinations against filesystem policy and existing reparse points. No package may overwrite lifecycle metadata, secret roots, active data, or another release.

Never execute arbitrary installation scripts declared by an untrusted archive. Use a bounded set of trusted product-owned steps. Signed scripts or payloads still need correct target and ownership checks.

Keep a compatible prior lifecycle/recovery executable outside the files being replaced. Updater self-update must preserve its own recovery path and journal readability; never require the broken new UI or updater to restore itself.

## 11. Optional own-IPFS and upstream change request

CanDoItAll.IPFS is a separate .NET engine with its own format. Do not run Kubo repo migration tools on its data.

At the audited upstream SHA, StartAsync automatically migrates to the latest format; the sole MigrateTo1 migration swallows pin-conversion errors; MigrationManager can advance the version after a skipped unsupported transition; repository VerifyAsync is unimplemented. NodeControl settings and remote-pin stores quarantine unknown schema versions, which is not a safe future downgrade contract. These are specific upstream limitations, not a reason to rewrite the engine inside this repository.

The CanDoItAll-side driver may safely manage only a pinned and verified capability set. It must preserve a cold complete node checkpoint, required passphrase, and NodeControl data when NodeControl is installed. Initial creation or same-format exact-version restart may be enabled only after focused evidence proves the selected operation. Do not infer safe format migration from API compatibility.

Prepare an upstream request covering:

- Non-mutating format/compatibility inspection and explicit maintenance/validation startup.
- Fail-closed migrations with durable progress and validation before format-version publication.
- Unsupported/newer format refusal without quarantine/reset.
- Repository integrity verification, including pins/blocks and identity/key continuity.
- Explicit backup/restore and no-network validation semantics.
- Stable machine-readable results and the tested supported upgrade edges.

Until the required upstream contract and exact transition are proven, show unsupported format upgrades/downgrades and adoption of unknown existing formats as unavailable with the reason and next step. Fresh creation and exact-version same-format restart can be enabled independently after focused proof of the pinned artifact's creation, stop, restart and recovery behavior. Keep normal CanDoItAll installation and PostgreSQL flows usable when IPFS is omitted. Do not silently substitute Kubo, an unrelated public node, or an empty local node.

## 12. Evidence and source references

These are implementation source references, not claims that this bundle has already passed runtime testing.

- [Current installer operations](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/operations/installed-web-app.md)
- [Purpose roots and deployment contracts](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/operations/installing-instances.md)
- [Existing backup/restore cautions](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/operations/backup-and-restore.md)
- [Dataset activation command](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Infrastructure/DatasetActivationCommand.cs)
- [Dataset activation coordinator](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Composition/DatasetActivationCoordinator.cs)
- [Existing profile reader](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Foundation/CanDoItAll.Infrastructure/ControlPlane/ExistingDatabaseProfileReader.cs)
- [Durable file writer](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Foundation/CanDoItAll.Infrastructure/FileSystem/DurableFileWriter.cs)
- [Data Protection key-ring owner](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Foundation/CanDoItAll.Infrastructure/ControlPlane/DataProtectionKeyRingProtection.cs)
- [Secret migration owner](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/Modules/CanDoItAll.Modules.Security/SecretMigration.cs)
- [Own-IPFS migration manager](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.Engine/Migration/MigrationManager.cs)
- [Own-IPFS migration implementation](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.Engine/Migration/MigrateTo1.cs)
- [Own-IPFS backup contract](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/docs/operations/backup-and-restore.md)
- [PostgreSQL versioning policy](https://www.postgresql.org/support/versioning/)
- [PostgreSQL pg_upgrade](https://www.postgresql.org/docs/current/pgupgrade.html)
- [PostgreSQL pg_dump](https://www.postgresql.org/docs/current/app-pgdump.html)
- [PostgreSQL pg_dumpall](https://www.postgresql.org/docs/current/app-pg-dumpall.html)
- [PostgreSQL Docker image layout](https://github.com/docker-library/docs/blob/master/postgres/README.md)
- [ASP.NET Core key encryption at rest](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest)
- [Windows ProtectedData](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata)
