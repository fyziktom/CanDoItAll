#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $CandidateRoot,
    [Parameter(Mandatory)] [string] $ExpectedRelease,
    [switch] $InstallSetup,
    [switch] $RequireNativeAutomation
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sourceRevision = git -C $repo rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot identify the release source revision.' }
$paths = @(git -C $repo -c core.quotePath=false ls-tree -r --name-only $sourceRevision -- Templates)
if ($LASTEXITCODE -ne 0 -or $paths -cnotcontains 'Templates/Agents/manifest.json') {
    throw 'The committed application template inventory is required for candidate verification.'
}
$expectedTemplates = [Collections.Generic.HashSet[string]]::new([string[]]$paths, [StringComparer]::Ordinal)
$root = (Get-Item -LiteralPath $CandidateRoot).FullName
$distribution = Join-Path $root 'distribution'
$setup = @(Get-ChildItem -LiteralPath $distribution -File -Filter '*Setup.exe')
$portable = @(Get-ChildItem -LiteralPath $distribution -File -Filter '*.zip')
if ($setup.Count -ne 1 -or $portable.Count -ne 1) {
    throw 'Expected one Windows setup executable and one portable archive.'
}
if ($setup[0].VersionInfo.ProductVersion -cne $ExpectedRelease) {
    throw 'The setup confirmation must display the packaged release version.'
}
$archive = [IO.Compression.ZipFile]::OpenRead($portable[0].FullName)
try {
    $names = [Collections.Generic.Dictionary[string, IO.Compression.ZipArchiveEntry]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $archive.Entries) {
        $name = $entry.FullName.Replace('\','/')
        if (!$names.TryAdd($name, $entry)) {
            throw "Duplicate archive path: $name"
        }
    }
    $manifests = @($names.Keys | Where-Object { $_ -match '(^|/)release\.json$' } | Where-Object {
        $prefix = $_.Substring(0, $_.Length - 'release.json'.Length)
        $names.ContainsKey($prefix + 'CanDoItAll.Installer.Desktop.exe')
    })
    if ($manifests.Count -ne 1) {
        throw 'The actual portable archive has no unique installable release.'
    }
    $metadata = $manifests[0]
    $prefix = $metadata.Substring(0, $metadata.Length - 'release.json'.Length)
    foreach ($required in 'recovery/CanDoItAll.Installer.Cli.exe','recovery/coreclr.dll','coreclr.dll','Microsoft.ui.xaml.dll',
            'wwwroot/index.html','wwwroot/_framework/blazor.webview.js','wwwroot/_content/CanDoItAll.Installer.Ui/wizard.css') {
        if (!$names.ContainsKey($prefix + $required)) {
            throw "Incomplete Windows archive: $required"
        }
    }
    $reader = [IO.StreamReader]::new($names[$metadata].Open())
    try {
        $manifest = ConvertFrom-Json -InputObject $reader.ReadToEnd()
    } finally {
        $reader.Dispose()
    }
    if ($manifest.version -ne 2 -or $manifest.release -cne $ExpectedRelease -or $manifest.sourceCommit -cne $sourceRevision) {
        throw 'The archived application has a different release identity.'
    }
    $payloadPrefix = $prefix + 'payload/'
    $templatePrefix = $payloadPrefix + 'Templates/'
    $templates = [string[]]@($names.Keys | Where-Object {
        $_.StartsWith($templatePrefix, [StringComparison]::OrdinalIgnoreCase) -and !$_.EndsWith('/')
    } | ForEach-Object { $_.Substring($payloadPrefix.Length) })
    if (!$expectedTemplates.SetEquals($templates)) {
        throw "The archive must contain exactly the $($expectedTemplates.Count) template files tracked by the source revision."
    }
    $archivedCount = @($names.Keys | Where-Object { $_.StartsWith($payloadPrefix, [StringComparison]::Ordinal) -and !$_.EndsWith('/') }).Count
    if ($manifest.files.Count -ne $archivedCount -or $archivedCount -eq 0) {
        throw 'The archived application inventory is incomplete.'
    }
    $ipfsPrefix = $prefix + 'ipfs/'
    $ipfsCount = @($names.Keys | Where-Object { $_.StartsWith($ipfsPrefix, [StringComparison]::Ordinal) -and !$_.EndsWith('/') }).Count
    if ($ipfsCount -ne $manifest.ipfsFiles.Count -or
            !$names.ContainsKey($ipfsPrefix + 'CanDoItAll.IPFS.NodeControl.exe') -or
            !$names.ContainsKey($ipfsPrefix + 'node/CanDoItAll.IPFS.Engine.exe')) {
        throw 'The archive must contain the complete optional IPFS distribution.'
    }
    foreach ($part in @(@{Root=$payloadPrefix; Files=$manifest.files}, @{Root=$ipfsPrefix; Files=$manifest.ipfsFiles})) {
      foreach ($file in $part.Files) {
        $key = $part.Root + $file.path
        if (!$names.ContainsKey($key) -or $names[$key].Length -ne $file.length) {
            throw "Missing or changed archived file: $($file.path)"
        }
        $stream = $names[$key].Open()
        try {
            $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))
            if ($hash -ine $file.sha256) {
                throw "Content hash mismatch: $($file.path)"
            }
        } finally {
            $stream.Dispose()
        }
      }
    }
} finally {
    $archive.Dispose()
}

