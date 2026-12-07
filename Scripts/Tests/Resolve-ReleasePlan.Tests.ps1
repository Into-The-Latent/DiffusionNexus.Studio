#Requires -Version 7.2
# Tests for Scripts/Resolve-ReleasePlan.ps1, the branch and version rules of the release button.
# Run: pwsh -NoProfile -File Scripts/Tests/Resolve-ReleasePlan.Tests.ps1
# Exit code = number of failed assertions. CI runs every Scripts/Tests/*.Tests.ps1.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestKit.ps1')

$plan = Join-Path $PSScriptRoot '..' 'Resolve-ReleasePlan.ps1'

function Invoke-Plan([string]$Repo, [string]$Kind, [string]$Branch, [string]$Version = '', [string]$StableTags = '', [hashtable]$Environment = @{}) {
    $arguments = @('-Kind', $Kind, '-Branch', $Branch, '-Version', $Version, '-StableTags', $StableTags, '-RepoRoot', $Repo)
    Invoke-Script $plan $arguments $Environment
}

function Assert-Plan($Result, [string]$Version, [string]$Name) {
    Assert-True ($Result.ExitCode -eq 0) "$Name (exit 0)" $Result.Output
    Assert-Match $Result.Output "(?m)^version=$([regex]::Escape($Version))$" "$Name (version=$Version)"
    Assert-Match $Result.Output "(?m)^tag=v$([regex]::Escape($Version))$" "$Name (tag=v$Version)"
}

function Assert-Refused($Result, [string]$Pattern, [string]$Name) {
    Assert-True ($Result.ExitCode -eq 1) "$Name (exit 1)" $Result.Output
    Assert-Match $Result.Output "::error::.*$Pattern" "$Name (says why)"
}

Write-Host 'First release'
$repo = New-RepoFixture
Assert-Plan (Invoke-Plan $repo 'preview' 'main') '0.1.0' 'no tags, empty version -> 0.1.0'
Assert-Plan (Invoke-Plan $repo 'test' 'main') '0.1.0' 'test build with no tags -> 0.1.0'

Write-Host 'Next patch on main'
$repo = New-RepoFixture
Add-Tag $repo 'v0.1.0'; Add-Commit $repo 'two'; Add-Tag $repo 'v0.2.0'; Add-Commit $repo 'three'
Assert-Plan (Invoke-Plan $repo 'preview' 'main') '0.2.1' 'highest tag + 1 patch'
Add-Tag $repo 'v1.0.0-rc1'; Add-Tag $repo 'nightly'; Add-Tag $repo 'v0.10'
Assert-Plan (Invoke-Plan $repo 'preview' 'main') '0.2.1' 'non-plain tags are ignored'
Add-Tag $repo 'v0.10.0'
Assert-Plan (Invoke-Plan $repo 'stable' 'main') '0.10.1' 'versions compare as numbers, not text'

Write-Host 'Version input'
$repo = New-RepoFixture
Add-Tag $repo 'v0.3.0'; Add-Commit $repo 'next'
Assert-Plan (Invoke-Plan $repo 'preview' 'main' 'v0.4.0') '0.4.0' 'a leading v is accepted'
Assert-Plan (Invoke-Plan $repo 'preview' 'main' ' 0.4.0 ') '0.4.0' 'surrounding spaces are accepted'
Assert-Refused (Invoke-Plan $repo 'preview' 'main' '0.4') 'X\.Y\.Z' '0.4 is refused'
Assert-Refused (Invoke-Plan $repo 'preview' 'main' '0.4.0-beta') 'suffix' 'a suffix is refused'
Assert-Refused (Invoke-Plan $repo 'test' 'main' '0.4.0-beta') 'suffix' 'a suffix is refused for a test build too'
Assert-Plan (Invoke-Plan $repo 'preview' 'main' 'V0.4.0') '0.4.0' 'a leading capital V is accepted'
Assert-Refused (Invoke-Plan $repo 'preview' 'main' '0.04.1') 'leading zero' 'a leading zero is refused'
Assert-Refused (Invoke-Plan $repo 'test' 'main' '01.0.0') 'leading zero' 'a leading zero is refused for a test build too'
Assert-Refused (Invoke-Plan $repo 'preview' 'main' '99999999999.0.0') 'too large' 'a number beyond a version part is refused with a message'

