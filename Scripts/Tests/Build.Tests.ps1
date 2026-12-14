#Requires -Version 7.2
# Tests for Scripts/build.ps1 (the stable build), its helpers in _common.ps1 and the build.cmd wrapper.
# Run: pwsh -NoProfile -File Scripts/Tests/Build.Tests.ps1
# Exit code = number of failed assertions. CI runs every Scripts/Tests/*.Tests.ps1.
#
# The real build.ps1 runs in a throwaway repo with a real git origin. Only four things are replaced, in
# the fixture's copy of _common.ps1: the stable root (a temp folder, never E:\StableVersion), the user
# environment variable that names another one, dotnet, and where the Start Menu entry goes.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestKit.ps1')

$scripts = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$studio  = 'DiffusionNexus Studio.exe'
$marker  = 'diffusionnexusstudio-install.json'

# What replaces the outside world. __LOG__ is the fixture's call log.
$fakes = @'

$script:FakeLog = '__LOG__'
if ($env:FAKE_EXAMPLE) { $script:OneOffExample = $env:FAKE_EXAMPLE }
function Get-ShortcutPath { "$FakeLog.lnk" }
function Write-ShortcutFile { param([string]$InstallDir)
    if ($env:FAKE_SHORTCUT_FAILS) { throw 'the Start Menu is read-only' }
    Add-Content -LiteralPath $FakeLog "shortcut $InstallDir"
    [IO.File]::WriteAllText((Get-ShortcutPath), "$InstallDir\$AppExeName")
}
# A text file with the path in it stands in for the .lnk.
function Get-ShortcutTarget { if (Test-Path -LiteralPath (Get-ShortcutPath)) { [IO.File]::ReadAllText((Get-ShortcutPath)) } else { '' } }
function dotnet {
    $global:LASTEXITCODE = 0
    Add-Content -LiteralPath $FakeLog "dotnet $($args -join ' ') [in $((Get-Location).ProviderPath)]"
    if ($args[0] -eq '--version') { if ($env:FAKE_SDK_MISSING) { $global:LASTEXITCODE = 155; return '9.0.100 [C:\dotnet\sdk]' }; return '10.0.0' }
    if ($env:FAKE_DOTNET_FAILS -eq $args[0]) { $global:LASTEXITCODE = 7; return }
    if ($args[0] -eq 'test' -and $env:FAKE_TEST_WRITES) { [IO.File]::WriteAllText($env:FAKE_TEST_WRITES, 'keep') }
    if ($args[0] -eq 'publish') {
        $app = Join-Path $PublishDir 'win-unpacked'
        foreach ($file in $RequiredFiles) {
            if ($file -eq $env:FAKE_DOTNET_FORGETS) { continue }
            $path = Join-Path $app $file
            [void][IO.Directory]::CreateDirectory((Split-Path -Parent $path))
            [IO.File]::WriteAllText($path, "built $($args -match '^-p:Version=')")
        }
    }
}
function npm { }
if ($env:FAKE_COPY_FAILS) {
    function Copy-Item { [CmdletBinding()] param([Parameter(ValueFromPipeline)]$Item, [string]$Destination, [switch]$Recurse, [switch]$Force)
        process { if ($Item.Name -ne 'resources') { Microsoft.PowerShell.Management\Copy-Item -LiteralPath $Item.FullName -Destination $Destination -Recurse } }
        end { throw 'the disk is full' }
    }
}
if ($env:FAKE_JUNCTION_FAILS) {
    function New-Junction { param([string]$Path, [string]$Target)
        if ($Target -like $env:FAKE_JUNCTION_FAILS) { throw 'the scanner holds it' }
        New-Item -ItemType Junction -Path $Path -Target $Target | Out-Null
    }
}
'@

# Replaces the one place that holds $Old. A default these tests could not take out would be the real stable
# root, so nothing runs then.
function Edit-Once([string]$Text, [string]$Old, [string]$New) {
    if ([regex]::Matches($Text, [regex]::Escape($Old)).Count -ne 1) { throw "_common.ps1 does not say this exactly once: $Old" }
    $Text.Replace($Old, $New)
}

