#requires -Version 7.2
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]+$')][string] $TargetService,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]+$')][string] $ReferenceService
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$baseline = '20261201150509_InitialPostgreSqlBaseline'
$legacyHistory = '615d0bdd6829962780898eb897589388165ddb4fb15a2dd8c9ebf40c925c05c9'

function Read-Postgres([string] $Service, [string] $Sql) {
    $rows = $Sql | psql -X -w -qAt -v ON_ERROR_STOP=1 --dbname "service=$Service"
    if ($LASTEXITCODE -ne 0) {
        throw "PostgreSQL command failed for service '$Service'."
    }
    return $rows
}

function Get-SchemaHash([string] $Service) {
    $dump = pg_dump --no-password --schema-only --no-owner --no-privileges --restrict-key=CanDoItAllBeta --dbname "service=$Service"
    if ($LASTEXITCODE -ne 0) {
        throw "Schema dump failed for service '$Service'."
    }
    # Use the same client for both databases; patch-version banners do not describe schema.
    $schema = ($dump -cnotmatch '^-- Dumped from database version ') -join "`n"
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($schema)))
}

if ($TargetService -eq $ReferenceService) {
    throw 'Use a separate, freshly migrated reference database.'
}
foreach ($service in $ReferenceService, $TargetService) {
    $major = Read-Postgres $service "SELECT current_setting('server_version_num')::integer / 10000"
    if ($major -ne '18') {
        throw "Service '$service' must select PostgreSQL 18."
    }
}
$historySql = 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C"'
$reference = @(Read-Postgres $ReferenceService $historySql)
if ($reference.Count -ne 1 -or $reference[0] -cne $baseline) {
    throw "Reference must contain exactly the beta baseline '$baseline'."
}
if ((Get-SchemaHash $ReferenceService) -cne (Get-SchemaHash $TargetService)) {
    throw 'Schemas differ. Compare schema-only dumps and reconcile the stopped target on a restored copy.'
}
$target = @(Read-Postgres $TargetService $historySql)
if ($target.Count -eq 1 -and $target[0] -ceq $baseline) {
    Write-Output "Service '$TargetService' already has the verified beta baseline."
    return
}
$digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($target -join "`n"))))
if ($digest -ine $legacyHistory) {
    throw 'Expected the complete 70-migration pre-beta chain. Complete the predecessor upgrade before adoption.'
}
if ($PSCmdlet.ShouldProcess($TargetService, 'Replace the verified pre-beta EF migration history')) {
    Read-Postgres $TargetService @"
BEGIN;
SET LOCAL lock_timeout = '5s';
LOCK TABLE public."__EFMigrationsHistory" IN ACCESS EXCLUSIVE MODE;
DO `$adopt`$
BEGIN
    IF (SELECT encode(sha256(convert_to(string_agg("MigrationId", chr(10) ORDER BY "MigrationId" COLLATE "C"), 'UTF8')), 'hex')
        FROM public."__EFMigrationsHistory") IS DISTINCT FROM '$legacyHistory' THEN
        RAISE EXCEPTION 'Pre-beta migration history changed during adoption';
    END IF;
    DELETE FROM public."__EFMigrationsHistory";
    INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('$baseline', '10.0.14');
END
`$adopt`$;
COMMIT;
"@
    Write-Output "Service '$TargetService' now has the beta baseline."
}
