# Shared by Update-CatalogSeed.Tests.ps1 and Test-CatalogSeed.Tests.ps1 - dot-source it instead of TestKit.ps1, which it
# loads. Taken over from the installer's TestKit.ps1 (2026-12-27, #117): a repo that carries the seed, and the catalog
# repo's GitHub Releases, served over local HTTP so the path under test is the real one (a download, a redirect, a 404).
#   <Releases>\download\vN\{manifest.json,catalog.zip}   = the assets of release vN
#   <Releases>\latest                                    = a text file naming the tag releases/latest redirects to

. (Join-Path $PSScriptRoot 'TestKit.ps1')
$script:ReleaseServers = [System.Collections.Generic.List[object]]::new()

# -Port is the first port tried (0: probe a free one). Another process can take a probed port before
# the listener binds it, on a busy runner or with test files running in parallel, so a bind that
# fails moves to a newly probed port instead of failing the case.
function Start-ReleaseServer([string]$Root, [int]$Port = 0) {
    $listener = $null
    for ($attempt = 1; -not $listener; $attempt++) {
        if (-not $Port) {
            $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
            $probe.Start(); $Port = $probe.LocalEndpoint.Port; $probe.Stop()
        }
        $candidate = [System.Net.HttpListener]::new()
        $candidate.Prefixes.Add("http://127.0.0.1:$Port/")
        try { $candidate.Start(); $listener = $candidate }
        catch [System.Net.HttpListenerException] {
            $candidate.Close()
            if ($attempt -ge 10) { throw "no free port for the fixture release server after $attempt attempts: $($_.Exception.Message)" }
            $Port = 0
        }
    }
    # A runspace of its own, not Start-ThreadJob: thread jobs are throttled to five at a time, and
    # every server here blocks in GetContext for the whole run, so the sixth fixture would never
    # be served and every download from it would time out.
    $serve = {
        param($listener, $root)
        while ($listener.IsListening) {
            try { $context = $listener.GetContext() } catch { break }
            $response = $context.Response
            $path = $context.Request.Url.AbsolutePath
            $latest = Join-Path $root 'releases' 'latest'
            if ($path -match '^/releases/latest/download/(.+)$' -and (Test-Path -LiteralPath $latest -PathType Leaf)) {
                $tag = (Get-Content -LiteralPath $latest -Raw).Trim()
                $response.StatusCode = 302
                $response.RedirectLocation = "/releases/download/$tag/$($Matches[1])"
            } else {
                $file = Join-Path $root ($path.TrimStart('/') -replace '/', [IO.Path]::DirectorySeparatorChar)
                if (Test-Path -LiteralPath $file -PathType Leaf) {
                    $bytes = [IO.File]::ReadAllBytes($file)
                    $response.ContentLength64 = $bytes.Length
                    $response.OutputStream.Write($bytes, 0, $bytes.Length)
                } else { $response.StatusCode = 404 }
            }
            $response.Close()
        }
    }
    $shell = [powershell]::Create()
    [void]$shell.AddScript($serve.ToString()).AddArgument($listener).AddArgument($Root)
    $handle = $shell.BeginInvoke()
    $server = [pscustomobject]@{ Url = "http://127.0.0.1:$Port/releases"; Listener = $listener; Shell = $shell; Handle = $handle }
    $script:ReleaseServers.Add($server)
    $server
}

function New-CatalogFixture {
    $root = Join-Path ([IO.Path]::GetTempPath()) ("studio o'test [x]-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $script:FixtureRoots.Add($root)
    $fixture = [pscustomobject]@{ Root = $root; Repo = Join-Path $root 'repo' }
    New-Item -ItemType Directory -Path $fixture.Repo | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $root 'releases') | Out-Null
    $fixture | Add-Member -NotePropertyName Releases -NotePropertyValue (Join-Path $root 'releases')
    $fixture | Add-Member -NotePropertyName ReleaseUrl -NotePropertyValue (Start-ReleaseServer $root).Url
    $fixture
}

# One packed release, as the catalog CI writes it: catalog.zip holding the content given, and the
# manifest with the zip's sha256. -Commit defaults to a sha derived from the version, so two
# versions never share one; two packs of the same version with different -Content share version
# and commit and differ in bytes, like a re-pack.
function Publish-CatalogRelease($Fixture, [int]$Version, [string]$Commit, [string]$Channel = 'Stable', [string]$Content, [switch]$NotLatest, [string[]]$Workloads = @(), [string]$Tag = "v$Version") {
    $dir = Join-Path $Fixture.Releases 'download' $Tag
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $stage = Join-Path $dir 'stage'
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    if (-not $Content) { $Content = "catalog v$Version" }
    Set-Content -LiteralPath (Join-Path $stage 'catalog.json') -Value "{ `"schemaVersion`": 1, `"content`": `"$Content`" }"
    $zip = Join-Path $dir 'catalog.zip'
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }   # a re-pack of the same version
    # ZipFile, not Compress-Archive: the latter globs its destination, and [x] in the fixture path breaks it.
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
    Remove-Item -LiteralPath $stage -Recurse -Force
    if (-not $Commit) { $Commit = ('{0:x8}' -f $Version) * 5 }
    Write-CatalogManifest $dir -Version $Version -Commit $Commit -Channel $Channel -Workloads $Workloads -Sha256 (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    if (-not $NotLatest) { Set-Content -LiteralPath (Join-Path $Fixture.Releases 'latest') -Value "v$Version" -NoNewline }
    $dir
}