$absent = Join-Path ([IO.Path]::GetTempPath()) ('CanDoItAll-absent-' + [guid]::NewGuid().ToString('N'))
$cli = Join-Path $root 'package/recovery/CanDoItAll.Installer.Cli.exe'
$inventory = & $cli discover | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $inventory.bundledVersion -cne $ExpectedRelease) {
    throw 'Instance discovery must report the verified bundled release.'
}
$reply = & $cli status $absent | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $null -eq $reply -or $reply.version -ne 1 -or (Test-Path -LiteralPath $absent)) {
    throw 'A status-only request must return a versioned result without creating an instance.'
}
Write-Host "Verified $archivedCount payload files from the distributable archive and independent CLI status for $ExpectedRelease."

if (!$InstallSetup) {
    return
}

$defaultPackage = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CanDoItAll.InstanceManager'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CanDoItAll.InstanceManager'
if ((Test-Path -LiteralPath $defaultPackage) -or (Test-Path -LiteralPath $uninstallKey)) {
    throw 'An instance manager shell is already installed for this user. Use a clean Windows account for setup verification.'
}
$ownedName = 'CanDoItAll-setup-' + [guid]::NewGuid().ToString('N')
$ownedRoot = Join-Path ([IO.Path]::GetTempPath()) $ownedName
$installRoot = Join-Path $ownedRoot 'CanDoItAll installé'
Write-Host "Owned setup fixture: $ownedRoot"
[IO.Directory]::CreateDirectory($ownedRoot) | Out-Null

function Invoke-InstallerTool([string] $File, [string[]] $Arguments, [int] $ExpectedExitCode = 0,
        [string] $WorkingDirectory, [scriptblock] $AfterStart) {
    $start = [Diagnostics.ProcessStartInfo]::new($File)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    if ($WorkingDirectory) {
        $start.WorkingDirectory = $WorkingDirectory
    }
    foreach ($argument in $Arguments) {
        $start.ArgumentList.Add($argument)
    }
    $child = [Diagnostics.Process]::Start($start)
    try {
        if ($AfterStart) {
            & $AfterStart $child
        }
        if (!$child.WaitForExit(300000) -or $child.ExitCode -ne $ExpectedExitCode) {
            throw "Setup verification tool failed: $([IO.Path]::GetFileName($File))."
        }
    } finally {
        if (!$child.HasExited) {
            $child.Kill($true)
            if (!$child.WaitForExit(10000)) {
                throw "Setup verification process $($child.Id) did not stop."
            }
        }
        $child.Dispose()
    }
}

