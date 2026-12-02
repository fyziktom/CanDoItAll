#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Export','Import')][string] $Stage,
    [Parameter(Mandatory)][string] $PackageRoot,
    [Parameter(Mandatory)][string] $Exchange,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9-]{6,64}$')][string] $TestId,
    [string] $NativePostgresArchive,
    [ValidateSet('Native','Docker')][string] $Backend = 'Native',
    [switch] $RequireDifferentMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$cli = (Get-Item -LiteralPath (Join-Path $PackageRoot 'recovery/CanDoItAll.Installer.Cli.exe')).FullName
$exchangeRoot = (Get-Item -LiteralPath $Exchange).FullName
$archive = Join-Path $exchangeRoot 'retained.zip'
$summary = Join-Path $exchangeRoot 'expected.json'
$fixtureId = [guid]::NewGuid().ToString('N')
$tmp = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
$owned = Join-Path $tmp ('cdit-' + $fixtureId.Substring(0,10))
$instance = Join-Path $owned 'instance'
$data = Join-Path $owned 'data for migration'
$name = "Transfer $Stage $($fixtureId.Substring(0,8))"
$marker = Join-Path $owned 'fixture-owner.json'
if (Test-Path -LiteralPath $owned) { throw 'Fixture path already exists.' }
$null = [IO.Directory]::CreateDirectory($owned)
@{id=$fixtureId;root=$owned} | ConvertTo-Json | Set-Content -LiteralPath $marker
Write-Host "Owned $Stage fixture $owned"

function Invoke-Worker([hashtable] $Request, [string] $Command = 'execute', [int] $ExitCode = 0) {
    $Request.version = 1
    $Request.instanceRoot = $instance
    if (!$Request.ContainsKey('operationId')) { $Request.operationId = [guid]::NewGuid() }
    Write-Host "$Stage $Command $($Request.action)"
    $lines = $Request | ConvertTo-Json -Compress -Depth 8 | & $cli $Command
    $reply = $lines | ConvertFrom-Json
    if ($LASTEXITCODE -ne $ExitCode) { throw "$Stage $($Request.action) returned $($reply.outcome) at $($reply.phase): $($reply.message)" }
    return $reply
}

function Get-Port {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    try {
        $listener.Start()
        return $listener.LocalEndpoint.Port
    } finally { $listener.Stop() }
}

function Test-ShortcutMigration([guid] $InstanceId) {
    $desktop = [Environment]::GetFolderPath('DesktopDirectory')
    $plain = Join-Path $desktop "$name.lnk"
    $legacy = Join-Path $desktop "$name ($($InstanceId.ToString('N').Substring(0,8))).lnk"
    $numbered = Join-Path $desktop "$name (2).lnk"
    if ((Test-Path -LiteralPath $legacy) -or (Test-Path -LiteralPath $numbered)) { throw 'The shortcut fixture requires unused names.' }
    $shell = New-Object -ComObject WScript.Shell
    try {
        $actual = $shell.CreateShortcut($plain)
        try {
            if ($actual.Arguments -cne ('launch "' + $instance + '"')) { throw 'Missing the owned, hash-free desktop shortcut.' }
        } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($actual) }
        Move-Item -LiteralPath $plain -Destination $legacy
        $foreign = $shell.CreateShortcut($plain)
        try {
            $foreign.TargetPath = Join-Path ([Environment]::GetFolderPath('System')) 'notepad.exe'
            $foreign.Description = $fixtureId
            $foreign.Save()
        } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($foreign) }
        $before = (Get-FileHash -LiteralPath $plain).Hash
        try {
            $null = Invoke-Worker @{action='stop'}
            $null = Invoke-Worker @{action='start'}
            $replacement = $shell.CreateShortcut($numbered)
            try {
                if ($replacement.Arguments -cne ('launch "' + $instance + '"') -or (Test-Path -LiteralPath $legacy) -or
                    (Get-FileHash -LiteralPath $plain).Hash -cne $before) { throw 'Legacy or colliding shortcut ownership was lost.' }
            } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($replacement) }
        } finally {
            if ((Get-FileHash -LiteralPath $plain).Hash -cne $before) { throw 'The test shortcut was changed by another writer.' }
            Remove-Item -LiteralPath $plain
        }
    } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
}

$ports = [Collections.Generic.HashSet[int]]::new()
while ($ports.Count -lt 5) { $null = $ports.Add((Get-Port)) }
$web, $database, $api, $ipfsApi, $ipfsControl = @($ports)
$apiUri = "http://127.0.0.1:$api/api"
$phrase = "Synthetic transfer test $TestId"
$adminSecret = "Synthetic account test $TestId"
$readerSecret = "Synthetic reader test $TestId"
$workspace = "Portable workspace $TestId"
$ownerSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$machine = [guid](Get-CimInstance -ClassName Win32_ComputerSystemProduct -Property UUID).UUID
if ($machine -in [guid]::Empty, [guid]'ffffffff-ffff-ffff-ffff-ffffffffffff') { throw 'The Windows host must expose a valid SMBIOS UUID.' }
$machineDigest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($machine.ToByteArray()))
$install = @{action='install';displayName=$name;dataRoot=$data;databaseMode=$Backend;webPort=$web;databasePort=$database
    shell=@{desktopShortcut=$false;startMenuShortcut=$false;api=@{address='loopback';port=$api}}}
