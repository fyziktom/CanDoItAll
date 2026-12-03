#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Tag,
    [Parameter(Mandatory)] [string] $Commit,
    [semver] $PackageFloor
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$pattern = '^v(?<version>(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-[0-9a-z-]+(?:\.[0-9a-z-]+)*)?)$'
function Read-Version([string] $Name) {
    if ($Name -cmatch $pattern) {
        $raw = $Matches.version
        $version = $null
        if ([semver]::TryParse($raw, [ref]$version) -and $version.ToString() -ceq $raw -and
                !($version.PreReleaseLabel -split '\.' -match '^0[0-9]+$')) {
            return $version
        }
    }
}

function Get-PublishedPackageFloor {
    $index = Invoke-RestMethod -Uri 'https://api.nuget.org/v3/index.json' -TimeoutSec 30
    $service = $index.resources | Where-Object { $_.'@type' -contains 'SearchQueryService/3.5.0' } | Select-Object -First 1
    if (!$service) { throw 'The NuGet index has no SemVer 2 search service.' }

    $highest = $null
    $skip = 0
    do {
        $url = "$($service.'@id')?q=CanDoItAll&prerelease=true&semVerLevel=2.0.0&take=100&skip=$skip"
        $page = Invoke-RestMethod -Uri $url -TimeoutSec 30
        foreach ($package in $page.data) {
            if ($package.owners -notcontains 'fyziktom' -or $package.id -notmatch '^CanDoItAll(?:\.|$)' -or
                    $package.id -match '^CanDoItAll\.IPFS(?:\.|$)') { continue }
            foreach ($published in $package.versions) {
                $number = [semver]::Parse($published.version)
                if (!$highest -or $number -gt $highest) { $highest = $number }
            }
        }
        if ($page.data.Count -eq 0 -and $skip -lt $page.totalHits) { throw 'NuGet returned an incomplete package catalog.' }
        $skip += $page.data.Count
    } while ($skip -lt $page.totalHits)

    if (!$highest) { throw 'NuGet returned no published CanDoItAll package versions for fyziktom.' }
    return $highest
}

$candidate = Read-Version $Tag
if (!$candidate) { throw "Expected a canonical vMAJOR.MINOR.PATCH release tag. Received '$Tag'." }
$tagCommit = git rev-parse --verify "refs/tags/$Tag^{commit}"
if ($LASTEXITCODE -ne 0 -or $tagCommit -cne $Commit) {
    throw "The release tag $Tag does not point to the event commit."
}
git merge-base --is-ancestor $Commit refs/remotes/origin/main
if ($LASTEXITCODE -ne 0) {
    throw "The tagged commit $Commit must already belong to main."
}
$tags = @(git tag --merged refs/remotes/origin/main --list 'v*')
if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect version tags on main.' }
foreach ($existing in $tags) {
    if ($existing -ceq $Tag) { continue }
    $other = Read-Version $existing
    if ($other -and $candidate -le $other) {
        throw "Release $Tag must be newer than the existing main tag $existing."
    }
}
if (!$PackageFloor) { $PackageFloor = Get-PublishedPackageFloor }
if ($candidate -lt $PackageFloor) {
    throw "Release $Tag is below published CanDoItAll package version $PackageFloor."
}
$candidate.ToString()
