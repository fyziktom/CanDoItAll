# PostgreSQL beta baseline

Fresh installations apply `20261201150509_InitialPostgreSqlBaseline` once. Subsequent releases append migrations. The first beta replaces the 70 PostgreSQL migrations from `20260728161028_InitialPostgreSqlBaseline` through `20261122153403_AddDefinitionSharingOptions`. Their implementation, backfills and historical transition tests remain available at [the last pre-beta installer commit](https://github.com/fyziktom/CanDoItAll/tree/9f6725cb1aa79cb49e96abf15e6a0cdc450d37e4). The server version stays PostgreSQL 18. For a PostgreSQL 16 cluster, complete the [major-version migration](../../tools/dev/Migrate-PostgreSql16To18.md) first.

## Keep an existing developer database

1. Identify the exact instance, active database/profile, PostgreSQL server, workspace, file storage and keyring. Stop all application instances, agents and workers that can write to them, and keep schema migrations and administrative DDL offline throughout the cutover. Take a full custom-format `pg_dump` and back up matching profile files, workspace, activation records and secrets. Windows-managed instances can use their [checkpoint or portable export](windows-instance-manager.md). Prove that the backup restores into an isolated copy, with its matching keys.
2. Rehearse the following steps on that copy. If any of the 70 migration IDs are missing, start with the compatible predecessor binary and run its normal database bootstrap up through the linked commit. It runs the original backfills and, where supported, reconciles earlier squashes. Stop it before continuing. Investigate unrecognized branches, missing history, local tables or indexes, and incomplete backfills against their owning revision. Preserve local data and review any repair before applying it.
3. Create a separate empty reference database on PostgreSQL 18. From a checkout containing this baseline, set `CANDOITALL_MIGRATIONS_POSTGRES_CONNECTION` privately to **that reference database** and run the commands below. The target migration is explicit so the procedure also works after later migrations are appended. Use the repository SDK, matching EF Core 10 tooling and the usual sibling source dependencies.

```powershell
$project = './src/Foundation/CanDoItAll.Migrations.PostgreSql'
dotnet ef database update 20261201150509_InitialPostgreSqlBaseline --project $project --context AppDbContext
Remove-Item Env:CANDOITALL_MIGRATIONS_POSTGRES_CONNECTION
```

4. Configure two libpq service entries (for example `beta_reference` and `dev_clone`) with their exact database, host, port and user. Set `PGSERVICEFILE` to that private file. Supply credentials through the client password file or another private libpq mechanism. Both services must expose the canonical schema in `public`. Put the PostgreSQL 18 `pg_dump` and `psql` executables on PATH. Both dumps are taken with the same client. Preview, then apply the cutover.

```powershell
./tools/dev/Set-PostgreSqlBetaBaseline.ps1 -ReferenceService beta_reference -TargetService dev_clone -WhatIf
./tools/dev/Set-PostgreSqlBetaBaseline.ps1 -ReferenceService beta_reference -TargetService dev_clone
```

The tool checks the reference identity, compares complete schema-only dumps (including column order, defaults, indexes, constraints, sequences and extensions; excluding deployment-specific ownership and grants), and verifies the exact ordered predecessor history. If a check fails, compare the two `pg_dump --schema-only --no-owner --no-privileges --restrict-key=CanDoItAllBeta` outputs privately. Resolve the differences on the copy and repeat the preview. A missing history or a different branch needs a recovery decision from the database owner. The application reports the runbook path at startup.

The only write replaces the 70 history rows with one baseline row in a locked transaction. Repeating the tool on an already adopted, matching baseline succeeds. The operator keeps each database quiescent during the comparison and transaction.

5. Query `SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"`. Immediately after adoption, expect the single baseline and version `10.0.14`. Compare business row counts and retained identifiers or data-only dumps from before and after adoption. Start the matching beta twice, verify health and a retained workspace, project and credential-backed operation. Later binaries can now apply ordinary pending migrations.
6. Repeat the verified procedure for the real stopped instance after taking its own fresh backup. Keep the old recovery set and binary until acceptance. To roll back, stop the beta and restore the complete matching backup and binary. Preserve and reconcile writes made after the cutover before restoring. The beta baseline refuses EF downgrade to zero.

## Upgrade a registered workspace

For profiles already on the beta migration chain, keep the original hosting mode.
The web bootstrap and the offline `dataset-activation` command both read
`WebHost:Collaboration`. For Shared, use the same Mode, InstanceId, ProfileId and
workspace root as the original host. Stop other writers before offline activation.
Check these values in the environment of the command itself.

The application checks migration history and the existing hosting registration
before applying pending migrations. A beta dataset with an active lifecycle and
no hosting registration is personal. Starting it as Shared cannot convert it.

On normal startup and offline bootstrap, the activation record and the SQL
dataset must both be absent or identify the same active dataset before an
upgrade. Explicit attachment, reactivation and resumption instead check the
selection required by that operation. The offline `restore-previous` command
also checks the hosting identity before publishing the restored selection.
It does not apply migrations.

On a matching personal upgrade, normal readiness registers the mode in the
transaction that validates the existing installation. A fresh bootstrap registers
the mode in the activation transaction. Installed-host verification requires an
existing registration and performs no adoption.

If the host reports a conflicting identity, check the selected database, activation
record, storage root and configuration before retrying. Do not delete the hosting
row or edit migration history to bypass the check. If the registration is absent
on an installed profile, run the supported setup or migration procedure on a
restored copy first. Keep the matching application, database, workspace and
control-plane backup together. A failed activation after a successful schema
upgrade does not undo migrations.

## Start an empty developer instance

For disposable data, select a new, explicitly empty database and a new matching instance/data root. Normal installer or application bootstrap creates the baseline and initializes the instance. Keep existing database and files until the owner has verified the new instance and decided whether to retire them.
