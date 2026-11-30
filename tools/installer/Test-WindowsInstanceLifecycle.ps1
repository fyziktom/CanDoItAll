#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PackageRoot,
    [string] $NativePostgresArchive,
    [string] $ResumeFixture,
    [ValidateSet('Native','Docker')][string] $Backend = 'Native'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$cli = (Get-Item -LiteralPath (Join-Path $PackageRoot 'recovery/CanDoItAll.Installer.Cli.exe')).FullName
$owned = if ($ResumeFixture) { (Get-Item -LiteralPath $ResumeFixture).FullName } else {
    Join-Path ([IO.Path]::GetTempPath()) ('cdiw-' + [guid]::NewGuid().ToString('N').Substring(0,8))
}
$instance = Join-Path $owned 'Café local'
$checkpoint = Join-Path $owned 'recovery point'
$ownerPath = Join-Path $owned 'fixture-owner.json'
$resourceId = [guid]::NewGuid()
$owner = @{ id = $resourceId; root = $owned; instance = $instance; package = $PackageRoot }
if ($ResumeFixture) {
    $previousOwner = Get-Content -Raw -LiteralPath $ownerPath | ConvertFrom-Json
    $item = Get-Item -LiteralPath $owned
    if ($item.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -or
        $item.Name -notmatch '^cdiw-[0-9a-f]{8}$' -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $previousOwner.root -ne $owned -or $previousOwner.instance -ne $instance) {
        throw 'The requested test fixture cannot be reconciled.'
    }
    $resourceId = [guid]$previousOwner.id
} else {
    [IO.Directory]::CreateDirectory($owned) | Out-Null
    $owner | ConvertTo-Json | Set-Content -LiteralPath $ownerPath
}
Write-Host "Owned Windows instance fixture $owned ($resourceId)"

function New-Port {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    try {
        $listener.Start()
        return $listener.LocalEndpoint.Port
    } finally {
        $listener.Stop()
    }
}

function New-Worker([hashtable] $Request, [string] $Command = 'execute') {
    $info = [Diagnostics.ProcessStartInfo]::new($cli)
    $info.ArgumentList.Add($Command)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $info.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $process = [Diagnostics.Process]::Start($info)
    $process.StandardInput.Write(($Request | ConvertTo-Json -Compress -Depth 10))
    $process.StandardInput.Close()
    return $process
}

function Invoke-Request([hashtable] $Request, [string] $Command = 'execute') {
    $Request.version = 1
    if (!$Request.ContainsKey('operationId')) {
        $Request.operationId = [guid]::NewGuid()
    }
    $Request.instanceRoot = $instance
    $process = New-Worker $Request $Command
    try {
        $read = $process.StandardOutput.ReadToEndAsync()
        if (!$process.WaitForExit(900000)) {
            $process.Kill()
            throw "Timed out waiting for $($Request.action)."
        }
        $reply = $read.GetAwaiter().GetResult() | ConvertFrom-Json
        if ($process.ExitCode -ne 0 -and !($Command -eq 'status' -and $process.ExitCode -in 3,4)) {
            throw "Action $($Request.action): $($reply.outcome) $($reply.phase) $($reply.message)"
        }
        return $reply
    } finally {
        $process.Dispose()
    }
}

function Assert-Value($Actual, $Expected, [string] $What) {
    if ($Actual -ne $Expected) {
        throw "$What expected '$Expected', observed '$Actual'."
    }
}

$progressPath = Join-Path $owned 'fixture-progress.json'
$jobPath = Join-Path $instance 'state/operation.json'
$selectionPath = Join-Path $instance 'state/selection.json'
$cutoffFile = Join-Path $instance 'data/workspace/installer-checkpoint-proof.txt'
$cutoff = 'checkpoint cutoff'
$later = 'post-checkpoint work'

function Read-Json([string] $Path) {
    Get-Content -Raw -LiteralPath $Path | ConvertFrom-Json -AsHashtable
}

function Save-Progress {
    $bytes = [Text.Encoding]::UTF8.GetBytes(($progress | ConvertTo-Json -Depth 6))
    $temporary = $progressPath + '.' + [guid]::NewGuid().ToString('N')
    $stream = [IO.File]::Open($temporary, 'CreateNew', 'Write', 'None')
    try {
        $stream.Write($bytes)
        $stream.Flush($true)
    } finally {
        $stream.Dispose()
    }
    [IO.File]::Move($temporary, $progressPath, $true)
}

