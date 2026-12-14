#Requires -Version 7.2
<#
.SYNOPSIS
    Builds and tests DiffusionNexus Studio and installs it on this PC as the next stable version.

.DESCRIPTION
    Builds the solution in Release, runs the tests, packages the Electron app and copies it into a
    folder named after the version under E:\StableVersion (DiffusionNexusStudio-0.1.4.170). Then it
    points E:\StableVersion\DiffusionNexusStudio at that folder - the fixed path the Start Menu entry
    "DiffusionNexus Studio (stable build)" opens. Older versions stay beside the new one; delete them
    by hand when you like.

    This is for this PC only. A release for users is the GitHub release button (see CLAUDE.md), a
    setup program is Scripts\Build-Package.ps1.

    The version is the patch after the highest release tag (Resolve-ReleasePlan.ps1) plus the number of
    commits on main. It is stamped for this build only: nothing is committed, tagged or pushed. A
    version that is already installed is refused; when its current link or its Start Menu entry is missing or
    wrong, that is put right and nothing is built.

    A stable build only happens from a clean main that is level with origin. On any other branch the
    script stops before building anything; give it -InstallDir for a build that goes somewhere else.

    A running Studio is left alone. The script says at the end what that means for the new version.

    The build has no update feed, so it never updates itself: run this script again instead. It uses
    the same settings and library as the installed Studio (%LocalAppData%\DiffusionNexus.Studio).

    E:\StableVersion is the default. A PC without that drive names another folder in the user environment
    variable STABLE_VERSION_ROOT, which CodeSwitchX sets under Settings > Yard.

.PARAMETER InstallDir
    A folder of your own for the build instead of a versioned one. No Start Menu entry is written, the
    current link does not move, and any branch is fine, also with uncommitted changes. The build is
    stamped <next release>-oneoff.g<commit> so it cannot be mistaken for a stable one. Must be outside
    the repo and the stable root, and must be empty or a folder this script made a one-off build in
    before: that build is replaced. If anything else lies beside it, the script stops.

.PARAMETER SkipTests
    Skip the test run. For when you have just run the suite.

.PARAMETER NoShortcut
    Leave the Start Menu entry as it is. A one-off -InstallDir build never writes it.

.EXAMPLE
    .\Scripts\build.cmd
    The next stable version.

.EXAMPLE
    .\Scripts\build.cmd -InstallDir C:\Builds\DiffusionNexusStudio-test -SkipTests
    Try this branch's build without touching the stable versions or the Start Menu.
#>
[CmdletBinding()]
param(
    [string]$InstallDir,
    [switch]$SkipTests,
    [switch]$NoShortcut
)

. (Join-Path $PSScriptRoot '_common.ps1')

# One root for this PC, not a parameter. A stable build repoints the Start Menu wherever it goes, so a root
# of your own would be a full install somewhere unexpected; -InstallDir is the way to build somewhere else.
Assert-StableRootSetting
$InstallRoot = Resolve-FullPath $DefaultInstallRoot
# Asked of the parameter, not of its value: -InstallDir with an empty variable behind it must not turn
# into a stable build.
$stable = -not $PSBoundParameters.ContainsKey('InstallDir')
if (-not $stable -and -not $InstallDir.Trim()) { Fail "-InstallDir is empty." @("Give it a folder, or leave it out for the next stable version.") }
# Through build.cmd, a backslash before the closing quote makes the quote part of the path, and every switch
# behind it as well.
if ($InstallDir -match '"') { Fail "-InstallDir holds a quote: $InstallDir" @("Leave out the backslash at the end of the folder. Nothing was built.") }
if (-not $stable) { $InstallDir = Resolve-FullPath $InstallDir }
if (-not $stable) {
    $drive = [System.IO.Path]::GetPathRoot($InstallDir)
    if (-not (Test-Path -LiteralPath $drive)) {
        Fail "There is no $drive on this PC right now, so nothing can be installed there." @(
            "Give the test build a folder on a drive that is there, for example:",
            "  .\Scripts\build.cmd -InstallDir $(Format-PathArgument $OneOffExample)"
        )
    }
}

