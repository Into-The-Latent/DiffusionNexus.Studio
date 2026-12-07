#Requires -Version 7.2
<#
.SYNOPSIS
    Generates THIRD-PARTY-NOTICES.txt and PACKAGE-INVENTORY.md for DiffusionNexus Studio, and checks
    every licence against the allow-list.

.DESCRIPTION
    Copied from the installer's Scripts/Generate-ThirdPartyNotices.ps1 (2026-12-07) and extended with
    the licence gate the owner asked for: only open-source software that is free for commercial use.

    Studio ships three kinds of third-party material:

      1. .NET packages    - read from the shipped project's restore graph (obj/project.assets.json)
                            and resolved against the local NuGet cache. Run 'dotnet restore' first.
      2. Electron         - the Electron binary itself, plus Chromium/Node.js and their dependencies,
                            whose notices electron-builder installs beside the executable.
      3. Node.js packages - the npm packages bundled into app.asar by electron-builder. Their
                            inventory is kept in Scripts/license-data/npm-inventory.json, which
                            -RefreshNpm rewrites from the packaged node_modules folder.

    THIRD-PARTY-NOTICES.txt covers what ships. PACKAGE-INVENTORY.md lists EVERY package Studio uses:
    the restore graphs of all projects under src/ and tests/ (test and build-only packages included),
    the npm inventory, and the hand-written entries in Scripts/license-data/supplements.json.

    The licence gate checks every row of the inventory. A licence passes when its SPDX expression is
    allowed by Scripts/license-data/allowed-licenses.json (OR: one side, AND: both). A package that
    names its licence only by URL is recognised through license-urls.json. Anything else fails the
    gate unless Scripts/license-data/exceptions.json names it - and an exception is the owner's
    decision, never a builder's. See docs/third-party-licenses.md.

.PARAMETER ProjectDir
    The shipped project, whose restore graph the notices are made from.

.PARAMETER NpmModulesDir
    The node_modules folder of the PACKAGED app. Defaults to the Release publish output. Read only
    with -RefreshNpm.

.PARAMETER RefreshNpm
    Rescan NpmModulesDir. Without -Check it rewrites npm-inventory.json and both outputs. With -Check
    a difference from the committed inventory is only a warning (ElectronNET installs its npm
    packages fresh on every build, by version range), but a disallowed licence still fails.

.PARAMETER Check
    Do not write. Fail when a licence is not allowed, or when THIRD-PARTY-NOTICES.txt or
    PACKAGE-INVENTORY.md differs from what would be generated (line endings ignored).

.EXAMPLE
    dotnet restore DiffusionNexus.Studio.slnx
    dotnet publish src/DiffusionNexus.Studio.Electron -c Release
    pwsh Scripts/Generate-ThirdPartyNotices.ps1 -RefreshNpm

.EXAMPLE
    pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check
