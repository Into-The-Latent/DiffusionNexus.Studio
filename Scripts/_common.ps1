# Shared settings and helpers for the stable build script (build.ps1). Dot-sourced by it and by
# Scripts/Tests/Build.Tests.ps1 - not meant to be run on its own.
#
# The design is the one the owner's other apps use (CodeSwitchX, RawCutX, DiffusionNexus). A bug fixed
# here is probably in their Scripts\_common.ps1 too.

$ErrorActionPreference = 'Stop'

# PowerShell 7.4+ turns a non-zero native exit code into a thrown exception. $LASTEXITCODE is checked
# by hand here, so a failure prints as a readable message and not as a stack trace.
$PSNativeCommandUseErrorActionPreference = $false

$script:RepoRoot   = Split-Path -Parent $PSScriptRoot
$script:Solution   = Join-Path $RepoRoot 'DiffusionNexus.Studio.slnx'
$script:ProjectDir = Join-Path $RepoRoot 'src\DiffusionNexus.Studio.Electron'
$script:Project    = Join-Path $ProjectDir 'DiffusionNexus.Studio.Electron.csproj'
# Where Electron.NET publishes to; electron-builder puts the finished app into win-unpacked below it.
$script:PublishDir = Join-Path $ProjectDir 'bin\Release\net10.0\win-x64\publish'

# Every stable build gets a folder of its own under the install root, named after the app and its
# version: E:\StableVersion\DiffusionNexusStudio-0.1.4.170. Older versions stay beside it.
# E:\StableVersion\DiffusionNexusStudio is a junction to the newest one.
#
# CodeSwitchX reads the next six settings from this file's text (its Yard offers Build and Run, and
# compares the installed build with GitHub). Keep them plain quoted strings, one per line.
$script:AppName            = 'DiffusionNexusStudio'
$script:DefaultInstallRoot = 'E:\StableVersion'
# The user environment variable that names another stable root on this PC, for all the apps' scripts at
# once (#37). CodeSwitchX sets it in Settings > Yard.
$script:InstallRootVariable = 'STABLE_VERSION_ROOT'
$script:ReleaseBranch      = 'main'
# Not "DiffusionNexus Studio.lnk": that one belongs to the installed release (the setup program writes
# and removes it).
$script:ShortcutName       = 'DiffusionNexus Studio (stable build).lnk'
# build.ps1 drops this in the install folder. Nothing is ever deleted from a folder that does not
# carry it, so a mistyped -InstallDir cannot take out a neighbour.
$script:InstallMarkerName  = 'diffusionnexusstudio-install.json'

# A folder for a test build, as the messages suggest one. On the Windows drive, which every PC has.
$script:OneOffExample = "$env:SystemDrive\Builds\$AppName-test"
# The same for the stable root: a fixed D:\ could be the very drive that is missing.
$script:RootExample = "$env:SystemDrive\StableVersion"

# Electron's exe is what the user starts; it starts the .NET part from resources\bin.
$script:AppExeName  = 'DiffusionNexus Studio.exe'
$script:HostExeName = 'DiffusionNexus.Studio.Electron.exe'
# What a packaged app must hold. Without one of them it starts and quits again, or not at all.
$script:RequiredFiles = @($AppExeName, 'resources\app.asar', "resources\bin\$HostExeName")

function Write-Step { param([string]$Message) Write-Host ""; Write-Host "==> $Message" -ForegroundColor Cyan }
function Write-Note { param([string]$Message) Write-Host "    $Message" -ForegroundColor DarkGray }
function Write-Ok   { param([string]$Message) Write-Host "    [ok] $Message" -ForegroundColor Green }
function Write-Warn { param([string]$Message) Write-Host "    [!]  $Message" -ForegroundColor Yellow }

function Fail {
    param([string]$Message, [string[]]$Hints)
    Write-Host ""
    Write-Host "    [x] $Message" -ForegroundColor Red
    foreach ($hint in $Hints) { Write-Host "        $hint" -ForegroundColor Yellow }
    Write-Host ""
    exit 1
}

# --- the stable root ---------------------------------------------------------------------------

# The stable root of this PC: what the user environment variable says, else the default. Only the saved
# value counts, never this process's copy of it: a terminal or an app that was open before the variable
# changed, or was taken away, still hands its old copy down, and the build would go to another folder
# than the one CodeSwitchX's Yard looks in.
function Get-StableRoot {
    param([string]$Variable, [string]$Default)
    $saved = "$([Environment]::GetEnvironmentVariable($Variable, 'User'))".Trim()
    if ($saved) { return $saved }
    return $Default
}
# The root without the variable is kept: builds made before it was set are still there, so it stays closed
# to one-off builds.
$script:BuiltInInstallRoot = $DefaultInstallRoot
$script:DefaultInstallRoot = Get-StableRoot $InstallRootVariable $DefaultInstallRoot

