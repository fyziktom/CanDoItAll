# Package preparation and review

Date: 2026-11-29.
Artifact: CanDoItAll Windows installer implementation brief for Codex GPT-6.2 Astra max.

## What was prepared

A self-contained implementation brief for the existing CanDoItAll repository and the user's installer branch. It includes architectural decisions, project/process boundaries, Windows MAUI/Velopack publishing, lifecycle/recovery, a practical wizard, existing product integration owners, focused validation/CI policy, release operations, source evidence and a separate own-IPFS handoff.

The JSON documents are deliberately non-production examples. No installer binary, migration script, actual release manifest, signature, secret or successful runtime result is included.

## Review performed

An independent review of the main documents checked architectural consistency, scope, unnecessary process rigidity, Windows-only delivery, MAUI/product build separation, onboarding ownership, external PostgreSQL rights and rollback boundaries.

Corrections applied:

1. The implementation prompt and lifecycle documents consistently limit repository mutations to the authorized CanDoItAll scope. Required upstream IPFS changes are a precise handoff unless separately authorized.
2. Per-user process/ACL/DPAPI/IPC identity is distinguished from the existing trusted-local product web UI. Loopback binding does not authenticate a browser user by Windows SID.
3. The minimal persistent starter-content/no-demo policy is established before the first catalog read, rather than added only after an initial uncontrolled seed.
4. Fresh verified IPFS creation/same-format restart is distinguished from unsupported format migration/adoption. Optional component limitations do not block installation without the node.
5. Normal uninstall, including the Windows Settings route, coordinates active maintenance, stops exclusively owned runtime and disables its restart policy while retaining data and leaving external/shared services alone.

A separate review of lifecycle-related architecture, release operations and examples was incorporated before final archive delivery.

## Mechanical package checks

The final archive is checked for:

- UTF-8 readability and nonempty documents.
- Balanced Markdown fences and valid relative document links.
- Syntactically valid JSON, with every example explicitly marked illustrative and forbidden as production input.
- Pinned CanDoItAll and CanDoItAll.IPFS source-link paths present in the inspected Git trees.
- No accidental tool-citation tokens or inclusion of research caches, fetched source trees, runtime data or helper scripts.
- A single clean archive root, safe relative ZIP members and no symlink entries.
- File inventory, SHA-256 checksums, ZIP CRC integrity and extracted-content equality.

PACKAGE_MANIFEST.json and SHA256SUMS.txt identify the files included in this archive. Checksums establish package consistency, not code signing or a working application.

## Explicitly not performed

No source changes, commits, pushes, PRs, installer build, database setup/migration, IPFS migration, application tests, actual Windows installation, signing or GitHub CI run were performed while preparing this brief.

The future implementation must provide those relevant proofs itself. A document review is not evidence for a successful migration, portable backup or Windows package.

## Known preparation limits

The user-created installer branch was not exposed by the remote branch lookup/list during preparation. The prompt instructs Codex to inspect the actual local/remote checkout and use the existing branch without resetting or manufacturing its base.

Repository evidence is pinned to the main/development source snapshot and the own-IPFS snapshot listed in reference/10_repository_evidence.md. Legitimate later changes must be reconciled on the implementation branch.

macOS/Linux installer packages are deferred. Production signing credentials, release-feed configuration and own-IPFS migration/artifact capability remain implementation/environment inputs, not fabricated values in this package.

## Workflow intent

This review file records preparation of the brief. It is not a requirement for the implementing model to generate an equivalent review document at every stage. Continue autonomously, use affected local tests and mandatory static checks, then run the final full GitHub CI against the actual implementation head.
