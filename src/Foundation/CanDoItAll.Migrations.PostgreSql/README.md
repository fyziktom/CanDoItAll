# CanDoItAll.Migrations.PostgreSql

## Purpose

PostgreSQL EF Core migrations for the CanDoItAll application model.

## Project Type

- SDK: `Microsoft.NET.Sdk`
- Target framework(s): `net10.0`
- Validation command:

```powershell
dotnet build src/Foundation/CanDoItAll.Migrations.PostgreSql/CanDoItAll.Migrations.PostgreSql.csproj
```

## Dependencies

The authoritative project and package dependency list is in [CanDoItAll.Migrations.PostgreSql.csproj](CanDoItAll.Migrations.PostgreSql.csproj). This README focuses on the project's purpose, boundaries, and validation.

## Architecture Notes

This project owns provider-specific EF Core migration assets only. Runtime behavior belongs in Infrastructure or the owning product module.

`PostgreSqlAppDbContextFactory` uses the complete `CanDoItAll.Composition.ModuleAssemblies.All`
catalog. The Infrastructure compatibility factory requires that same catalog and fails
if it cannot be loaded. Model registration rejects partially loadable assemblies instead
of generating a subset schema.

Plugin and Scheduler tables are owned by this migration chain. Runtime startup does not
recreate them with separate SQL definitions. The CRM/HR lookup seed still runs after
migrations; it inserts missing lookup values without changing schema.

The beta chain starts at `20261201150509_InitialPostgreSqlBaseline`. It includes PostgreSQL defaults required by older writers, the deferred chat receipt constraint, the three custom indexes, `pg_trgm` and the cancellation-recovery seed. Physical column order and constraint names match the final pre-beta schema so a retained database can be compared with a fresh one.

Follow the [pre-beta database adoption and rollback runbook](../../../docs/operations/postgresql-beta-baseline.md) before starting a beta binary on retained developer data. Append future migrations through the complete design-time factory. Keep applied migrations immutable.

## Validation

Use the [isolated PostgreSQL 18 test service](../../../docs/testing.md#postgresql-test-server).

```powershell
dotnet test tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj --filter FullyQualifiedName~MigrationBootstrapIntegrationTests
dotnet ef migrations has-pending-model-changes --project src/Foundation/CanDoItAll.Migrations.PostgreSql --context AppDbContext
```
