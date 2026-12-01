# CanDoItAll.IPFS integration and upstream handoff

## 1. Scope and desired outcome

The optional node is the custom CanDoItAll.IPFS .NET engine with its NodeControl application. It is not a packaged Kubo process. Do not substitute Kubo repository migrations or assume compatibility because familiar HTTP endpoints exist.

The Windows installer should inspect and use verified capabilities, preserve node identity/data and fail safely on unsupported transitions. CanDoItAll remains installable when this component is skipped.

This handoff is a precise request for work in the IPFS repository, not permission to modify or publish that repository's main branch as part of the CanDoItAll installer task. If a separately authorized IPFS branch/artifact is provided, coordinate through its real contract. Otherwise record the capability blocker and continue independent Windows work.

## 2. Current observed source

Repository: fyziktom/CanDoItAll.IPFS.
Inspected main: 1869a78e45ea6591a7c5acb24ac83f7401685711.

| Area | Source observation | Installer consequence |
| --- | --- | --- |
| Native packaging | Build-Release.ps1 declares win-x64, linux-x64 and linux-arm; the latter is ARM32, not ARM64. No audited osx or Windows ARM64 native release target | Implement/test Windows x64 only; do not claim other node packages |
| Engine startup | IpfsEngine.StartAsync invokes MirgrateToVersionAsync(LatestVersion) before normal networking | Starting a newer executable is already a possible data migration |
| Current migration | MigrateTo1 implements the current 0-to-1 path; pin conversion catches can swallow failures | A normal process start/exit is insufficient evidence that all authoritative content migrated |
| Migration version publication | MigrationManager uses a direct version-file write; a false CanUpgrade/CanDowngrade does not itself prevent advancing CurrentVersion | Future migration refusal and crash publication need explicit safe semantics |
| Integrity verification | BlockRepositoryApi.VerifyAsync is unimplemented; the related NodeControl verify surface does not supply the promised proof | Do not mark a generic repository verify call as successful validation |
| Settings/pin requests | ServerNodeSettingsStore and RemotePinRequestStore can quarantine an unsupported payload and return empty/default state | Downgrade/newer-format detection must fail without silently making a fresh logical state |
| Explorer index | ExplorerIndexStore has explicit unsupported-newer-schema behavior | Preserve this boundary and identify whether data is authoritative or rebuildable |
| Key material | KeyChain requires externally supplied passphrase/derived protection material | A repository copy alone does not establish key recoverability |
| Backup scope | Operational documentation covers node repository and NodeControl state as separate roots/volumes | Capture both when installed, with a stopped consistent boundary |

The false-capability version-advance concern is a latent contract weakness: the currently inspected migration advertises support. Do not present it as evidence that a false flag has already caused user data loss. Similarly, unsupported-schema handling is a future downgrade risk; the audit did not execute a damaging downgrade.

These are static source findings, not incident reports.

## 3. Required upstream maintenance contract

Choose idiomatic public APIs/CLI names in that repository. The contract needs these semantics:

### Non-mutating inspection

Return engine/repository format, NodeControl store schemas, peer identity, supported upgrade/downgrade edges and required key availability without starting normal networking, migration, GC, pin processing or repair.

Missing, corrupt and unsupported-newer state must be distinct. An existing recorded repository that cannot be read is not a new empty repository. Preserve files for recovery.

### Explicit migration

Accept expected source format, target format, operation identity and an explicit maintenance context. Reject unsupported edges before modifying data. Do not advance version when a migration was skipped, refused or failed.

Preserve pin conversion failures and other authoritative errors as actionable outcomes. Use durable progress/publication, recovery/resume rules and validation before committing the new format. Recovery after process termination must reconcile actual state.

An atomic version-file rename alone does not make the entire migration atomic; the operation contract still needs to account for partial content updates.

### Validation without external effects

Provide meaningful integrity checks for blocks, pin references, key/peer identity continuity and relevant NodeControl stores. Distinguish complete verification, sampled verification, unsupported verification and failure.

A validation/restore rehearsal must not connect to the public network, announce a copied identity, run pin workflows or collect data. Do not run the source and candidate peers online with the same identity.