Write-Host 'Branch rules'
$repo = New-RepoFixture
Add-Tag $repo 'v0.3.0'
New-Branch $repo 'feature/x'; Add-Commit $repo 'work'
Assert-Refused (Invoke-Plan $repo 'preview' 'feature/x') 'main' 'preview from a feature branch is refused'
Assert-Refused (Invoke-Plan $repo 'stable' 'feature/x' -StableTags 'v0.3.0') 'main' 'stable from a feature branch is refused'
Assert-Plan (Invoke-Plan $repo 'test' 'feature/x') '0.3.1' 'test build from a feature branch, empty version -> next patch'

Write-Host 'Existing and lower versions'
$repo = New-RepoFixture
Add-Tag $repo 'v0.3.0'; Add-Commit $repo 'two'; Add-Tag $repo 'v0.5.0'; Add-Commit $repo 'three'
Assert-Refused (Invoke-Plan $repo 'stable' 'main' '0.5.0' -StableTags 'v0.3.0') 'already exists' 'an existing tag is refused'
Assert-Refused (Invoke-Plan $repo 'preview' 'main' '0.4.0') 'higher than' 'a version below the highest tag on main is refused'
Assert-Plan (Invoke-Plan $repo 'test' 'main' '0.4.0') '0.4.0' 'a test build only needs a plain version'

Write-Host 'Hotfix'
$repo = New-RepoFixture
Add-Tag $repo 'v0.4.0'; Add-Commit $repo 'preview work'; Add-Tag $repo 'v0.5.0'; Add-Commit $repo 'more'
New-Branch $repo 'hotfix/crash' 'v0.4.0'; Add-Commit $repo 'the fix'
Assert-Plan (Invoke-Plan $repo 'stable' 'hotfix/crash' -StableTags 'v0.4.0') '0.4.1' 'hotfix, empty version -> last Stable + 1 patch'
Assert-Plan (Invoke-Plan $repo 'stable' 'hotfix/crash' '0.4.1' -StableTags 'v0.4.0') '0.4.1' 'hotfix 0.4.1 accepted below the Preview'
Assert-Refused (Invoke-Plan $repo 'stable' 'hotfix/crash' '0.4.0' -StableTags 'v0.4.0') 'already exists|higher than' 'hotfix at the last Stable is refused'
Assert-Refused (Invoke-Plan $repo 'preview' 'hotfix/crash' -StableTags 'v0.4.0') 'main' 'preview from a hotfix branch is refused'
Assert-Plan (Invoke-Plan $repo 'test' 'hotfix/crash' -StableTags 'v0.4.0') '0.4.1' 'test build from a hotfix branch -> last Stable + 1 patch'

Write-Host 'Hotfix branch not started from the last Stable'
$repo = New-RepoFixture
Add-Tag $repo 'v0.4.0'; Add-Commit $repo 'two'; Add-Tag $repo 'v0.4.1'
New-Branch $repo 'hotfix/old' 'v0.4.0'; Add-Commit $repo 'fix on the old one'
Assert-Refused (Invoke-Plan $repo 'stable' 'hotfix/old' -StableTags 'v0.4.0,v0.4.1') 'v0\.4\.1' 'a hotfix branch without the latest Stable tag is refused'

Write-Host 'Hotfix with no Stable release'
$repo = New-RepoFixture
Add-Tag $repo 'v0.1.0'
New-Branch $repo 'hotfix/early'; Add-Commit $repo 'fix'
Assert-Refused (Invoke-Plan $repo 'stable' 'hotfix/early') 'no Stable release' 'a hotfix with no Stable release is refused'

Write-Host 'GITHUB_OUTPUT'
$repo = New-RepoFixture
$outFile = Join-Path $repo 'github output.txt'
[IO.File]::WriteAllText($outFile, '')
$result = Invoke-Plan $repo 'preview' 'main' -Environment @{ GITHUB_OUTPUT = $outFile }
Assert-Plan $result '0.1.0' 'plan with GITHUB_OUTPUT'
$written = [IO.File]::ReadAllText($outFile)
Assert-Match $written '(?m)^version=0\.1\.0\r?$' 'GITHUB_OUTPUT holds the version'
Assert-Match $written '(?m)^tag=v0\.1\.0\r?$' 'GITHUB_OUTPUT holds the tag'

Complete-Tests
