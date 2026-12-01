# Focused Validation and Release Evidence

## Validation policy

Build and test the affected implementation locally. Do not run the entire Stable solution or unfiltered product test projects locally for this bundle. Reserve the full configured repository validation for final GitHub CI on the exact implementation commit.

This scope limit does not waive the repository's mandatory portability-static gate, rendering-register review, or required ownership/cleanup rules. Read current AGENTS.md, .github/copilot-instructions.md, docs/testing.md, and .github/workflows/ci.yml before modifying source/build/test tooling. Follow later legitimate repository changes without weakening the safety requirements here.

Use standard Debug/Release configurations and existing output trees. Serialize builds sharing outputs. Never create a configuration or duplicate full build-output tree named after this bundle or a validation attempt. Refresh affected production and owning test assemblies before discovery/execution.

For each filter, record its exact expression, expected expanded discovery count, actual count, source commit, and result. Use --list-tests for a new/changed selection. Zero tests or an unexplained count mismatch invalidates the result. Do not invent counts in advance of implementation.

Local policy tests with mocked filesystem/process boundaries are useful but do not establish native PostgreSQL, Docker, DPAPI, package, or GUI behavior. Require the narrow real boundary proof where that capability is shipped.

## 1. Reuse and minimally extend existing proof

Start with the owning topics, then add only tests needed for the new contract:

| Existing area | Candidate focused selections |
| --- | --- |
| Legacy installer ownership, state, PostgreSQL 18 checks | tools/install/tests/Test-CanDoItAllWebAppInstallScripts.ps1 and Test-PostgreSql18Safety.ps1, plus new adoption behavior tests |
| Durable file publication and pending recovery | Existing DurableFileWriter tests; identify exact current test names from source |
| Canonical profile and recovery identity | ExistingDatabaseProfileReader/session and profile-switch tests; identify exact current test names |
| Dataset activation and restoration | DatasetActivationCommandTests, DatasetActivationServiceTests, DatasetActivationRestorationTests, DatasetActivationCommandProcessTests, DatasetActivationCoordinatorTests, DatasetActivationRestorationIntegrationTests |
| Secret continuity and transfer | DataProtectionKeyRingPortabilityTests, SecretMigrationTests, SecretPortabilityTests, SecretPortabilityIntegrationTests; add focused full-backup portability cases |
| Schema application authority | AppDbContextMigrationAuthorityTests and the smallest affected migration integration selection |
| New lifecycle behavior | Plan/status, ownership, journal/resume, package trust, adoption, backup/restore, launch gates, and compatibility tests owned by the new feature |

These are starting points, not instructions to run every listed class on every edit. Inspect actual project ownership and choose the narrowest behavior filter. Preserve existing tests unless their contract is intentionally changed; do not replace real failure checks with string-presence assertions or broad skips.

### Baseline and proof budgets

- Run a focused test after the owning change and rerun only when its source, dependency, environment, or contract is invalidated.
- Reuse one explicitly isolated PostgreSQL 18 test endpoint and its database leases across relevant lanes. The ordinary app/database on port 5032 is never a fixture.
- Create a separate native cluster or Docker volume only for a test that actually exercises that backend's lifecycle. Reuse that owned fixture across compatible cases.
- Keep logical fixture data small but representative: stable IDs, related rows, project files with non-ASCII names/content, encrypted values/history, storage bindings, pending/recent work, and two profiles where needed.
- Use bounded waits tied to observable conditions, not long sleeps. Keep migration/restore timeouts appropriate to measured fixture size and distinguish operation timeout from cleanup timeout.
- Keep a compact proof manifest and selected diagnostics. Target a small retained text proof set; do not commit full database dumps, executable distributions, raw vaults, repeated logs, or duplicate output graphs.
- Reuse a validated dependency download cache where appropriate; label it as an intentional cache and do not confuse it with a disposable database fixture.

## 2. Essential Windows flow matrix

Prove the applicable flows on a real supported Windows host. The final validation record must distinguish Passed, Failed, Blocked, NotImplemented, and NotApplicable. A missing Docker engine is a valid availability result only for the negative-path test; it does not count as proof of the managed Docker flow.

