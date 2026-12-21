#Requires -Version 7.0
# CI-only static checks. Never execute a packaged program on the build runner.
[CmdletBinding()]
param([string]$Folder = (Join-Path $PSScriptRoot '../artifacts/distribution'))
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$archives = @(Get-ChildItem -LiteralPath $Folder -File -Filter 'PeriDock-*-win-x64-*.zip')
if (!$archives.Count) { throw 'No packages found.' }
foreach ($archive in $archives) {
    $expected = (Get-Content -LiteralPath ($archive.FullName + '.sha256') -Raw).Trim() -split '\s+'
    if ($expected.Count -ne 2 -or $expected[1] -cne $archive.Name) { throw 'Malformed checksum file.' }
    $verification = @{
        Package = $archive.FullName
        ExpectedSha256 = $expected[0]
    }
    $result = & "$PSScriptRoot/Test-WindowsPackage.ps1" @verification
    if ($result.SmokeRequested -or $null -ne $result.SmokeExitCode -or
        $result.SelfContained -ne $archive.Name.EndsWith('-self-contained.zip') -or
        !$result.AsInvokerManifest) { throw 'Unexpected package metadata.' }
    $result | ConvertTo-Json -Compress
    $verification.ExpectedSha256 = '0' * 64
    try {
        $null = & "$PSScriptRoot/Test-WindowsPackage.ps1" @verification
        throw 'An invalid checksum was not rejected.'
    } catch {
        if ($_.Exception.Message -ne 'ZIP checksum mismatch.') { throw }
    }
    try {
        $null = & "$PSScriptRoot/Test-WindowsPackage.ps1" @verification -LaunchSmoke
        throw 'Expected explicit directory guard.'
    } catch {
        if ($_.Exception.Message -ne 'Smoke requires a separately extracted directory.') { throw }
    }
}
