# Release artifacts, trust and operations

## 1. Ship a product, not a source-build instruction

The Windows customer installs a published x64 package. They do not need a source checkout, .NET SDK, MAUI workloads, Node.js or development MCP tools.

Use self-contained .NET publication for the shell, lifecycle CLI and managed application where the selected profile requires it. The MAUI shell additionally needs Windows App SDK self-containment and an explicit WebView2 prerequisite. Native OS dependencies remain a real packaging concern.

Do not overwrite the repository's established framework-dependent Unix/server deployment profile to achieve this. Add a separate Windows desktop profile with explicit ownership and validation. The existing deployment-support manifest should distinguish source/tested/runtime/package evidence, not mark every OS supported because the common code compiles.

## 2. Release outputs

Produce a small, reproducible set of artifacts rather than hand-copying build directories:

| Artifact | Purpose |
| --- | --- |
| Windows setup/bootstrapper | Install shell and declared GUI prerequisites; create expected launch/uninstall integration |
| Shell update payload | Velopack-owned binary update with matching CLI/library version and trust policy |
| CanDoItAll application payload | Complete published app with required assets and versioned maintenance entry point |
| Lifecycle/recovery payload | Independently runnable inspection/resume tool and compatible contracts |
| Dependency descriptors/payload references | Exact PostgreSQL and optional own-IPFS artifacts/digests, supported platforms and migration capabilities |
| Verified release manifest | Product/channel/version/architecture, compatibility and artifact identities |
| Build evidence | Source SHA, toolchain versions, hashes, test/CI linkage and signing state |
| Third-party notices | License/redistribution notices from the exact bundled dependencies and runtime payloads |

Artifacts may be physically combined where practical. Do not give two updaters ownership of the same directory. Keep required recovery versions while an operation or retained checkpoint references them.

The default online setup can download large verified payloads. Offline packaging is optional later; do not claim it works if WebView2 or a dependency still requires network access. A download cache can reduce repeated work, but it is not the only trusted recovery store.

## 3. Release manifest and verification

Use a versioned product-specific release manifest. Include component ID, version, target OS/architecture, source/build identity, expected size/hash, trusted artifact reference, allowed entry points, supported data/schema ranges, maintenance protocol range and relevant upgrade edges.

Verify authenticity as well as integrity. A checksum downloaded from the same unauthenticated source is not a trust root. Use an established signing/verification primitive and a pinned trust policy appropriate to the release channel. Do not invent cryptographic algorithms.

Define signer/key rotation, permitted channels and downgrade handling. Production must reject development fixture keys and unverifiable manifests. Internal testing can use an explicit isolated development key without pretending the result is production-signed. The public verification material may ship in the product; private signing material belongs in protected release infrastructure.

Manifest parsing is strict and bounded. Reject unknown incompatible schema versions, duplicate/ambiguous artifact identities, unexpected product/channel/architecture, mismatched hashes and unsupported transitions. An unknown newer journal or data format is preserved and reported, not overwritten by a new empty default.

Download and verify every payload/tool needed for an operation before changing active data. Revalidate before execution. Bound archive size, entry count and total expanded size; plan enough disk for the actual checkpoint/migration method. Avoid a hard-coded “twice the database size” promise when retained releases, dumps, expanded files and temp space differ.

Use stable exact artifact references and container digests. Do not release a descriptor containing latest tags, fabricated hashes or an unverified IPFS binary. If an upstream artifact is unavailable, expose that component capability honestly.

## 4. Safe package extraction and process execution

Extract into a new owned staging root. Treat package metadata and archive paths as untrusted input even when the expected producer is ours.

Reject traversal and aliasing across platforms: slash/backslash traversal, rooted/drive-relative/UNC/device paths, alternate streams, Windows reserved names, trailing-dot/space aliases, case collisions and duplicate entries. Prevent symlink/reparse/hardlink escapes both in the archive and in pre-existing destination parents. Revalidate before publication to avoid a path substitution race.

No package content may overwrite product data, the lifecycle journal, credentials or an unrelated installation. Execute only declared verified tools by exact path with structured arguments; do not build a shell command from free-form UI text or manifest fields.

Track child identity with process start time, executable path, user and installation, not PID or port alone. Graceful shutdown is preferred. A forced stop, when necessary, is limited to an owned process and recorded in the recovery outcome.

The final Windows artifact smoke should cover paths with spaces and non-ASCII characters, a standard non-admin user, already-installed prerequisites, and a controlled missing-prerequisite case. Do not modify the shared host's system runtime simply to simulate that case.

## 5. Windows signing and distribution