| Flow | Minimum observable proof |
| --- | --- |
| Fresh native install | No preinstalled SDK required; dedicated owned cluster; loopback/auth configuration; UI launch; create representative data; clean stop/restart with the same data and profile identity. |
| Fresh managed Docker install | Reachable Linux engine identified; owned labeled container/volume; pinned digest and expected PGDATA; start/restart retains data; unrelated resources unchanged. |
| External PostgreSQL attach | Exact existing database/profile attached; no server restart/create/drop; compatible least-privilege profile works; unavailable/credential/schema failures remain explicit. |
| Multiple profiles | At least two profiles, including external or inactive; switching uses canonical identity; incompatible/unavailable inactive profile cannot silently fall back; only selected resources mutate. |
| Legacy native adoption | Existing manifest/DPAPI/state read without reinitialization; custom roots and stable IDs retained; old/new launcher race prevented; same data and secrets after restart. |
| Legacy Docker adoption | Container/volume identity verified and preserved; Docker outage does not switch backend; conflicting names/labels/mounts refused. |
| Interrupted legacy initial setup | Pending-state parameters remain authoritative; missing final manifest cannot cause backend reselection or a fresh empty cluster. |
| App update | Signed payload stages separately; checkpoint and maintenance boundary established; explicit migration/validation; successful cutover preserves data and prevents duplicate effects. |
| Managed PG update | At least one real same-major update/restart scenario and the explicitly supported major edge; major upgrade uses a new target and validates restore before cutover. |
| Repair/reinstall | Corrupt/missing immutable application file repaired with exact retained data/credentials; repair does not initialize DB, reset keys, or delete a volume. |
| Backup and same-account restore | Matching DB/files/key material restored to new targets; representative data, file bytes, and secrets usable; original target preserved. |
| Portable encrypted restore | Different Windows user/machine boundary, or an equivalent isolated Windows-account fixture; DPAPI/key-ring/vault portability proved end to end, not just archive decryption. |
| Recovery without UI | Recovery/status works when MAUI/WebView2 is unavailable or the GUI exits; no dependency on the ordinary app host starting. |
| Default uninstall | Wizard and Windows Settings/package routes coordinate pending work, stop exclusively owned runtime and disable its startup/container restart policy; remove owned program/launch entries; retain authoritative data/checkpoints; external/shared resources unchanged. |
| Explicit permanent removal | Preview lists exact owned resources; wrong identity/shared use refuses deletion; proof uses only disposable fixtures. |
| Optional own-IPFS | When supported, use the pinned own-node artifact and verify identity/pins/key access across restart/recovery. When upstream capability is blocked, prove explicit unavailable state and successful installation without IPFS. |

For the PostgreSQL major edge, prefer the repository's documented 16-to-18 path where the selected packaging supports it. Unknown major/edge must fail before mutation. Do not claim every PostgreSQL major or every platform from one tested path.

External-server tests must include a profile that can read/write an already prepared application database but cannot create/drop databases. Capability reporting must distinguish that valid use from an unavailable automatic restore-to-new-database path.

## 3. Data preservation assertions

Use a common retained fixture to compare before/after successful update, failed update recovery, repair, reinstall, and restore:

- Stable entity and profile identifiers, ownership relationships, expected schema history, and application dataset binding.
- Representative CRM/project/workflow/chat/provider-history records using their owning readers.
- Exact project/attachment bytes and hashes, including non-ASCII text and names.
- Canonical workspace aliases, host-bound storage roots, and expected resolved physical paths.
- Existing database credentials, a vault-backed application secret, and retained Data Protection-dependent content.
- Pending job/operation state with a deterministic external-effect recorder; no production email/provider/remote calls.
- Optional own-IPFS identity, selected pinned CIDs, corresponding readable bytes, and required key/passphrase continuity.

Counts alone are insufficient for retained rows. Compare relevant identities/fields and owner-level read results. A fresh seed yielding the same number of rows is not data preservation.

Restore/clone validation must prove it cannot touch the original workspace. Seed a source-only sentinel file and access recorder, rebind the candidate through the real path owners, then verify all candidate reads/writes resolve to intended roots. A different DB name/port with original physical paths is a failing isolation test.

After a successful restore, restart again from published artifacts. This catches accidental reliance on process memory, temporary credentials, a leftover source checkout, or a still-running old dependency.

## 4. Crash and resume matrix

Inject failures at the shared lifecycle coordinator boundary rather than duplicating a huge cross-product for every backend. Then exercise the backend-specific risky boundaries with real processes.

| Interruption/failure point | Required invariant after resume |
| --- | --- |
| During download/extraction | Active release/data untouched; unverified staging cannot execute. |
| After durable intent but before resource creation | Resume reconciles identity and creates at most one owned resource. |
| After resource creation but before completion record | Existing matching resource adopted into the same operation; no duplicate cluster/volume. |
| During checkpoint creation | Incomplete checkpoint never marked verified; original installation remains recoverable. |
| After checkpoint, before migration | Resume uses the exact recorded checkpoint and source identities. |
| During migration | Partial/uncertain state blocks normal startup; safe resume or compensating restore preserves last recoverable copy. |
| After migration, before selection commit | Candidate validates or prior recovery unit returns coherently; no mixed file/DB state. |
| After selection publication, before final journal write | Reconcile observed selection and child-owner outcomes; do not blindly migrate or revert again. |
| While validating | No scheduler/import/agent external effects; validation failure cannot hide a write cutoff. |
| After WritesEnabled | Failed health probe does not automatically replace current data with an older checkpoint. |
| During cleanup | Completed usable installation remains selected; leftovers reported and bounded; retention cannot remove its last recovery point. |
| During updater self-update | Prior independent recovery executable and readable journal remain available. |

