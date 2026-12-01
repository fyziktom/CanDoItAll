# CanDoItAll Agent Instructions

Read [the engineering instructions](.github/copilot-instructions.md) for code style,
architecture, ownership, and integration rules.

Use `$apply-candoitall-shared-standards` for CI/test repairs and repository conventions.
Canonical shared guidance and reusable skills live in `CanDoItAll.SharedInfo`; keep
repository-specific scanners, baselines, and test commands here.

## Validation Closure

Before repairing tests or changing source, build/configuration, or validation tooling,
read [Testing](docs/testing.md) and the current [CI workflow](.github/workflows/ci.yml).

Run the `portability-static` procedure in [Testing](docs/testing.md#portability-static-gate)
when repairing tests or changing protected files, including supporting production edits
and changes brought in by a merge. Running only affected tests or leaving the full suite
to CI does not waive this static gate.

Review all added/stale findings, repair genuine portability defects, and regenerate the
scan after source edits. Refresh intentional, reviewed baseline deltas in the same
change, inspect the diff, and require final enforcement without `--write-baseline`.
Report that result alongside the focused tests; do not claim completion while it fails.

## PostgreSQL migrations

Append new migrations after the beta baseline. Use the complete design-time model in
`CanDoItAll.Migrations.PostgreSql`. Follow the [pre-beta cutover procedure](docs/operations/postgresql-beta-baseline.md)
for retained profiles before starting the new host or installer.

## Development Build And Fixture Reuse

Use the standard `Debug` and `Release` configurations and refresh their existing `bin`
and `obj` outputs after changes. Never create a configuration or output directory named
after a bundle, stage, attempt or build. Serialize builds that share outputs; release an
owned host's file locks before rebuilding. Historical custom-configuration commands are
execution records, not instructions for new work.

For UI iteration, reuse dotnetwatch for the relevant application or lightweight sandbox
when hot reload is useful. Build and validate the final candidate with the same standard
configuration. Follow [development build and fixture reuse](docs/testing.md#development-build-and-fixture-reuse).

Reuse a suitable explicitly isolated test server and its database leases across related
lanes. Do not create a Docker stack for every bundle or stage. A dedicated temporary
fixture needs a concrete test requirement and cleanup after its last use. Preserve the
ordinary application/database on 5032 and installed MCP tooling.

## Temporary Resource Cleanup

Follow [bundle resource cleanup](docs/testing.md#bundle-resource-cleanup) for every bundle
run, including recovery after a crash. Record ownership before creating containers,
volumes, networks, processes or temporary directories. Clean them up after their last
required use and verify cleanup before closing the bundle. Keep only the reviewed proof
needed by its validation record.

Preserve the ordinary instance on port 5032, its databases, useful unrelated containers,
and installed MCP tools. Never prune Docker globally or delete the entire `.artifacts`
directory: it also contains persistent tool installations. If cleanup is blocked, record
the exact remaining resources and resolve or explicitly report the blocker; do not claim
cleanup succeeded or keep accumulating replacement fixtures.

## UI and module boundaries

[UI component seams](docs/architecture/ui-component-seams.md) is the canonical guidance for
separating a feature's rendering from the host that owns its state, its reads and its
writes: placement, the seam contracts, state and effect ownership, mutation outcomes,
reconciliation after a commit, the scenario host and the proof layers. Read it before
extracting a renderer, adding a workspace surface or changing an editor's lifetime.

The module-decoupling and CRM / HR extraction records under
[docs/architecture](docs/architecture) describe what each completed slice did and what it
left with its original owner.
