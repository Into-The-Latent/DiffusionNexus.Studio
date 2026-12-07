#Requires -Version 7.2
<#
.SYNOPSIS
    Builds the DiffusionNexus Studio setup program, for a test build or a release.

.DESCRIPTION
    Run by .github/workflows/release.yml after Scripts/Resolve-ReleasePlan.ps1 has decided the
    version. Runs locally too. Packaging follows the installer's Scripts/New-Release.ps1:

    1. `dotnet publish` with the LOCAL builder config (no publish block), because electron-builder
       auto-publishes whenever a provider is configured.
    2. The npm packages are only known after that publish, so the notices are regenerated from the
       packaged tree (-RefreshNpm). When that changes them, the app is published again, so the notices
       it embeds match the npm packages it ships. The refreshed files are left in
       <OutDir>/licence-inventory for committing.
    3. Kind test: done. The setup has no app-update.yml, so a test build never updates itself and can
       never block the real release of the same number.
    4. Kind release: electron-builder runs again over the same output with the REAL config and
       "publish never": the provider is present, so app-update.yml (inside the app) and latest.yml are
       generated, and nothing is uploaded. The workflow uploads with gh.

.PARAMETER Version
    Plain X.Y.Z.

.PARAMETER Kind
    test or release.

.PARAMETER OutDir
    Where the files to upload are put: the setup .exe, and for a release its .blockmap and latest.yml.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')][string]$Version,
    [Parameter(Mandatory)][ValidateSet('test', 'release')][string]$Kind,
    [Parameter(Mandatory)][string]$OutDir
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$repoRoot = Split-Path -Parent $PSScriptRoot
$project  = Join-Path $repoRoot 'src' 'DiffusionNexus.Studio.Electron'
$csproj   = Join-Path $project 'DiffusionNexus.Studio.Electron.csproj'
$publish  = Join-Path $project 'bin' 'Release' 'net10.0' 'win-x64' 'publish'
$setupName = "DiffusionNexus-Studio-Setup-$Version.exe"
$generator = Join-Path $PSScriptRoot 'Generate-ThirdPartyNotices.ps1'
$licenceFiles = @(
    (Join-Path $repoRoot 'THIRD-PARTY-NOTICES.txt'),
    (Join-Path $repoRoot 'PACKAGE-INVENTORY.md'),
    (Join-Path $PSScriptRoot 'license-data' 'npm-inventory.json')
)

[void][IO.Directory]::CreateDirectory($OutDir)
$OutDir = (Resolve-Path -LiteralPath $OutDir).Path

function Invoke-Publish {
    # Publish copies a file only when the source is NEWER than the copy already in the publish folder,
    # so stale files survive into the installer (installer v3.0.8 shipped that way). Start empty.
    if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
    Write-Host "dotnet publish $Version" -ForegroundColor Cyan
    dotnet publish $csproj -c Release --nologo "-p:Version=$Version"
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
}

function Get-LicenceHashes {
    $licenceFiles | ForEach-Object { if (Test-Path -LiteralPath $_) { (Get-FileHash -LiteralPath $_).Hash } else { '' } }
}

Write-Host "Step 1: publish" -ForegroundColor Cyan
Invoke-Publish

Write-Host "Step 2: notices from the packaged npm tree" -ForegroundColor Cyan
$before = Get-LicenceHashes
pwsh -NoProfile -File $generator -RefreshNpm
if ($LASTEXITCODE -ne 0) { throw 'The licence gate failed (see the ::error:: lines above).' }
$after = Get-LicenceHashes
if (Compare-Object $before $after) {
    Write-Host '::warning::The packaged npm packages changed the notices. Publishing again so the app embeds the new ones; commit the files in licence-inventory/.'
    $inventoryOut = Join-Path $OutDir 'licence-inventory'
    [void][IO.Directory]::CreateDirectory($inventoryOut)
    $licenceFiles | ForEach-Object { Copy-Item -LiteralPath $_ -Destination $inventoryOut -Force }
    Invoke-Publish
}

$setup = Join-Path $publish $setupName
if ($Kind -eq 'test') {
    if (-not (Test-Path -LiteralPath $setup)) { throw "Expected setup missing: $setup" }
    Copy-Item -LiteralPath $setup -Destination $OutDir -Force
    Write-Host "Test build ready: $(Join-Path $OutDir $setupName)" -ForegroundColor Green
    return
}

Write-Host "Step 3: repackaging with the publishing config (emits app-update.yml and latest.yml)" -ForegroundColor Cyan

# Written into a generated config rather than passed as `-c.some.path value` overrides, because those
# do not survive PowerShell (see the installer's New-Release.ps1). electron-builder does not read the
# csproj's ElectronVersion either, so it is taken from there: one copy, no drift.
[xml]$csprojXml = Get-Content -LiteralPath $csproj -Raw
$electronVersion = @($csprojXml.Project.PropertyGroup.ElectronVersion | Where-Object { $_ }) | Select-Object -First 1
if (-not $electronVersion) { throw 'No ElectronVersion in the Electron csproj.' }
$builderConfig = Get-Content -LiteralPath (Join-Path $project 'Properties' 'electron-builder.json') -Raw | ConvertFrom-Json -AsHashtable
$builderConfig.electronVersion = $electronVersion
$builderConfig.appId           = 'diffusion-nexus-studio'
$builderConfig.buildVersion    = $Version
$builderConfig.copyright       = "Copyright $([char]0x00A9) Into The Latent"
$builderConfig.extraResources  = 'bin/**/*'
# app.asar is built from the 'app' subfolder only, keeping the .NET output under bin/ outside it.
$builderConfig.directories     = @{ app = 'app'; output = $publish }

$generatedConfig = Join-Path $publish 'electron-builder.publish.json'
$builderConfig | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $generatedConfig -Encoding utf8

Push-Location -LiteralPath $publish
try {
    npx electron-builder --config=./electron-builder.publish.json --publish never
    if ($LASTEXITCODE -ne 0) { throw 'electron-builder failed.' }
}
finally { Pop-Location }

# Fail loudly rather than shipping an installer that can never update itself.
$appUpdate = Join-Path $publish 'win-unpacked' 'resources' 'app-update.yml'
if (-not (Test-Path -LiteralPath $appUpdate)) { throw 'app-update.yml was not generated - the packaged app would not be able to update.' }

$files = @($setup, "$setup.blockmap", (Join-Path $publish 'latest.yml'))
foreach ($f in $files) {
    if (-not (Test-Path -LiteralPath $f)) { throw "Expected release file missing: $f" }
    Copy-Item -LiteralPath $f -Destination $OutDir -Force
}
Write-Host "Release files ready in $OutDir" -ForegroundColor Green
