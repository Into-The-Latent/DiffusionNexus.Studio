#Requires -Version 7.2
<#
.SYNOPSIS
    The branch and version rules of the release button (.github/workflows/release.yml).

.DESCRIPTION
    Decides the version of a release, or refuses it, BEFORE anything is built, tagged or published.
    Prints `version=X.Y.Z` and `tag=vX.Y.Z` and appends the same lines to $env:GITHUB_OUTPUT when
    that is set. A refusal prints `::error::<why>` and exits 1.

    Rules, in this order:
      1. The version is trimmed and may carry one leading "v".
      2. Branch: a test build from any branch; Preview from main only; Stable from main, or from a
         hotfix/ branch that contains the latest Stable release's tag (it was started from it).
      3. An empty version is the next patch: after the highest plain tag, or on a hotfix/ branch after
         the highest Stable tag. 0.1.0 when there is nothing to follow.
      4. The version is plain X.Y.Z. A suffix (0.4.0-beta) is refused: electron-updater then matches
         releases by suffix and turns pre-releases on by default. Preview is the GitHub pre-release
         flag, never a suffix.
      5. Preview and Stable only: the tag must not exist, and the version must be higher than every
         plain tag (from main) or every Stable tag (from a hotfix/ branch, so 0.4.1 can follow Stable
         0.4.0 while Preview 0.5.0 is out).

.PARAMETER Kind
    test, preview or stable - the release form's dropdown.

.PARAMETER Branch
    The branch the run was started from (github.ref_name).

.PARAMETER Version
    The release form's version field. Empty = next patch.

.PARAMETER StableTags
    Comma-separated tags of the Stable releases (not pre-release, not draft), read by the workflow
    with gh. Passed in so this script needs no network.

.PARAMETER RepoRoot
    The checkout whose tags are read. Defaults to the current folder.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('test', 'preview', 'stable')][string]$Kind,
    [Parameter(Mandatory)][string]$Branch,
    [string]$Version = '',
    [string]$StableTags = '',
    [string]$RepoRoot = '.'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

function Stop-Release([string]$Message) {
    Write-Host "::error::$Message"
    exit 1
}

# Plain X.Y.Z as semver has it: no leading zeros (0.04.1 is not semver, and would read as 0.4.1 here).
$plainVersion = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$'

function Get-PlainVersions([string[]]$Tags) {
    # Where first: with no tags at all the pipeline carries a single $null.
    $parsed = $null
    @($Tags | Where-Object { $_ } | ForEach-Object { $_.Trim() } |
        Where-Object { $_.StartsWith('v') -and $_.Substring(1) -match $plainVersion -and [version]::TryParse($_.Substring(1), [ref]$parsed) } |
        ForEach-Object { [version]$_.Substring(1) } | Sort-Object)
}

function Get-NextPatch([version[]]$Versions) {
    if ($Versions.Count -eq 0) { return '0.1.0' }
    $top = $Versions[-1]
    "$($top.Major).$($top.Minor).$($top.Build + 1)"
}

# 1. Normalise.
$Version = $Version.Trim()
if ($Version -match '^[vV]') { $Version = $Version.Substring(1) }

$allTags = @(git -C $RepoRoot tag --list 'v*')
if ($LASTEXITCODE -ne 0) { Stop-Release "Could not read the tags of '$RepoRoot'." }
$plainVersions = Get-PlainVersions $allTags
$stableVersions = Get-PlainVersions ($StableTags -split ',' | Where-Object { $_.Trim() })
$isHotfix = $Branch.StartsWith('hotfix/')

# 2. Branch.
switch ($Kind) {
    'preview' {
        if ($Branch -ne 'main') { Stop-Release "A Preview release comes from main only, not from '$Branch'. Start the run from main." }
    }
    'stable' {
        if ($Branch -ne 'main' -and -not $isHotfix) {
            Stop-Release "A Stable release comes from main or a hotfix/ branch, not from '$Branch'."
        }
    }
}

if ($isHotfix -and $Kind -eq 'stable') {
    if ($stableVersions.Count -eq 0) {
        Stop-Release "There is no Stable release to fix yet, so a hotfix/ branch cannot release. Release from main."
    }
    $latestStableTag = "v$($stableVersions[-1].ToString(3))"
    git -C $RepoRoot merge-base --is-ancestor $latestStableTag HEAD 2>$null
    if ($LASTEXITCODE -ne 0) {
        Stop-Release "The hotfix/ branch '$Branch' does not contain the latest Stable release $latestStableTag. Start the hotfix branch from $latestStableTag."
    }
}

# 3. Empty version.
if (-not $Version) {
    $Version = if ($isHotfix -and $stableVersions.Count -gt 0) { Get-NextPatch $stableVersions } else { Get-NextPatch $plainVersions }
}

# 4. Format.
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    Stop-Release "The version '$Version' is not a plain X.Y.Z. A suffix such as -beta is not allowed: electron-updater would match releases by the suffix and turn pre-releases on. Preview is the GitHub pre-release flag instead."
}
if ($Version -notmatch $plainVersion) {
    Stop-Release "The version '$Version' has a leading zero in one of its numbers. Write it without (0.4.1, not 0.04.1): it is not a valid version for the updater."
}
$requested = $null
if (-not [version]::TryParse($Version, [ref]$requested)) {
    Stop-Release "The version '$Version' has a number that is too large."
}

# 5. Tag and order, for releases only.
if ($Kind -ne 'test') {
    if ($allTags -contains "v$Version") {
        Stop-Release "The tag v$Version already exists. To make a Preview build Stable, untick 'pre-release' on its GitHub release instead of releasing again."
    }
    if ($isHotfix) {
        $top = $stableVersions[-1]
        if ($requested -le $top) { Stop-Release "A hotfix version must be higher than the latest Stable release $($top.ToString(3)); $Version is not." }
    }
    elseif ($plainVersions.Count -gt 0) {
        $top = $plainVersions[-1]
        if ($requested -le $top) { Stop-Release "The version must be higher than every existing release (highest: $($top.ToString(3))); $Version is not." }
    }
}

$lines = @("version=$Version", "tag=v$Version")
$lines | ForEach-Object { Write-Output $_ }
if ($env:GITHUB_OUTPUT) { $lines | Add-Content -LiteralPath $env:GITHUB_OUTPUT -Encoding utf8 }
exit 0