Write-Host ""
Write-Host "  DiffusionNexus Studio - Release build" -ForegroundColor White
if ($stable) { Write-Note "root     $InstallRoot  (next stable version)" }
else         { Write-Note "install  $InstallDir  (one-off build)" }

# --- preflight ---------------------------------------------------------------------------
# Everything that can refuse the build comes first, so a wrong branch costs seconds.
Write-Step "Checking prerequisites"

foreach ($tool in @(
        @{ Name = 'git';    Hint = "Install git from https://git-scm.com. The version comes from the commits and tags." },
        @{ Name = 'dotnet'; Hint = "Install the .NET SDK that global.json names from https://dotnet.microsoft.com/download" },
        @{ Name = 'npm';    Hint = "Install Node.js from https://nodejs.org. Packaging the Electron app needs it." })) {
    if (-not (Get-Command $tool.Name -ErrorAction SilentlyContinue)) { Fail "$($tool.Name) is not on your PATH." @($tool.Hint) }
}
$sdk = Invoke-Dotnet @('--version')
if ($LASTEXITCODE -ne 0) {
    $sdk | Out-Host   # the SDKs it found
    Fail "The .NET SDK that global.json names is not installed (see dotnet's message above)." @(
        "Install exactly that version from https://dotnet.microsoft.com/download"
    )
}
Write-Ok ".NET SDK $sdk"

if ($stable) {
    Assert-ReleaseReady
    Assert-InstallRootUsable $InstallRoot
    $version    = "$(Get-NextReleaseVersion).$(Get-CommitCount)"
    $InstallDir = Get-VersionedInstallDir -InstallRoot $InstallRoot -Version $version
    if ((Test-StableInstalled $InstallDir) -and (Repair-StableInstall $InstallRoot $InstallDir -NoShortcut:$NoShortcut)) {
        Write-Ok "$version was already installed, so nothing was built"
        exit $(if ($NoShortcut -or (Test-ShortcutOpens (Get-CurrentLinkPath $InstallRoot))) { 0 } else { 1 })
    }
    Assert-StableTargetFree -InstallDir $InstallDir -Version $version
}
else {
    # A build inside the repo is swept up by the next one, and each build then copies the last into itself.
    if (Test-PathUnder $InstallDir $RepoRoot -OrEqual) {
        Fail "-InstallDir must be outside the repo ($RepoRoot)."
    }
    # A hand-picked folder in the stable root would be a "stable version" that skipped every check. That holds
    # for the root this PC uses, and for the built-in one, where older versions may still be.
    foreach ($root in $InstallRoot, $BuiltInInstallRoot) {
        if (-not (Test-PathUnder $InstallDir $root -OrEqual)) { continue }
        Fail "-InstallDir must be outside the stable root ($root)." @(
            "That folder holds the stable versions, which only a build without -InstallDir makes, from $ReleaseBranch.",
            "Put a one-off build somewhere else, for example:",
            "  .\Scripts\build.cmd -InstallDir $(Format-PathArgument $OneOffExample)"
        )
    }
    $version = Get-OneOffVersion -Release (Get-NextReleaseVersion) -Commit (Get-HeadCommit) -Dirty:(@(Get-WorkingTreeChanges).Count -gt 0)
}
$commit = Get-HeadCommit

# The install root is shared with other apps, and the folder is deleted before the new build goes in.
if ((Test-DirectoryHasContent $InstallDir) -and -not (Test-OurInstall $InstallDir -OneOff:(-not $stable))) {
    $what = if ($stable) { 'a Studio install made by this script' } else { 'a one-off Studio build made by this script' }
    Fail "$InstallDir already holds files that are not $what." @(
        "Not one of them was touched. Move that folder out of the way, or give the build a folder of its own:",
        "  .\Scripts\build.cmd -InstallDir $(Format-PathArgument $OneOffExample)"
    )
}