function Assert-ManagerPrompt([string] $Folder) {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    $start = [Diagnostics.ProcessStartInfo]::new($setup[0].FullName)
    $start.UseShellExecute = $false
    $start.ArgumentList.Add('--installto')
    $start.ArgumentList.Add($Folder)
    $child = [Diagnostics.Process]::Start($start)
    try {
        $deadline = [Diagnostics.Stopwatch]::StartNew()
        while ($child.MainWindowHandle -eq [IntPtr]::Zero) {
            if ($child.HasExited -or $deadline.Elapsed.TotalSeconds -gt 20) {
                throw 'The manager update prompt did not open.'
            }
            Start-Sleep -Milliseconds 100
            $child.Refresh()
        }
        $window = [Windows.Automation.AutomationElement]::FromHandle($child.MainWindowHandle)
        $expected = @{ Installed='0.0.0-0'; Incoming=$ExpectedRelease; Continue='Update manager'; Cancel='Cancel' }
        foreach ($name in $expected.Keys) {
            $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $name)
            $control = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
            if (!$control -or $control.Current.Name -cne $expected[$name]) {
                throw "Unexpected or missing manager prompt value for $name."
            }
        }
        if (!$child.CloseMainWindow() -or !$child.WaitForExit(5000) -or $child.ExitCode -ne 0) {
            throw 'Closing the manager prompt must cancel setup.'
        }
    } finally {
        if (!$child.HasExited) {
            $child.Kill()
        }
        $child.Dispose()
    }
}

