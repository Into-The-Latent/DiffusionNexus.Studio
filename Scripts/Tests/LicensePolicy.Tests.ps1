#Requires -Version 7.2
# Tests for Scripts/LicensePolicy.ps1: SPDX expressions against the allow-list, licence URLs, exceptions.
# Run: pwsh -NoProfile -File Scripts/Tests/LicensePolicy.Tests.ps1
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestKit.ps1')
. (Join-Path $PSScriptRoot '..' 'LicensePolicy.ps1')

$allowed = @('MIT', 'Apache-2.0', 'BSD-2-Clause', 'BSD-3-Clause', 'ISC', 'Zlib', '0BSD', 'Unlicense', 'CC0-1.0', 'BlueOak-1.0.0', 'Python-2.0')

Write-Host 'Expressions'
Assert-True (Test-LicenseExpression 'MIT' $allowed) 'MIT is allowed'
Assert-True (-not (Test-LicenseExpression 'GPL-3.0-only' $allowed)) 'GPL-3.0-only is not allowed'
Assert-True (Test-LicenseExpression 'MIT OR GPL-3.0-only' $allowed) 'OR: one allowed side is enough'
Assert-True (-not (Test-LicenseExpression 'MIT AND LGPL-2.1-only' $allowed)) 'AND: both sides must be allowed'
Assert-True (Test-LicenseExpression '(Apache-2.0 OR MIT) AND BSD-3-Clause' $allowed) 'parentheses'
Assert-True (-not (Test-LicenseExpression '(GPL-2.0-only OR LGPL-2.1-only) AND MIT' $allowed)) 'parentheses, nothing allowed in the group'
Assert-True (Test-LicenseExpression 'Apache-2.0 WITH LLVM-exception' $allowed) 'WITH: the licence before WITH decides'
Assert-True (Test-LicenseExpression 'mit' $allowed) 'ids compare case-insensitively'
Assert-True (Test-LicenseExpression ' MIT ' $allowed) 'surrounding spaces'
Assert-True (-not (Test-LicenseExpression '' $allowed)) 'an empty expression is not allowed'
Assert-True (-not (Test-LicenseExpression 'MIT OR' $allowed)) 'a broken expression is not allowed'
Assert-True (-not (Test-LicenseExpression 'SEE LICENSE IN LICENSE.txt' $allowed)) 'npm "SEE LICENSE IN" is not an allowed id'

Write-Host 'Licence URLs'
$map = @{ 'https://raw.githubusercontent.com/xunit/xunit/master/license.txt' = 'Apache-2.0' }
Assert-Equal (Resolve-LicenseFromUrl 'https://raw.githubusercontent.com/xunit/xunit/master/license.txt' $map) 'Apache-2.0' 'URL found'
Assert-Equal (Resolve-LicenseFromUrl ' https://raw.githubusercontent.com/xunit/xunit/master/license.txt/ ' $map) 'Apache-2.0' 'URL found with a trailing slash and spaces'
Assert-Equal (Resolve-LicenseFromUrl 'https://example.invalid/license' $map) $null 'unknown URL'
Assert-Equal (Resolve-LicenseFromUrl '' $map) $null 'empty URL'

Write-Host 'Exceptions'
$exceptions = @(
    [pscustomobject]@{ package = '7-Zip nsis7z plugin'; version = '*'; license = 'LGPL-2.1-only' },
    [pscustomobject]@{ package = 'Some.Package'; version = '1.2.3'; license = 'MPL-2.0' }
)
Assert-True ($null -ne (Find-LicenseException '7-zip NSIS7Z plugin' '19.0' $exceptions)) 'matched by * and case-insensitively'
Assert-True ($null -ne (Find-LicenseException 'Some.Package' '1.2.3' $exceptions)) 'matched by exact version'
Assert-True ($null -eq (Find-LicenseException 'Some.Package' '1.2.4' $exceptions)) 'another version is not matched'
Assert-True ($null -eq (Find-LicenseException 'Other' '1.0.0' $exceptions)) 'another package is not matched'

Complete-Tests