# A variable that names no full path would mean another folder for every folder the script is run from.
# Asked by build.ps1, not while this file loads: an exit in a dot-sourced file need not end the script.
function Assert-StableRootSetting {
    if ($DefaultInstallRoot -match '^([A-Za-z]:[\\/]|[\\/]{2})') { return }
    Fail "The environment variable $InstallRootVariable says '$DefaultInstallRoot', which is not a full path." @(
        "Set it to a folder such as ${RootExample}: in CodeSwitchX under Settings > Yard, or with",
        "  [Environment]::SetEnvironmentVariable('$InstallRootVariable', '$RootExample', 'User')"
    )
}

# The nearest folder from this one up to the drive that a build was installed in, or $null. Asked by the
# marker's ending, so every app's install counts, and by what is in it: a file npm wrote does not. The way as it is written and the real one are both walked:
# the current link has the marker in it, and a link into a version hides the folders above.
function Get-InstallAbove {
    param([string]$Path)
    foreach ($start in (Resolve-FullPath $Path), (Resolve-RealPath $Path)) {
        for ($folder = $start; $folder; $folder = [System.IO.Path]::GetDirectoryName($folder)) {
            $marker = Get-ChildItem -LiteralPath $folder -Filter '*-install.json' -File -Force -ErrorAction SilentlyContinue |
                Where-Object { (Get-Content -LiteralPath $_.FullName -Raw -ErrorAction SilentlyContinue) -match '"installedAt"' }
            if ($marker) { return $folder }
        }
    }
    return $null
}

# Before anything is built: the root has to be there, outside the repo, and on a drive that can hold the
# current link. A network share and an exFAT drive cannot hold a junction, and without this every build
# would build, test, package and copy and only then fail. So one is made and taken away again.
function Assert-InstallRootUsable {
    param([string]$InstallRoot)
    $hints = @(
        "Choose another folder for this PC: in CodeSwitchX under Settings > Yard, or with",
        "  [Environment]::SetEnvironmentVariable('$InstallRootVariable', '$RootExample', 'User')",
        "Nothing was built."
    )
    $top = [System.IO.Path]::GetPathRoot($InstallRoot)
    if (-not (Test-Path -LiteralPath $top)) {
        Fail "Stable builds go to $InstallRoot, and this PC cannot open $top." $hints
    }
    if (Test-PathUnder $InstallRoot $RepoRoot -OrEqual) {
        Fail "Stable builds go to $InstallRoot, which is inside the repo ($RepoRoot)." (
            @("A build inside the repo is swept up by the next one, and each build then copies the last into itself.") + $hints)
    }
    $install = Get-InstallAbove $InstallRoot
    if ($install) {
        Fail "Stable builds go to $InstallRoot, which is in an installed version ($install)." (
            @("The new version would go with that one when you delete it.") + $hints)
    }
    $current = Get-CurrentLinkPath $InstallRoot
    if ((Test-Path -LiteralPath $current) -and -not (Get-DirectoryLinkTarget $current)) {
        if ((Test-OurInstall $current) -or -not (Test-DirectoryHasContent $current)) {
            Fail "Stable builds go to $InstallRoot, and $current is a folder there, not the link to the newest version." (
                @("A copy of the stable folder turns that link into a folder. It holds nothing of yours: delete it, then run the build again.") + $hints)
        }
        Fail "Stable builds go to $InstallRoot, and $current is a folder of its own there, not the link to the newest version." (
            @("With a root such as D:\Repos it is a clone of this repo. The link could not be made, and CodeSwitchX's Yard would not see the build.") + $hints)
    }
    $probe = Join-Path $InstallRoot "$AppName-link-test-$PID"
    try {
        [void][IO.Directory]::CreateDirectory($InstallRoot)
        New-Junction $probe $InstallRoot
    }
    catch {
        Fail "Stable builds go to $InstallRoot, and no folder link can be made there - $($_.Exception.Message)" (
            @("The Start Menu entry opens the newest version through such a link. A network share and an exFAT drive cannot hold one.") + $hints)
    }
    try { Remove-DirectoryLink $probe }
    catch {
        Fail "The trial link $probe could not be removed - $($_.Exception.Message)" @(
            "Delete that link by hand (the link only, it points at the folder it is in), then run the build again.",
            "Nothing was built."
        )
    }
}

# --- paths -----------------------------------------------------------------------------------

