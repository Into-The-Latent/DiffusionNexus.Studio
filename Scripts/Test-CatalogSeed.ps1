#Requires -Version 7.2
<#
.SYNOPSIS
    Fails when the catalog Studio brings along is not a stable release of the catalog, or lacks what the engine needs.

.DESCRIPTION
    The Engine project embeds a catalog (src/DiffusionNexus.Studio.Engine/Assets/Catalog: catalog.zip and manifest.json). It says
    what belongs into the engine (#117), and nothing else brings a newer one to the user than the next Studio. The
    release button runs this script before it builds, with the engine's entry as -RequireWorkload: a Studio whose
    catalog has no such entry could not install its engine.

    Equal means: the seed's catalogVersion, commit, archive.sha256, channel and pack time are the latest stable
    manifest's, and catalog.zip really has that sha256. The manifest is downloaded from
    <ReleaseBase>/latest/download/manifest.json; public, no token. Taken over from the installer's script.

    Exit codes:
      0  the seed is the latest stable catalog
      3  it is an older stable release, exactly the release of its own number. The release button lets it pass: the
         catalog is released more often than Studio, and mostly for the installer.
      4  no release may carry it: it is no stable release of the catalog, or the workload asked for is not in it
      2  it could not be checked: a release could not be downloaded, the seed is missing or damaged, or it has
         uncommitted changes. (1 is left to pwsh, which uses it for a script that does not parse.)

.PARAMETER RepoRoot
    The Studio repo. Defaults to the folder above this script.

.PARAMETER ReleaseBase
    The catalog repo's releases page. Default: DIFFUSIONNEXUS_CATALOG_RELEASES when set (the script tests serve a
    fixture there), else https://github.com/Into-The-Latent/DiffusionNexus.Catalog/releases. The URL read is printed
    with the answer, so a redirected check is never mistaken for the real one.

.PARAMETER RequireWorkload
    The id of a workload the catalog has to hold.

.EXAMPLE
    pwsh Scripts/Test-CatalogSeed.ps1 -RequireWorkload 450db240-24f8-4372-a16f-03a624c49b19
#>
[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$ReleaseBase,
    [string]$RequireWorkload
)

$ErrorActionPreference = 'Stop'
# git answers with exit codes that are data here; a session that turns native exit codes into errors
# must not apply.
$PSNativeCommandUseErrorActionPreference = $false

trap {
    Write-Host "Catalog seed NOT checked: $($_.Exception.Message)" -ForegroundColor Red
    exit 2
}

function Stop-Unchecked([string]$Reason) {
    Write-Host "Catalog seed NOT checked: $Reason" -ForegroundColor Red
    exit 2
}

# Checked, and wrong.
function Stop-NotStable([string]$Reason) {
    Write-Host $Reason -ForegroundColor Red
    Write-Host $fix -ForegroundColor Yellow
    exit 4
}

. (Join-Path $PSScriptRoot 'CatalogRelease.ps1')
if (-not $RepoRoot) { $RepoRoot = Split-Path -Parent $PSScriptRoot }
$releaseBase = Get-CatalogReleaseBase $ReleaseBase
$manifestUrl = "$releaseBase/latest/download/manifest.json"