function Assert-NothingForeign {
    $foreign = @(Get-ForeignItem $InstallDir)
    if ($foreign.Count -eq 0) { return }
    Fail "$InstallDir holds more than the build that is in it: $(($foreign | Select-Object -First 5) -join ', ')." @(
        "A new build replaces that folder, so these would be deleted. Nothing in it was touched.",
        "Move them out of the folder, or give the build a folder of its own."
    )
}
Assert-NothingForeign

# A one-off build replaces its folder, and the packaging empties the publish folder. A running Studio
# holds its files. It is not closed for you.
foreach ($folder in @($PublishDir) + @(if (-not $stable) { $InstallDir })) {
    $locking = @(Get-FolderProcess $folder)
    if ($locking.Count -gt 0) {
        Fail "DiffusionNexus Studio is running from $folder (PID $($locking[0].ProcessId))." @("Close it, then run the build again.")
    }
}
Write-Ok "version $version"
Write-Note "install  $InstallDir"

$untouched = if ($stable) { "The stable root is as it was; the current version is unchanged." } else { "$InstallDir is as it was." }

# --- build and test ----------------------------------------------------------------------
# Tests come before the packaging on purpose: a build you are about to use is the worst place to
# discover a red suite.
# Electron.NET cuts Version back to X.Y.Z, because an npm version has only three numbers, and that
# reaches the .NET part too. InformationalVersion is what the app shows in its footer, so it is given on
# its own; without it every stable build before the next release would call itself 0.1.4.
$versionArgs = @("-p:Version=$version", "-p:InformationalVersion=$version")

Write-Step "Building (Release)"
Invoke-Dotnet (@('build', $Solution, '-c', 'Release', '--nologo') + $versionArgs)
if ($LASTEXITCODE -ne 0) { Fail "The build failed (exit code $LASTEXITCODE)." @("Scroll up for the first error.", $untouched) }

if ($SkipTests) {
    Write-Step "Tests SKIPPED (-SkipTests)"
}
else {
    Write-Step "Running tests"
    Invoke-Dotnet @('test', $Solution, '-c', 'Release', '--no-build', '--nologo')
    if ($LASTEXITCODE -ne 0) { Fail "The test run failed (exit code $LASTEXITCODE)." @("Scroll up for the first failed test.", $untouched) }
}

# --- package -----------------------------------------------------------------------------
# electron-builder.stable.json makes only the unpacked app, no setup program: nobody installs this one.
# As in Build-Package.ps1 the publish folder starts empty, because publish copies a file only when the
# source is newer than the copy already there.
Write-Step "Packaging the Electron app"
try { if (Test-Path -LiteralPath $PublishDir) { Remove-Item -LiteralPath $PublishDir -Recurse -Force } }
catch { Fail "Could not empty $PublishDir - $($_.Exception.Message)" @("Something is probably still holding a file there. Close it and try again.", $untouched) }
Invoke-Dotnet (@('publish', $Project, '-c', 'Release', '--nologo', '-p:ElectronBuilderJson=electron-builder.stable.json') + $versionArgs)
if ($LASTEXITCODE -ne 0) { Fail "The publish failed (exit code $LASTEXITCODE)." @("Scroll up for the first error.", $untouched) }

$packaged = Join-Path $PublishDir 'win-unpacked'
foreach ($file in $RequiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $packaged $file))) {
        Fail "The publish reported success but $file is missing from $packaged." @($untouched)
    }
}

