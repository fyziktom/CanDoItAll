#requires -Version 7.2
[CmdletBinding()]
param(
    [string] $OutputRoot,
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._-]{0,100}$')]
    [string] $Release
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne [Runtime.InteropServices.Architecture]::X64) {
    throw 'Build this candidate on Windows x64.'
}

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$OutputRoot) {
    $OutputRoot = Join-Path $repo 'artifacts/installer/windows-x64'
}
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
if (!$Release) {
    $Release = git -C $repo rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or $Release -notmatch '^[a-f0-9]{40}$') {
        throw 'Supply a release identity or use a Git checkout with a verified HEAD.'
    }
    $sourceChanges = git -C $repo status --porcelain --untracked-files=all -- src tests/Installer tools/installer tools/install Templates Directory.Build.props Directory.Build.targets
    if ($LASTEXITCODE -ne 0) {
        throw 'Cannot inspect the build inputs.'
    }
    if ($sourceChanges) {
        $Release += '-worktree'
    }
}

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

function Publish-Project([string] $Project, [string] $Output, [string[]] $Properties = @()) {
    dotnet publish (Join-Path $repo $Project) --configuration Release --runtime win-x64 --self-contained true --output $Output -m:1 -p:CopyOutputSymbolsToPublishDirectory=false --nologo @Properties
    if ($LASTEXITCODE -ne 0) {
        throw "Publication failed for $Project."
    }
}

function Assert-File([string] $File) {
    if (!(Test-Path -LiteralPath $File -PathType Leaf) -or (Get-Item -LiteralPath $File).Length -eq 0) {
        throw "Published asset is missing or empty: $File"
    }
}

try {
    Publish-Project 'src/Installer/CanDoItAll.Installer.Desktop/CanDoItAll.Installer.Desktop.csproj' $package
    $recovery = Join-Path $package 'recovery'
    $payload = Join-Path $package 'payload'
    Publish-Project 'src/App/CanDoItAll.Web/CanDoItAll.Web.csproj' $payload
    $localSettings = @(Get-ChildItem -File -LiteralPath $payload -Filter 'appsettings*.json' |
        Where-Object Name -notin 'appsettings.json','appsettings.Development.json')
    if ($localSettings.Count -gt 0) {
        throw 'The Web publication contains local settings overrides. Remove developer configuration from the distribution inputs.'
    }

    foreach ($file in @(
        'CanDoItAll.Installer.Desktop.exe', 'coreclr.dll', 'Microsoft.ui.xaml.dll', 'WebView2Loader.dll',
        'wwwroot/index.html', 'wwwroot/_framework/blazor.webview.js', 'wwwroot/_content/CanDoItAll.Installer.Ui/wizard.css',
        'payload/CanDoItAll.Web.exe', 'payload/coreclr.dll', 'payload/CanDoItAll.Web.runtimeconfig.json',
        'payload/Templates/Agents/manifest.json', 'payload/wwwroot/css/output.css'
    )) {
        Assert-File (Join-Path $package $file)
    }

    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE'),(Join-Path $repo 'THIRD-PARTY-NOTICES.md') -Destination $package
    $notices = Join-Path $package 'licenses'
    [IO.Directory]::CreateDirectory($notices) | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'licenses/Velopack-LICENSE.txt') -Destination $notices
    $assets = Get-Content -Raw -LiteralPath (Join-Path $repo 'src/Installer/CanDoItAll.Installer.Desktop/obj/project.assets.json') | ConvertFrom-Json -AsHashtable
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

    $entries = foreach ($file in (Get-ChildItem -Recurse -File -Force -LiteralPath $payload | Sort-Object FullName -CaseSensitive)) {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Published files must be regular files: $($file.FullName)"
        }
        if ($file.Extension -ieq '.pdb' -or $file.Name -ieq 'createdump.exe') {
            Remove-Item -LiteralPath $file.FullName
            continue
        }
        [ordered]@{
            path = [IO.Path]::GetRelativePath($payload, $file.FullName).Replace('\', '/')
            sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash
            length = $file.Length
        }
    }
    $manifest = [ordered]@{ version = 1; release = $Release; files = @($entries) }
    $manifestPath = Join-Path $package 'release.json'
    $manifest | ConvertTo-Json -Depth 5 -Compress | Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM
    Publish-Project 'src/Installer/CanDoItAll.Installer.Cli/CanDoItAll.Installer.Cli.csproj' $recovery @("-p:CanDoItAllInstallerReleaseManifest=$manifestPath")
    Assert-File (Join-Path $recovery 'CanDoItAll.Installer.Cli.exe')
    Assert-File (Join-Path $recovery 'coreclr.dll')

    Push-Location -LiteralPath $PSScriptRoot
    try {
        dotnet tool restore
        if ($LASTEXITCODE -ne 0) {
            throw 'The pinned Velopack tool could not be restored.'
        }
        $version = '0.1.0-internal.g' + ($Release -replace '[^a-zA-Z0-9-]', '-')
        dotnet tool run vpk -- pack --packId CanDoItAll.InstanceManager --packVersion $version --packTitle 'CanDoItAll Instance Manager' --packAuthors CanDoItAll --runtime win-x64 --packDir $package --mainExe CanDoItAll.Installer.Desktop.exe --outputDir $distribution --framework webview2 --instLocation PerUser --shortcuts StartMenuRoot --delta None
        if ($LASTEXITCODE -ne 0) {
            throw 'The Windows installer package could not be produced.'
        }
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
    $checksums | Set-Content -LiteralPath (Join-Path $distribution 'SHA256SUMS.txt') -Encoding ascii
    Move-Item -LiteralPath $staging -Destination $destination
    Write-Host "Unsigned internal candidate: $destination"
} finally {
    if (Test-Path -LiteralPath $staging) {
        $owned = Get-Item -LiteralPath $staging
        if ($owned.Parent.FullName -ne $OutputRoot -or $owned.Name -notmatch '^\.partial-[a-f0-9]{32}$' -or
                ($owned.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected staging identity; inspect $staging."
        }
        Remove-Item -LiteralPath $owned.FullName -Recurse -Force
    }
}