# ------------------------------------------------------------------------ the seed under judgement
# -LiteralPath throughout: a checkout under a folder with [ ] in its name must not read as "no seed".
$seedDir = Join-Path $RepoRoot $CatalogSeedFolder
$manifestPath = Join-Path $seedDir 'manifest.json'
$zipPath = Join-Path $seedDir 'catalog.zip'
foreach ($file in $manifestPath, $zipPath) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { Stop-Unchecked "$file does not exist." }
}
# Uncommitted seed files must never ship: a release records a commit, and the seed in that commit
# would not be the seed built. An untracked file in the folder counts too.
# Only stdout lines are files. git may write to stderr and still exit 0 (a CRLF warning during the
# index refresh, a deprecation notice); that text is only for the message when git fails.
$git = Invoke-Native { git -C $RepoRoot status --porcelain --untracked-files=all -- $CatalogSeedFolder }
$status = $git.Out
if ($git.ExitCode -ne 0) { Stop-Unchecked "git status in $RepoRoot failed:`n$(($git.Err + $git.Out) -join "`n")" }
if ($status.Count -gt 0) {
    Stop-Unchecked "the seed under $CatalogSeedFolder has uncommitted changes:`n$(($status | ForEach-Object { "  $_" }) -join "`n")`nCommit them (or restore the files) and run the check again."
}
$fix = "-> pwsh Scripts/Update-CatalogSeed.ps1, then commit $CatalogSeedFolder."
$seedText = Get-Content -LiteralPath $manifestPath -Raw
try { $seed = Read-CatalogManifest $seedText "the embedded seed manifest $manifestPath" }
catch { Stop-Unchecked $_.Exception.Message }
$zipHash = Get-Sha256 $zipPath
if ($zipHash -ne $seed.Sha256) {
    Stop-Unchecked "$zipPath does not match its manifest: its sha256 is $zipHash, the manifest says $($seed.Sha256). Run pwsh Scripts/Update-CatalogSeed.ps1 to replace both files, then commit."
}
if ($seed.Channel -ne 'Stable') {
    Stop-NotStable "$manifestPath is a $($seed.Channel) manifest. The seed is always a stable catalog."
}
if ($RequireWorkload) {
    $ids = @(($seedText | ConvertFrom-Json).workloads | ForEach-Object { $_.id })
    if ($ids -notcontains $RequireWorkload) {
        Stop-NotStable "The embedded catalog v$($seed.Version) has no workload $RequireWorkload. Release a catalog that has it first (the DiffusionNexus.Catalog repo), then update the seed."
    }
}

# A release's manifest, downloaded: its seed and its text. Anything short of that is "not checked".
function Get-ReleaseManifest([string]$Url, [string]$What) {
    $temp = Join-Path ([IO.Path]::GetTempPath()) ("catalogseed-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temp | Out-Null
    try {
        try { Read-CatalogReleaseManifest $Url (Join-Path $temp 'manifest.json') $What } catch { Stop-Unchecked $_.Exception.Message }
    } finally { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}

# What the seed has that the release does not. Empty = the seed is that release: the five values,
# and in the working tree the whole manifest, parsed (so CRLF, a BOM or indentation do not count).
# The pack time is listed only when the first three agree: otherwise it differs anyway.
function Get-Differences($Release) {
    $lines = @(
        if ($seed.Version -ne $Release.Version) {
            $direction = if ($seed.Version -lt $Release.Version) { 'the seed is behind' } else { 'the seed is ahead: content the stable channel does not serve' }
            "catalogVersion $($seed.Version) vs $($Release.Version) ($direction)"
        }
        if ($seed.Commit -ne $Release.Commit) { "commit $($seed.Short) vs $($Release.Short)" }
        if ($seed.Sha256 -ne $Release.Sha256) { "archive sha256 $($seed.Sha256.Substring(0, 12))... vs $($Release.Sha256.Substring(0, 12))..." }
    )
    if ($lines.Count -eq 0 -and $seed.GeneratedAt -ne $Release.GeneratedAt) {
        $lines = @("generatedAt $($seed.GeneratedAt.ToString('o')) vs $($Release.GeneratedAt.ToString('o')): not the release's pack time (hand-made or re-packed)")
    }
    if ($lines.Count -eq 0) {
        $parsed = { param($text) $text | ConvertFrom-Json | ConvertTo-Json -Depth 32 -Compress }
        if ((& $parsed $seedText) -ne (& $parsed $Release.Text)) {
            $lines = @("the manifest itself is not the release's (channel, generatedAt or a section hash): hand-made or re-packed")
        }
    }
    $lines
}

# ------------------------------------------------------------------------ the latest stable release
$remote = Get-ReleaseManifest $manifestUrl 'the latest stable manifest'
if ($remote.Channel -ne 'Stable') { Stop-Unchecked "$manifestUrl is a $($remote.Channel) manifest, not a Stable one." }

# ---------------------------------------------------------------------------------- the verdict
$differences = @(Get-Differences $remote)
if ($differences.Count -eq 0) {
    Write-Host "Catalog seed v$($seed.Version) ($($seed.Short)) is the latest stable catalog. ($manifestUrl)" -ForegroundColor Green
    exit 0
}
Write-Host "The embedded seed is not the latest stable catalog (v$($remote.Version), $($remote.Short), $manifestUrl):" -ForegroundColor Yellow
$differences | ForEach-Object { Write-Host "  $_" }
if ($seed.Version -gt $remote.Version) { Stop-NotStable "A seed ahead of the latest stable release is no stable release." }
if ($seed.Version -eq $remote.Version) { Stop-NotStable "Another catalog under the number of the latest stable release is no stable release." }

# Behind. The override is for a deliberate hold-back, so the seed must be exactly the stable
# release of its own number, as Update-CatalogSeed.ps1 -Version N embeds it.
$tagUrl = "$releaseBase/download/v$($seed.Version)/manifest.json"
$tag = Get-ReleaseManifest $tagUrl "the stable release v$($seed.Version)"
$tagDifferences = @(Get-Differences $tag)
if ($tag.Channel -ne 'Stable') { $tagDifferences += "$tagUrl is a $($tag.Channel) manifest" }
if ($tagDifferences.Count -gt 0) {
    Write-Host "It is not the stable release v$($seed.Version) either ($tagUrl):" -ForegroundColor Red
    $tagDifferences | ForEach-Object { Write-Host "  $_" }
    Stop-NotStable "The seed is no stable catalog release."
}
Write-Host "It is the older stable release v$($seed.Version) ($tagUrl)." -ForegroundColor Yellow
Write-Host $fix -ForegroundColor Yellow
exit 3