# --- install -----------------------------------------------------------------------------
Write-Step "Installing into $InstallDir"
if (Test-DirectoryHasContent $InstallDir) {
    # The check above already refused a folder that is not ours, but that was a build and a test run
    # ago, and a recursive delete checks for itself.
    if (-not (Test-OurInstall $InstallDir -OneOff:(-not $stable))) {
        Fail "Refusing to clean $InstallDir - it carries no Studio install marker." @("Only a folder this script made is ever deleted.")
    }
    Assert-NothingForeign
    try { Clear-InstallFolder $InstallDir }
    catch { Fail "Could not clean $InstallDir - $($_.Exception.Message)" @("Something is probably still holding a file there. Close it and try again.") }
    Write-Ok "the earlier build there is removed"
}

# Claimed before the first file goes in: a copy interrupted part-way would otherwise leave a folder full
# of files and no marker, which every later run refuses to clean. "complete" is false until a one-off is
# copied or a stable build is current; a complete stable folder is never cleaned again.
$contents = @(Get-ChildItem -LiteralPath $packaged -Force | ForEach-Object { $_.Name })
$current  = "The current version is unchanged."
if ($stable -and (Test-InstallCurrent $InstallDir)) {
    # The current version was deleted by hand and is rebuilt here. Its link leads nowhere, and left alone it
    # would make a copy that stops half-way look like the installed version.
    Remove-DirectoryLink (Get-CurrentLinkPath $InstallRoot)
    $current = "The current version had been deleted before, so the Start Menu entry opens nothing until a build succeeds."
}
try {
    Write-InstallMarker -InstallDir $InstallDir -Version $version -Commit $commit -Contents $contents
    Get-ChildItem -LiteralPath $packaged -Force | Copy-Item -Destination $InstallDir -Recurse -Force
}
catch {
    $hints = if ($stable) { @($current, "$InstallDir may hold a part of this build. The next run of this commit cleans it; after a new commit, delete it by hand.") }
             else         { @("$InstallDir may hold a part of this build; the next run into it cleans it.") }
    Fail "Could not copy the app into $InstallDir - $($_.Exception.Message)" $hints
}
if (-not $stable) { Write-InstallMarker -InstallDir $InstallDir -Version $version -Commit $commit -Contents $contents -Complete }
$size = (Get-ChildItem -LiteralPath $InstallDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Ok ("{0:N0} MB" -f $size)

# --- make it the current version ------------------------------------------------------------
$startDir = $InstallDir
if ($stable) {
    Write-Step "Making $version the current version"
    if (Set-CurrentLink -InstallRoot $InstallRoot -Target $InstallDir) {
        $startDir = Get-CurrentLinkPath $InstallRoot
        Write-Ok "$startDir -> $InstallDir"
    }
    else {
        Write-Warn "no current link; the Start Menu entry will open $InstallDir directly, and a taskbar pin made earlier still opens the old build"
    }
    # Only now. Marked before the link moved, a build whose link failed would be finished on paper, never
    # used, and refused by every later run.
    Write-InstallMarker -InstallDir $InstallDir -Version $version -Commit $commit -Contents $contents -Complete

    if ($NoShortcut) { Write-Ok "Start Menu entry left as it is, as asked" }
    else             { Set-StartMenuShortcut $startDir }
}

# --- done ----------------------------------------------------------------------------------
Write-Host ""
Write-Host "  Build complete - DiffusionNexus Studio $version$(if (-not $stable) { ' (one-off)' })" -ForegroundColor Green

# Studio runs once per user, the installed release included: a second start only brings up the first.
foreach ($process in Get-RunningStudio) {
    Write-Warn "Studio is still running from $($process.ExecutablePath) (PID $($process.ProcessId)). Close it before you start this build: only one Studio runs at a time."
    if ($stable -and (Test-StartedThroughLink $process.ExecutablePath -LeadsTo $InstallDir)) {
        Write-Warn "It was started through $startDir, which now leads to the new version, so files it opens from now on are the new version's. Restart it soon."
    }
}
Write-Host "  Start it: " -NoNewline
Write-Host (Join-Path $startDir $AppExeName) -ForegroundColor White
Write-Host ""
# The last native command may have been a git that answered "no"; the build itself is fine.
exit 0