function Complete-Stage([int] $Number, [string] $Name) {
    Assert-Value $progress.completed ($Number - 1) 'Previous verification stage'
    $progress.completed = $Number
    Save-Progress
    Write-Host "Verified $Backend $Name for $resourceId."
}

function Get-OperationId([string] $Step) {
    if (!$progress.operations.Contains($Step)) {
        $progress.operations[$Step] = [guid]::NewGuid().ToString('D')
        Save-Progress
    }
    return $progress.operations[$Step]
}

function Read-Job {
    if (Test-Path -LiteralPath $jobPath -PathType Leaf) {
        return Read-Json $jobPath
    }
}

function Invoke-Step([string] $Step, [hashtable] $Request) {
    $id = Get-OperationId $Step
    $job = Read-Job
    $Request.operationId = $id
    if ($job -and $job.id -eq $id) {
        Assert-Value $job.action $Request.action 'Recorded worker action'
        if ($job.phase -ne 'finished') {
            return Invoke-Request @{action='resume';operationId=$id}
        }
        return Invoke-Request @{action='inspect'} 'status'
    }
    if ($job -and $job.phase -ne 'finished') {
        throw "Another unfinished operation owns this fixture: $($job.action) $($job.id) $($job.phase)."
    }
    if ($Request.action -eq 'install') {
        $plan = Invoke-Request $Request 'plan'
        $Request.planToken = $plan.planToken
    }
    return Invoke-Request $Request
}

function Require-Health {
    Assert-Value (Invoke-WebRequest -TimeoutSec 30 -Uri ("http://127.0.0.1:$($progress.webPort)/health")).StatusCode 200 'Product health'
}

function Measure-Cutoff {
    if (Test-Path -LiteralPath $cutoffFile -PathType Leaf) {
        return (Get-Content -Raw -LiteralPath $cutoffFile).Trim()
    }
}

function Interrupt-Update {
    $id = Get-OperationId 'update'
    $job = Read-Job
    $ownJob = $job -and $job.id -eq $id
    if ($ownJob -and $progress.interruptionRequested) {
        $status = Invoke-Request @{action='inspect'} 'status'
        Assert-Value $status.operationId $id 'Interrupted update ID'
        Assert-Value $status.outcome 'recoveryRequired' 'Independent crash diagnosis'
    } else {
        if ($ownJob -and $job.phase -eq 'finished') {
            throw 'The update completed without a recorded interruption.'
        }
        $command = if ($ownJob) { 'resume' } else { 'update' }
        $worker = New-Worker @{version=1;action=$command;operationId=$id;instanceRoot=$instance}
        try {
            $output = $worker.StandardOutput.ReadToEndAsync()
            $updateKey = ([guid]$id).ToString('N')
            $pending = Join-Path $instance ("checkpoints/$updateKey.pending-$updateKey")
            $clock = [Diagnostics.Stopwatch]::StartNew()
            while (!(Test-Path -LiteralPath $pending -PathType Container) -and !$worker.HasExited -and $clock.Elapsed.TotalMinutes -lt 10) {
                Start-Sleep -Milliseconds 50
            }
            if ($worker.HasExited) {
                $reply = $output.GetAwaiter().GetResult() | ConvertFrom-Json
                throw "Update exited before the checkpoint interruption: $($reply.outcome) $($reply.phase) $($reply.message)"
            }
            if (!(Test-Path -LiteralPath $pending -PathType Container)) {
                throw 'The update did not reach its pending checkpoint.'
            }
            $currentJob = Read-Job
            Assert-Value $currentJob.id $id 'Live update identity'
            Assert-Value $currentJob.phase 'databaseReady' 'Live update phase'
            $progress.interruptionRequested = $true
            Save-Progress
            $worker.Kill()
            $worker.WaitForExit()
            $status = Invoke-Request @{action='inspect'} 'status'
            Assert-Value $status.operationId $id 'Interrupted update ID'
            Assert-Value $status.outcome 'recoveryRequired' 'Independent crash diagnosis'
        } finally {
            $worker.Dispose()
        }
    }
    $progress.interruptionConfirmed = $true
    Save-Progress
}