Include disk-full or injected I/O failure, file-in-use/antivirus-style replacement failure, canceled operation, missing credential, lost Docker connection, port conflict, wrong cluster version, tampered identity/manifest, and process termination.

At least one interruption test must kill the actual owned lifecycle process and resume in a fresh process. In-process exceptions alone cannot prove persistence, abandoned-lock handling, PID reuse protections, or absence of memory-only state.

Reuse existing durable-file fault injection and prepared activation/recovery fixtures. Test both normal rollback and the Unconfirmed path. Do not force ambiguous outcomes into Success for easier assertions.

## 5. Concurrency, effect fencing, and activation

Prove that:

1. Two independent UI/CLI processes cannot mutate the same installation concurrently.
2. The ordinary launcher refuses to start writers while a pending operation requires recovery.
3. A stale PID or a process using the configured port is not treated as owned.
4. A profile or physical target changed after planning invalidates the operation.
5. Existing activation SQL/file mismatch is diagnosed without minting a new identity.
6. Restore/reactivation preserves canonical finite-pool guards and rejects stale admissions.
7. Validation mode never starts the ordinary scheduler, imports, LLM dispatch, process recovery, or provider seeding.
8. Restoring a snapshot containing old pending work does not automatically repeat a recorded external effect.

Use an explicit effect counter/receipt fixture to assert zero calls during validation and the expected bounded behavior after final release. A mocked empty scheduler registered only in a test host does not prove the shipped validation entry point is safe.

## 6. Package trust and extraction negatives

Test the actual package verifier/extractor, not only the plan layer:

- Invalid/missing signature, wrong signer, wrong product/channel/architecture, modified payload, missing manifest entry, duplicate entry, and unauthorized downgrade.
- Traversal with slash and backslash, absolute/drive-relative paths, UNC/device paths, alternate data streams, reserved Windows names, case collisions, and trailing-dot/space aliasing.
- Symlink/hardlink/reparse-point escape and an existing reparse point substituted at the destination.
- Oversized entries, excessive count, decompression expansion, truncated archive, interrupted writes, and insufficient space.
- Attempt to overwrite secret/data/lifecycle roots or execute undeclared package content.
- Production channel rejects development trust material; the isolated development-signing fixture remains explicit.

Assert rejection before active-state mutation, owned staging cleanup/recovery status, and no writes outside the allowed root. Verify the actual published artifact on a clean Windows host, not only a locally built executable.

## 7. Secret and backup tests

Test backup creation/import with wrong recovery password, modified authenticated metadata, truncated ciphertext, missing historical keys, unavailable source DPAPI identity, unsupported secret-provider export, and incomplete backup coverage.

Before portable export, prove the source can decrypt the selected credential/content under its original security context. After import under the destination identity, prove app-profile connection, vault reference resolution, and historical encrypted content access without access to the source user's DPAPI files.

No test should weaken production protection to make portability pass. For example, replacing DPAPI with unprotected Development keys only proves that development configuration.

Scan retained evidence for unique synthetic secret sentinels as well as known credential patterns. Do not print connection strings, serialize SecureString contents, or retain decrypted staging. Failure diagnostics must explain missing provider/key access without revealing the material.

Distinguish a verified same-account checkpoint from a verified portable backup in both result objects and UI. If the full cross-account proof is blocked, record that capability as blocked and the precise remaining work; archive encryption alone is not completion.

## 8. UI evidence and degraded operation

Use the shipped UI behavior at the repository's supported large-desktop viewport where applicable. Cover the default native path, advanced Docker/external selection, readable plan, progress/cancellation state, conflict/error recovery, reinstall/repair, and backup/restore cutoff wording.

Use focused component tests for presentation logic and a small actual Windows package smoke for platform integration. Playwright can cover browser-rendered content, but it does not by itself prove a MAUI/WebView2 desktop host, shell launch, Windows shortcuts, or native prerequisite handling.

Exercise UI process exit while the worker has an operation record. Relaunch must show the same operation and recovery state. Exercise missing WebView2 or blocked GUI startup and invoke the independent CLI to inspect/resume the appropriate safe step. Do not remove the real machine's shared WebView2 installation merely to create this fixture.

