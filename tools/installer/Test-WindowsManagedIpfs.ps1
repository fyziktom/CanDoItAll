#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PackageRoot,
    [Parameter(Mandatory)][string] $NativePostgresArchive
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$cli = (Get-Item -LiteralPath (Join-Path $PackageRoot 'recovery/CanDoItAll.Installer.Cli.exe')).FullName
$archive = (Get-Item -LiteralPath $NativePostgresArchive).FullName
$id = [guid]::NewGuid().ToString('N')
$tmp = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
$fixture = New-Item -ItemType Directory -Path (Join-Path $tmp ("cdip-" + $id.Substring(0,10)))
$owner = Join-Path $fixture.FullName 'fixture-owner.json'
@{id=$id;root=$fixture.FullName} | ConvertTo-Json | Set-Content -LiteralPath $owner
$instance = Join-Path $fixture.FullName 'instance'
$data = Join-Path $fixture.FullName 'workspace'
$sample = Join-Path $fixture.FullName 'sample.txt'
$downloaded = Join-Path $fixture.FullName 'readback'
$name = 'Managed IPFS ' + $id.Substring(0,8)
Write-Host "Managed IPFS fixture $($fixture.FullName)"

function Invoke-Worker([hashtable] $Request, [string] $Command = 'execute') {
    $Request.version = 1
    $Request.instanceRoot = $instance
    if (!$Request.ContainsKey('operationId')) { $Request.operationId = [guid]::NewGuid() }
    $reply = $Request | ConvertTo-Json -Depth 6 -Compress | & $cli $Command | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { throw "$Command $($Request.action) failed at $($reply.phase): $($reply.message)" }
    return $reply
}

$ports = [Collections.Generic.HashSet[int]]::new()
while ($ports.Count -lt 5) {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    try {
        $listener.Start()
        $null = $ports.Add($listener.LocalEndpoint.Port)
    } finally { $listener.Stop() }
}
$web, $database, $api, $engine, $control = @($ports)
$node = "http://127.0.0.1:$engine/api/v0"
$controlUri = [uri]"http://127.0.0.1:$control/"
$setup = @{action='install';displayName=$name;dataRoot=$data;databaseMode='Native';webPort=$web;databasePort=$database
    nativePostgresArchive=$archive;localIpfs=@{apiPort=$engine;controlPort=$control}
    shell=@{desktopShortcut=$false;startMenuShortcut=$false;api=@{address='loopback';port=$api}}
    onboarding=@{workspaceName=$name;currencyCode='USD';currencyCultureName='en-US';promptOutputFormat='Markdown';teamKeys=@()}}
$setup.planToken = (Invoke-Worker $setup 'plan').planToken
$ready = Invoke-Worker $setup
if ($ready.outcome -ne 'ready') { throw 'The managed instance did not reach readiness.' }

$peer = (Invoke-RestMethod -Method Post -Uri "$node/id").ID
$page = Invoke-WebRequest -Uri $controlUri
$blazor = [regex]::Match($page.Content, '<script[^>]+src="([^"]*_framework/blazor\.web[^"]*\.js)"')
if (!$peer -or !$blazor.Success -or (Invoke-WebRequest -Uri ([uri]::new($controlUri, $blazor.Groups[1].Value))).StatusCode -ne 200) {
    throw 'The IPFS engine and the installed NodeControl client must both be available.'
}
$icons = [regex]::Match($page.Content, 'href="([^"]*_content/CanDoItAll\.Components\.BaseLib/css/material-symbols(?:\.[\w-]+)?\.css)"')
if (!$icons.Success) {
    throw 'The installed NodeControl page does not reference the shared icon stylesheet.'
}
$stylesheetUri = [uri]::new($controlUri, $icons.Groups[1].Value)
$stylesheet = Invoke-WebRequest -Uri $stylesheetUri
$font = [regex]::Match($stylesheet.Content, 'url\(["'']?([^)"'']+\.woff2)["'']?\)')
if (!$font.Success) {
    throw 'The installed shared icon stylesheet does not reference its font.'
}
$fontResponse = Invoke-WebRequest -Uri ([uri]::new($stylesheetUri, $font.Groups[1].Value))
if ($fontResponse.RawContentLength -lt 4 -or [Text.Encoding]::ASCII.GetString($fontResponse.Content, 0, 4) -cne 'wOF2') {
    throw 'The installed NodeControl icon font is missing or is not a WOFF2 file.'
}
[IO.File]::WriteAllText($sample, "Reinstall proof $id")
$uploaded = Invoke-WebRequest -Method Post -Uri "$node/add?pin=true&progress=false" -Form @{file=(Get-Item -LiteralPath $sample)}
$cid = ($uploaded.Content | ConvertFrom-Json).Hash
if (!$cid) { throw 'Adding the sample file did not return a CID.' }

$repair = @{action='repair'}
$repair.planToken = (Invoke-Worker $repair 'plan').planToken
$null = Invoke-Worker $repair
$pins = Invoke-RestMethod -Method Post -Uri "$node/pin/ls"
Invoke-WebRequest -Method Post -Uri "$node/cat?arg=$cid" -OutFile $downloaded
if ((Invoke-RestMethod -Method Post -Uri "$node/id").ID -cne $peer -or $pins.Keys.PSObject.Properties.Name -cnotcontains $cid -or
    (Get-FileHash -LiteralPath $sample).Hash -cne (Get-FileHash -LiteralPath $downloaded).Hash -or
    (Invoke-WebRequest -Uri ([uri]::new($controlUri, 'health/live'))).StatusCode -ne 200) {
    throw 'Reinstall failed to preserve the peer identity, pinned file or NodeControl service.'
}

$null = Invoke-Worker @{action='uninstall'}
$purge = @{action='purge';confirmInstanceName=$name}
$purge.planToken = (Invoke-Worker $purge 'plan').planToken
$null = Invoke-Worker $purge
$receipt = Get-Content -LiteralPath $owner -Raw | ConvertFrom-Json
if ($receipt.root -ne $fixture.FullName -or $receipt.id -ne $id -or $fixture.Parent.FullName -ne $tmp -or
    $fixture.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or (Test-Path -LiteralPath $instance) -or (Test-Path -LiteralPath $data)) {
    throw 'The instance or data was retained, or fixture ownership changed.'
}
Remove-Item -LiteralPath $sample, $downloaded, $owner
[IO.Directory]::Delete($fixture.FullName)
Write-Host 'PASS managed IPFS install and reinstall, NodeControl, persistent peer identity, pinned content and removal.'