function Get-FixtureDockerResources([string] $OwnerLabel) {
    $containers = @(docker ps -aq --filter "label=com.candoitall.owner=$OwnerLabel")
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect fixture containers.' }
    $volumes = @(docker volume ls -q --filter "label=com.candoitall.owner=$OwnerLabel")
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect fixture volumes.' }
    return @{ containers = $containers; volumes = $volumes }
}

function Test-DiscoveredInstance([string] $Kind) {
    $inventory = & $cli discover | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { throw 'Instance discovery failed.' }
    $matches = @($inventory.instances | Where-Object { $_.root -eq $instance })
    if ($matches.Count -ne 1 -or $matches[0].kind -ne $Kind) { throw "Expected one $Kind registration for the owned instance." }
}

function Test-InstanceLinks([bool] $Installed) {
    $identity = Read-Json (Join-Path $instance 'instance.json')
    $name = "$($identity.name).lnk"
    $desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) $name
    $menu = Join-Path ([Environment]::GetFolderPath('Programs')) "CanDoItAll/$name"
    Assert-Value (Test-Path -LiteralPath $desktop -PathType Leaf) $Installed 'Requested desktop shortcut'
    Assert-Value (Test-Path -LiteralPath $menu -PathType Leaf) $false 'Unselected Start menu shortcut'
    if ($Installed) {
        $shell = New-Object -ComObject WScript.Shell
        try {
            $link = $shell.CreateShortcut($desktop)
            try {
                Assert-Value $link.Arguments ('launch "' + $instance + '"') 'Shortcut instance'
                $icon = Join-Path $instance 'state/CanDoItAll.ico'
                Assert-Value ($link.IconLocation -replace ',\s*0$','') $icon 'Shortcut branded icon'
                Assert-Value (Get-FileHash -LiteralPath $icon).Hash (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot '../../src/Installer/Brand/CanDoItAll.ico')).Hash 'Corporate icon'
            } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) }
        } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
    }
}