if ($NativePostgresArchive) { $install.nativePostgresArchive = (Get-Item -LiteralPath $NativePostgresArchive).FullName }
$completed = $false
try {
    if ($Stage -eq 'Export') {
        if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath $summary)) { throw 'Use an empty exchange directory.' }
        $install.localIpfs = @{apiPort=$ipfsApi;controlPort=$ipfsControl}
        $install.apiAdminPassword = $adminSecret
        $install.shell.desktopShortcut = $true
        $install.onboarding = @{workspaceName=$workspace;currencyCode='CZK';currencyCultureName='cs-CZ';promptOutputFormat='Markdown';teamKeys=@()
            apiAccess=@{adminName='transfer-admin';enableHttpAdministration=$true}}
    } else {
        $source = Get-Content -Raw -LiteralPath $summary | ConvertFrom-Json
        if ($source.testId -cne $TestId) { throw 'The export belongs to a different test run.' }
        if ($RequireDifferentMachine -and ($source.smbios -cnotmatch '^[0-9A-F]{64}$' -or $source.smbios -ceq $machineDigest)) {
            throw 'The import requires distinct source and destination Windows SMBIOS identities.'
        }
        $install.portablePath = $archive
        $install.archivePassword = $phrase + ' wrong'
        $null = Invoke-Worker $install 'plan' 2
        if (Test-Path -LiteralPath $instance) { throw 'An incorrect transfer phrase created an instance.' }
        $install.archivePassword = $phrase
    }
    $install.planToken = (Invoke-Worker $install 'plan').planToken
    $ready = Invoke-Worker $install
    if ($ready.outcome -ne 'ready') { throw 'The instance did not reach readiness.' }
    $selection = Get-Content -LiteralPath (Join-Path $instance 'state/selection.json') -Raw | ConvertFrom-Json
    $identity = Get-Content -LiteralPath (Join-Path $instance 'instance.json') -Raw | ConvertFrom-Json
    $installedIpfs = Join-Path $instance "releases/$($selection.slot)/ipfs"
    if ($Stage -eq 'Export') {
        $nodeUri = "http://127.0.0.1:$ipfsApi/api/v0/id"
        $id = (Invoke-RestMethod -Method Post -Uri $nodeUri).ID
        if (!$id -or (Invoke-WebRequest "http://127.0.0.1:$ipfsControl/health/live").StatusCode -ne 200) {
            throw 'The opted-in IPFS engine and NodeControl must both be ready.'
        }
        $controlBase = [uri]"http://127.0.0.1:$ipfsControl/"
        $controlPage = Invoke-WebRequest -Uri $controlBase
        $blazor = [regex]::Match($controlPage.Content, '<script[^>]+src="([^"]*_framework/blazor\.web[^"]*\.js)"')
        if (!$blazor.Success -or (Invoke-WebRequest -Uri ([uri]::new($controlBase, $blazor.Groups[1].Value))).StatusCode -ne 200) {
            throw 'The installed NodeControl page must serve its Blazor client script.'
        }
        $repair = @{action='repair'}
        $repair.planToken = (Invoke-Worker $repair 'plan').planToken
        $null = Invoke-Worker $repair
        if ((Invoke-RestMethod -Method Post -Uri $nodeUri).ID -cne $id -or !(Test-Path -LiteralPath $installedIpfs -PathType Container)) {
            throw 'Reinstall did not preserve the managed IPFS node identity.'
        }
    } elseif (Test-Path -LiteralPath $installedIpfs) {
        throw 'The default installation unexpectedly installed IPFS.'
    }
    $login = Invoke-RestMethod -Method Post -Uri "$apiUri/access/login" -ContentType 'application/json' -Body (
        @{userName='transfer-admin';password=$adminSecret} | ConvertTo-Json)
    if (!$login.isAdministrator) { throw 'The recorded administrator could not authenticate.' }
    if ($Stage -eq 'Export') {
        $null = Invoke-RestMethod -Method Post -Uri "$apiUri/access/users" -ContentType 'application/json' -Headers @{Authorization="Bearer $($login.token)"} -Body (
            @{userName='transfer-reader';displayName='Workspace reader';password=$readerSecret;enabled=$true;scopes=@('api.settings.workspace.read')} | ConvertTo-Json)
    }
    $reader = Invoke-RestMethod -Method Post -Uri "$apiUri/access/login" -ContentType 'application/json' -Body (
        @{userName='transfer-reader';password=$readerSecret} | ConvertTo-Json)
    $settings = Invoke-RestMethod -Uri "$apiUri/settings/workspace" -Headers @{Authorization="Bearer $($reader.token)"}
    if (!$selection.requireApiAccess -or $settings.values.workspaceName -cne $workspace) { throw 'The workspace or API account was not preserved.' }
    $sample = Join-Path $data 'workspace/move-proof.txt'
    if ($Stage -eq 'Export') {
        $TestId | Set-Content -LiteralPath $sample
        Test-ShortcutMigration $identity.id
        $null = Invoke-Worker @{action='purge';confirmInstanceName=$name} 'plan' 2
    } elseif ($source.profile -ne $selection.profileId -or $source.dataset -ne $selection.datasetNamespace -or
        $source.cluster -eq $selection.database.systemIdentifier -or $source.instance -eq $identity.id -or
        $source.fileDigest -cne (Get-FileHash -LiteralPath $sample).Hash) {
        throw 'Imported identity, PostgreSQL independence or workspace contents differ.'
    }
    $null = Invoke-Worker @{action='uninstall'}
    if ($Stage -eq 'Export') {
        $export = Invoke-Worker @{action='exportPortable';portablePath=$archive;archivePassword=$phrase}
        if ($export.checkpointPath -ne $archive -or (Invoke-Worker @{action='inspect'} 'status').phase -ne 'Removed') {
            throw 'Export must leave the saved ZIP and a retired source.'
        }
        @{testId=$TestId;smbios=$machineDigest;profile=$selection.profileId;dataset=$selection.datasetNamespace
            cluster=$selection.database.systemIdentifier;instance=$identity.id;fileDigest=(Get-FileHash -LiteralPath $sample).Hash} |
            ConvertTo-Json | Set-Content -LiteralPath $summary
    }
    $null = Invoke-Worker @{action='purge';confirmInstanceName='unconfirmed'} 'plan' 2
    $prior = $data + '.before-' + [guid]::NewGuid().ToString('N')
    $other = $data + '.before-' + [guid]::NewGuid().ToString('N')
    foreach ($generation in @($prior, $other)) {
        $null = New-Item -ItemType Directory -Path $generation -ErrorAction Stop
        Set-Acl -LiteralPath $generation -AclObject (Get-Acl -LiteralPath $data)
    }
    Copy-Item -LiteralPath (Join-Path $data 'instance-owner.json') -Destination $prior
    $otherMarker = Join-Path $other 'instance-owner.json'
    $testOwner = ([guid]$fixtureId).ToString('D')
    $testOwner | ConvertTo-Json | Set-Content -LiteralPath $otherMarker
    $purge = @{action='purge';confirmInstanceName=$name}
    $purge.planToken = (Invoke-Worker $purge 'plan').planToken
    $readerLock = [IO.File]::Open((Join-Path $data 'instance-owner.json'), 'Open', 'Read', 'Read')
    try {
        $blocked = Invoke-Worker $purge 'execute' 4
        if ($blocked.outcome -ne 'recoveryRequired') { throw 'A locked owned file must leave a recoverable removal.' }
    } finally { $readerLock.Dispose() }
    $remaining = Invoke-Worker @{action='inspect'} 'status' 4
    if ($remaining.operationId -ne $purge.operationId) { throw 'Removal lost the confirmed operation identity.' }
    $null = Invoke-Worker @{action='resume';operationId=$purge.operationId}
    $discovered = & $cli discover $instance | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or (Test-Path -LiteralPath $instance) -or (Test-Path -LiteralPath $data) -or
        (Test-Path -LiteralPath $prior) -or !(Test-Path -LiteralPath $otherMarker) -or
        @($discovered.instances | Where-Object root -eq $instance).Count -or !(Test-Path -LiteralPath $archive)) {
        throw 'Purge must remove the owned instance, its separate data and its registration, and keep the transfer ZIP.'
    }
    if ($Backend -eq 'Docker') {
        $label = 'com.candoitall.owner=' + $ownerSid + '/' + ([guid]$identity.id).ToString('N')
        $containers = @(docker ps -aq --filter "label=$label")
        if ($LASTEXITCODE -or $containers.Count) { throw 'Owned Docker container remains.' }
        $volumes = @(docker volume ls -q --filter "label=$label")
        if ($LASTEXITCODE -or $volumes.Count) { throw 'Owned Docker volume remains.' }
    }
    $completed = $true
} finally {
    if ($completed) {
        $entry = Get-Item -LiteralPath $owned
        $receipt = Get-Content -Raw -LiteralPath $marker | ConvertFrom-Json
        if ($entry.FullName -ne $receipt.root -or $receipt.id -ne $fixtureId -or $entry.Parent.FullName -ne $tmp -or
            ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Fixture ownership changed.' }
        $survivor = Get-Item -LiteralPath $other
        if ($survivor.Parent.FullName -ne $entry.FullName -or $survivor.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
            (Get-Content -Raw -LiteralPath $otherMarker | ConvertFrom-Json) -cne $testOwner) { throw 'The synthetic neighboring folder changed ownership.' }
        Remove-Item -LiteralPath $otherMarker
        [IO.Directory]::Delete($survivor.FullName)
        Remove-Item -LiteralPath $marker
        [IO.Directory]::Delete($entry.FullName)
    } else { Write-Host "Preserved owned fixture for diagnosis: $owned" }
}
Write-Host "PASS $Stage on $Backend, including database and key migration evidence and permanent removal."
