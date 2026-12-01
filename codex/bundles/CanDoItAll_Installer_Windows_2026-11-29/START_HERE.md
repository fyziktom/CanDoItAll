# CanDoItAll Windows installer implementation brief

Prepared for **Codex GPT-6.2 Astra, max reasoning**, 29 November 2026.

This is one self-contained implementation brief for the existing **fyziktom/CanDoItAll** repository, target branch **installer**. It is a design and evidence package, not an implementation, a tested installer, a runnable migration, or a replacement for the repository's engineering instructions.

## User intent and delivery scope

Build a usable Windows installation and maintenance experience for ordinary CanDoItAll users. The same product should install, adopt an existing installation, repair, reinstall while preserving data, back up, restore, and perform supported updates. PostgreSQL is required; CanDoItAll.IPFS is optional. Native, installer-owned Docker, and external components have distinct ownership and capabilities.

Use a focused product implementation in the existing repository. Create separate solution projects/libraries so another project can later copy the architectural pattern. Do not build a generic installer framework, arbitrary-product plugin marketplace, or new repository.

The implemented and demonstrated platform is **Windows x64**. Keep lifecycle contracts and reusable UI free of unnecessary Windows coupling. macOS is the next intended desktop target; Linux may use the same CLI and a more technical installation path later. Do not spend this delivery implementing or packaging those platforms, and do not claim their installation has been validated. Preserve existing cross-platform application builds.

A **.NET MAUI Blazor Hybrid Windows shell** with a small reusable Razor UI library is the preferred native wizard. A self-contained CLI/recovery process remains independent of MAUI, WebView2 and the product database. The primary CanDoItAll UI continues to run as the existing web application and is opened in the system browser. The installer WebView is for trusted bundled setup UI only.

## Read this package efficiently

1. Read this file, `PROMPT_FOR_CODEX.md`, and `architecture/01_scope_and_decisions.md`.
2. Read `architecture/02_solution_and_runtime.md`, `architecture/03_windows_distribution.md`, and `architecture/04_lifecycle_recovery.md` before choosing boundaries.
3. Use `product/05_wizard.md` and `product/06_onboarding_and_ownership.md` for the real setup behavior and existing owner seams.
4. Use `implementation/07_execution_strategy.md`, `implementation/08_validation_and_ci.md`, and `implementation/09_release_and_operations.md` while implementing.
5. Consult `reference/10_repository_evidence.md`, `reference/11_sources.md`, and `reference/12_ipfs_dependency_handoff.md` when touching those areas.

The examples are illustrative design data, not approved production schemas or executable configurations. Implement and validate the actual contracts in C#.

## How to interpret the guidance

**User requirements** are fixed: Windows first; target installer branch; separate solution projects; a useful wizard; preserve valuable data; focused local tests; final broad validation in GitHub CI; autonomy appropriate to this model.

**Correctness invariants** are fixed: explicit resource ownership, no silent empty-database fallback, no secret disclosure, controlled schema changes, proven recovery, no falsely claimed protection/validation.

**Design choices** are proposals. Project names, interface shapes, screen grouping, exact file layout and implementation order may change if the result is simpler and still meets the intent. Record material changes briefly in the final implementation note. Do not seek approval for routine engineering decisions.

**Roadmap outcomes** are not stop gates. Work continuously, group changes sensibly, parallelize independent work, and resolve findings without waiting at every phase. Do not create a document, review loop, bundle number or fixed test count for every intermediate step. A small final note plus useful test evidence is enough.

Existing repository safety, ownership and required static checks still apply. The user's specific instruction overrides any older bundle suggestion to run the full local test suite: run affected tests locally, then the final full pipeline in GitHub CI. Do not disable gates or edit tests merely to avoid a genuine failure.

## Branch and baseline

Remote source review on 2026-11-29 found:

- CanDoItAll main: `643489e293ae249f6f1e7f6eebc3316a02fda9b0`.
- CanDoItAll development: `5dc4aad779153d97fef87abab928dd9d3a338eb4`.
- Both point to tree `a0dd0f47212cafdb3934f718deab63f6b45000cd`.
- CanDoItAll.IPFS main: `1869a78e45ea6591a7c5acb24ac83f7401685711`.
- The user reports creating **installer**. GitHub branch lookup and listing did not expose it during preparation. It may exist locally or become visible later.

Inspect the actual checkout, worktree changes, local branches and fetched remote refs. Use the user's existing installer branch. Do not reset user changes, replace the branch, infer a different base, or implement on main/development. The SHAs above are evidence anchors, not instructions to reset to old commits. If installer is genuinely absent after local and remote discovery, report that precise branch/base blocker; continue non-mutating assessment where useful. Do not silently manufacture a replacement branch.

Refresh relevant facts against the selected branch once. Reuse unchanged evidence; do not repeat the whole analysis by default.

## Meaning of done

A Windows user can install a prebuilt artifact without a source checkout, SDK, Node.js or development MCP tools; select supported options; launch CanDoItAll; and later repair or perform a supported update without losing data.

A deliberately interrupted stateful update can be reconciled and either completed or safely recovered using the independent recovery process. Automatic fallback is limited to the protected interval before new writes or external effects are enabled.

Template selections are respected after restart. Unselected optional agent packs do not reappear through implicit seeding. Existing edited definitions/history are preserved. Provider setup uses real credential and provider owners. API accounts are not presented as a nonexistent full SSR login system.

The Windows package and tests are built from the final source. A final GitHub CI run is tied to the final implementation commit. CI failure, skipped scenarios, unavailable Docker, missing signing credentials and unsupported optional dependency migrations are described accurately, not converted into a green status.

## What not to build in this delivery

- Native macOS or Linux installer packages, mobile apps, App Store distribution.
- A replacement main application UI or a new full multi-user/SSO system.
- A new generic domainless installer platform.
- A replacement for existing provider, secret, project, template or dataset owners.
- An automatic installer for every optional development/AI tool.
- A new local full-suite validation ritual.

A real product limitation is allowed to remain explicit; a simulated implementation or a hidden unsafe fallback is not.

