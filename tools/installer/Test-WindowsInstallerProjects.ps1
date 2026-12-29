#requires -Version 7.2
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))

function Test-Selection([string] $Project, [string] $Filter, [int] $Expected) {
    $path = Join-Path $repo "tests/Installer/$Project/$Project.csproj"
    $list = @(dotnet test $path --configuration Release --list-tests --filter $Filter /m:1 --nologo)
    $list | Write-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Cannot discover $Project."
    }
    $count = @($list | Where-Object { $_ -match '^\s+CanDoItAll\.Installer\.[\w.]+(?:\(.*\))?\s*$' }).Count
    if ($count -ne $Expected) {
        throw "Expected $Expected tests for $Filter, discovered $count."
    }
    dotnet test $path --configuration Release --no-build --no-restore --filter $Filter /m:1 --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Installer test selection failed: $Filter"
    }
}

Test-Selection 'CanDoItAll.Installer.Tests' 'FullyQualifiedName~CanDoItAll.Installer.Tests.InstallerIntegrityTests' 5
Test-Selection 'CanDoItAll.Installer.Tests' 'FullyQualifiedName~CanDoItAll.Installer.Tests.ManagerSetupTests' 21
Test-Selection 'CanDoItAll.Installer.Tests' 'FullyQualifiedName~PortableArchiveTests' 2
Test-Selection 'CanDoItAll.Installer.Tests' 'FullyQualifiedName~ReleaseVersionTests' 13
Test-Selection 'CanDoItAll.Installer.Ui.Tests' 'FullyQualifiedName~CanDoItAll.Installer.Ui.Tests.WizardTests' 14
Test-Selection 'CanDoItAll.Installer.Ui.Tests' 'FullyQualifiedName~StarterSelectionTests' 4
Test-Selection 'CanDoItAll.Installer.Database.Tests' 'FullyQualifiedName~WindowsPostgresTests&FullyQualifiedName!~CheckpointRoundTrip&FullyQualifiedName!~PortableRowsPreserveHistoryAndCanResumeBeforeOwnedPurge' 4
$previousLane = $env:CANDOITALL_INSTALLER_DATABASE_TEST
try {
    $env:CANDOITALL_INSTALLER_DATABASE_TEST = 'native'
    Test-Selection 'CanDoItAll.Installer.Database.Tests' 'FullyQualifiedName~WindowsPostgresTests.NativeCheckpointRoundTrip' 1
} finally {
    $env:CANDOITALL_INSTALLER_DATABASE_TEST = $previousLane
}