#>
[CmdletBinding()]
param(
    [string]$ProjectDir = 'src/DiffusionNexus.Studio.Electron',
    [string]$NpmModulesDir,
    [string]$OutputPath,
    [string]$InventoryPath,
    [switch]$RefreshNpm,
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LicensePolicy.ps1')

$repoRoot = Split-Path -Parent $PSScriptRoot
$dataDir  = Join-Path $PSScriptRoot 'license-data'
$textsDir = Join-Path $dataDir 'texts'
$npmInventoryPath = Join-Path $dataDir 'npm-inventory.json'
if (-not $OutputPath) { $OutputPath = Join-Path $repoRoot 'THIRD-PARTY-NOTICES.txt' }
if (-not $InventoryPath) { $InventoryPath = Join-Path $repoRoot 'PACKAGE-INVENTORY.md' }
if (-not $NpmModulesDir) {
    $NpmModulesDir = Join-Path $repoRoot $ProjectDir 'bin' 'Release' 'net10.0' 'win-x64' 'publish' 'app' 'node_modules'
}
$shippedProject = Split-Path -Leaf $ProjectDir

function Normalize-Text { param([string]$Text) ; return ($Text -replace "`r`n", "`n") }

$supplements = Get-Content (Join-Path $dataDir 'supplements.json') -Raw | ConvertFrom-Json
$allowed     = @((Get-Content (Join-Path $dataDir 'allowed-licenses.json') -Raw | ConvertFrom-Json).allowed)
$exceptions  = @((Get-Content (Join-Path $dataDir 'exceptions.json') -Raw | ConvertFrom-Json).exceptions)
$urlMap = @{}
foreach ($p in (Get-Content (Join-Path $dataDir 'license-urls.json') -Raw | ConvertFrom-Json).urls.PSObject.Properties) { $urlMap[$p.Name] = $p.Value }

# ---------------------------------------------------------------- NuGet cache
$nugetRoot = $env:NUGET_PACKAGES
if (-not $nugetRoot) { $nugetRoot = Join-Path $env:USERPROFILE '.nuget/packages' }
if (-not (Test-Path -LiteralPath $nugetRoot)) { throw "NuGet package cache not found at '$nugetRoot'." }
Write-Host "NuGet cache           : $nugetRoot"

function Get-NuspecField {
    param([string]$Xml, [string]$Field)
    $m = [regex]::Match($Xml, "<$Field>(?<v>[^<]*)</$Field>")
    if ($m.Success) { return [System.Net.WebUtility]::HtmlDecode($m.Groups['v'].Value).Trim() }
    return ''
}

# The packages of one project's restore graph, first-party and auto-referenced build assets left out.
# Microsoft.AspNetCore.App.Internal.Assets and the like are suppressParent All, never shipped, and
# their version follows the INSTALLED SDK, which would make the freshness check fail on every SDK
# patch bump.
function Get-RestoreGraphPackages([string]$ProjectPath) {
    $assets = Join-Path $ProjectPath 'obj' 'project.assets.json'
    if (-not (Test-Path -LiteralPath $assets)) { throw "Restore graph not found at '$assets'. Run 'dotnet restore DiffusionNexus.Studio.slnx' first." }
    $graph = Get-Content -LiteralPath $assets -Raw | ConvertFrom-Json

    $autoReferenced = @()
    foreach ($fw in $graph.project.frameworks.PSObject.Properties) {
        foreach ($dep in $fw.Value.dependencies.PSObject.Properties) {
            if ($dep.Value.autoReferenced -eq $true) { $autoReferenced += $dep.Name }
        }
    }

    $result = @()
    foreach ($entry in $graph.libraries.PSObject.Properties) {
        if ($entry.Value.type -ne 'package') { continue }
        $id, $version = $entry.Name -split '/', 2

        $skip = $false
        foreach ($prefix in $supplements.excludePrefixes) {
            if ($id.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { $skip = $true; break }
        }
        if ($skip -or $autoReferenced -contains $id) { continue }

        # NuGet's global-packages layout lower-cases BOTH segments.
        $pkgDir = Join-Path $nugetRoot $id.ToLowerInvariant() $version.ToLowerInvariant()
        $nuspec = Get-ChildItem -LiteralPath $pkgDir -Filter '*.nuspec' -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $nuspec) { throw "Package '$id/$version' is not in the NuGet cache. Run 'dotnet restore' first." }
        $xml = Get-Content -LiteralPath $nuspec.FullName -Raw

        $license = ''
        $licenseFile = ''
        $mExpr = [regex]::Match($xml, '<license type="expression">(?<v>[^<]+)</license>')
        $mFile = [regex]::Match($xml, '<license type="file">(?<v>[^<]+)</license>')
        $licenseUrl = Get-NuspecField $xml 'licenseUrl'
        if ($mExpr.Success) { $license = $mExpr.Groups['v'].Value.Trim() }
        elseif ($mFile.Success) { $license = 'FILE'; $licenseFile = $mFile.Groups['v'].Value }
        elseif ($mapped = Resolve-LicenseFromUrl $licenseUrl $urlMap) { $license = $mapped }
        else { $license = 'UNDECLARED' }

        $result += [pscustomobject]@{
            Id          = $id
            Version     = $version
            License     = $license
            LicenseFile = $licenseFile
            LicenseUrl  = $licenseUrl
            Copyright   = Get-NuspecField $xml 'copyright'
            Authors     = Get-NuspecField $xml 'authors'
            ProjectUrl  = Get-NuspecField $xml 'projectUrl'
            PackageDir  = $pkgDir
        }
    }

    [pscustomobject]@{ Graph = $graph; Packages = @($result | Sort-Object Id) }
}

# ------------------------------------------------------- the shipped project
$shipped = Get-RestoreGraphPackages (Join-Path $repoRoot $ProjectDir)
$components = $shipped.Packages
Write-Host ("Shipped .NET packages : {0} ({1})" -f $components.Count, $shippedProject)

# A package whose nuspec points at a license FILE has no SPDX text to print in section 2, so it must
# be reproduced verbatim through a bundledNotices entry, which also names its licence for the gate.
foreach ($c in ($components | Where-Object { $_.License -eq 'FILE' })) {
    if (-not ($supplements.bundledNotices | Where-Object { $_.packageId -eq $c.Id })) {
        throw "Package '$($c.Id)' ships its license as a file ('$($c.LicenseFile)'). Add a bundledNotices entry (packageId, file, title, note, license) for it in supplements.json."
    }
}

# ---------------------------------------------- runtime packs (self-contained)
# Self-contained publishing embeds the .NET runtime packs, and each ships its own
# THIRD-PARTY-NOTICES.TXT (zlib, Brotli, the Unicode data, ...). Reproduce every notice file found.
$runtimePacks = @()
foreach ($fw in $shipped.Graph.project.frameworks.PSObject.Properties) {
    foreach ($d in @($fw.Value.downloadDependencies)) {
        if (-not $d) { continue }
        $v = (($d.version -replace '[\[\]\(\)]', '') -split ',')[0].Trim()
        $dir = Join-Path $nugetRoot $d.name.ToLowerInvariant() $v.ToLowerInvariant()
        if (-not (Test-Path -LiteralPath $dir)) { throw "Runtime pack '$($d.name)/$v' is not in the NuGet cache. Run 'dotnet restore' first." }
        $file = Get-ChildItem -LiteralPath $dir -Filter 'THIRD-PARTY-NOTICES*' -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($file) { $runtimePacks += [pscustomobject]@{ Name = $d.name; Version = $v; File = $file.FullName } }
    }
}
$runtimePacks = @($runtimePacks | Sort-Object Name)
Write-Host ("Runtime pack notices  : {0}" -f $runtimePacks.Count)

# ------------------------------------------------------- every project
$projectDirs = @(foreach ($folder in @('src', 'tests')) {
    $root = Join-Path $repoRoot $folder
    if (Test-Path -LiteralPath $root) {
        Get-ChildItem -LiteralPath $root -Directory | Where-Object { Get-ChildItem -LiteralPath $_.FullName -Filter '*.csproj' -File }
    }
}) | Sort-Object Name

$allNuget = [ordered]@{}
foreach ($dir in $projectDirs) {
    foreach ($p in (Get-RestoreGraphPackages $dir.FullName).Packages) {
        $key = "$($p.Id)/$($p.Version)"
        if (-not $allNuget.Contains($key)) {
            $allNuget[$key] = [pscustomobject]@{ Package = $p; UsedBy = [System.Collections.Generic.SortedSet[string]]::new() }
        }
        [void]$allNuget[$key].UsedBy.Add($dir.Name)
    }
}
Write-Host ("All .NET packages     : {0} (in {1} projects)" -f $allNuget.Count, $projectDirs.Count)

# ------------------------------------------------ collect Node.js packages
# Every package.json whose folder sits directly under a node_modules folder (or under a scoped @org
# folder inside one) is one shipped package -- at ANY depth: electron-updater carries its own nested
# node_modules/semver, packed into app.asar like everything else. Duplicates by name+version collapse.
function Get-NpmInventory {
    param([string]$ModulesDir)
    $found = @{}
    foreach ($pjFile in (Get-ChildItem -LiteralPath $ModulesDir -Recurse -Filter 'package.json' -File)) {
        $dir = $pjFile.Directory
        $parent = $dir.Parent
        $isPackageRoot = ($parent.Name -eq 'node_modules') -or
            ($parent.Name.StartsWith('@') -and $parent.Parent -and $parent.Parent.Name -eq 'node_modules')
        if (-not $isPackageRoot) { continue }

        $j = Get-Content -LiteralPath $pjFile.FullName -Raw | ConvertFrom-Json
        if (-not $j.name) { continue }

        $skip = $false
        foreach ($prefix in $supplements.npmExcludePrefixes) {
            if ($j.name.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { $skip = $true; break }
        }
        if ($skip) { continue }

        $license = ''
        if ($j.license -is [string]) { $license = $j.license }
        elseif ($j.license -and $j.license.type) { $license = $j.license.type }
        elseif ($j.licenses) { $license = (($j.licenses | ForEach-Object { if ($_.type) { $_.type } else { $_ } }) -join ' OR ') }
        if (-not $license) { $license = 'UNDECLARED' }

        $licenseText = ''
        $licenseFile = Get-ChildItem -LiteralPath $dir.FullName -File |
            Where-Object { $_.Name -match '^(LICEN[CS]E|COPYING|NOTICE)([-.].*)?$' } |
            Sort-Object { $_.Name -notmatch '^LICEN' }, Name |
            Select-Object -First 1
        if ($licenseFile) { $licenseText = (Get-Content -LiteralPath $licenseFile.FullName -Raw).TrimEnd() }

        $repo = ''
        if ($j.repository -is [string]) { $repo = $j.repository }
        elseif ($j.repository -and $j.repository.url) { $repo = $j.repository.url }

        $author = ''
        if ($j.author -is [string]) { $author = $j.author }
        elseif ($j.author -and $j.author.name) { $author = $j.author.name }

        $found["$($j.name)@$($j.version)"] = [pscustomobject][ordered]@{
            name        = $j.name
            version     = [string]$j.version
            license     = $license
            author      = $author
            repository  = $repo
            licenseText = Normalize-Text $licenseText
        }
    }
    return @($found.Values | Sort-Object name, version)
}

$npmFresh = $null
if ($RefreshNpm) {
    if (-not (Test-Path -LiteralPath $NpmModulesDir)) { throw "-RefreshNpm: packaged app not found at '$NpmModulesDir'. Run 'dotnet publish src/DiffusionNexus.Studio.Electron -c Release' first." }
    Write-Host "Node.js packages from : $NpmModulesDir"
    $npmFresh = Get-NpmInventory -ModulesDir $NpmModulesDir
    Write-Host ("Node.js packages      : {0}" -f $npmFresh.Count)
}
else {
    Write-Host "Node.js packages      : committed inventory (pass -RefreshNpm after 'dotnet publish' to rescan)"
}

if (-not (Test-Path -LiteralPath $npmInventoryPath) -and -not $npmFresh) {
    throw "No npm inventory at '$npmInventoryPath'. Run 'dotnet publish src/DiffusionNexus.Studio.Electron -c Release' and then this script with -RefreshNpm."
}

$npmFreshJson = $null
if ($npmFresh) { $npmFreshJson = Normalize-Text (ConvertTo-Json -InputObject @($npmFresh) -Depth 5) }
$npmCommittedJson = if (Test-Path -LiteralPath $npmInventoryPath) { Normalize-Text (Get-Content -LiteralPath $npmInventoryPath -Raw) } else { '' }

# The inventory the notices are made from. With -Check it is the committed one (what the committed
# notices were made from); the fresh scan is still gated below.
if ($Check -or -not $npmFresh) { $npmInventory = @($npmCommittedJson | ConvertFrom-Json) } else { $npmInventory = $npmFresh }
if ($Check -and $npmFreshJson -and ($npmFreshJson.TrimEnd() -cne $npmCommittedJson.TrimEnd())) {
    Write-Host "::warning::The packaged npm packages differ from $npmInventoryPath (ElectronNET installs them by version range). Run: pwsh Scripts/Generate-ThirdPartyNotices.ps1 -RefreshNpm after a publish, and commit the result."
}

# ------------------------------------------------------- the licence gate
$rows = [System.Collections.Generic.List[object]]::new()
$violations = [System.Collections.Generic.List[string]]::new()

function Add-InventoryRow([string]$Name, [string]$Version, [string]$License, [string]$Source, [string]$UsedBy, [bool]$Ships, [string]$Problem = '') {
    $status = ''
    if ($Problem) {
        $status = 'NOT ALLOWED'
        $violations.Add("${Name} ${Version}: $Problem")
    }
    elseif (Test-LicenseExpression $License $allowed) {
        $status = 'allowed'
    }
    elseif ($e = Find-LicenseException $Name $Version $exceptions) {
        $status = "exception: $($e.reason)"
    }
    else {
        $status = 'NOT ALLOWED'
        $violations.Add("${Name} ${Version}: licence '$License' is not on the allow-list and has no exception. Accepting it is the owner's decision (Scripts/license-data/exceptions.json).")
    }
    $rows.Add([pscustomobject]@{ Name = $Name; Version = $Version; License = $License; Source = $Source; UsedBy = $UsedBy; Ships = $Ships; Status = $status })
}

foreach ($entry in $allNuget.Values) {
    $p = $entry.Package
    $license = $p.License
    $problem = ''
    if ($license -eq 'FILE') {
        $notice = $supplements.bundledNotices | Where-Object { $_.packageId -eq $p.Id } | Select-Object -First 1
        if ($notice -and $notice.license) { $license = $notice.license }
        else { $problem = "ships its licence as a file ('$($p.LicenseFile)') and supplements.json names no licence for it." }
    }
    elseif ($license -eq 'UNDECLARED') {
        $url = if ($p.LicenseUrl) { " (licence URL: $($p.LicenseUrl))" } else { '' }
        $problem = "declares no licence expression$url. Map the URL in license-urls.json only if it serves an allow-listed licence; otherwise this is the owner's decision."
    }
    $ships = $entry.UsedBy.Contains($shippedProject)
    Add-InventoryRow $p.Id $p.Version $license 'nuget' (($entry.UsedBy | ForEach-Object { $_ }) -join ', ') $ships $problem
}

$npmGated = if ($npmFresh) { $npmFresh } else { $npmInventory }
foreach ($n in $npmGated) {
    Add-InventoryRow $n.name $n.version $n.license 'npm' "$shippedProject (app.asar)" $true
}

foreach ($s in $supplements.supplements) {
    $ships = [bool]$s.ships
    $usedBy = switch ($s.source) { 'setup.exe' { 'the setup program' } 'build' { 'the build' } default { 'the installed app' } }
    Add-InventoryRow $s.title $s.version $s.license $s.source $usedBy $ships
}

Write-Host ("Licence gate          : {0} entries, {1} not allowed" -f $rows.Count, $violations.Count)
if ($violations.Count -gt 0) {
    foreach ($v in $violations) { Write-Host "::error::$v" }
    exit 1
}

# --------------------------------------------------------------------- notices
$sb   = [System.Text.StringBuilder]::new()
$rule = '=' * 80
$thin = '-' * 80
function Add-Line { param([string]$Text = '') ; [void]$sb.AppendLine($Text) }

Add-Line $rule
Add-Line 'THIRD-PARTY SOFTWARE NOTICES AND INFORMATION'
Add-Line 'DiffusionNexus Studio by Into the Latent'
Add-Line $rule
Add-Line ''
Add-Line 'This product incorporates material from the projects listed below. The original'
Add-Line 'copyright notices and the licenses under which we received such material are set'
Add-Line 'forth in this document.'
Add-Line ''
Add-Line 'Sections 1 and 2 are the complete restore closure of the shipped .NET project. It is'
Add-Line 'a superset of what the released binaries actually link: a few entries may be'
Add-Line 'build-time only. They are listed anyway so the notice is never narrower than the'
Add-Line 'product. Section 4 covers the Electron runtime, the .NET runtime and the setup'
Add-Line 'program, section 5 the Node.js packages bundled into the application archive.'
Add-Line ''
Add-Line 'GENERATED FILE - DO NOT EDIT BY HAND.'
Add-Line 'Regenerate with:  pwsh Scripts/Generate-ThirdPartyNotices.ps1 [-RefreshNpm]'
Add-Line 'Inputs:           <project>/obj/project.assets.json          (restore graph)'
Add-Line '                  <nuget cache>/<runtime pack>/THIRD-PARTY-NOTICES.TXT'
Add-Line '                  Scripts/license-data/npm-inventory.json    (bundled Node.js packages)'
Add-Line '                  Scripts/license-data/supplements.json      (hand-authored entries)'
Add-Line ''

Add-Line $thin
Add-Line '1. .NET COMPONENT INVENTORY'
Add-Line $thin
Add-Line ''
foreach ($c in $components) {
    if ($c.License -eq 'FILE') { $label = 'see sect. 3' } else { $label = $c.License }
    Add-Line ("  {0,-14} {1} {2}" -f $label, $c.Id, $c.Version)
}
Add-Line ''

Add-Line $thin
Add-Line '2. LICENSE TEXTS (.NET COMPONENTS)'
Add-Line $thin
Add-Line ''

$byLicense = $components | Where-Object { $_.License -ne 'FILE' } | Group-Object License | Sort-Object Name
foreach ($group in $byLicense) {
    $textFile = Join-Path $textsDir ($group.Name + '.txt')
    if (-not (Test-Path -LiteralPath $textFile)) {
        throw "No license text for '$($group.Name)'. Add Scripts/license-data/texts/$($group.Name).txt."
    }
    Add-Line ("### {0}" -f $group.Name)
    Add-Line ''
    Add-Line 'Applies to the following components:'
    foreach ($c in ($group.Group | Sort-Object Id)) {
        if ($c.Copyright) { $attribution = $c.Copyright }
        elseif ($c.Authors) { $attribution = "Copyright (c) $($c.Authors)" }
        else { $attribution = '(no copyright notice declared)' }
        Add-Line ("  - {0} {1}" -f $c.Id, $c.Version)
        Add-Line ("      {0}" -f $attribution)
    }
    Add-Line ''
    Add-Line (Get-Content -LiteralPath $textFile -Raw).TrimEnd()
    Add-Line ''
    Add-Line $thin
    Add-Line ''
}

Add-Line '3. BUNDLED NOTICE FILES'
Add-Line $thin
Add-Line ''
Add-Line 'Notice files that ship inside the .NET runtime packs embedded by self-contained'
Add-Line 'publishing, and inside any package that carries its own, reproduced verbatim.'
Add-Line ''
foreach ($rp in $runtimePacks) {
    Add-Line ("### {0} {1} (runtime pack)" -f $rp.Name, $rp.Version)
    Add-Line ("Source: {0}" -f (Split-Path -Leaf $rp.File))
    Add-Line ''
    Add-Line (Get-Content -LiteralPath $rp.File -Raw).TrimEnd()
    Add-Line ''
    Add-Line $thin
    Add-Line ''
}
if ($runtimePacks.Count -eq 0 -and (-not $supplements.bundledNotices -or $supplements.bundledNotices.Count -eq 0)) {
    Add-Line 'No shipped component carries its own notice file.'
    Add-Line ''
}
foreach ($b in $supplements.bundledNotices) {
    $pkg = $components | Where-Object { $_.Id -eq $b.packageId } | Select-Object -First 1
    if (-not $pkg) { throw "Bundled-notice package '$($b.packageId)' is no longer in the restore graph. Update supplements.json." }
    $file = Join-Path $pkg.PackageDir $b.file
    if (-not (Test-Path -LiteralPath $file)) { throw "Notice file '$($b.file)' not found in package '$($b.packageId)'." }
    Add-Line ("### {0}" -f $b.title)
    Add-Line ("Source: {0} {1} :: {2}" -f $pkg.Id, $pkg.Version, $b.file)
    Add-Line ''
    Add-Line ("NOTE: {0}" -f $b.note)
    Add-Line ''
    Add-Line (Get-Content -LiteralPath $file -Raw).TrimEnd()
    Add-Line ''
    Add-Line $thin
    Add-Line ''
}

Add-Line '4. RUNTIMES, THE SETUP PROGRAM AND OTHER COMPONENTS NOT EXPRESSED BY A PACKAGE GRAPH'
Add-Line $thin
Add-Line ''
foreach ($s in ($supplements.supplements | Where-Object { $_.ships })) {
    $file = Join-Path $textsDir $s.textFile
    if (-not (Test-Path -LiteralPath $file)) { throw "Supplement text '$($s.textFile)' not found." }
    Add-Line ("### {0} - {1}" -f $s.title, $s.license)
    Add-Line ''
    Add-Line ("NOTE: {0}" -f $s.note)
    Add-Line ''
    Add-Line (Get-Content -LiteralPath $file -Raw).TrimEnd()
    Add-Line ''
    Add-Line $thin
    Add-Line ''
}

Add-Line '5. NODE.JS PACKAGES BUNDLED INTO THE APPLICATION'
Add-Line $thin
Add-Line ''
Add-Line 'The following npm packages are packed into app.asar by electron-builder. Each entry'
Add-Line 'reproduces the license file found in the package as shipped; a package that ships no'
Add-Line 'license file is covered by the standard text of its declared license.'
Add-Line ''
foreach ($n in $npmInventory) {
    Add-Line ("  {0,-14} {1} {2}" -f $n.license, $n.name, $n.version)
}
Add-Line ''
foreach ($n in $npmInventory) {
    Add-Line ("### {0} {1} - {2}" -f $n.name, $n.version, $n.license)
    if ($n.author) { Add-Line ("Author: {0}" -f $n.author) }
    if ($n.repository) { Add-Line ("Source: {0}" -f $n.repository) }
    Add-Line ''
    if ($n.licenseText) {
        Add-Line $n.licenseText.TrimEnd()
    }
    else {
        $stdFile = Join-Path $textsDir ($n.license + '.txt')
        if (-not (Test-Path -LiteralPath $stdFile)) {
            throw "npm package '$($n.name)' ships no license file and there is no standard text for '$($n.license)'. Add Scripts/license-data/texts/$($n.license).txt."
        }
        Add-Line ("(no license file in the package; the standard {0} text applies)" -f $n.license)
        Add-Line ''
        if ($n.author) { Add-Line ("Copyright (c) {0}" -f $n.author); Add-Line '' }
        Add-Line (Get-Content -LiteralPath $stdFile -Raw).TrimEnd()
    }
    Add-Line ''
    Add-Line $thin
    Add-Line ''
}

Add-Line 'END OF THIRD-PARTY NOTICES'

# Pure CRLF. Upstream notice texts carry mixed endings, and a mixed-ending output would not
# round-trip through git's autocrlf normalisation, which would make the CI freshness check flap.
$notices = $sb.ToString() -replace "`r`n", "`n" -replace "`n", "`r`n"

# --------------------------------------------------------------------- inventory
$md = [System.Text.StringBuilder]::new()
[void]$md.AppendLine('# Package inventory')
[void]$md.AppendLine()
[void]$md.AppendLine('Every package DiffusionNexus Studio uses, with its licence. GENERATED FILE - DO NOT EDIT BY HAND.')
[void]$md.AppendLine('Regenerate with `pwsh Scripts/Generate-ThirdPartyNotices.ps1`; rules in `docs/third-party-licenses.md`.')
[void]$md.AppendLine()
[void]$md.AppendLine('- **Source**: `nuget` (restore graph of a project), `npm` (bundled into app.asar), `bundled` (part of the')
[void]$md.AppendLine('  installed app), `setup.exe` (inside the setup program), `build` (used to build, not shipped).')
[void]$md.AppendLine('- **Ships**: in what users install. For NuGet: in the restore closure of the shipped project, a superset.')
[void]$md.AppendLine('- **Status**: `allowed` (on the allow-list) or `exception` (accepted by the owner, with the reason).')
[void]$md.AppendLine()
[void]$md.AppendLine('| Package | Version | Licence | Source | Used by | Ships | Status |')
[void]$md.AppendLine('|---|---|---|---|---|---|---|')
$sourceOrder = @{ 'nuget' = 0; 'npm' = 1; 'bundled' = 2; 'setup.exe' = 3; 'build' = 4 }
foreach ($r in ($rows | Sort-Object { $sourceOrder[$_.Source] }, Name, Version)) {
    $cells = @($r.Name, $r.Version, $r.License, $r.Source, $r.UsedBy, $(if ($r.Ships) { 'yes' } else { 'no' }), $r.Status) |
        ForEach-Object { "$_".Replace('|', '\|') }
    [void]$md.AppendLine('| ' + ($cells -join ' | ') + ' |')
}
$inventory = $md.ToString() -replace "`r`n", "`n" -replace "`n", "`r`n"

# --------------------------------------------------------------------- check or write
if ($Check) {
    $stale = $false
    foreach ($pair in @(@($OutputPath, $notices), @($InventoryPath, $inventory))) {
        $path, $expectedText = $pair
        if (-not (Test-Path -LiteralPath $path)) {
            Write-Host "::error::$path is missing. Run: pwsh Scripts/Generate-ThirdPartyNotices.ps1"
            $stale = $true
            continue
        }
        $committed = Normalize-Text (Get-Content -LiteralPath $path -Raw)
        $expected  = Normalize-Text $expectedText
        if ($committed -cne $expected) {
            Write-Host "::error::$path is out of date. Run: pwsh Scripts/Generate-ThirdPartyNotices.ps1 and commit the result."
            Write-Host 'First differing lines:'
            Compare-Object ($committed -split "`n") ($expected -split "`n") |
                Select-Object -First 30 |
                Format-Table -AutoSize | Out-String | Write-Host
            $stale = $true
        }
    }
    if ($stale) { exit 1 }
    Write-Host 'Third-party notices and package inventory are current.'
    return
}

$utf8 = [System.Text.UTF8Encoding]::new($false)
if ($npmFreshJson) {
    [System.IO.File]::WriteAllText($npmInventoryPath, ($npmFreshJson -replace "`n", "`r`n") + "`r`n", $utf8)
    Write-Host "Wrote                 : $npmInventoryPath"
}
[System.IO.File]::WriteAllText($OutputPath, $notices, $utf8)
Write-Host ("Wrote                 : {0} ({1:N0} lines)" -f $OutputPath, ($notices -split "`n").Count)
[System.IO.File]::WriteAllText($InventoryPath, $inventory, $utf8)
Write-Host ("Wrote                 : {0} ({1} packages)" -f $InventoryPath, $rows.Count)
