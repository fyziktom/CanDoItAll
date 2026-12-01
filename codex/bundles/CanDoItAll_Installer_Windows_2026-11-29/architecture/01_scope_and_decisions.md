# Scope and architectural decisions

## 1. Product outcome

CanDoItAll Desktop is the installed user's entry point to one local CanDoItAll instance and its maintenance. It owns the desired installation configuration and a recoverable operation plan. The CanDoItAll engine remains the owner of product data, provider configuration, authoring, security and dataset semantics.

The initial experience should fit ordinary Windows users: download, open setup, choose recommended or custom setup, confirm the plan, install, open CanDoItAll. Repair and recovery remain discoverable later. Advanced options should be available without forcing every first-time user through database/server vocabulary.

This is a Windows implementation with architectural portability. It is not a claim that every future operating-system adapter already exists.

## 2. Decisions and permitted flexibility

| Decision | Direction | Flexibility |
|---|---|---|
| Repository and branch | Existing CanDoItAll repository, user-created installer branch | Hard user requirement |
| Primary platform | Windows x64 | Other OS packaging deferred |
| Wizard shell | MAUI Blazor Hybrid, Windows-only target initially | A documented concrete blocker can justify a simpler independent Blazor setup host, not an unplanned whole-app rewrite |
| Main product UI | Existing Web host opened in system browser | Avoid embedding untrusted product/browser navigation in installer WebView |
| Core execution | Platform-neutral C# lifecycle application library plus independent CLI | Names and exact project count are recommendations |
| Process lifetime | Long-running maintenance is independent of the wizard window | UI disconnect/reconnect must not duplicate the operation |
| App distribution | Prebuilt artifacts; Velopack for Windows shell distribution is preferred | Pin and validate a compatible tool version; no MSI/MSIX/Velopack overlap over the same files |
| PostgreSQL default | Dedicated per-user native instance | Docker/external are explicit choices; preserve existing recorded mode |
| IPFS | Optional CanDoItAll.IPFS engine | Capabilities are release-specific; Kubo rules do not describe this engine |
| First-run content | Minimal actual data plus explicitly selected starter content | Keep required distributed template assets; do not seed fake history |
| Identity/access | Local OS-user desktop default; existing API accounts only when configured honestly | Full SSR multi-user login/SSO is a separate product feature |
| Validation | Focused local work, final full GitHub CI | Mandatory static portability checks remain |
| Reuse | Small explicit libraries and written boundaries | No speculative plugin framework, reflection-based installer catalog or new generic repository |

## 3. Deliverable capabilities

### Required Windows behavior

- Install from an already built signed/trusted release source, or an explicitly labelled internal unsigned candidate. End users need neither source, SDK, build tools nor PowerShell development scripts.
- Detect the current Windows account, supported architecture, necessary system dependencies, owned existing installations, paths, ports and disk capacity.
- Preserve/adopt the existing Windows installer deployment with a reviewable identity map.
- Provision or reuse installer-owned native PostgreSQL; manage installer-owned Docker PostgreSQL when an available compatible engine is explicitly selected; connect an external supported PostgreSQL database.
- Create or connect optional IPFS only through a verified component contract. Distinguish fresh install, existing repository adoption and repository format update.
- Configure initial provider(s), secret references and intended defaults using the product's owner services.
- Respect explicit agent/team starter selections across restart and upgrade; preserve user-edited definitions, identity and history.
- Launch/open/stop the local instance, optionally start after logon, and expose usable status and diagnostics.
- Repair/reinstall binaries and registrations without resetting data, credentials or selected backend.
- Create and restore a consistent local recovery set. Provide a real encrypted portable export path, or accurately disable that action until its cross-account recovery is demonstrated.
- Perform application upgrades with a tested schema transition and recovery; handle PostgreSQL minor replacement and a bounded, tested major migration plan rather than arbitrary version guessing.
- Preserve data on ordinary uninstall. Full data deletion is separately selected and limited to verified owned resources.
- Recover after process death, power interruption, failed dependency start and failed validation.
- Produce a Windows installation candidate and an implementation/evidence note tied to final CI.

