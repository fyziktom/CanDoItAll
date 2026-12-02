#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Tag,
    [Parameter(Mandatory)] [string] $Commit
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

$candidate = Read-Version $Tag
if (!$candidate -or $candidate -le [semver]'0.1.18') {
    throw "Expected a canonical vMAJOR.MINOR.PATCH tag above the published CanDoItAll package floor. Received '$Tag'."
}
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
$candidate.ToString()