# A clone on main, level with a bare origin, tagged v0.2.0 and one commit on.
function New-BuildFixture {
    $base = Join-Path ([IO.Path]::GetTempPath()) ("studio build o'test [x]-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $script:FixtureRoots.Add($base)
    $f = [pscustomobject]@{ Base = $base; Repo = "$base\repo"; Root = "$base\stable"; Origin = "$base\origin.git"; Log = "$base\calls.log"; Link = "$base\stable\DiffusionNexusStudio"; RootVariable = "STUDIO_TEST_ROOT_$([guid]::NewGuid().ToString('N'))" }
    foreach ($dir in "$($f.Repo)\Scripts", $f.Root) { [void][IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($f.Log, '')
    foreach ($name in '_common.ps1', 'build.ps1', 'build.cmd', '_started-by-explorer.ps1', 'Resolve-ReleasePlan.ps1') {
        Copy-Item -LiteralPath (Join-Path $scripts $name) -Destination "$($f.Repo)\Scripts"
    }
    # The root goes in where the script names its default, so what the script makes of it runs too. The variable
    # gets a name of this fixture's own, and what is saved for the user is stood in for: the build must not go by
    # what this PC has set, and a test must not set it.
    $common = [IO.File]::ReadAllText("$($f.Repo)\Scripts\_common.ps1")
    $common = Edit-Once $common "= 'E:\StableVersion'" "= $(ConvertTo-Literal $f.Root)"
    $common = Edit-Once $common "= 'STABLE_VERSION_ROOT'" "= '$($f.RootVariable)'"
    $common = Edit-Once $common "[Environment]::GetEnvironmentVariable(`$Variable, 'User')" '[Environment]::GetEnvironmentVariable("saved_$Variable")'
    [IO.File]::WriteAllText("$($f.Repo)\Scripts\_common.ps1", $common + $fakes.Replace('__LOG__', $f.Log.Replace("'", "''")))
    [IO.File]::WriteAllText("$($f.Repo)\.gitignore", "bin/`n")
    Invoke-FixtureGit $f.Repo @('init', '--quiet', '--initial-branch=main') | Out-Null
    Invoke-FixtureGit $f.Repo @('add', '.') | Out-Null
    Add-Commit $f.Repo 'initial'
    Add-Tag $f.Repo 'v0.2.0'
    Add-Commit $f.Repo 'two'
    [void][IO.Directory]::CreateDirectory($f.Origin)
    Invoke-FixtureGit $f.Origin @('init', '--quiet', '--bare', '--initial-branch=main') | Out-Null
    Invoke-FixtureGit $f.Repo @('remote', 'add', 'origin', $f.Origin) | Out-Null
    Invoke-FixtureGit $f.Repo @('push', '--quiet', '--tags', 'origin', 'main') | Out-Null
    $f
}

function Push-Commit($Fixture, [string]$Message) {
    Add-Commit $Fixture.Repo $Message
    Invoke-FixtureGit $Fixture.Repo @('push', '--quiet', 'origin', 'main') | Out-Null
}

function Invoke-Build($Fixture, [string[]]$Arguments = @(), [hashtable]$Environment = @{}) {
    # Resolve-ReleasePlan.ps1 writes to GITHUB_OUTPUT when it is set, which it is in CI.
    Invoke-Script "$($Fixture.Repo)\Scripts\build.ps1" $Arguments (@{ GITHUB_OUTPUT = $null } + $Environment)
}

# Runs code with the fixture's _common.ps1 loaded.
function Invoke-Common($Fixture, [string]$Code) {
    $file = "$($Fixture.Base)\snippet-$([guid]::NewGuid().ToString('N').Substring(0, 8)).ps1"
    [IO.File]::WriteAllText($file, ". '$("$($Fixture.Repo)\Scripts\_common.ps1".Replace("'", "''"))'`n$Code")
    Invoke-Script $file @()
}

function Read-Marker([string]$Folder) { Get-Content -LiteralPath "$Folder\$marker" -Raw | ConvertFrom-Json }
function Get-Log($Fixture) { [IO.File]::ReadAllText($Fixture.Log) }
function Get-LinkTarget([string]$Path) { $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue; if ($item) { @($item.Target)[0] } }
function ConvertTo-Literal([string]$Text) { "'" + $Text.Replace("'", "''") + "'" }

function Assert-BuildRefused($Result, $Fixture, [string]$Pattern, [string]$Name) {
    Assert-True ($Result.ExitCode -eq 1) "$Name (exit 1)" $Result.Output
    Assert-Match $Result.Output $Pattern "$Name (says why)"
    Assert-True ((Get-Log $Fixture) -notmatch 'dotnet (build|publish)') "$Name (nothing was built)" (Get-Log $Fixture)
}

# A stand-in for a running Studio: ping.exe under its name. Windows then reports it as Studio's process.
function Start-StandIn([string]$Folder, [string]$Through = $Folder) {
    Copy-Item -LiteralPath "$env:SystemRoot\System32\PING.EXE" -Destination "$Folder\$studio" -Force
    Start-Process -FilePath "$Through\$studio" -ArgumentList '-n', '300', '127.0.0.1' -WindowStyle Hidden -PassThru
}

try {
    Write-Host 'What CodeSwitchX reads from _common.ps1'
    # Its rule: $script:Name = 'value' at a line's start, the last one counts (StableBuild.cs, SettingLine).
    $common = [IO.File]::ReadAllText((Join-Path $scripts '_common.ps1'))
    $settings = @{}
    foreach ($m in [regex]::Matches($common, "(?m)^\s*\`$script:(\w+)\s*=\s*'([^']*)'")) { $settings[$m.Groups[1].Value] = $m.Groups[2].Value }
    Assert-Equal $settings.ReleaseBranch 'main' 'the release branch is readable'
    Assert-Equal $settings.InstallRootVariable 'STABLE_VERSION_ROOT' 'the variable for another stable folder is readable'
    Assert-Equal "$($settings.DefaultInstallRoot)\$($settings.AppName)\$($settings.InstallMarkerName)" "E:\StableVersion\DiffusionNexusStudio\$marker" 'the install marker is readable'
    $properties = Join-Path $scripts '..\src\DiffusionNexus.Studio.Electron\Properties'
    $release = Get-Content -LiteralPath "$properties\electron-builder.json" -Raw | ConvertFrom-Json
    Assert-Match $settings.ShortcutName '^[^\\/]+\.lnk$' 'the shortcut is a bare file name'
    Assert-True ($settings.ShortcutName -ine "$($release.nsis.shortcutName).lnk") "the shortcut is not the installed release's"

    Write-Host 'The packaging config'
    $local = Get-Content -LiteralPath "$properties\electron-builder.stable.json" -Raw | ConvertFrom-Json
    Assert-Equal (@($local.win.target.target) -join ',') 'dir' 'only the unpacked app, no setup program'
    Assert-Equal $local.win.icon $release.win.icon 'the same icon as a release'
    Assert-True ($null -eq $local.publish) 'no publish provider: such a build has no update feed'

    Write-Host 'A stable build'
    $f = New-BuildFixture
    $r = Invoke-Build $f
    $first = "$($f.Root)\DiffusionNexusStudio-0.2.1.2"
    Assert-True ($r.ExitCode -eq 0) 'succeeds' $r.Output
    Assert-True (Test-Path -LiteralPath "$first\$studio") 'the next release number and the commit count name the folder' $r.Output
    Assert-True (Test-Path -LiteralPath "$first\resources\bin\DiffusionNexus.Studio.Electron.exe") 'the .NET part is in it'
    Assert-Equal (Get-LinkTarget $f.Link) $first 'the current link leads to it'
    $m = Read-Marker $f.Link
    Assert-Equal $m.version '0.2.1.2' 'the marker names the version'
    Assert-Equal $m.commit "$(Invoke-FixtureGit $f.Repo @('rev-parse', '--short', 'HEAD'))" 'the marker names the commit'
    Assert-True ($m.complete -eq $true) 'the marker says complete'
    $log = Get-Log $f
    Assert-Match $log "(?s)dotnet build .*dotnet test .*dotnet publish .*shortcut " 'build, test, publish, Start Menu, in this order'
    Assert-True ($log.Contains("shortcut $($f.Link)")) 'the Start Menu entry goes through the link' $log
    Assert-Equal ([regex]::Matches($log, '-p:Version=0\.2\.1\.2 -p:InformationalVersion=0\.2\.1\.2 ').Count) 2 'build and publish carry the version, also the one the app shows'
    Assert-Match $log 'dotnet publish .*-p:ElectronBuilderJson=electron-builder\.stable\.json' 'the publish makes no setup program'
    Assert-Equal ([regex]::Matches($log, [regex]::Escape("[in $($f.Repo)]")).Count) ([regex]::Matches($log, 'dotnet ').Count) 'every dotnet call runs in the repo, where global.json is'
    Assert-Equal "$(Invoke-FixtureGit $f.Repo @('status', '--porcelain'))" '' 'the repo is as it was'
    Assert-Equal "$(Invoke-FixtureGit $f.Repo @('rev-list', '--count', 'HEAD'))" '2' 'nothing was committed'

    Write-Host 'The same commit again'
    [IO.File]::WriteAllText($f.Log, '')
    Assert-BuildRefused (Invoke-Build $f) $f 'already installed' 'refused'
    Assert-True (Test-Path -LiteralPath "$first\$studio") 'the installed version is still there'
    # The run died between moving the link and marking the folder: the link alone has to stop it.
    (Get-Content -LiteralPath "$first\$marker" -Raw).Replace('"complete": true', '"complete": false') | Set-Content -LiteralPath "$first\$marker"
    Assert-BuildRefused (Invoke-Build $f) $f 'already installed' 'refused for the folder the link leads to, whatever its marker says'

    (Get-Content -LiteralPath "$first\$marker" -Raw).Replace('"complete": false', '"complete": true') | Set-Content -LiteralPath "$first\$marker"

    Write-Host 'Only the Start Menu entry is missing'
    Remove-Item -LiteralPath "$($f.Log).lnk"
    Assert-BuildRefused (Invoke-Build $f @('-NoShortcut')) $f 'already installed' '-NoShortcut asks for nothing'
    $r = Invoke-Build $f
    Assert-True ($r.ExitCode -eq 0 -and (Get-Log $f).Contains("shortcut $($f.Link)")) 'the next run writes it' $r.Output
    Assert-True ((Get-Log $f) -notmatch 'dotnet (build|publish)') 'and builds nothing' (Get-Log $f)

    Write-Host 'The Start Menu entry opens something else'
    # The stable folder was changed and changed back without a new commit, and one entry that names the version itself.
    foreach ($opens in "$($f.Base)\other\DiffusionNexusStudio\$studio", "$first\$studio") {
        [IO.File]::WriteAllText("$($f.Log).lnk", $opens)
        [IO.File]::WriteAllText($f.Log, '')
        $r = Invoke-Build $f @('-NoShortcut')
        Assert-BuildRefused $r $f ([regex]::Escape("The Start Menu entry opens $opens")) '-NoShortcut leaves it and says what it opens'
        $r = Invoke-Build $f @() @{ FAKE_SHORTCUT_FAILS = '1' }
        Assert-True ($r.ExitCode -eq 1) 'one that cannot be written (exit 1)' $r.Output
        $r = Invoke-Build $f
        Assert-True ($r.ExitCode -eq 0 -and $r.Output.Contains("the Start Menu entry opened $opens")) 'the next run says what it was' $r.Output
        Assert-Equal ([IO.File]::ReadAllText("$($f.Log).lnk")) "$($f.Link)\$studio" 'and makes it open the current link'
        Assert-True ((Get-Log $f) -notmatch 'dotnet (build|publish)') 'and builds nothing' (Get-Log $f)
    }
    $r = Invoke-Build $f
    Assert-BuildRefused $r $f ([regex]::Escape("$($f.Link) opens it.")) 'then nothing is left to put right'
    Assert-True ($r.Output -notmatch 'may be the version|Start Menu entry') 'and nothing is guessed' $r.Output

    Write-Host 'Only the current link is missing'
    [IO.Directory]::Delete($f.Link, $false)
    [IO.File]::WriteAllText($f.Log, '')
    $r = Invoke-Build $f
    Assert-True ($r.ExitCode -eq 0 -and (Get-LinkTarget $f.Link) -eq $first) 'the next run puts it back' $r.Output
    Assert-True ((Get-Log $f) -notmatch 'dotnet (build|publish)') 'and builds nothing' (Get-Log $f)

    Write-Host 'The current link leads to a deleted version'
    [IO.Directory]::Delete($f.Link, $false)
    $gone = "$($f.Root)\DiffusionNexusStudio-0.2.1.1"
    [void][IO.Directory]::CreateDirectory($gone)
    New-Item -ItemType Junction -Path $f.Link -Target $gone | Out-Null
    Assert-BuildRefused (Invoke-Build $f) $f ([regex]::Escape("$($f.Link) opens $gone, not this version")) 'a version somebody went back to stays, and is named'
    [IO.Directory]::Delete($gone)
    $r = Invoke-Build $f
    Assert-True ($r.ExitCode -eq 0 -and (Get-LinkTarget $f.Link) -eq $first) 'a deleted one gives way to the installed version' $r.Output

    Write-Host 'The current version was deleted by hand'
    Remove-Item -LiteralPath $first -Recurse -Force
    $r = Invoke-Build $f
    Assert-True ($r.ExitCode -eq 0 -and (Test-Path -LiteralPath "$($f.Link)\$studio")) 'the next run builds it again' $r.Output
    Get-ChildItem -LiteralPath $first -Force | Remove-Item -Recurse -Force
    $r = Invoke-Build $f @() @{ FAKE_COPY_FAILS = '1' }
    Assert-True ($r.ExitCode -eq 1 -and $r.Output -match 'the disk is full') 'a rebuild that stops half-way (exit 1)' $r.Output
    Assert-True ($r.Output -notmatch 'current version is unchanged') 'does not claim the current version still opens' $r.Output
    Assert-True (Test-Path -LiteralPath "$first\$studio") 'the exe is already in the half copy'
    $r = Invoke-Build $f
    Assert-True ($r.ExitCode -eq 0 -and (Test-Path -LiteralPath "$($f.Link)\resources\app.asar")) 'the next run rebuilds it' $r.Output
    Remove-Item -LiteralPath "$first\$studio"
    $r = Invoke-Build $f
    Assert-True ($r.ExitCode -eq 0 -and (Test-Path -LiteralPath "$($f.Link)\$studio")) 'also when only the exe is gone and the marker still says complete' $r.Output
    [IO.File]::WriteAllText($f.Log, '')

    Write-Host 'The next commit'
    Push-Commit $f 'three'
    [IO.File]::WriteAllText("$($f.Repo)\src\DiffusionNexus.Studio.Electron\bin\Release\net10.0\win-x64\publish\win-unpacked\stale.dll", 'old')
    $r = Invoke-Build $f @('-SkipTests', '-NoShortcut')
    $second = "$($f.Root)\DiffusionNexusStudio-0.2.1.3"
    Assert-True ($r.ExitCode -eq 0) 'succeeds' $r.Output
    Assert-Equal (Get-LinkTarget $f.Link) $second 'the link moves to the new folder'
    Assert-True (Test-Path -LiteralPath "$first\$studio") 'the old version stays'
    Assert-True (-not (Test-Path -LiteralPath "$second\stale.dll")) 'a file of an earlier publish is not in it'
    Assert-True ((Get-Log $f) -notmatch 'dotnet test|shortcut') '-SkipTests and -NoShortcut do what they say' (Get-Log $f)

    Write-Host 'A release tag only origin has'
    Push-Commit $f 'four'
    Add-Tag $f.Repo 'v0.3.0'
    Invoke-FixtureGit $f.Repo @('push', '--quiet', 'origin', 'v0.3.0') | Out-Null
    Invoke-FixtureGit $f.Repo @('tag', '-d', 'v0.3.0') | Out-Null
    $r = Invoke-Build $f
    Assert-Equal (Get-LinkTarget $f.Link) "$($f.Root)\DiffusionNexusStudio-0.3.1.4" 'is fetched and counted from'

    Write-Host 'What stops a stable build'
    $f = New-BuildFixture
    New-Branch $f.Repo 'feature/x'
    Assert-BuildRefused (Invoke-Build $f) $f "on branch 'feature/x', not main" 'another branch'
    Switch-Branch $f.Repo 'main'
    [IO.File]::WriteAllText("$($f.Repo)\new.cs", '')
    Assert-BuildRefused (Invoke-Build $f) $f '(?s)uncommitted or untracked.*new\.cs' 'an untracked file'
    Invoke-FixtureGit $f.Repo @('config', 'status.showUntrackedFiles', 'no') | Out-Null
    Assert-BuildRefused (Invoke-Build $f) $f 'uncommitted or untracked' 'an untracked file the git config hides'
    Remove-Item -LiteralPath "$($f.Repo)\new.cs"
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', '')) $f '-InstallDir is empty' 'an empty -InstallDir is no stable build'
    Add-Commit $f.Repo 'never pushed'
    Assert-BuildRefused (Invoke-Build $f) $f '1 commit\(s\) ahead of origin/main' 'a main ahead of origin'
    Invoke-FixtureGit $f.Repo @('push', '--quiet', 'origin', 'main') | Out-Null
    Invoke-FixtureGit $f.Repo @('reset', '--quiet', '--hard', 'HEAD~1') | Out-Null
    Assert-BuildRefused (Invoke-Build $f) $f '1 commit\(s\) behind origin/main' 'a main behind origin'
    Invoke-FixtureGit $f.Repo @('reset', '--quiet', '--hard', 'origin/main') | Out-Null
    Invoke-FixtureGit $f.Repo @('remote', 'set-url', 'origin', "$($f.Base)\gone.git") | Out-Null
    Assert-BuildRefused (Invoke-Build $f) $f 'git fetch failed' 'an origin that cannot be reached'
    Invoke-FixtureGit $f.Repo @('remote', 'set-url', 'origin', $f.Origin) | Out-Null
    # A damaged index: git status fails and prints nothing to stdout.
    $index = [IO.File]::ReadAllBytes("$($f.Repo)\.git\index")
    [IO.File]::WriteAllText("$($f.Repo)\.git\index", 'broken')
    Assert-BuildRefused (Invoke-Build $f) $f 'git status failed' 'a git status that fails is not a clean tree'
    [IO.File]::WriteAllBytes("$($f.Repo)\.git\index", $index)
    $head = "$(Invoke-FixtureGit $f.Repo @('rev-parse', 'HEAD'))"
    [IO.File]::WriteAllText("$($f.Repo)\.git\shallow", "$head`n")
    $r = Invoke-Common $f 'Get-CommitCount'
    Assert-True ($r.ExitCode -eq 1 -and $r.Output -match 'shallow') 'a shallow clone has no commit count' $r.Output
    Remove-Item -LiteralPath "$($f.Repo)\.git\shallow"
    $target = "$($f.Root)\DiffusionNexusStudio-0.2.1.3"
    [void][IO.Directory]::CreateDirectory($target)
    [IO.File]::WriteAllText("$target\mine.txt", 'keep')
    Assert-BuildRefused (Invoke-Build $f) $f 'already holds files' 'a folder that is not ours'
    Assert-Equal ([IO.File]::ReadAllText("$target\mine.txt")) 'keep' 'and it is untouched'

    Write-Host 'The stable folder of this PC'
    $f = New-BuildFixture
    $elsewhere = "$($f.Base)\elsewhere"
    [void][IO.Directory]::CreateDirectory($elsewhere)
    $saved = @{ "saved_$($f.RootVariable)" = " $elsewhere " }
    $r = Invoke-Build $f @() $saved
    Assert-True ($r.ExitCode -eq 0 -and (Test-Path -LiteralPath "$elsewhere\DiffusionNexusStudio-0.2.1.2\$studio")) 'is the one the environment variable names' $r.Output
    Assert-Equal (Get-LinkTarget "$elsewhere\DiffusionNexusStudio") "$elsewhere\DiffusionNexusStudio-0.2.1.2" 'with its current link'
    Assert-True ((Get-Log $f).Contains("shortcut $elsewhere\DiffusionNexusStudio")) 'which the Start Menu entry opens' (Get-Log $f)
    Assert-Equal @(Get-ChildItem -LiteralPath $elsewhere).Count 2 'the trial link is gone again'
    Assert-Equal @(Get-ChildItem -LiteralPath $f.Root).Count 0 'the built-in one stays as it was'
    [IO.File]::WriteAllText($f.Log, '')
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', "$elsewhere\test") $saved) $f "outside the stable root \($([regex]::Escape($elsewhere))\)" 'is closed to a one-off build'
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', "$($f.Root)\test") $saved) $f "outside the stable root \($([regex]::Escape($f.Root))\)" 'and so is the built-in one, where older versions may still be'
    $missing = [char[]](90..68) | Where-Object { -not (Test-Path -LiteralPath "$($_):\") } | Select-Object -First 1
    foreach ($case in @(
            @{ Root = 'StableVersion';               Says = 'not a full path';       Name = 'a name without a drive' },
            @{ Root = "$($missing):StableVersion";   Says = 'not a full path';       Name = 'a drive without a backslash' },
            @{ Root = "$($missing):\StableVersion";  Says = 'this PC cannot open';   Name = 'a drive that is not there' },
            @{ Root = "$elsewhere\DiffusionNexusStudio"; Says = 'in an installed version'; Name = 'the current link' },
            @{ Root = "$elsewhere\DiffusionNexusStudio-0.2.1.2"; Says = 'in an installed version'; Name = 'a version folder' },
            @{ Root = "$elsewhere\DiffusionNexusStudio-0.2.1.2\resources\new"; Says = 'in an installed version'; Name = 'a folder in a version' },
            @{ Root = "$($f.Repo)\stable";           Says = 'which is inside the repo'; Name = 'a folder in the repo' })) {
        # Only a drive that is not there, and run from the fixture: with a check gone, the build must not go to a
        # real folder of this PC.
        Push-Location -LiteralPath $f.Base
        try { $r = Invoke-Build $f @() @{ "saved_$($f.RootVariable)" = $case.Root } } finally { Pop-Location }
        Assert-BuildRefused $r $f $case.Says $case.Name
        Assert-Match $r.Output 'Settings > Yard' "$($case.Name) (says where to change it)"
        Assert-True $r.Output.Contains("'$env:SystemDrive\StableVersion'") "$($case.Name) (with an example on a drive that is there)" $r.Output
    }
    Assert-BuildRefused (Invoke-Build $f @() @{ FAKE_JUNCTION_FAILS = '*\stable' }) $f 'no folder link can be made there - the scanner holds it' 'a drive that cannot hold a link'
    # Another app's version, through a link into it: no folder of the way as it is written has a marker.
    [void][IO.Directory]::CreateDirectory("$($f.Base)\far\Other-1.0\sub")
    [IO.File]::WriteAllText("$($f.Base)\far\Other-1.0\other-install.json", '{ "installedAt": "2026-01-01" }')
    New-Item -ItemType Junction -Path "$($f.Base)\alias" -Target "$($f.Base)\far\Other-1.0\sub" | Out-Null
    Assert-BuildRefused (Invoke-Build $f @() @{ "saved_$($f.RootVariable)" = "$($f.Base)\alias" }) $f "in an installed version \($([regex]::Escape("$($f.Base)\far\Other-1.0"))\)" "another app's version, through a link"
    [IO.Directory]::Delete("$($f.Base)\alias", $false)
    # The other way round: the way leads through a version and out of it again, and is gone with that version.
    New-Item -ItemType Junction -Path "$($f.Base)\far\Other-1.0\out" -Target $elsewhere | Out-Null
    Assert-BuildRefused (Invoke-Build $f @() @{ "saved_$($f.RootVariable)" = "$($f.Base)\far\Other-1.0\out" }) $f 'in an installed version' 'a link that lies in a version'
    [IO.Directory]::Delete("$($f.Base)\far\Other-1.0\out", $false)
    $r = Invoke-Build $f @('-InstallDir', "$($f.Base)\one off") @{ "saved_$($f.RootVariable)" = "$($missing):\StableVersion" }
    Assert-True ($r.ExitCode -eq 0 -and (Test-Path -LiteralPath "$($f.Base)\one off\$studio")) 'a one-off build needs no stable folder' $r.Output
    # Not a build's marker, only a name that ends like one.
    [IO.File]::WriteAllText("$($f.Base)\npm-install.json", '{ "name": "tool" }')
    $r = Invoke-Build $f @() @{ "saved_$($f.RootVariable)" = '  ' }
    Assert-Equal (Get-LinkTarget $f.Link) "$($f.Root)\DiffusionNexusStudio-0.2.1.2" 'a blank variable means the built-in one'
    # The real file: only its Get-StableRoot asks Windows for the saved value.
    $snippet = "$($f.Base)\saved.ps1"
    [IO.File]::WriteAllText($snippet, ". $(ConvertTo-Literal "$scripts\_common.ps1")`n`$env:$($f.RootVariable) = 'D:\Old'`nGet-StableRoot '$($f.RootVariable)' 'E:\Default'")
    Assert-Equal (Invoke-Script $snippet @()).Output 'E:\Default' "a terminal's old copy of the variable is not the setting"

    Write-Host 'The real Start Menu functions, on a .lnk of this test'
    [IO.File]::WriteAllText($snippet, @"
. $(ConvertTo-Literal "$scripts\_common.ps1")
function Get-ShortcutPath { $(ConvertTo-Literal "$($f.Base)\entry.lnk") }
"none=`$(Get-ShortcutTarget)"
Write-ShortcutFile $(ConvertTo-Literal $f.Link)
"target=`$(Get-ShortcutTarget)"
"link=`$(Test-ShortcutOpens $(ConvertTo-Literal $f.Link))"
Write-ShortcutFile $(ConvertTo-Literal "$($f.Root)\DiffusionNexusStudio-0.2.1.2")
"version=`$(Test-ShortcutOpens $(ConvertTo-Literal $f.Link))"
"@)
    $r = Invoke-Script $snippet @()
    Assert-Equal $r.Output "none=`ntarget=$($f.Link)\$studio`nlink=True`nversion=False" 'only an entry through the current link is right'

    Write-Host 'An SDK that is not there'
    $f = New-BuildFixture
    $r = Invoke-Build $f @() @{ FAKE_SDK_MISSING = '1' }
    Assert-BuildRefused $r $f '\.NET SDK that global\.json names is not installed' 'stops the build'
    Assert-Match $r.Output '9\.0\.100 \[C:\\dotnet\\sdk\]' 'and the ones dotnet found are shown'

    Write-Host 'A step that fails'
    foreach ($step in 'build', 'test', 'publish') {
        $f = New-BuildFixture
        $r = Invoke-Build $f @() @{ FAKE_DOTNET_FAILS = $step }
        Assert-True ($r.ExitCode -eq 1) "dotnet $step (exit 1)" $r.Output
        Assert-Match $r.Output 'The stable root is as it was' "dotnet $step (says the root is untouched)"
        Assert-Equal @(Get-ChildItem -LiteralPath $f.Root).Count 0 "dotnet $step (the root is untouched)"
    }
    foreach ($file in 'resources\app.asar', "resources\bin\DiffusionNexus.Studio.Electron.exe") {
        $f = New-BuildFixture
        $r = Invoke-Build $f @() @{ FAKE_DOTNET_FORGETS = $file }
        Assert-True ($r.ExitCode -eq 1 -and $r.Output.Contains("$file is missing")) "a publish without $file" $r.Output
        Assert-Equal @(Get-ChildItem -LiteralPath $f.Root).Count 0 "a publish without $file (the root is untouched)"
    }

    $f = New-BuildFixture
    $null = Invoke-Build $f
    $held = [IO.File]::Open("$($f.Repo)\src\DiffusionNexus.Studio.Electron\bin\Release\net10.0\win-x64\publish\win-unpacked\$studio", 'Open', 'Read', 'None')
    Push-Commit $f 'three'
    try { $r = Invoke-Build $f } finally { $held.Dispose() }
    Assert-True ($r.ExitCode -eq 1 -and $r.Output -match '(?s)Could not empty .*The stable root is as it was') 'a publish folder something holds' $r.Output

    Write-Host 'A Start Menu entry that cannot be written'
    $f = New-BuildFixture
    $r = Invoke-Build $f @() @{ FAKE_SHORTCUT_FAILS = '1' }
    Assert-True ($r.ExitCode -eq 0 -and $r.Output -match 'could not be written - the Start Menu is read-only') 'is a warning' $r.Output
    Assert-True ((Read-Marker $f.Link).complete -eq $true) 'the build is installed'

    Write-Host 'A current link that cannot be made'
    $f = New-BuildFixture
    # Only the links to a version: the trial link before the build leads to the root itself.
    $r = Invoke-Build $f @() @{ FAKE_JUNCTION_FAILS = '*\DiffusionNexusStudio-*' }
    Assert-True ($r.ExitCode -eq 1) 'the first build (exit 1)' $r.Output
    Assert-Match $r.Output 'There is no current link now' 'the first build (says that there is none)'
    $first = "$($f.Root)\DiffusionNexusStudio-0.2.1.2"
    Assert-True ((Read-Marker $first).complete -eq $false) 'the folder is not marked complete'
    [IO.File]::WriteAllText("$first\resources\leftover.dll", 'old')
    $r = Invoke-Build $f
    Assert-True ($r.ExitCode -eq 0) 'the next run rebuilds it' $r.Output
    Assert-True (-not (Test-Path -LiteralPath "$first\resources\leftover.dll")) 'from an empty folder'
    Push-Commit $f 'three'
    $r = Invoke-Build $f @() @{ FAKE_JUNCTION_FAILS = '*.3' }
    Assert-True ($r.ExitCode -eq 1) 'a later build (exit 1)' $r.Output
    Assert-Equal (Get-LinkTarget $f.Link) $first 'the link is put back on the old version'
    $r = Invoke-Build $f @() @{ FAKE_JUNCTION_FAILS = '*\DiffusionNexusStudio-*' }
    Assert-Match $r.Output 'is gone and could not be put back \(the scanner holds it\)' 'a link that cannot be put back says why'

    Write-Host 'A real folder where the link should be'
    $f = New-BuildFixture
    [void][IO.Directory]::CreateDirectory($f.Link)
    [IO.File]::WriteAllText("$($f.Link)\mine.txt", 'keep')
    Assert-BuildRefused (Invoke-Build $f) $f "$([regex]::Escape($f.Link)) is a folder of its own there" 'stops the build: CodeSwitchX would never see it'
    Assert-Equal ([IO.File]::ReadAllText("$($f.Link)\mine.txt")) 'keep' 'and is left alone'
    Assert-Equal @(Get-ChildItem -LiteralPath $f.Root).Count 1 'nothing is put beside it'
    Remove-Item -LiteralPath "$($f.Link)\mine.txt"
    Assert-BuildRefused (Invoke-Build $f) $f 'A copy of the stable folder turns that link into a folder' 'an empty one is what a copy made of the link'
    [IO.Directory]::Delete($f.Link)
    $null = Invoke-Build $f
    $copy = "$($f.Base)\copy"
    Copy-Item -LiteralPath $f.Root -Destination $copy -Recurse
    [void][IO.Directory]::CreateDirectory("$copy\DiffusionNexusStudio")
    if (Get-LinkTarget "$copy\DiffusionNexusStudio") { [IO.Directory]::Delete("$copy\DiffusionNexusStudio", $false) }
    Copy-Item -LiteralPath "$($f.Root)\DiffusionNexusStudio-0.2.1.2" -Destination "$copy\DiffusionNexusStudio" -Recurse -Force
    [IO.File]::WriteAllText($f.Log, '')
    $atCopy = @{ "saved_$($f.RootVariable)" = $copy }
    $r = Invoke-Build $f @() $atCopy
    Assert-BuildRefused $r $f 'A copy of the stable folder turns that link into a folder' 'so is one with our build in it'
    Assert-True ($r.Output -notmatch 'clone') 'which is not called a clone' $r.Output
    Remove-Item -LiteralPath "$copy\DiffusionNexusStudio" -Recurse -Force
    $r = Invoke-Build $f @() $atCopy
    Assert-True ($r.ExitCode -eq 0 -and (Get-LinkTarget "$copy\DiffusionNexusStudio") -eq "$copy\DiffusionNexusStudio-0.2.1.2") 'and after it is deleted the link is made' $r.Output
    [IO.Directory]::Delete("$copy\DiffusionNexusStudio", $false)

    Write-Host 'A one-off build'
    $f = New-BuildFixture
    New-Branch $f.Repo 'feature/x'
    Add-Commit $f.Repo 'branch work'
    $oneOff = "$($f.Base)\one off"
    $r = Invoke-Build $f @('-InstallDir', "$oneOff\")
    $sha = "$(Invoke-FixtureGit $f.Repo @('rev-parse', '--short', 'HEAD'))"
    Assert-True ($r.ExitCode -eq 0) 'from a branch succeeds, with a trailing backslash' $r.Output
    Assert-Equal (Read-Marker $oneOff).version "0.2.1-oneoff.g$sha" 'is stamped as a one-off'
    Assert-True ((Read-Marker $oneOff).complete -eq $true) 'is marked complete'
    Assert-Equal @(Get-ChildItem -LiteralPath $f.Root).Count 0 'leaves the stable root alone'
    Assert-True ((Get-Log $f) -notmatch 'shortcut') 'writes no Start Menu entry'
    [IO.File]::WriteAllText("$($f.Repo)\new.cs", '')
    [IO.File]::WriteAllText("$oneOff\resources\leftover.dll", 'old')
    $r = Invoke-Build $f @('-InstallDir', $oneOff)
    Assert-Equal (Read-Marker $oneOff).version "0.2.1-oneoff.g$sha.dirty" 'says when it holds uncommitted changes'
    Assert-True (-not (Test-Path -LiteralPath "$oneOff\resources\leftover.dll")) 'replaces an earlier one-off'
    [void][IO.Directory]::CreateDirectory("$oneOff\my clone")
    [IO.File]::WriteAllText("$oneOff\my clone\work.txt", 'keep')
    [IO.File]::WriteAllText($f.Log, '')
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', $oneOff)) $f 'holds more than the build that is in it: my clone' 'with something else beside it'
    Assert-True ((Test-Path -LiteralPath "$oneOff\my clone\work.txt") -and (Test-Path -LiteralPath "$oneOff\$studio")) 'and nothing in it is touched'
    Remove-Item -LiteralPath "$oneOff\my clone" -Recurse
    # The build and the tests take minutes: something may be put there meanwhile.
    $r = Invoke-Build $f @('-InstallDir', $oneOff) @{ FAKE_TEST_WRITES = "$oneOff\notes.txt" }
    Assert-True ($r.ExitCode -eq 1 -and $r.Output -match 'holds more than the build that is in it: notes\.txt') 'with something put beside it while the build ran' $r.Output
    Assert-True ((Test-Path -LiteralPath "$oneOff\notes.txt") -and (Test-Path -LiteralPath "$oneOff\$studio")) 'and nothing in it is touched then either'
    Remove-Item -LiteralPath "$oneOff\notes.txt"

    Write-Host 'A one-off build through a junction'
    $far = "$($f.Base)\far"
    [void][IO.Directory]::CreateDirectory($far)
    $alias = "$($f.Base)\alias"
    New-Item -ItemType Junction -Path $alias -Target $far | Out-Null
    $null = Invoke-Build $f @('-InstallDir', $alias)
    $r = Invoke-Build $f @('-InstallDir', $alias)
    Assert-True ($r.ExitCode -eq 0 -and (Test-Path -LiteralPath "$far\$studio")) 'a second one still goes through it' $r.Output
    Assert-Equal (Get-LinkTarget $alias) $far 'the junction stays a junction'
    [IO.Directory]::Delete($alias, $false)

    Write-Host 'Where a one-off build may not go'
    [IO.File]::WriteAllText($f.Log, '')
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', "$($f.Repo)\out")) $f 'outside the repo' 'the repo'
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', "$($f.Root)\test")) $f 'outside the stable root' 'the stable root'
    $alias = "$($f.Base)\alias"
    New-Item -ItemType Junction -Path $alias -Target $f.Root | Out-Null
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', "$alias\test")) $f 'outside the stable root' 'the stable root through a junction'
    [IO.Directory]::Delete($alias, $false)
    $free = [char[]](90..68) | Where-Object { -not (Test-Path -LiteralPath "$($_):\") } | Select-Object -First 1
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', "$($free):\x")) $f "There is no $($free):" 'a drive that is not there'
    $other = "$($f.Base)\other"
    [void][IO.Directory]::CreateDirectory($other)
    [IO.File]::WriteAllText("$other\mine.txt", 'keep')
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', $other)) $f 'already holds files' 'a folder with other files'
    '{ "app": "DiffusionNexusStudio", "version": "0.2.1.2", "complete": false }' | Set-Content -LiteralPath "$other\$marker"
    Assert-BuildRefused (Invoke-Build $f @('-InstallDir', $other)) $f 'already holds files' 'a folder with a stable marker'
    Assert-Equal ([IO.File]::ReadAllText("$other\mine.txt")) 'keep' 'and nothing in it is touched'

    Write-Host 'A clean that stops half-way'
    $held = [IO.File]::Open("$oneOff\$studio", 'Open', 'Read', 'None')
    try { $r = Invoke-Build $f @('-InstallDir', $oneOff) } finally { $held.Dispose() }
    Assert-True ($r.ExitCode -eq 1 -and $r.Output -match 'Could not clean') 'is reported' $r.Output
    Assert-True (Test-Path -LiteralPath "$oneOff\$marker") 'leaves the marker'
    $r = Invoke-Build $f @('-InstallDir', $oneOff)
    Assert-True ($r.ExitCode -eq 0) 'so the next run can clean the folder' $r.Output

    Write-Host 'A running Studio'
    $running = Start-StandIn $oneOff
    try {
        [IO.File]::WriteAllText($f.Log, '')
        Assert-BuildRefused (Invoke-Build $f @('-InstallDir', $oneOff)) $f "is running from .* \(PID $($running.Id)\)" 'in the one-off folder'
    }
    finally { $running.Kill(); $running.WaitForExit() }
    $running = Start-StandIn "$($f.Repo)\src\DiffusionNexus.Studio.Electron\bin\Release\net10.0\win-x64\publish\win-unpacked"
    try { Assert-BuildRefused (Invoke-Build $f @('-InstallDir', "$($f.Base)\two")) $f "is running from .*publish \(PID $($running.Id)\)" 'in the publish folder' }
    finally { $running.Kill(); $running.WaitForExit() }
    $f = New-BuildFixture
    $null = Invoke-Build $f
    $running = Start-StandIn "$($f.Root)\DiffusionNexusStudio-0.2.1.2" $f.Link
    try {
        Push-Commit $f 'three'
        $r = Invoke-Build $f
        Assert-True ($r.ExitCode -eq 0 -and -not $running.HasExited) 'is not closed by a stable build' $r.Output
        Assert-Match $r.Output "still running from .* \(PID $($running.Id)\)" 'is reported at the end'
        Assert-Match $r.Output 'was started through .* which now leads to the new version' 'and what the moved link means for it'
    }
    finally { $running.Kill(); $running.WaitForExit() }

    # Somebody went back to the old version, runs it through the link, and then deletes the link to go on with the new one.
    [IO.Directory]::Delete($f.Link, $false)
    New-Item -ItemType Junction -Path $f.Link -Target "$($f.Root)\DiffusionNexusStudio-0.2.1.2" | Out-Null
    $running = Start-StandIn "$($f.Root)\DiffusionNexusStudio-0.2.1.2" $f.Link
    try {
        [IO.Directory]::Delete($f.Link, $false)
        $r = Invoke-Build $f
        Assert-True ($r.ExitCode -eq 0 -and $r.Output -match 'already installed, so nothing was built') 'an installed version is put right beside it' $r.Output
        Assert-Match $r.Output "still running from .* \(PID $($running.Id)\)" 'and it is reported then too'
    }
    finally { $running.Kill(); $running.WaitForExit() }
    $running = Start-StandIn "$($f.Root)\DiffusionNexusStudio-0.2.1.3"
    try {
        [IO.Directory]::Delete($f.Link, $false)
        $r = Invoke-Build $f
        Assert-True ($r.ExitCode -eq 0 -and $r.Output -notmatch 'still running') 'the installed version itself is no reason to close anything' $r.Output
    }
    finally { $running.Kill(); $running.WaitForExit() }
    Push-Commit $f 'four'
    $null = Invoke-Build $f @() @{ FAKE_JUNCTION_FAILS = '*.4' }
    $running = Start-StandIn "$($f.Root)\DiffusionNexusStudio-0.2.1.4"
    try {
        [IO.File]::WriteAllText($f.Log, '')
        Assert-BuildRefused (Invoke-Build $f) $f 'was never made current' 'in a version folder that never became current'
    }
    finally { $running.Kill(); $running.WaitForExit() }

    Write-Host 'Paths'
    $driveRoot = [IO.Path]::GetPathRoot($f.Root)
    $share = "\\localhost\$($driveRoot[0])$"
    $code = @"
`$root = $(ConvertTo-Literal $f.Root)
"below=`$(Test-PathUnder "`$root\a\b" `$root)"
"neighbour=`$(Test-PathUnder "`$(`$root)X\a" `$root)"
"itself=`$(Test-PathUnder `$root `$root)"
"orEqual=`$(Test-PathUnder "`$root\" `$root -OrEqual)"
[Environment]::CurrentDirectory = `$root
"driveRoot=`$(Test-PathUnder `$root $(ConvertTo-Literal $driveRoot))"
if (Test-Path -LiteralPath '$share') { "share=`$(Test-PathUnder ('$share' + `$root.Substring(2) + '\a') `$root)"; "shareRoot=`$(Test-PathUnder '$share\a' `$root)" }
else { 'share=True'; 'shareRoot=False'; 'no admin share here: not checked' }
`$serial = (Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='$($driveRoot[0]):'").VolumeSerialNumber
"serial=`$((Get-FolderId `$root).Split(':')[0] -ieq `$serial)"
"@
    $r = Invoke-Common $f $code
    foreach ($expected in 'below=True', 'neighbour=False', 'itself=False', 'orEqual=True', 'driveRoot=True', 'share=True', 'shareRoot=False', 'serial=True') {
        Assert-Match $r.Output "(?m)^$expected\s*$" $expected
    }
    if ($r.Output -match 'not checked') { Write-Host '        (no admin share on this PC: the share paths were not checked)' }

    Write-Host 'No message asks for a .ps1 to be typed'
    # A fresh Windows refuses it, and Windows PowerShell 5.1 cannot run this one at all.
    foreach ($name in '_common.ps1', 'build.ps1', 'README.md') {
        Assert-True (-not [IO.File]::ReadAllText("$scripts\$name").Contains('.\Scripts\build.ps1')) $name
    }

    Write-Host 'A one-off build through build.cmd'
    $f = New-BuildFixture
    $odd = "$($f.Base)\it's a [test] folder"
    $env:DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE = 'never'
    Push-Location -LiteralPath $f.Repo
    try {
        $output = & "$($f.Repo)\Scripts\build.cmd" -InstallDir $odd 2>&1; $code = $LASTEXITCODE
        Assert-True ($code -eq 0 -and (Test-Path -LiteralPath "$odd\$studio")) 'a folder with a space, an apostrophe and brackets' ($output -join "`n")

        # "C:\a b\" typed in a Command Prompt: the backslash makes the closing quote part of the path, and the next
        # switch too. PowerShell 7 doubles that backslash, so a .cmd file stands in for what was typed.
        [IO.File]::WriteAllText($f.Log, '')
        [IO.File]::WriteAllText("$($f.Base)\paste.cmd", "@.\Scripts\build.cmd -InstallDir `"$($f.Base)\a b\`" -SkipTests`r`n")
        $output = & "$($f.Base)\paste.cmd" 2>&1; $code = $LASTEXITCODE
        Assert-True ($code -eq 1 -and "$output" -match '-InstallDir holds a quote') 'a folder whose closing quote was swallowed is refused' ($output -join "`n")
        Assert-True ((Get-Log $f) -notmatch 'dotnet') 'and nothing is built' (Get-Log $f)

        # The command out of a message, pasted into PowerShell and into a Command Prompt, which keeps single quotes.
        New-Branch $f.Repo 'feature/x'
        $example = "$($f.Base)\it's printed"
        $r = Invoke-Build $f @() @{ FAKE_EXAMPLE = $example }
        $command = @($r.Output -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -like '.\Scripts\build.cmd -InstallDir*' })
        Assert-Equal ($command -join '|') ".\Scripts\build.cmd -InstallDir `"$example`"" 'a message names the whole command'
        $output = Invoke-Expression $command[0] 2>&1; $code = $LASTEXITCODE
        Assert-True ($code -eq 0 -and (Read-Marker $example).complete -eq $true) 'it runs in PowerShell as it is printed' ($output -join "`n")
        [IO.File]::WriteAllText("$($f.Base)\paste.cmd", "@$($command[0])`r`n")
        $output = & "$($f.Base)\paste.cmd" 2>&1; $code = $LASTEXITCODE
        Assert-True ($code -eq 0) 'and in a Command Prompt' ($output -join "`n")
    }
    finally { Pop-Location; $env:DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE = $null }
    $r = Invoke-Common $f 'Format-PathArgument ''C:\a b\''; Format-PathArgument ''C:\''; Format-PathArgument ''C:\it''''s $new'''
    Assert-Equal $r.Output "`"C:\a b`"`nC:\`n'C:\it''s `$new'" 'a folder in a message is quoted so that it can be typed'

    Write-Host 'build.cmd'
    # A stand-in build.ps1 that only ends with the code it is given. stdin is closed, so a wait ends at once
    # and shows as its "Press any key" line.
    $cmdDir = "$($f.Base)\cmd"
    [void][IO.Directory]::CreateDirectory($cmdDir)
    Copy-Item -LiteralPath "$scripts\build.cmd", "$scripts\_started-by-explorer.ps1" -Destination $cmdDir
    [IO.File]::WriteAllText("$cmdDir\build.ps1", 'param([int]$Code) exit $Code')
    function Invoke-Wrapper([int]$Code, $Pause) {
        $env:DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE = $Pause
        try { $output = $null | & "$cmdDir\build.cmd" $Code 2>&1; [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output -join "`n" } }
        finally { $env:DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE = $null }
    }
    foreach ($case in @(
            @{ Code = 0; Pause = $null;    Waits = $false; Name = 'a good build does not wait here' },
            @{ Code = 3; Pause = $null;    Waits = $true;  Name = 'a failed build waits' },
            @{ Code = 3; Pause = 'never '; Waits = $false; Name = '"never " with a space never waits' },
            @{ Code = 0; Pause = 'always'; Waits = $true;  Name = '"always" waits' })) {
        $r = Invoke-Wrapper $case.Code $case.Pause
        Assert-Equal $r.ExitCode $case.Code "$($case.Name) (exit $($case.Code))"
        Assert-True (($r.Output -match 'Press any key') -eq $case.Waits) $case.Name $r.Output
    }
    [IO.File]::WriteAllText("$cmdDir\args.cmd", "@call `"%~dp0build.cmd`" 5 C:\Builds(1)\x`r`n@exit /b %ERRORLEVEL%`r`n")
    [IO.File]::WriteAllText("$cmdDir\build.ps1", 'param([int]$Code, [string]$Folder) "folder=$Folder"; exit $Code')
    $output = $null | & "$cmdDir\args.cmd" 2>&1
    Assert-True ($LASTEXITCODE -eq 5 -and "$output" -match 'folder=C:\\Builds\(1\)\\x') 'a ) in an argument reaches the script' "$output"
    Assert-Match (Invoke-Wrapper 0 'perhaps').Output 'neither never nor always' 'another value is reported'
    Assert-True ([IO.File]::ReadAllText("$scripts\build.cmd") -notmatch '(?<!\r)\n') 'build.cmd has CRLF line endings'

    Write-Host 'Started by Explorer'
    # The helper names the process that has to have started the wrapper: this test's own pwsh stands in.
    $starter = (Get-Process -Id $PID).ProcessName + '.exe'
    [IO.File]::WriteAllText("$cmdDir\ask.cmd", "@pwsh -NoProfile -File `"%~dp0_started-by-explorer.ps1`" -StarterName $starter`r`n@exit /b %ERRORLEVEL%`r`n")
    & "$cmdDir\ask.cmd"
    Assert-Equal $LASTEXITCODE 0 'a cmd /c whose parent is the starter'
    [IO.File]::WriteAllText("$cmdDir\ask.cmd", "@pwsh -NoProfile -File `"%~dp0_started-by-explorer.ps1`"`r`n@exit /b %ERRORLEVEL%`r`n")
    & "$cmdDir\ask.cmd"
    Assert-Equal $LASTEXITCODE 1 'the same from a shell'
}
finally {
    # The links first: deleting a folder tree stops at a junction.
    foreach ($base in $script:FixtureRoots) {
        foreach ($root in 'stable', 'elsewhere') {
            if (Get-LinkTarget "$base\$root\DiffusionNexusStudio") { [IO.Directory]::Delete("$base\$root\DiffusionNexusStudio", $false) }
        }
        if (Get-LinkTarget "$base\alias") { [IO.Directory]::Delete("$base\alias", $false) }
    }
}
Complete-Tests