Keep screenshots for major outcomes, not every intermediate click. Record which Windows host/package version produced them. Do not describe screenshots of a mockup as evidence of a working installer.

## 9. Mandatory static closure

Run the current documented portability-static procedure after final source changes, even though the full local test suite is excluded. At the researched baseline the commands are:

~~~powershell
$portabilityScan = Join-Path ([System.IO.Path]::GetTempPath()) (
    "candoitall-portability-{0}.json" -f [guid]::NewGuid().ToString("N")
)
python ./tools/Validation/Portability/test_enforce_portability_baseline.py
python ./tools/Validation/Portability/test_scan_artifacts_for_secrets.py
python -m unittest discover -s ./tools/Validation/Rendering -p "test_*.py"
python ./tools/Validation/Rendering/check_rendering_register.py --repo .
python ./tools/Validation/Portability/scan_portability.py --repo-root . --output $portabilityScan --tracked-only
python ./tools/Validation/Portability/enforce_portability_baseline.py --scan $portabilityScan --baseline ./tools/Validation/Portability/portability-risk-baseline.json
~~~

Check git status. If new protected files remain untracked, repeat the scan without --tracked-only so the complete proposed source is covered. Review every ADDED and STALE finding; fix genuine issues and rescan. An intentional Windows adapter belongs at an explicit platform boundary and must not create Windows assumptions in common lifecycle/product code.

Only after review may the baseline be refreshed with --write-baseline. Inspect its diff, then require a final enforcement pass without that option. Do not weaken patterns, omit new files, reuse an old scan, or call the gate CI-only. Review changed rendering-register entries separately; baseline enforcement does not replace that check.

## 10. Final GitHub CI and exact artifact identity

At the researched baseline, the CI workflow listens for pushes to main/development; pushing installer alone does not run the full gate. It also exposes workflow_dispatch with platform-scope choices split/full.

After focused local proof and static closure, run the final configured CI on the exact installer branch commit using the full scope. For example, after verifying the current workflow still has that input:

~~~text
gh workflow run ci.yml --ref installer -f platform-scope=full
~~~

Record branch, exact head SHA, workflow/run URL, input, completed job conclusions, and artifact hashes. A successful run for an earlier commit is not proof for later changes. If implementation requires a new Windows installer build/package smoke job, add the focused job and validate it without dropping existing product jobs.

Full product CI across existing OS targets detects regressions; it does not certify Linux/macOS installers that this Windows-only bundle does not implement. Keep these claims separate.

Do not claim GitHub CI passed if dispatch is blocked, the run is still pending, required jobs were skipped/canceled, or the exact artifact was not tested. Report a narrow remaining CI blocker without rerunning the entire suite locally as a substitute.

## 11. Resource cleanup and final report

Before creating fixtures, record ownership: exact native process identities/start times, cluster roots, database leases, Docker context/container/volume/network IDs and labels, ports, and temporary directories.

Cleanup belongs in finally/disposal and in crash resume. Stop only verified owned processes. Check that no retained consumer uses a volume before deleting it. Never prune Docker globally, delete the entire .artifacts directory, modify ordinary port 5032 state, or remove installed MCP tools.

On an unavailable Docker engine or locked path, retain the exact bounded cleanup record and report the blocked resources. Do not accumulate a replacement fixture per retry or report successful cleanup without verification.

The final evidence manifest should include:

- Source baseline and final implementation SHA.
- Implemented capabilities and explicit upstream/environment blockers.
- Affected production builds, focused filters, expected/actual discovery counts, and outcomes.
- Actual Windows native/Docker/external/adoption/update/backup/recovery proof.
- Verified backup protection/portability scope.
- Final no-write portability enforcement and rendering review result.
- Exact final GitHub CI run and package hashes.
- Cleanup confirmation and deliberately retained artifacts.

Use a concise summary plus links to the compact proof. Do not commit bulk runtime data merely to demonstrate effort.

## Sources

- [Repository agent rules](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/AGENTS.md)
- [Testing and static gate](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/testing.md)
- [CI workflow](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/.github/workflows/ci.yml)
- [Installed Windows operations](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/operations/installed-web-app.md)
- [Dataset restoration process contract](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/src/App/CanDoItAll.Web/Infrastructure/DatasetActivationRestorationCommand.cs)
- [Existing PostgreSQL preservation runbook](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/tools/dev/Migrate-PostgreSql16To18.md)
- [Secure configuration and vault profiles](https://github.com/fyziktom/CanDoItAll/blob/643489e293ae249f6f1e7f6eebc3316a02fda9b0/docs/secure-configuration.md)