try {
    $guardRoot = Join-Path $ownedRoot 'Newer manager'
    $current = Join-Path $guardRoot 'current'
    [IO.Directory]::CreateDirectory($current) | Out-Null
    $manifestPath = Join-Path $current 'sq.version'
    $manager = Join-Path $current 'CanDoItAll.Installer.Desktop.exe'
    $stub = Join-Path $guardRoot 'Update.exe'
    [IO.File]::WriteAllText($stub, 'stub')
    [IO.File]::WriteAllText($manager, 'manager')
    [IO.File]::WriteAllText($manifestPath, '<package><metadata><id>CanDoItAll.InstanceManager</id><mainExe>CanDoItAll.Installer.Desktop.exe</mainExe><version>99999.0.0</version></metadata></package>')
    $before = (Get-FileHash -LiteralPath $manifestPath).Hash
    Invoke-InstallerTool $setup[0].FullName @('--silent','--installto',$guardRoot) -ExpectedExitCode 1
    if ((Get-FileHash -LiteralPath $manifestPath).Hash -cne $before) {
        throw 'The launcher changed a newer manager.'
    }
    $metadata = [IO.File]::ReadAllText($manifestPath).Replace('99999.0.0','0.0.0-0')
    [IO.File]::WriteAllText($manifestPath, $metadata)
    if ($RequireNativeAutomation) {
        Assert-ManagerPrompt $guardRoot
        if ([IO.File]::ReadAllText($manifestPath) -cne $metadata) {
            throw 'Cancelling setup changed the existing manager.'
        }
    }
    $dead = Join-Path $guardRoot '.dead'
    $sentinel = Join-Path $guardRoot 'unrelated.txt'
    [IO.File]::WriteAllText($dead, '')
    [IO.File]::WriteAllText($sentinel, $ownedName)
    Invoke-InstallerTool $setup[0].FullName @('--silent','--installto',$guardRoot,'--log',(Join-Path $ownedRoot 'guard.log')) -ExpectedExitCode 1
    if (![IO.File]::Exists($dead) -or [IO.File]::ReadAllText($sentinel) -cne $ownedName -or [IO.File]::ReadAllText($manifestPath) -cne $metadata) {
        throw 'Setup changed a nonempty manager folder containing a stale .dead marker.'
    }

    Invoke-InstallerTool $setup[0].FullName @('--silent','--installto',$installRoot,'--log',(Join-Path $ownedRoot 'logs/setup.log'))
    $installed = Join-Path $installRoot 'current'
    $installedManager = Join-Path $installed 'CanDoItAll.Installer.Desktop.exe'
    $managerHash = (Get-FileHash -LiteralPath $installedManager).Hash
    $retryLog = Join-Path $ownedRoot 'replacement.log'
    [IO.File]::WriteAllText($retryLog, ('x' * (1MB + 1)) + [Environment]::NewLine)
    $probe = Join-Path $installed 'recovery/locked-probe.tmp'
    $handle = [IO.File]::Open($probe, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::ReadWrite)
    try {
        Invoke-InstallerTool $setup[0].FullName @('--silent','--installto',$installRoot,'--log',$retryLog) -WorkingDirectory $installed -AfterStart {
            param([Diagnostics.Process] $launcher)
            $timer = [Diagnostics.Stopwatch]::StartNew()
            while (!$launcher.WaitForExit(50) -and $timer.Elapsed.TotalSeconds -lt 300) {
                if (![IO.File]::Exists($retryLog)) {
                    continue
                }
                try {
                    $stream = [IO.File]::Open($retryLog, 'Open', 'Read', [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
                } catch [IO.IOException] {
                    # The package writer can hold the log exclusively until its first attempt exits.
                    if (($_.Exception.HResult -band 0xffff) -ne 32) {
                        throw
                    }
                    continue
                }
                $reader = [IO.StreamReader]::new($stream)
                try {
                    if ($reader.ReadToEnd().Contains('Manager directory busy; retrying')) {
                        $handle.Dispose()
                        return
                    }
                } finally {
                    $reader.Dispose()
                }
            }
            throw 'Setup did not retry the locked manager replacement.'
        }
    } finally {
        $handle.Dispose()
    }
    if ([IO.File]::Exists($probe) -or (Get-FileHash -LiteralPath $installedManager).Hash -cne $managerHash -or
            ![IO.File]::Exists((Join-Path $installRoot 'Update.exe')) -or ![IO.File]::Exists((Join-Path $installed 'sq.version'))) {
        throw 'The retry did not replace the locked installation with the packaged manager.'
    }

    Remove-Item -LiteralPath $installedManager
    Invoke-InstallerTool $setup[0].FullName @('--silent','--installto',$installRoot,'--log',(Join-Path $ownedRoot 'repair.log'))
    if ((Get-FileHash -LiteralPath $installedManager).Hash -cne $managerHash) {
        throw 'Repair did not restore the packaged manager executable.'
    }
    $installedCli = Join-Path $installed 'recovery/CanDoItAll.Installer.Cli.exe'
    $installedStatus = & $installedCli status $absent | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $installedStatus.phase -ne 'Absent' -or (Test-Path -LiteralPath $absent)) {
        throw 'The installed recovery tool failed its read-only preflight.'
    }
    $request = @{ version=1; action='plan'; plannedAction='install'; operationId=[guid]::NewGuid(); instanceRoot=$absent }
    $plan = $request | ConvertTo-Json -Compress | & $installedCli plan | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $plan.outcome -ne 'completed' -or !$plan.planToken -or (Test-Path -LiteralPath $absent)) {
        throw 'The installed CLI could not verify its own packaged application and create a read-only plan.'
    }
    & (Join-Path $PSScriptRoot 'Test-WindowsWizard.ps1') -PackageRoot $installed -RequireNativeAutomation:$RequireNativeAutomation
} finally {
    $updater = Join-Path $installRoot 'Update.exe'
    if (Test-Path -LiteralPath $updater -PathType Leaf) {
        Invoke-InstallerTool $updater @('--silent','uninstall')
    }
    if ((Test-Path -LiteralPath (Join-Path $installRoot 'current/CanDoItAll.Installer.Desktop.exe')) -or (Test-Path -LiteralPath $uninstallKey)) {
        throw "Shell uninstall requires attention. Owned setup fixture: $ownedRoot"
    }
    $owned = Get-Item -LiteralPath $ownedRoot
    if ($owned.FullName -ne [IO.Path]::GetFullPath($ownedRoot) -or $owned.Name -cne $ownedName -or
            ($owned.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected setup fixture identity.'
    }
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        try {
            if (Test-Path -LiteralPath $owned.FullName) {
                Remove-Item -LiteralPath $owned.FullName -Recurse -Force -ErrorAction Stop
            }
            break
        } catch [IO.IOException] {
            if ($attempt -eq 29) {
                throw
            }
            [Threading.Thread]::Sleep(500)
        }
    }
}
Write-Host 'Verified per-user setup, locked replacement, repair, installed release verification, WebView2 and degraded startup, and shell uninstall.'