A verified manifest and an HTTP health response are useful but do not establish content completeness.

### Backup and restore

Define authoritative roots, required externally protected material, consistency boundary and supported restore targets. Include NodeControl settings/pin request/SQLite state when applicable. Restore into separate owned roots and validate before selection.

Export/reprotect the passphrase/key material through an explicit approved secret owner. No plaintext environment dump or hard-coded default passphrase belongs in the installer artifact.

Do not claim that deleting unpinned blocks is a repair step. Garbage collection is separate and destructive for the relevant content; it must not happen implicitly during setup/update.

### Machine-readable outcomes

Return versioned results with Completed, Refused, RecoveryRequired and Unconfirmed or equivalent distinctions, redacted diagnostic codes and the exact operation/repository identity. The caller must know whether authoritative state may have changed.

## 4. What CanDoItAll can implement before that contract exists

| Operation | Safe first-delivery policy |
| --- | --- |
| Skip node | Fully supported when chosen application features/data do not require it |
| Connect external node | Verify actual required API/capabilities and credentials; no lifecycle ownership |
| Create a fresh managed node | Enable only for a pinned available Windows artifact and verified empty-target initialization path |
| Start/stop same supported format/version | Verify exact ownership, keys, data and process behavior; no implied arbitrary-update support |
| Checkpoint existing managed node | Stop all owned writers; copy complete declared roots and protected-material references; label verification strength truthfully |
| Upgrade across a repository/store format | Disabled until the exact supported edge and recovery contract are proven |
| Downgrade by starting an old executable | Refuse unless its compatibility with all current engine/NodeControl stores is explicitly proven |
| Restore older node state after resumed use | Explicit restore with cutoff and coherent product recovery scope; no automatic data discard |
| Change native/Docker mode | Explicit transfer/cutover operation with complete identity/key preservation; otherwise report unsupported |

If no trustworthy published artifact exists for a selected option, do not silently build another repo from whatever main currently contains, invent a release URL or ship an untracked local fork. Use the approved release recipe/CI artifact if authorized and verifiable; otherwise explain the missing artifact.

“Fresh native install works” and “arbitrary automatic upgrade is safe” are different capability claims. Show that difference in the wizard and final implementation report.

## 5. Targeted upstream proof

A future IPFS change should cover the actual affected migration/store tests and a fresh-process recovery case:

- A pin conversion I/O/corrupt-input failure is observable and does not publish success.
- A migration with CanUpgrade/CanDowngrade=false leaves version and authoritative data unchanged.
- Process death before/during/after version publication has a deterministic recovery outcome.
- Unknown newer engine/settings/pin/SQLite formats are preserved and refused.
- Cold backup/restore preserves known blocks, pins, peer identity and key usability.
- Validation performs no network announcement or external pin request.
- Old/new NodeControl compatibility is explicit; a stale executable cannot silently reset settings.
- The Windows release artifact contains the expected runtime and management components.

Use isolated repositories with synthetic content and bounded cleanup. Do not run broad upstream tests locally merely because the installer task depends on one small contract; use focused tests and that repository's required final CI when its work is authorized.

## 6. Primary source links

- [Native build](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/tools/deployment/Build-Release.ps1)
- [Release/validation workflow](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/.github/workflows/validation.yml)
- [Engine startup](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.Engine/IpfsEngine.cs)
- [Migration manager](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.Engine/Migration/MigrationManager.cs)
- [Current migration](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.Engine/Migration/MigrateTo1.cs)
- [Block repository verification](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.Engine/CoreApi/BlockRepositoryApi.cs)
- [NodeControl settings](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.NodeControl/Services/ServerNodeSettingsStore.cs)
- [Remote pin requests](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.NodeControl/Services/RemotePinRequestStore.cs)
- [Explorer index](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.NodeControl/Services/ExplorerIndexStore.cs)
- [Key chain](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/src/CanDoItAll.IPFS.Engine/Cryptography/KeyChain.cs)
- [Backup/restore guide](https://github.com/fyziktom/CanDoItAll.IPFS/blob/1869a78e45ea6591a7c5acb24ac83f7401685711/docs/operations/backup-and-restore.md)
