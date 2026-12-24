#requires -Version 7.2
[CmdletBinding()]
param(
    [string] $OutputRoot,
    [Parameter(Mandatory)]
    [ValidatePattern('^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9a-z-]+(\.[0-9a-z-]+)*)?$')]
    [string] $Release
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne [Runtime.InteropServices.Architecture]::X64) {
    throw 'Build this candidate on Windows x64.'
}

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$revision = git -C $repo rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0 -or $revision -cnotmatch '^[a-f0-9]{40}$') {
    throw 'A Git checkout with a verified source commit is required to package an installer.'
}
$version = [semver]::Parse($Release)
if ($version.ToString() -cne $Release -or $version.PreReleaseLabel -split '\.' -match '^0[0-9]+$') {
    throw 'The installer requires a canonical semantic version.'
}
if (!$OutputRoot) {
    $OutputRoot = Join-Path $repo 'artifacts/installer/windows-x64'
}
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)

$destination = Join-Path $OutputRoot $Release
if (Test-Path -LiteralPath $destination) {
    throw "The release destination already exists: $destination"
}
[IO.Directory]::CreateDirectory($OutputRoot) | Out-Null
$staging = Join-Path $OutputRoot ('.partial-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($staging) | Out-Null
Write-Host "Owned staging directory: $staging"
$package = Join-Path $staging 'package'
$distribution = Join-Path $staging 'distribution'
$sourceParent = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
$sourceName = 'cdi-src-' + [guid]::NewGuid().ToString('N').Substring(0,12)
$sources = Join-Path $sourceParent $sourceName
$createdSources = $false
$subst = Join-Path ([Environment]::GetFolderPath('System')) 'subst.exe'
$drive = $null
$driveOwner = [guid]::NewGuid().ToString('N')
$markerName = '.candoitall-packaging-owner'

function Copy-Commit([string] $Repository, [string] $Commit, [string] $Target) {
    $origin = (Get-Item -LiteralPath $Repository).FullName.TrimEnd('\')
    $top = git -C $origin rev-parse --show-toplevel
    if ($LASTEXITCODE -ne 0 -or [IO.Path]::GetFullPath($top) -ine $origin) {
        throw "A Git repository containing the requested commit is required at $origin."
    }
    git -c core.longpaths=true clone --quiet --shared --no-checkout -- $origin $Target
    if ($LASTEXITCODE -ne 0) {
        throw "Cannot open a clean source checkout for $origin."
    }
    git -C $Target -c core.longpaths=true -c "core.hooksPath=$sources" checkout --quiet --detach $Commit
    if ($LASTEXITCODE -ne 0) {
        throw "The required source revision $Commit is unavailable in $origin."
    }
    $verified = git -C $Target rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or $verified -cne $Commit) {
        throw "The temporary checkout does not match $Commit."
    }
    Write-Host "Verified source: $([IO.Path]::GetFileName($Target)) $Commit"
}

function Get-CiPin([string] $Name) {
    $pins = [regex]::Matches($workflow, "(?m)^  ${Name}: *([0-9a-f]{40})\s*$")
    if ($pins.Count -ne 1) {
        throw "Cannot identify the reviewed $Name revision in the committed CI workflow."
    }
    return $pins[0].Groups[1].Value
}

function Publish-Project([string] $Project, [string] $Output, [string[]] $Properties = @()) {
    Push-Location -LiteralPath $source
    try {
        dotnet publish $Project --configuration Release --runtime win-x64 --self-contained true --output $Output -m:1 -nr:false -p:CopyRepositoryTemplatesToOutput=false -p:CopyOutputSymbolsToPublishDirectory=false "-p:CanDoItAllComponentsRepositoryRoot=$components" "-p:CanDoItAllFileToolsRepositoryRoot=$fileTools" "-p:Version=$Release" --nologo @Properties
        if ($LASTEXITCODE -ne 0) {
            throw "Publication failed for $Project."
        }
    } finally {
        Pop-Location
    }
}

function Get-Inventory([string] $Root) {
    foreach ($file in (Get-ChildItem -Recurse -File -Force -LiteralPath $Root | Sort-Object FullName -CaseSensitive)) {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Published files must be regular files: $($file.FullName)"
        }
        if ($file.Extension -ieq '.pdb' -or $file.Name -ieq 'createdump.exe') {
            Remove-Item -LiteralPath $file.FullName
            continue
        }
        [ordered]@{
            path = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
            sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash
            length = $file.Length
        }
    }
}

