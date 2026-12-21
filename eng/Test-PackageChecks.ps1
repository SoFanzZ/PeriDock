#Requires -Version 7.0
# CI-only static checks. Never execute a packaged program on the build runner.
[CmdletBinding()]
param([string]$Folder = (Join-Path $PSScriptRoot '../artifacts/distribution'))
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$archives = @(Get-ChildItem -LiteralPath $Folder -File -Filter 'PeriDock-*-win-x64-*.zip')
if (!$archives.Count) { throw 'No packages found.' }
# Only zero-length synthetic entries go into these negative cases.
foreach ($forbidden in 'Microsoft.Extensions.TimeProvider.Testing.dll','settings.json.bak','history-v1.json.tmp',
                        'fixtures/replay.json','measurements/1/summary.json','monitor.json','samples.csv') {
    $bad = Join-Path ([IO.Path]::GetTempPath()) ('peridock-unexpected-' + [Guid]::NewGuid().ToString('N') + '.zip')
    try {
        $bundle = [IO.Compression.ZipFile]::Open($bad, [IO.Compression.ZipArchiveMode]::Create)
        try { $null = $bundle.CreateEntry("PeriDock/$forbidden") } finally { $bundle.Dispose() }
        $sha = (Get-FileHash -LiteralPath $bad -Algorithm SHA256).Hash
        try {
            $null = & "$PSScriptRoot/Test-WindowsPackage.ps1" -Package $bad -ExpectedSha256 $sha
            throw 'Unexpected acceptance of test files or private state.'
        } catch {
            if ($_.Exception.Message -ne 'Unexpected development files in ZIP.') { throw }
        }
    } finally {
        if (Test-Path -LiteralPath $bad -PathType Leaf) { Remove-Item -LiteralPath $bad -Force }
    }
}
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
        !$result.AsInvokerManifest -or $result.EmulatedTarget -or $result.HostArchitecture -ne 'X64') {
        throw 'Unexpected package metadata.'
    }
    try {
        $null = & "$PSScriptRoot/Test-WindowsPackage.ps1" @verification -RequireArm64Emulation
        throw 'Unexpected acceptance of an x64 host as ARM64.'
    } catch {
        if ($_.Exception.Message -ne 'Expected a Windows 11 ARM64 compatibility host.') { throw }
    }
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