# A path as it is typed behind a switch. In double quotes, which PowerShell and a Command Prompt both take off;
# in single quotes only a path PowerShell would change inside double ones. Without a backslash at its end: on
# the way through build.cmd, \" would be a quote in the path.
function Format-PathArgument {
    param([string]$Path)
    if ($Path.Length -le 3) { return $Path }   # C:\ keeps its backslash: C: alone is the current folder there
    $Path = $Path.TrimEnd('\')
    if ($Path -match '[$`]') { return "'" + $Path.Replace("'", "''") + "'" }
    return '"' + $Path + '"'
}

# Absolute path, with no requirement that it already exists.
function Resolve-FullPath {
    param([string]$Path)
    return [System.IO.Path]::GetFullPath([System.IO.Path]::Combine((Get-Location).ProviderPath, $Path))
}

# The compiled helper behind Resolve-RealPath and Get-FolderId. A type added with Add-Type stays in
# the PowerShell window until it closes, so the name is this repo's own and carries a number: raise
# the number whenever the C# changes, or a window that ran an older copy keeps using that one.
function Get-PathInfoType {
    $name = 'DiffusionNexusStudio.BuildScripts.PathInfoV3'
    if (-not ($name -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DiffusionNexusStudio.BuildScripts
{
    public static class PathInfoV3
    {
        // Pack = 4: the FILETIMEs in BY_HANDLE_FILE_INFORMATION are two DWORDs, aligned on 4 bytes.
        // As 8-aligned longs every later field moves, the volume serial reads as 0, and C:\ and E:\
        // get the same ID.
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct FileInformation
        {
            public uint Attributes;
            public long Created;
            public long Accessed;
            public long Written;
            public uint VolumeSerial;
            public uint SizeHigh;
            public uint SizeLow;
            public uint Links;
            public uint IndexHigh;
            public uint IndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint length, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

        // No access asked for, every kind of sharing allowed, and BACKUP_SEMANTICS so a folder opens.
        private static SafeFileHandle Open(string path)
        {
            return CreateFile(path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        }

        public static string RealPath(string path)
        {
            using (SafeFileHandle handle = Open(path))
            {
                if (handle.IsInvalid) { return null; }
                StringBuilder buffer = new StringBuilder(4096);
                uint length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
                if (length == 0 || length >= buffer.Capacity) { return null; }
                string real = buffer.ToString();
                if (real.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) { return @"\\" + real.Substring(8); }
                if (real.StartsWith(@"\\?\", StringComparison.Ordinal)) { return real.Substring(4); }
                return real;
            }
        }

        // Which file or folder it is, however the path is spelled: the serial number of the volume
        // and the number of the file on that volume.
        public static string Id(string path)
        {
            using (SafeFileHandle handle = Open(path))
            {
                if (handle.IsInvalid) { return null; }
                FileInformation information;
                if (!GetFileInformationByHandle(handle, out information)) { return null; }
                return information.VolumeSerial.ToString("x8") + ":" + information.IndexHigh.ToString("x8") + information.IndexLow.ToString("x8");
            }
        }
    }
}
'@
    }
    return ($name -as [type])
}

# The path with every alias taken out of it: an 8.3 name (E:\STABLE~1), a junction or symlink, a
# subst drive. Windows only resolves those for something that exists, so the nearest existing
# ancestor is asked and whatever is not there yet is put back on the end. Falls back to the plain
# full path when Windows cannot say.
function Resolve-RealPath {
    param([string]$Path)
    $full = Resolve-FullPath $Path
    $existing = $full
    $missing  = @()
    while ($existing -and -not (Test-Path -LiteralPath $existing)) {
        $missing  = @([System.IO.Path]::GetFileName($existing.TrimEnd('\'))) + $missing
        $existing = [System.IO.Path]::GetDirectoryName($existing.TrimEnd('\'))
    }
    if (-not $existing) { return $full }
    $real = (Get-PathInfoType)::RealPath($existing)
    if (-not $real) { return $full }
    foreach ($name in $missing) { $real = [System.IO.Path]::Combine($real, $name) }
    return $real
}

# Which file or folder a path leads to, as an ID that is the same through every spelling of it, or
# $null for something that does not exist. A real path cannot do this for a share that leads back
# to this PC: \\localhost\E$\StableVersion stays a share path, and only the ID says it is
# E:\StableVersion.
function Get-FolderId {
    param([string]$Path)
    return (Get-PathInfoType)::Id((Resolve-FullPath $Path))
}

# True when two paths lead to the same file or folder, whether or not it exists yet.
function Test-SamePath {
    param([string]$Path, [string]$Other)
    if ((Resolve-RealPath $Path).TrimEnd('\') -ieq (Resolve-RealPath $Other).TrimEnd('\')) { return $true }
    $id = Get-FolderId $Path
    return ($null -ne $id) -and ($id -eq (Get-FolderId $Other))
}

# Asks where the path really goes, not how it is spelled, so an alias of the parent is still under
# it, whether or not the folder itself exists yet. Two questions, because each sees what the other
# cannot: the real path takes out an 8.3 name, a junction and a subst drive; the ID of each folder
# above the path catches a share or a mapped drive that leads back to this PC.
function Test-PathUnder {
    param([string]$Path, [string]$Parent, [switch]$OrEqual)
    # Names of their own: PowerShell ignores case, so a local $parent would be the parameter $Parent,
    # and the ID below would be asked of the trimmed path. For a drive root that is "E:", which
    # Windows reads as the current folder on E:, not as E:\.
    $realPath   = (Resolve-RealPath $Path).TrimEnd('\')
    $realParent = (Resolve-RealPath $Parent).TrimEnd('\')
    if ($OrEqual -and $realPath.Equals($realParent, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    if ($realPath.StartsWith($realParent + '\', [StringComparison]::OrdinalIgnoreCase)) { return $true }

    $parentId = Get-FolderId $Parent
    if (-not $parentId) { return $false }
    # Untrimmed for the same reason: a drive root stays E:\, never E:.
    $folder = Resolve-FullPath $Path
    if (-not $OrEqual) { $folder = [System.IO.Path]::GetDirectoryName($folder.TrimEnd('\')) }
    while ($folder) {
        if ((Get-FolderId $folder) -eq $parentId) { return $true }
        $folder = [System.IO.Path]::GetDirectoryName($folder.TrimEnd('\'))
    }
    return $false
}

function Test-DirectoryHasContent {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    return (@(Get-ChildItem -LiteralPath $Path -Force -ErrorAction SilentlyContinue).Count -gt 0)
}

# Deletes the link itself and never what it points at.
function Remove-DirectoryLink {
    param([string]$Path)
    [System.IO.Directory]::Delete($Path, $false)
}

# Where a directory link points, or $null for a real folder or nothing at all.
function Get-DirectoryLinkTarget {
    param([string]$Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($item -and $item.PSObject.Properties['Target'] -and @($item.Target)[0]) { return @($item.Target)[0] }
    return $null
}

# --- git and dotnet ----------------------------------------------------------------------------

# -Quiet drops stderr; without it the user sees git's own message. Check $LASTEXITCODE afterwards.
function Invoke-Git {
    param([string[]]$Arguments, [switch]$Quiet)
    if ($Quiet) { & git -C $RepoRoot @Arguments 2>$null }
    else        { & git -C $RepoRoot @Arguments }
}

# From the repo, wherever the script was started: dotnet takes the SDK version from the global.json of
# the folder it runs in. Check $LASTEXITCODE afterwards.
function Invoke-Dotnet {
    param([string[]]$Arguments)
    Push-Location -LiteralPath $RepoRoot
    try { & dotnet @Arguments }
    finally { Pop-Location }
}

function Get-HeadCommit {
    $commit = "$(Invoke-Git @('rev-parse', '--short', 'HEAD') -Quiet)".Trim()
    if ($LASTEXITCODE -ne 0 -or -not $commit) { Fail "$RepoRoot is not a git checkout with a commit in it." }
    return $commit
}

# The lines git status prints, or a refusal. The exit code decides, not the output: a git that fails
# here prints nothing, and nothing reads as "no changes". Untracked files are asked for by name, because
# status.showUntrackedFiles=no in the user's git config would hide them.
function Get-WorkingTreeChanges {
    $changes = @(Invoke-Git @('status', '--porcelain', '--untracked-files=normal') -Quiet)
    if ($LASTEXITCODE -ne 0) {
        Fail "git status failed (exit code $LASTEXITCODE), so the working tree could not be checked." @(
            "Run git status yourself to see why - a damaged index or a safe.directory refusal are the usual causes."
        )
    }
    return $changes
}

# --- the version -------------------------------------------------------------------------------

# X.Y.Z as the release button counts it, from the release tags in this clone. The rule stays in
# Resolve-ReleasePlan.ps1.
function Get-NextReleaseVersion {
    $plan = @(& (Join-Path $PSScriptRoot 'Resolve-ReleasePlan.ps1') -Kind test -Branch $ReleaseBranch -RepoRoot $RepoRoot)
    $line = $plan | Where-Object { "$_" -match '^version=\d+\.\d+\.\d+$' } | Select-Object -First 1
    if ($LASTEXITCODE -ne 0 -or -not $line) { Fail "Scripts\Resolve-ReleasePlan.ps1 gave no version for the next release." }
    return "$line".Substring('version='.Length)
}

# The number of commits HEAD has, or a refusal. A shallow clone counts only what it fetched, which
# would hand out a number some earlier build already had.
function Get-CommitCount {
    $shallow = "$(Invoke-Git @('rev-parse', '--is-shallow-repository') -Quiet)".Trim()
    if ($LASTEXITCODE -ne 0) { Fail "git could not tell whether this clone is shallow." }
    if ($shallow -eq 'true') {
        Fail "This clone is shallow, so its commit count is not the real one." @(
            "Fetch the whole history, then run this again:  git fetch --unshallow"
        )
    }
    $count = "$(Invoke-Git @('rev-list', '--count', 'HEAD') -Quiet)".Trim()
    if ($LASTEXITCODE -ne 0 -or $count -notmatch '^\d+$') { Fail "git could not count the commits of HEAD." }
    return $count
}

# The version a one-off -InstallDir build is stamped with, so the app's footer can never pass it off as
# a stable build. The 'g' in front of the hash is load-bearing: a short hash can be all digits with a
# leading zero, which is not a valid SemVer identifier, and NuGet's restore then fails with nothing but
# MSB4181. '.dirty' says it holds changes no commit has.
function Get-OneOffVersion {
    param([string]$Release, [string]$Commit, [switch]$Dirty)
    $version = "$Release-oneoff.g$Commit"
    if ($Dirty) { $version += '.dirty' }
    return $version
}

# Everything that has to be true before a build may go into the stable root. This refuses rather
# than asks: a yes/no here would put a "stable" build of unmerged code on disk, under a number a
# later commit on main is going to have.
function Assert-ReleaseReady {
    $branch = "$(Invoke-Git @('rev-parse', '--abbrev-ref', 'HEAD') -Quiet)".Trim()
    if ($LASTEXITCODE -ne 0 -or -not $branch) { Fail "$RepoRoot is not a git checkout." }
    if ($branch -ne $ReleaseBranch) {
        Fail "You are on branch '$branch', not $ReleaseBranch." @(
            "Stable builds are only made from $ReleaseBranch, so the stable folder only ever holds merged code.",
            "Merge the branch through its PR, then:  git checkout $ReleaseBranch; git pull",
            "To try this branch's build, give it a folder of its own outside $($DefaultInstallRoot):",
            "  .\Scripts\build.cmd -InstallDir $(Format-PathArgument $OneOffExample)"
        )
    }

    # Untracked files count too: the SDK compiles every *.cs it finds whether git knows it or not.
    $changes = @(Get-WorkingTreeChanges)
    if ($changes.Count -gt 0) {
        Fail "The working tree has uncommitted or untracked files." (
            @("A stable build has to match a commit on $ReleaseBranch. Commit, stash, ignore or delete these first:") +
            @($changes | Select-Object -First 8 | ForEach-Object { "  $_" })
        )
    }

    # --tags: the version counts from the last release tag. --force: origin's tags win, or a release tag
    # made again there stops the fetch with "would clobber existing tag".
    Write-Note "fetching origin/$ReleaseBranch and the release tags"
    Invoke-Git @('fetch', '--quiet', '--tags', '--force', 'origin', $ReleaseBranch)
    if ($LASTEXITCODE -ne 0) {
        Fail "git fetch failed." @("Check your network and GitHub login, then run this script again.")
    }

    # Both directions. Behind means the build would not be of what is on origin; ahead means it would be
    # of commits that never went through a PR, and the number it takes from the count would later belong
    # to a different commit.
    $counts = "$(Invoke-Git @('rev-list', '--left-right', '--count', "HEAD...origin/$ReleaseBranch") -Quiet)".Trim()
    if ($LASTEXITCODE -ne 0 -or -not ($counts -match '^(\d+)\s+(\d+)$')) {
        Fail "Could not compare $ReleaseBranch with origin/$ReleaseBranch." @("Does the remote 'origin' have a '$ReleaseBranch' branch?")
    }
    $ahead  = [int]$Matches[1]
    $behind = [int]$Matches[2]
    if ($ahead -gt 0) {
        Fail "$ReleaseBranch is $ahead commit(s) ahead of origin/$ReleaseBranch." @(
            "A stable build is of code that is already on origin. $ReleaseBranch takes commits only through PRs.",
            "Put those commits on a feature branch and open a PR for them."
        )
    }
    if ($behind -gt 0) {
        Fail "$ReleaseBranch is $behind commit(s) behind origin/$ReleaseBranch." @("git pull, then run this script again.")
    }
    Write-Ok "on $ReleaseBranch, clean, level with origin"
}

# --- running copies ----------------------------------------------------------------------------

# Every process of Studio on this PC whose exe path Windows tells: Electron's and the .NET part's. A
# `dotnet run` session is not among them, its Electron is called electron.exe.
function Get-StudioProcess {
    return @(Get-CimInstance Win32_Process -Filter "Name = '$AppExeName' OR Name = '$HostExeName'" -ErrorAction SilentlyContinue |
        Where-Object { $_.ExecutablePath })
}

# The ones started from this folder, however they were started: Windows reports the path as it was
# typed, so real paths are compared.
function Get-FolderProcess {
    param([string]$InstallDir)
    return @(Get-StudioProcess | Where-Object { Test-PathUnder $_.ExecutablePath $InstallDir })
}

# One per running Studio: Electron's main process. Its window, graphics and network helpers are the same
# exe with a --type= argument.
function Get-RunningStudio {
    return @(Get-StudioProcess | Where-Object { $_.Name -ieq $AppExeName -and $_.CommandLine -notmatch '\s--type=' })
}

# True when the exe was started through a directory link that now leads to $LeadsTo - the Start Menu's
# E:\StableVersion\DiffusionNexusStudio once it points at the new build. The app looks for the files it
# opens later through that same path, so those then come from the version the link points at.
function Test-StartedThroughLink {
    param([string]$ExecutablePath, [string]$LeadsTo)
    $target = Get-DirectoryLinkTarget ([System.IO.Path]::GetDirectoryName((Resolve-FullPath $ExecutablePath)))
    return [bool]$target -and (Test-SamePath $target $LeadsTo)
}

# Says which Studio still runs and what that means for the version in $InstallDir. Studio runs once per user,
# the installed release included: a second start only brings up the first. For a repair the list has to be made
# before the links are: afterwards the path of a Studio that was started through the link leads to this version,
# whatever it runs.
function Write-RunningStudio {
    param($Running, [string]$InstallDir, [switch]$Stable)
    foreach ($process in $Running) {
        Write-Warn "Studio is still running from $($process.ExecutablePath) (PID $($process.ProcessId)). Close it before you start this build: only one Studio runs at a time."
        if ($Stable -and (Test-StartedThroughLink $process.ExecutablePath -LeadsTo $InstallDir)) {
            Write-Warn "It was started through $([System.IO.Path]::GetDirectoryName($process.ExecutablePath)), which now leads to the new version, so files it opens from now on are the new version's. Restart it soon."
        }
    }
}

# --- install folders ---------------------------------------------------------------------------

function Get-VersionedInstallDir {
    param([string]$InstallRoot, [string]$Version)
    return [System.IO.Path]::Combine($InstallRoot, "$AppName-$Version")
}

# The fixed path the Start Menu shortcut and any taskbar pin open. [System.IO.Path]::Combine here and above:
# Join-Path fails on a drive this PC does not have.
function Get-CurrentLinkPath {
    param([string]$InstallRoot = $DefaultInstallRoot)
    return [System.IO.Path]::Combine((Resolve-FullPath $InstallRoot), $AppName)
}

# The parsed install marker of a folder, or $null when there is none, it cannot be read, or it is
# another app's.
function Read-InstallMarker {
    param([string]$InstallDir)
    $path = Join-Path $InstallDir $InstallMarkerName
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    try { $marker = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json }
    catch { return $null }
    if ($null -eq $marker -or $marker.app -ne $AppName) { return $null }
    return $marker
}

# $Contents: the names the build puts directly into the folder. Get-ForeignItem tells the rest by them.
function Write-InstallMarker {
    param([string]$InstallDir, [string]$Version, [string]$Commit, [string[]]$Contents, [switch]$Complete)
    [void][IO.Directory]::CreateDirectory($InstallDir)
    [ordered]@{
        app         = $AppName
        version     = $Version
        complete    = [bool]$Complete
        installedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        commit      = $Commit
        contents    = @($Contents)
        note        = 'Written by Scripts/build.ps1. Without this file the script refuses to clean this folder.'
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $InstallDir $InstallMarkerName) -Encoding utf8
}

# True only for a folder a previous build.ps1 published into. Everything destructive is gated on this.
# With -OneOff, only a one-off build's folder - a second line behind the path check, since a stable
# version is never a one-off's folder.
function Test-OurInstall {
    param([string]$InstallDir, [switch]$OneOff)
    $marker = Read-InstallMarker $InstallDir
    if ($null -eq $marker) { return $false }
    return (-not $OneOff) -or ("$($marker.version)" -match '-oneoff\.')
}

# True for a finished build. Only a real true counts: a hand-edited "false" is not finished.
function Test-InstallComplete {
    param([string]$InstallDir)
    $marker = Read-InstallMarker $InstallDir
    return ($null -ne $marker) -and ($marker.complete -is [bool]) -and $marker.complete
}

# What lies directly in an install folder that no build put there, by the marker's own list. Cleaning takes
# the whole folder, so a clone or notes somebody keeps beside a one-off build must stop it.
function Get-ForeignItem {
    param([string]$InstallDir)
    $ours = @((Read-InstallMarker $InstallDir).contents) + $InstallMarkerName
    return @(Get-ChildItem -LiteralPath $InstallDir -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin $ours } | ForEach-Object { $_.Name })
}

# True when the current link beside this folder names it, also when the folder is gone.
function Test-InstallCurrent {
    param([string]$InstallDir)
    $target = Get-DirectoryLinkTarget (Get-CurrentLinkPath (Split-Path -Parent $InstallDir))
    return [bool]$target -and (Test-SamePath $target $InstallDir)
}

# True for a version that was made current and is still there. Both signs are asked, the marker and the link,
# so a run that died between moving the link and marking the folder is still caught. A version the user
# deleted, or half deleted, is not installed, although the link may still name it.
function Test-StableInstalled {
    param([string]$InstallDir)
    return (Test-OurInstall $InstallDir) -and (Test-Path -LiteralPath (Join-Path $InstallDir $AppExeName)) -and
        ((Test-InstallComplete $InstallDir) -or (Test-InstallCurrent $InstallDir))
}

# Puts back what can be missing from an installed version: the current link, and the Start Menu entry. An
# entry is missing after a failed write or a -NoShortcut, and it is wrong when it opens anything but this
# root's current link: the stable folder was changed and changed back. CodeSwitchX starts the app through
# them, so they must not have to wait for a new commit. A link that leads to another version stays: somebody
# went back to that one. A link to a folder that is gone counts as missing. Says what it did. Returns $true
# when something was missing.
function Repair-StableInstall {
    param([string]$InstallRoot, [string]$InstallDir, [switch]$NoShortcut)
    $linkPath = Get-CurrentLinkPath $InstallRoot
    $repaired = $false
    # Test-Path is true for a junction whose target is gone, so the target is asked as well.
    $leadsTo = Get-DirectoryLinkTarget $linkPath
    if (-not (Test-Path -LiteralPath $linkPath) -or ($leadsTo -and -not (Test-Path -LiteralPath $leadsTo))) {
        [void](Set-CurrentLink -InstallRoot $InstallRoot -Target $InstallDir)
        Write-Ok "$linkPath led nowhere and opens $InstallDir again"
        $repaired = $true
    }
    if (-not $NoShortcut -and -not (Test-ShortcutOpens $linkPath)) {
        $opened = Get-ShortcutTarget
        Write-Note $(if ($opened) { "the Start Menu entry opened $opened" } else { "there was no Start Menu entry" })
        Set-StartMenuShortcut $linkPath
        $repaired = $true
    }
    return $repaired
}

# What opens an installed version right now, for the refusal below. Only what was looked up is said.
function Get-OpensHint {
    param([string]$InstallDir, [string]$Version)
    $linkPath = Get-CurrentLinkPath (Split-Path -Parent $InstallDir)
    $leadsTo  = Get-DirectoryLinkTarget $linkPath
    if ($leadsTo -and (Test-SamePath $leadsTo $InstallDir)) { "$linkPath opens it." }
    elseif ($leadsTo) {
        "$linkPath opens $leadsTo, not this version, and was left that way."
        "To open $Version again, delete that link (the link only) and run the build again."
    }
    $opened = Get-ShortcutTarget
    if (-not $opened) { "There is no Start Menu entry. A build without -NoShortcut writes it." }
    elseif (-not (Test-ShortcutOpens $linkPath)) { "The Start Menu entry opens $opened. A build without -NoShortcut changes that." }
}

# A stable build never republishes over an installed version. A folder that never became current - an
# interrupted copy, a link that could not be made - is cleaned by build.ps1; unless somebody started Studio
# from it by hand, in which case the clean would stop at the locked exe with half the folder gone.
function Assert-StableTargetFree {
    param([string]$InstallDir, [string]$Version)
    if (Test-StableInstalled $InstallDir) {
        Fail "$Version is already installed in $InstallDir." (
            @("A finished stable folder is never published over. Nothing was touched.") +
            @(Get-OpensHint $InstallDir $Version) +
            @("The number comes from the last release and the commits on $ReleaseBranch, and neither has moved since that build.",
            "Merge something new into $ReleaseBranch, then:  git pull; .\Scripts\build.cmd",
            "To try uncommitted or branch work, use a folder of your own:  .\Scripts\build.cmd -InstallDir $(Format-PathArgument $OneOffExample)")
        )
    }
    $running = @(Get-FolderProcess $InstallDir)
    if ($running.Count -gt 0) {
        Fail "DiffusionNexus Studio is running from $InstallDir (PID $($running[0].ProcessId))." @(
            "That folder holds a build of $Version that was never made current, and this run would rebuild it.",
            "Close that Studio, then run the build again."
        )
    }
}

# Empties an install folder, its marker last. The marker is what lets a later run clean the folder, so a
# delete that stops half-way - a file still held open - must not have taken it first. The name is
# compared, not the full path: Get-ChildItem writes an 8.3 name out long. The folder itself stays: it may
# be a drive root, which cannot be deleted, or a junction, which would come back as a real folder.
function Clear-InstallFolder {
    param([string]$InstallDir)
    foreach ($item in @(Get-ChildItem -LiteralPath $InstallDir -Force | Where-Object { $_.Name -ine $InstallMarkerName })) {
        if ($item.PSIsContainer -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { Remove-DirectoryLink $item.FullName }
        else { Remove-Item -LiteralPath $item.FullName -Recurse -Force }
    }
    Remove-Item -LiteralPath (Join-Path $InstallDir $InstallMarkerName) -Force
}

# Points the fixed path at the folder just published: creates the junction, or retargets the one an
# earlier build made. A real folder of that name is left alone and reported. Returns $true when the link
# now points at the target. A junction cannot be retargeted, only deleted and made again; when making it
# fails, the old one is put back, so the Start Menu entry still opens the previous version.
function Set-CurrentLink {
    param([string]$InstallRoot, [string]$Target)
    $linkPath   = Get-CurrentLinkPath $InstallRoot
    $targetPath = (Resolve-FullPath $Target).TrimEnd('\')

    $existingTarget = $null
    if (Test-Path -LiteralPath $linkPath) {
        $existingTarget = Get-DirectoryLinkTarget $linkPath
        if (-not $existingTarget) {
            Write-Warn "$linkPath is a real folder, not a link to a version - left alone"
            return $false
        }
        if ((Resolve-FullPath $existingTarget).TrimEnd('\') -ieq $targetPath) { return $true }
        Remove-DirectoryLink $linkPath
    }

    try { New-Junction $linkPath $targetPath }
    catch {
        $reason = $_.Exception.Message
        if (-not $existingTarget) {
            $state = "There is no current link now, so the Start Menu entry cannot start Studio until a run succeeds."
        }
        else {
            try {
                New-Junction $linkPath $existingTarget
                $state = "$linkPath still opens the previous version."
            }
            catch {
                $state = "$linkPath is gone and could not be put back ($($_.Exception.Message)), so the Start Menu entry cannot start Studio until a build succeeds."
            }
        }
        Fail "Could not point $linkPath at $targetPath - $reason" @(
            $state,
            "$targetPath holds the new build, but it is not current. Run the build again for this commit.",
            "If something holds $linkPath or $targetPath (a virus scanner, an Explorer window inside one), close it, then run the build again."
        )
    }
    return $true
}

function New-Junction {
    param([string]$Path, [string]$Target)
    New-Item -ItemType Junction -Path $Path -Target $Target | Out-Null
}

function Get-ShortcutPath { return Join-Path ([Environment]::GetFolderPath('Programs')) $ShortcutName }

# The exe the Start Menu entry opens right now, or '' without an entry or with one that cannot be read.
function Get-ShortcutTarget {
    $linkPath = Get-ShortcutPath
    if (-not (Test-Path -LiteralPath $linkPath)) { return '' }
    try { return "$((New-Object -ComObject WScript.Shell).CreateShortcut($linkPath).TargetPath)" }
    catch { return '' }
}

# True when the Start Menu entry opens the app through this folder, the current link as a rule. The folder's
# own name is compared and only the root above it by where it really is: an entry that names the version
# folder itself opens the same exe today and the old one after the next build.
function Test-ShortcutOpens {
    param([string]$StartDir)
    $target = Get-ShortcutTarget
    if (-not $target) { return $false }
    $folder = [System.IO.Path]::GetDirectoryName($target)
    $root   = if ($folder) { [System.IO.Path]::GetDirectoryName($folder) }
    if (-not $root) { return $false }
    return ([System.IO.Path]::GetFileName($target) -ieq $AppExeName) -and
        ([System.IO.Path]::GetFileName($folder) -ieq [System.IO.Path]::GetFileName($StartDir)) -and
        (Test-SamePath $root ([System.IO.Path]::GetDirectoryName($StartDir)))
}

# A Start Menu entry the user can pin to the taskbar with a right-click. Pinning itself cannot be
# scripted on Windows 11. A failure is a warning: the build is installed and current by then, and the next
# run writes an entry that is missing or wrong (Repair-StableInstall).
function Set-StartMenuShortcut {
    param([string]$InstallDir)
    try { Write-ShortcutFile $InstallDir }
    catch {
        Write-Warn "the Start Menu entry could not be written - $($_.Exception.Message)"
        Write-Warn "the build itself is installed. Run this again to write only the entry:  .\Scripts\build.cmd"
        return
    }
    Write-Ok "Start Menu entry at $(Get-ShortcutPath)"
}

function Write-ShortcutFile {
    param([string]$InstallDir)
    $shell    = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut((Get-ShortcutPath))
    $shortcut.TargetPath       = Join-Path $InstallDir $AppExeName
    $shortcut.WorkingDirectory = $InstallDir
    $shortcut.IconLocation     = (Join-Path $InstallDir $AppExeName) + ',0'
    $shortcut.Description      = 'DiffusionNexus Studio, the stable build from this PC'
    $shortcut.Save()
}
