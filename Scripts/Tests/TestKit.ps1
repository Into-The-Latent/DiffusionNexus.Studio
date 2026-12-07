# Shared by Scripts/Tests/*.Tests.ps1 - dot-source it. Plain pwsh, no Pester: the scripts under test
# need nothing Pester adds, and CI then needs nothing but pwsh and git. Modelled on the installer's
# Scripts/Tests/TestKit.ps1.
#
# Every fixture is a throwaway git repo in a folder whose name holds a SPACE, an APOSTROPHE and
# SQUARE BRACKETS, so every test also proves that paths are passed as arguments, never pasted into
# command text, and never handed to a -Path parameter (which reads [x] as a wildcard).

$script:Passed = 0
$script:Failed = 0
$script:FixtureRoots = [System.Collections.Generic.List[string]]::new()

function Invoke-FixtureGit([string]$Dir, [string[]]$GitArgs) {
    $output = & git -C $Dir -c core.autocrlf=false -c commit.gpgsign=false -c tag.gpgsign=false `
        -c user.name=studio-test -c user.email=studio-test@example.invalid @GitArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw "git $($GitArgs -join ' ') failed in ${Dir}:`n$($output -join "`n")" }
    $output
}

# A repo on main with one commit.
function New-RepoFixture {
    $root = Join-Path ([IO.Path]::GetTempPath()) ("studio o'test [x]-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $script:FixtureRoots.Add($root)
    [void][IO.Directory]::CreateDirectory($root)
    Invoke-FixtureGit $root @('init', '--quiet', '--initial-branch=main') | Out-Null
    Add-Commit $root 'initial'
    $root
}

function Add-Commit([string]$Repo, [string]$Message) {
    Invoke-FixtureGit $Repo @('commit', '--quiet', '--allow-empty', '-m', $Message) | Out-Null
}

function Add-Tag([string]$Repo, [string]$Tag) {
    Invoke-FixtureGit $Repo @('tag', $Tag) | Out-Null
}

# Creates and checks out a branch, from HEAD or from -From.
function New-Branch([string]$Repo, [string]$Name, [string]$From = 'HEAD') {
    Invoke-FixtureGit $Repo @('checkout', '--quiet', '-b', $Name, $From) | Out-Null
}

function Switch-Branch([string]$Repo, [string]$Name) {
    Invoke-FixtureGit $Repo @('checkout', '--quiet', $Name) | Out-Null
}

# Runs a script in a child pwsh with its arguments as an array (never pasted into command text).
# Returns the exit code and the combined output as one string.
function Invoke-Script([string]$Script, [string[]]$Arguments, [hashtable]$Environment = @{}) {
    $saved = @{}
    foreach ($key in $Environment.Keys) {
        $saved[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $Environment[$key])
    }
    try {
        $output = & pwsh -NoProfile -NonInteractive -File $Script @Arguments 2>&1
        [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = ($output | ForEach-Object { "$_" }) -join "`n" }
    }
    finally {
        foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
    }
}

function Assert-True([bool]$Condition, [string]$Name, [string]$Detail = '') {
    if ($Condition) {
        $script:Passed++
        Write-Host "  PASS  $Name" -ForegroundColor Green
    }
    else {
        $script:Failed++
        Write-Host "  FAIL  $Name" -ForegroundColor Red
        if ($Detail) { Write-Host ($Detail -split "`n" | ForEach-Object { "        $_" } | Out-String) }
    }
}

function Assert-Equal($Actual, $Expected, [string]$Name) {
    Assert-True ($Actual -ceq $Expected) $Name "expected: $Expected`nactual:   $Actual"
}

function Assert-Match([string]$Actual, [string]$Pattern, [string]$Name) {
    Assert-True ($Actual -match $Pattern) $Name "pattern: $Pattern`nactual:  $Actual"
}

# Removes the fixtures and exits with the number of failed assertions.
function Complete-Tests {
    foreach ($root in $script:FixtureRoots) {
        try {
            # git writes its objects read-only, and Directory.Delete refuses read-only files.
            Get-ChildItem -LiteralPath $root -Recurse -Force -File | ForEach-Object { $_.Attributes = 'Normal' }
            [IO.Directory]::Delete($root, $true)
        }
        catch { Write-Host "  (could not remove $root)" }
    }
    Write-Host ''
    Write-Host "$script:Passed passed, $script:Failed failed"
    exit $script:Failed
}