function Assert-File([string] $File) {
    if (!(Test-Path -LiteralPath $File -PathType Leaf) -or (Get-Item -LiteralPath $File).Length -eq 0) {
        throw "Published asset is missing or empty: $File"
    }
}

try {
    if (Test-Path -LiteralPath $sources) {
        throw 'The temporary source location is already in use.'
    }
    [IO.Directory]::CreateDirectory($sources) | Out-Null
    $createdSources = $true
    Write-Host "Owned temporary sources: $sources"
    [IO.File]::WriteAllText((Join-Path $sources $markerName), $driveOwner)
    foreach ($letter in 'Z'..'E') {
        $candidate = [string]$letter + ':'
        if ([IO.DriveInfo]::GetDrives().Name -contains ($candidate + '\')) {
            continue
        }
        & $subst $candidate $sources | Out-Null
        if ($LASTEXITCODE -eq 0) {
            $drive = $candidate
            break
        }
    }
    if (!$drive) {
        throw 'A free temporary build drive letter is required for Windows toolchain path limits.'
    }
    $driveRoot = $drive + '\'
    $driveMarker = [IO.Path]::Combine($driveRoot, $markerName)
    if ([IO.File]::ReadAllText($driveMarker) -cne $driveOwner) {
        throw "Cannot establish ownership of the temporary drive $drive."
    }
    Write-Host "Owned build drive: $drive for $sources"
    $source = Join-Path $driveRoot 'CanDoItAll'
    $components = Join-Path $driveRoot 'CanDoItAll.Components'
    $fileTools = Join-Path $driveRoot 'CanDoItAll.FileTools'
    $ipfs = Join-Path $driveRoot 'CanDoItAll.IPFS'
    Copy-Commit $repo $revision $source
    $workflow = Get-Content -Raw -LiteralPath (Join-Path $source '.github/workflows/ci.yml')
    $componentOrigin = $env:CanDoItAllComponentsRepositoryRoot ?? (Join-Path $repo '../CanDoItAll.Components')
    $fileToolsOrigin = $env:CanDoItAllFileToolsRepositoryRoot ?? (Join-Path $repo '../CanDoItAll.FileTools')
    Copy-Commit $componentOrigin (Get-CiPin 'CANDOITALL_COMPONENTS_COMMIT') $components
    Copy-Commit $fileToolsOrigin (Get-CiPin 'CANDOITALL_FILETOOLS_COMMIT') $fileTools
    $ipfsOrigin = $env:CanDoItAllIpfsRepositoryRoot ?? (Join-Path $repo '../CanDoItAll.IPFS')
    Copy-Commit $ipfsOrigin (Get-CiPin 'CANDOITALL_IPFS_COMMIT') $ipfs
    $ipfsComponents = git -C $ipfs rev-parse 'HEAD:vendor/CanDoItAll.Components'
    if ($LASTEXITCODE -ne 0 -or $ipfsComponents -cne (Get-CiPin 'CANDOITALL_COMPONENTS_COMMIT')) {
        throw 'IPFS and the product must use the same reviewed Components revision.'
    }
    Publish-Project 'src/Installer/CanDoItAll.Installer.Desktop/CanDoItAll.Installer.Desktop.csproj' $package @("-p:ApplicationDisplayVersion=$($version.Major).$($version.Minor).$($version.Patch)")
    $recovery = Join-Path $package 'recovery'
    $payload = Join-Path $package 'payload'
    Publish-Project 'src/App/CanDoItAll.Web/CanDoItAll.Web.csproj' $payload
    $companion = Join-Path $package 'ipfs'
    Publish-Project (Join-Path $ipfs 'src/CanDoItAll.IPFS.NodeControl/CanDoItAll.IPFS.NodeControl.csproj') $companion @('--framework','net11.0')
    Publish-Project (Join-Path $ipfs 'src/CanDoItAll.IPFS.Engine/CanDoItAll.IPFS.Engine.csproj') (Join-Path $companion 'node')
    foreach ($legal in 'LICENSE','THIRD-PARTY-NOTICES.md','Apache-2.0.txt') {
        Copy-Item -LiteralPath (Join-Path $ipfs $legal) -Destination $companion
    }
    $localSettings = @(Get-ChildItem -File -LiteralPath $payload -Filter 'appsettings*.json' |
        Where-Object Name -notin 'appsettings.json','appsettings.Development.json')
    if ($localSettings.Count -gt 0) {
        throw 'The Web publication contains local settings overrides. Remove developer configuration from the distribution inputs.'
    }

    foreach ($file in @(
        'CanDoItAll.Installer.Desktop.exe', 'coreclr.dll', 'Microsoft.ui.xaml.dll', 'WebView2Loader.dll',
        'wwwroot/index.html', 'wwwroot/_framework/blazor.webview.js', 'wwwroot/_content/CanDoItAll.Installer.Ui/wizard.css',
        'ipfs/CanDoItAll.IPFS.NodeControl.exe', 'ipfs/node/CanDoItAll.IPFS.Engine.exe',
        'ipfs/wwwroot/_content/CanDoItAll.Components.BaseLib/css/output.css',
        'payload/CanDoItAll.Web.exe', 'payload/coreclr.dll', 'payload/CanDoItAll.Web.runtimeconfig.json',
        'payload/Templates/Agents/manifest.json', 'payload/wwwroot/css/output.css'
    )) {
        Assert-File (Join-Path $package $file)
    }

    Copy-Item -LiteralPath (Join-Path $source 'LICENSE'),(Join-Path $source 'THIRD-PARTY-NOTICES.md') -Destination $package
    $notices = Join-Path $package 'licenses'
    [IO.Directory]::CreateDirectory($notices) | Out-Null
    Copy-Item -LiteralPath (Join-Path $source 'tools/installer/licenses/Velopack-LICENSE.txt') -Destination $notices
    Copy-Item -LiteralPath (Join-Path $source 'tools/installer/licenses/NuGet.Versioning.txt') -Destination $notices
    Copy-Item -LiteralPath (Join-Path $ipfs 'Apache-2.0.txt') -Destination $notices
    $assets = Get-Content -Raw -LiteralPath (Join-Path $source 'src/Installer/CanDoItAll.Installer.Desktop/obj/project.assets.json') | ConvertFrom-Json -AsHashtable
    foreach ($library in $assets.libraries.Values) {
        if ($library.type -ne 'package') {
            continue
        }
        foreach ($packageRoot in $assets.packageFolders.Keys) {
            $dependency = Join-Path $packageRoot $library.path
            if (!(Test-Path -LiteralPath $dependency -PathType Container)) {
                continue
            }
            foreach ($notice in (Get-ChildItem -File -LiteralPath $dependency | Where-Object Name -match '^(licen[cs]e|copying|third.party.notices?|notice)(\..+)?$')) {
                $name = ($library.path -replace '[/\\]', '-') + '-' + $notice.Name
                Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $notices $name)
            }
            break
        }
    }

    $manifest = [ordered]@{
        version = 2
        release = $Release
        sourceCommit = $revision
        files = @(Get-Inventory $payload)
        ipfsFiles = @(Get-Inventory $companion)
    }
    $manifestPath = Join-Path $package 'release.json'
    $manifest | ConvertTo-Json -Depth 5 -Compress | Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM
    Publish-Project 'src/Installer/CanDoItAll.Installer.Cli/CanDoItAll.Installer.Cli.csproj' $recovery @("-p:CanDoItAllInstallerReleaseManifest=$manifestPath")
    Assert-File (Join-Path $recovery 'CanDoItAll.Installer.Cli.exe')
    Assert-File (Join-Path $recovery 'coreclr.dll')

    Push-Location -LiteralPath (Join-Path $source 'tools/installer')
    try {
        dotnet tool restore
        if ($LASTEXITCODE -ne 0) {
            throw 'The pinned Velopack tool could not be restored.'
        }
        $icon = Join-Path $source 'src/Installer/Brand/CanDoItAll.ico'
        $splash = Join-Path $source 'src/Installer/Brand/setup-logo.png'
        dotnet tool run vpk -- pack --packId CanDoItAll.InstanceManager --packVersion $Release --packTitle 'CanDoItAll Instance Manager' --packAuthors CanDoItAll --runtime win-x64 --packDir $package --mainExe CanDoItAll.Installer.Desktop.exe --outputDir $distribution --framework webview2 --instLocation PerUser --icon $icon --splashImage $splash --splashProgressColor '#4BD5EE' --shortcuts None --delta None
        if ($LASTEXITCODE -ne 0) {
            throw 'The Windows installer package could not be produced.'
        }
    } finally {
        Pop-Location
    }

    $setup = Join-Path $distribution 'CanDoItAll.InstanceManager-win-Setup.exe'
    Assert-File $setup
    $launcher = Join-Path $source 'src/Installer/CanDoItAll.Installer.Setup'
    Push-Location -LiteralPath $source
    try {
        dotnet build $launcher --configuration Release -m:1 -nr:false --nologo "-p:Version=$Release" "-p:VelopackSetup=$setup"
        if ($LASTEXITCODE -ne 0) {
            throw 'The Windows setup launcher could not be built.'
        }
        Copy-Item -LiteralPath (Join-Path $launcher 'bin/Release/net472/CanDoItAll.Installer.Setup.exe') -Destination $setup -Force
    } finally {
        Pop-Location
    }

    $deliverables = @(Get-ChildItem -File -LiteralPath $distribution | Where-Object Extension -in '.exe','.zip')
    if ($deliverables.Count -ne 2) {
        throw 'Expected the setup executable and the portable recovery archive.'
    }
    $checksums = foreach ($file in $deliverables) {
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash
        "$hash  $($file.Name)"
    }
    Set-Content -LiteralPath (Join-Path $distribution 'SHA256SUMS.txt') -Encoding ascii -NoNewline -Value (($checksums -join "`n") + "`n")
    Move-Item -LiteralPath $staging -Destination $destination
    Write-Host "Unsigned Windows beta: $destination"
} finally {
    if ($drive) {
        if (![IO.File]::Exists($driveMarker) -or [IO.File]::ReadAllText($driveMarker) -cne $driveOwner) {
            throw "The temporary drive identity changed. Inspect $drive and $sources."
        }
        & $subst $drive /D | Out-Null
        if ($LASTEXITCODE -ne 0 -or [IO.File]::Exists($driveMarker)) {
            throw "The owned build drive $drive could not be released. Inspect $sources."
        }
        Write-Host "Released build drive: $drive"
    }
    if ($createdSources -and (Test-Path -LiteralPath $sources)) {
        $checkout = Get-Item -LiteralPath $sources
        if ($checkout.Parent.FullName -ine $sourceParent -or $checkout.Name -cne $sourceName -or
                ($checkout.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected temporary source identity; inspect $sources."
        }
        Remove-Item -LiteralPath $checkout.FullName -Recurse -Force
    }
    if (Test-Path -LiteralPath $staging) {
        $owned = Get-Item -LiteralPath $staging
        if ($owned.Parent.FullName -ne $OutputRoot -or $owned.Name -notmatch '^\.partial-[a-f0-9]{32}$' -or
                ($owned.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected staging identity; inspect $staging."
        }
        Remove-Item -LiteralPath $owned.FullName -Recurse -Force
    }
}