Use the selected Windows code-signing and timestamping service/certificate through CI secrets. Sign the intended executable/installer set according to the actual packager/toolchain, then verify the signed artifacts. A signature and a checksum are different evidence.

Do not promise that code signing immediately removes every Windows reputation prompt. Report actual signature verification and observed installation behavior. Never commit private certificates, passwords or recovery keys.

A release candidate can be unsigned for isolated internal validation when credentials are unavailable. The report must say so and identify the remaining production-distribution step. The task is not permission to publish a public release, merge into main or change protected repository settings.

Use GitHub Actions artifacts or the repository's established release-candidate mechanism for review. Keep public release channels deliberate, with a signed compatibility manifest. Update checks should not send database identifiers, provider secrets, content or unnecessary user data.

## 6. Updater servicing and recovery

A binary updater cannot guarantee a transactional PostgreSQL/IPFS update. The lifecycle manager establishes maintenance, captures/rehearses recovery, invokes owner migrations and commits a coherent selection.

Shell self-update is a separate controlled operation. Do not apply it while an incompatible worker is active, and keep a readable journal plus a usable independent recovery executable. Disable uncontrolled apply-on-startup behavior. Velopack callback limits make them inappropriate for migrations/backups.

Persist exact update intent before mutation. Retain the prior compatible release and checkpoint under bounded policy. After normal writers resume, restoring an older data state requires explicit user intent and clear cutoff; no later health probe may erase new work automatically.

Pin the first supported PostgreSQL/native/container versions from verified current inputs. Follow same-major and explicitly supported major-transition procedures; don't make the “update” button choose the newest upstream major.

The MAUI shell's support lifecycle is independent of .NET 10 LTS. Track its actual support window and the selected Windows App SDK/MAUI workload compatibility. Future shell maintenance should not force an unrelated rewrite of the product.

## 7. Support and diagnostics

Provide a redacted diagnostic export containing installation/component versions, source/build identity, capability results, current operation stage, verified resource IDs, bounded log excerpts and actionable failure codes.

Exclude connection strings with credentials, API keys, passphrases, JWT signing material, secret values, user document contents, raw databases and decrypted export staging. Paths and IDs can still be sensitive; show the contents/categories before sharing. Generating an export does not authorize sending it anywhere.

Document the recovery CLI path and common operations in the installed help. It should be possible to find the last operation and explain a missing key, unavailable Docker engine, wrong cluster version or unsupported format while the main GUI is broken.

Logs must be useful without dumping every command's environment. Keep bounded retention and never log a request body containing credentials. Use synthetic secret sentinels in targeted tests to verify redaction.

## 8. Uninstall and data retention

Normal uninstall removes the shell, shortcuts and owned startup integration while preserving product data and recovery information. Explain how to reinstall/adopt the retained installation.

Apply the lifecycle boundary to uninstall initiated both from the wizard and from Windows Settings/the packager. Resolve or safely defer an active maintenance operation; inhibit relaunch; then gracefully stop the verified owned Web host and exclusively owned native/container dependencies. Disable this installation's startup hooks and the restart policy of retained exclusively owned containers so the removed application does not silently return after logon or a Docker restart. Recheck shared consumers and leave external/shared services alone.

Use a supported uninstall entry point or bounded handoff to the lifecycle process before shell-owned binaries disappear. Do not put lengthy shutdown, backup or interactive recovery into time-limited Velopack callbacks. Refuse/defer a conflicting uninstall with an actionable state rather than killing a migrating worker. If cleanup cannot finish, preserve the independent recovery path and report the exact retained resources.

Explicit data deletion is a separate action with exact selected roots/profiles/owned volumes and consequences. Recheck ownership immediately before deletion; refuse external/shared/unidentified resources. The operation must not follow a path link into unrelated data.

Keep current-operation recovery artifacts until cleanup is safe. A failed Docker cleanup is reported with exact retained IDs, not hidden behind a successful-uninstall toast. Do not run global Docker prune, delete broad development roots or remove user-installed tooling.

## 9. Final CI linkage

Use the current CI workflow on the exact installer implementation SHA. At the audit baseline, dispatch ci.yml with platform-scope=full; a branch push alone does not trigger it.

A new Windows build/package/smoke job may be needed. Keep existing product validation and cross-platform regressions intact. Full product CI does not claim macOS/Linux installer readiness.

Record the SHA and hashes of the artifacts actually tested. If a final fix changes source or packaging, earlier artifact evidence no longer proves the replacement; rerun the affected artifact proof and final required gate.

See [validation and CI](08_validation_and_ci.md), [Windows distribution](../architecture/03_windows_distribution.md) and [source catalog](../reference/11_sources.md) for verified commands and primary documentation.