These are user journeys and correctness outcomes, not prescribed class-by-class tasks. The implementing agent may combine or sequence them efficiently.

### Constrained advanced behavior

A working Docker engine may be reused; installing Docker Desktop, WSL or accepting its license on the user's behalf is not part of the default setup. Probe availability and provide actionable recovery. Rootless/nonstandard Docker contexts need explicit capability detection rather than unconditional support claims.

External server upgrades and cluster-wide restores remain with their owners. The installer can initialize or migrate the application's dedicated database only within the selected scope and granted rights. An external dependency must not be converted into an installer-owned resource merely because a connection succeeds.

A known historical PostgreSQL 16-to-18 preservation path exists in the repository. Use it as evidence for a bounded supported transition if relevant to retained user installations. Ordinary current PostgreSQL 18 installs do not need a major upgrade just to use the new manager. Implemented transitions require executable restore evidence; unsupported majors are rejected before mutation.

### Deferred platform work

macOS: retain pure lifecycle contracts, portable component paths, typed secret-provider and process-owner abstractions, Razor UI reuse, and CLI. Later deliver Mac Catalyst native packaging, PostgreSQL/IPFS artifacts, credential integration, signing/notarization and actual-host recovery tests.

Linux: reuse core and CLI; later add explicit dependency provisioning/runbook and service integration. No requirement for a native MAUI Linux GUI.

Windows ARM64, machine-wide installations and shared system services are not silently covered by x64 per-user proof. They can be added later with their own artifact and ownership evidence.

## 4. Keep complexity at real boundaries

A separate project is justified for the UI, portable execution core, infrastructure adapters, Windows capabilities and a CLI/native entry point. A library per screen, a generic workflow framework, or a plugin for every installer step adds no value.

The desired reuse is architectural: another repository can copy the pattern and substitute its own product adapter, artifact catalog and defaults. Do not attempt to hide CanDoItAll facts behind hundreds of generic extension points. Name product-specific concepts honestly.

## 5. Hard invariants

1. The exact installation, account, database, data roots and containers are known before mutation.
2. A temporarily missing resource is never treated as consent to create an empty replacement.
3. Reinstall/repair preserve data and identity by default.
4. Successful file replacement does not prove data migration or activation succeeded.
5. A rollback point includes coherent authoritative data and the ability to decrypt it.
6. New normal work and external effects remain disabled through candidate validation.
7. After normal work resumes, silently restoring old data is prohibited.
8. Unsupported newer state is rejected without quarantine-and-reinitialize behavior.
9. Installation and product ownership are separate; the installer does not bypass domain mutation contracts.
10. Secrets are absent from release manifests, general operation logs, command-line arguments, diagnostic exports and source control.
11. New Windows projects do not force Windows/MAUI workloads into the existing portable restore/build graph.
12. Evidence is explicit about what was read, built, tested and actually installed.

## 6. Known product blockers that must inform implementation

The baseline source exposes two real onboarding mismatches: automatic agent/team seeding can undo checkbox choices, and existing API authentication is not a complete SSR login system. Resolve the first at the seed/import owner. Describe the second honestly and avoid expanding scope into full identity redesign.

CanDoItAll.IPFS has separate repository and NodeControl state versions and migration defects described in the dependency appendix. A health endpoint alone is not a proof of repository integrity. Do not advertise in-place automatic IPFS upgrades until the exact transition is tested.

The existing deployment-support manifest still contains a PostgreSQL 16 prerequisite while current install documentation/scripts use 18. Reconcile this narrowly with current evidence, without claiming that untested macOS deployment has become validated.

## 7. Sources

Repository evidence R01-R14 and external technology sources T01-T09 are listed in [the source catalog](../reference/11_sources.md). The implementation branch is the final authority for changed code; preserve these snapshot observations as rationale, not immutable assumptions.

