# The licence rules of Scripts/Generate-ThirdPartyNotices.ps1, as pure functions so they can be tested
# alone (Scripts/Tests/LicensePolicy.Tests.ps1). Dot-source it.
#
# The owner's goal: only open-source software that is free for commercial use. A package passes when its
# SPDX expression evaluates to allowed against Scripts/license-data/allowed-licenses.json, or when
# Scripts/license-data/exceptions.json names it - and an exception is always the owner's written decision.

# True when an SPDX licence expression is allowed: OR needs one allowed side, AND needs both, and for
# "X WITH exception" the licence X decides (an exception only ever grants more). Anything that does not
# parse - an empty string, npm's "SEE LICENSE IN ...", a dangling operator - is not allowed.
function Test-LicenseExpression([string]$Expression, [string[]]$Allowed) {
    $tokens = [System.Collections.Generic.List[string]]::new()
    foreach ($m in [regex]::Matches($Expression, '\(|\)|[^\s()]+')) { $tokens.Add($m.Value) }
    if ($tokens.Count -eq 0) { return $false }

    $state = @{ Pos = 0; Tokens = $tokens; Allowed = $Allowed; Failed = $false }
    $result = Read-OrExpression $state
    if ($state.Failed -or $state.Pos -ne $tokens.Count) { return $false }
    return $result
}

function Read-OrExpression($State) {
    $value = Read-AndExpression $State
    while (-not $State.Failed -and $State.Pos -lt $State.Tokens.Count -and $State.Tokens[$State.Pos] -ieq 'OR') {
        $State.Pos++
        $right = Read-AndExpression $State
        $value = $value -or $right
    }
    $value
}

function Read-AndExpression($State) {
    $value = Read-Term $State
    while (-not $State.Failed -and $State.Pos -lt $State.Tokens.Count -and $State.Tokens[$State.Pos] -ieq 'AND') {
        $State.Pos++
        $right = Read-Term $State
        $value = $value -and $right
    }
    $value
}

function Read-Term($State) {
    if ($State.Pos -ge $State.Tokens.Count) { $State.Failed = $true; return $false }
    $token = $State.Tokens[$State.Pos]

    if ($token -eq '(') {
        $State.Pos++
        $value = Read-OrExpression $State
        if ($State.Pos -ge $State.Tokens.Count -or $State.Tokens[$State.Pos] -ne ')') { $State.Failed = $true; return $false }
        $State.Pos++
        return $value
    }

    if ($token -in @(')') -or $token -ieq 'AND' -or $token -ieq 'OR' -or $token -ieq 'WITH') { $State.Failed = $true; return $false }

    $State.Pos++
    if ($State.Pos -lt $State.Tokens.Count -and $State.Tokens[$State.Pos] -ieq 'WITH') {
        $State.Pos++
        if ($State.Pos -ge $State.Tokens.Count) { $State.Failed = $true; return $false }
        $State.Pos++
    }

    # A trailing "+" (GPL-2.0+) is part of the id; -contains compares case-insensitively.
    return [bool]($State.Allowed -contains $token)
}

# The SPDX id a licence URL stands for, from Scripts/license-data/license-urls.json, or $null. Older
# NuGet packages declare only a <licenseUrl>; a mapping may be added only when the linked text IS a
# licence on the allow-list.
function Resolve-LicenseFromUrl([string]$Url, [hashtable]$Map) {
    if (-not $Url) { return $null }
    $key = $Url.Trim().TrimEnd('/')
    if (-not $key) { return $null }
    foreach ($entry in $Map.GetEnumerator()) {
        if ($entry.Key.Trim().TrimEnd('/') -ieq $key) { return $entry.Value }
    }
    $null
}

# The exceptions.json entry for a package, or $null. Matches the package name case-insensitively and
# the version exactly, or any version when the entry says "*".
function Find-LicenseException([string]$Name, [string]$Version, [object[]]$Exceptions) {
    foreach ($e in @($Exceptions)) {
        if (-not $e) { continue }
        if ($e.package -ine $Name) { continue }
        if ($e.version -eq '*' -or $e.version -eq $Version) { return $e }
    }
    $null
}