$success = $false
try {
    if (Test-Path -LiteralPath $progressPath -PathType Leaf) {
        $progress = Read-Json $progressPath
        Assert-Value $progress.owner $resourceId 'Progress receipt owner'
        Assert-Value $progress.backend $Backend 'Progress receipt backend'
    } else {
        $webPort = New-Port
        $dbPort = New-Port
        while ($dbPort -eq $webPort) {
            $dbPort = New-Port
        }
        $apiPort = New-Port
        while ($apiPort -in $webPort,$dbPort) { $apiPort = New-Port }
        $progress = @{owner=$resourceId.ToString('D'); backend=$Backend; completed=0; webPort=$webPort; databasePort=$dbPort; apiPort=$apiPort
            operations=@{}; interruptionRequested=$false; interruptionConfirmed=$false}
        if ($ResumeFixture) {
            $identity = Read-Json (Join-Path $instance 'instance.json')
            $job = Read-Job
            Assert-Value $identity.postgres.backend $Backend 'Existing backend'
            $progress.webPort = $identity.webPort
            $progress.databasePort = $identity.postgres.port
            if ($job.action -eq 'backup') {
                $key = ([guid]$job.id).ToString('N')
                if (!(Test-Path -LiteralPath ($checkpoint + '.pending-' + $key)) -and
                        !(Test-Path -LiteralPath (Join-Path $checkpoint 'checkpoint.dpapi'))) {
                    throw 'The prior backup has no corresponding checkpoint evidence.'
                }
                $baseline = Read-Json $selectionPath
                Assert-Value $job.previous.profileId $baseline.profileId 'Recorded prior profile'
                Assert-Value $job.previous.datasetNamespace $baseline.datasetNamespace 'Recorded prior dataset'
                Assert-Value (Measure-Cutoff) $cutoff 'Original checkpoint evidence'
                $progress.completed = 1
                $progress.profile = $baseline.profileId
                $progress.dataset = $baseline.datasetNamespace
                $progress.cluster = $baseline.database.systemIdentifier
                $progress.operations.backup = $job.id
            } elseif ($job.action -eq 'install') {
                $progress.operations.install = $job.id
            } else {
                throw 'This fixture predates the progress receipt and its current operation cannot be identified.'
            }
        }
        Save-Progress
    }
    if ($progress.completed -lt 1) {
        $install = @{
            action='install';displayName='Lifecycle verification';webPort=$progress.webPort
            databaseMode=$Backend;databasePort=$progress.databasePort
            onboarding=@{workspaceName='Lifecycle verification';currencyCode='CZK';currencyCultureName='cs-CZ';promptOutputFormat='Markdown';teamKeys=@()}
        }
        if ($progress.Contains('apiPort')) {
            $install.shell = @{desktopShortcut=$true; startMenuShortcut=$false; api=@{address='loopback';port=$progress.apiPort}}
        }
        if ($NativePostgresArchive) {
            $install.nativePostgresArchive = (Get-Item -LiteralPath $NativePostgresArchive).FullName
        }
        if (!(Read-Job)) {
            $unbound = $install.Clone()
            $unbound.onboarding = $install.onboarding.Clone()
            $unbound.onboarding.teamKeys = @('dotnet-delivery')
            foreach ($command in 'plan', 'execute') {
                try {
                    $null = Invoke-Request $unbound $command
                    throw "The installer accepted starter teams without a provider during $command."
                } catch {
                    if ($_.Exception.Message -notlike '*Select OpenAI or Ollama and a model*') { throw }
                }
                if (Test-Path -LiteralPath (Join-Path $instance 'instance.json')) {
                    throw 'A rejected starter selection registered an instance.'
                }
            }
        }
        $installed = Invoke-Step 'install' $install
        Assert-Value $installed.outcome 'ready' 'Fresh install'
        Require-Health
        if ($progress.Contains('apiPort')) {
            $api = "http://127.0.0.1:$($progress.apiPort)"
            Assert-Value (Invoke-RestMethod -Uri "$api/api/access/status").apiEnabled $true 'Dedicated open API'
            Assert-Value (Invoke-WebRequest -Uri "$api/" -SkipHttpErrorCheck).StatusCode 404 'Operator UI excluded from API port'
            Assert-Value $installed.trace.steps[-1].phase 'finished' 'Final journal phase'
            Test-DiscoveredInstance 'managed'
            Test-InstanceLinks $true
        }
        $first = Read-Json $selectionPath
        if (!$first.profileId -or !$first.datasetNamespace) { throw 'Missing activated product identities.' }
        $progress.profile = $first.profileId
        $progress.dataset = $first.datasetNamespace
        $progress.cluster = $first.database.systemIdentifier
        Complete-Stage 1 'fresh install'
    }
    if ($progress.completed -lt 2) {
        if (!(Test-Path -LiteralPath $cutoffFile -PathType Leaf)) {
            if ($progress.operations.Contains('backup')) { throw 'Cannot replace the original cutoff of an existing backup.' }
            $cutoff | Set-Content -LiteralPath $cutoffFile
        }
        Assert-Value (Measure-Cutoff) $cutoff 'Original checkpoint evidence'
        $saved = Invoke-Step 'backup' @{action='backup';checkpointPath=$checkpoint}
        Assert-Value $saved.checkpointPath $checkpoint 'Durable checkpoint'
        if (!(Test-Path -LiteralPath (Join-Path $checkpoint 'checkpoint.dpapi') -PathType Leaf)) { throw 'The backup has no protected seal.' }
        Require-Health
        Complete-Stage 2 'checkpoint'
    }
    if ($progress.completed -lt 3) {
        $marker = Measure-Cutoff
        if ($marker -eq $cutoff) {
            $later | Set-Content -LiteralPath $cutoffFile
        } else {
            Assert-Value $marker $later 'Preserved post-checkpoint marker'
        }
        $null = Invoke-Step 'repair' @{action='repair'}
        Assert-Value (Measure-Cutoff) $later 'Repair preserves post-checkpoint data'
        Require-Health
        Complete-Stage 3 'repair'
    }
    if ($progress.completed -lt 4) {
        if (!$progress.interruptionConfirmed) {
            Interrupt-Update
        }
        $null = Invoke-Step 'update' @{action='update'}
        Assert-Value (Measure-Cutoff) $later 'Resumed update'
        Require-Health
        Complete-Stage 4 'interrupted update and forward resume'
    }
    if ($progress.completed -lt 5) {
        $restored = Invoke-Step 'restore' @{action='restore';checkpointPath=$checkpoint;confirmRestore=$true}
        Assert-Value (Measure-Cutoff) $cutoff 'Explicit restore cutoff'
        if (!(Test-Path -LiteralPath (Join-Path $restored.checkpointPath 'checkpoint.dpapi'))) { throw 'Pre-restore checkpoint missing.' }
        $current = Read-Json $selectionPath
        Assert-Value $current.profileId $progress.profile 'Retained profile ID'
        Assert-Value $current.database.systemIdentifier $progress.cluster 'Retained PostgreSQL cluster'
        if (!$current.datasetNamespace -or $current.datasetNamespace -eq $progress.dataset) { throw 'Restored data needs a fresh namespace.' }
        Require-Health
        Complete-Stage 5 'restore and new activation'
    }
    if ($progress.completed -lt 6) {
        $null = Invoke-Step 'retire' @{action='uninstall'}
        Assert-Value (Measure-Cutoff) $cutoff 'Uninstall retains data'
        Complete-Stage 6 'uninstall'
    }
    if ($progress.completed -lt 7) {
        $null = Invoke-Step 'reinstall' @{action='repair'}
        Assert-Value (Measure-Cutoff) $cutoff 'Reinstall retains data'
        Require-Health
        Complete-Stage 7 'reinstall'
    }
    if ($progress.completed -lt 8) {
        $null = Invoke-Step 'finalRetire' @{action='uninstall'}
        Assert-Value (Measure-Cutoff) $cutoff 'Final uninstall retains data'
        if ($progress.Contains('apiPort')) {
            Test-DiscoveredInstance 'retained'
            Test-InstanceLinks $false
        }
        Complete-Stage 8 'final uninstall'
    }
    $success = $true
} finally {
    if ($success) {
        if ($Backend -eq 'Docker') {
            $registered = (Get-Content -Raw -LiteralPath (Join-Path $instance 'instance.json') | ConvertFrom-Json).id
            $key = ([guid]$registered).ToString('N')
            $ownerLabel = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value + '/' + $key
            $resources = Get-FixtureDockerResources $ownerLabel
            foreach ($cid in $resources.containers) {
                docker rm $cid | Out-Null
                if ($LASTEXITCODE) { throw 'Could not remove registered fixture container.' }
            }
            foreach ($volume in $resources.volumes) {
                docker volume rm $volume | Out-Null
                if ($LASTEXITCODE) { throw 'Could not remove registered fixture volume.' }
            }
            $remaining = Get-FixtureDockerResources $ownerLabel
            if ($remaining.containers.Count -or $remaining.volumes.Count) { throw 'A fixture Docker resource remains.' }
        }
        $tree = Get-Item -LiteralPath $owned
        $ownerCheck = Get-Content -Raw -LiteralPath $ownerPath | ConvertFrom-Json
        if ($tree.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -or
            $ownerCheck.id -ne $resourceId -or $tree.FullName -ne $ownerCheck.root -or $tree.Name -notmatch '^cdiw-[0-9a-f]{8}$' -or
            $tree.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Fixture ownership no longer matches.' }
        $identity = Read-Json (Join-Path $instance 'instance.json')
        $index = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CanDoItAll/Installer/RegisteredInstances'
        $pointer = Join-Path $index (([guid]$identity.id).ToString('N') + '.json')
        if (Test-Path -LiteralPath $pointer) {
            if ((Get-Content -Raw -LiteralPath $pointer | ConvertFrom-Json) -ne $instance) { throw 'Fixture registration ownership changed.' }
            Remove-Item -LiteralPath $pointer
        }
        Remove-Item -LiteralPath $tree.FullName -Recurse -Force
        if (Test-Path -LiteralPath $owned) { throw 'Fixture cleanup did not complete.' }
    } else {
        Write-Host "Retained failing owned fixture for diagnosis and recovery: $owned"
    }
}
Write-Host "PASS ${Backend}: fresh install, health, checkpoint, repair, real worker interruption/resume, restore, reinstall and cleanup."