function Write-CatalogManifest([string]$Dir, [int]$Version, [string]$Commit, [string]$Channel, [string]$Sha256, [string[]]$Workloads = @()) {
    $manifest = [ordered]@{
        schemaVersion = 1; catalogVersion = $Version; channel = $Channel; commit = $Commit
        generatedAt = '2026-09-25T14:15:43.8266732+00:00'
        archive = [ordered]@{ name = 'catalog.zip'; sha256 = $Sha256; bytes = (Get-Item -LiteralPath (Join-Path $Dir 'catalog.zip')).Length }
        workloads = @($Workloads | ForEach-Object { [ordered]@{ id = $_; name = "Workload $_" } }); workflows = @()
    }
    Set-Content -LiteralPath (Join-Path $Dir 'manifest.json') -Value ($manifest | ConvertTo-Json -Depth 5) -NoNewline
}

# The checkout of the fixture carrying the seed the way the real one does: a git repo with
# both files committed under src/DiffusionNexus.Studio.Engine/Assets/Catalog (the gate refuses an
# uncommitted seed, so -Uncommitted is the case, not the default).
function Set-CatalogSeed($Fixture, [string]$From, [switch]$Uncommitted) {
    $seed = Join-Path $Fixture.Repo 'src' 'DiffusionNexus.Studio.Engine' 'Assets' 'Catalog'
    New-Item -ItemType Directory -Force -Path $seed | Out-Null
    Copy-Item -LiteralPath (Join-Path $From 'manifest.json'), (Join-Path $From 'catalog.zip') -Destination $seed -Force
    if (-not (Test-Path -LiteralPath (Join-Path $Fixture.Repo '.git'))) {
        Invoke-FixtureGit $Fixture.Repo @('init', '--quiet', '--initial-branch=main')
    }
    if (-not $Uncommitted) {
        Invoke-FixtureGit $Fixture.Repo @('add', '--', 'src/DiffusionNexus.Studio.Engine/Assets/Catalog')
        Invoke-FixtureGit $Fixture.Repo @('commit', '--quiet', '-m', 'chore(catalog): embed the seed')
    }
    $seed
}

# Runs Test-CatalogSeed.ps1 in a child pwsh.
function Invoke-CatalogSeedCheck($Fixture, [string[]]$ExtraArgs = @(), [string]$ReleaseBase = $Fixture.ReleaseUrl) {
    $check = Join-Path $PSScriptRoot '..' 'Test-CatalogSeed.ps1'
    $output = & pwsh -NoProfile -File $check -RepoRoot $Fixture.Repo -ReleaseBase $ReleaseBase @ExtraArgs 2>&1
    [pscustomobject]@{ ExitCode = $LASTEXITCODE; Text = ($output | ForEach-Object { "$_" }) -join "`n" }
}

function Test-Case([string]$Name, [scriptblock]$Body) {
    try {
        & $Body
        Assert-True $true $Name
    } catch {
        Assert-True $false $Name $_.Exception.Message
    }
}

function Assert-Result($Result, [int]$ExitCode, [string[]]$Contains = @(), [string[]]$Lacks = @()) {
    if ($Result.ExitCode -ne $ExitCode) { throw "exit code $($Result.ExitCode), expected $ExitCode. Output:`n$($Result.Text)" }
    foreach ($text in $Contains) { if (-not $Result.Text.Contains($text)) { throw "output lacks '$text'. Output:`n$($Result.Text)" } }
    foreach ($text in $Lacks) { if ($Result.Text.Contains($text)) { throw "output should not contain '$text'. Output:`n$($Result.Text)" } }
}

# Throws, so that a case ends at its first difference (TestKit's Assert-Equal counts and goes on).
function Assert-Same($Actual, $Expected, [string]$What) {
    if ("$Actual" -ne "$Expected") { throw "$What was '$Actual', expected '$Expected'" }
}

function Assert-Like([string]$Actual, [string]$Pattern, [string]$What) {
    if ($Actual -notlike $Pattern) { throw "$What did not match '$Pattern'. Was:`n$Actual" }
}

function Complete-CatalogTests {
    foreach ($server in $script:ReleaseServers) {
        $server.Listener.Stop(); $server.Listener.Close()
        $server.Shell.Stop(); $server.Shell.Dispose()
    }
    Complete-Tests
}
