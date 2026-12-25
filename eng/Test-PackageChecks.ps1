#Requires -Version 7.0
# CI-only static checks. Never execute a packaged program on the build runner.
[CmdletBinding()]
param([string]$Folder = (Join-Path $PSScriptRoot '../artifacts/distribution'))
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$archives = @(Get-ChildItem -LiteralPath $Folder -File -Filter 'PeriDock-*-win-x64-*.zip')
if (!$archives.Count) { throw 'No packages found.' }

# Exercise cleanup in a throwaway checkout. Never change the actual package set.
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\','/')
$testRoot = [IO.Directory]::CreateTempSubdirectory('peridock-retention-').FullName
try {
    $eng = (New-Item -ItemType Directory -Path "$testRoot/eng").FullName
    $dist = (New-Item -ItemType Directory -Path "$testRoot/artifacts/distribution" -Force).FullName
    Copy-Item -LiteralPath "$PSScriptRoot/Limit-PreviewHistory.ps1" -Destination $eng
    Set-Content -LiteralPath "$testRoot/Directory.Build.props" -Value '<Project><PropertyGroup><Version>0.4.0-preview.12</Version></PropertyGroup></Project>'
    foreach ($n in 8..13) {
        $name = "PeriDock-0.4.0-preview.$n-win-x64-self-contained.zip"
        Set-Content -LiteralPath "$dist/$name" -Value "fixture $n"
        $sha = (Get-FileHash -LiteralPath "$dist/$name").Hash
        Set-Content -LiteralPath "$dist/$name.sha256" -Value "$sha  $name"
    }
    $alternate = 'PeriDock-0.4.0-preview.11-win-x64-desktop-runtime.zip'
    $old = 'PeriDock-0.4.0-preview.8-win-x64-setup.exe'
    $unrelated = 'PeriDock-0.4.0-preview.8-win-x64-notes.txt'
    $stable = 'PeriDock-0.3.0-win-x64-self-contained.zip'
    foreach ($name in $alternate, $old, $unrelated, $stable) {
        Set-Content -LiteralPath "$dist/$name" -Value 'fixture'
    }
    try {
        & "$eng/Limit-PreviewHistory.ps1"
        throw 'Expected a missing checksum to block cleanup.'
    } catch {
        if ($_.Exception.Message -notlike 'Invalid retained package checksum*') { throw }
    }
    if (@(Get-ChildItem -LiteralPath $dist).Count -ne 16) { throw 'Partial cleanup before verification.' }
    $sha = (Get-FileHash -LiteralPath "$dist/$alternate").Hash
    Set-Content -LiteralPath "$dist/$alternate.sha256" -Value "$sha  $alternate"
    & "$eng/Limit-PreviewHistory.ps1"
    & "$eng/Limit-PreviewHistory.ps1"
    $left = @(Get-ChildItem -LiteralPath $dist -File -Name)
    if ($left.Count -ne 14 -or ($left -like '*-preview.8-*' | Where-Object { $_ -ne $unrelated }) -or $stable -notin $left -or
        $unrelated -notin $left -or $alternate -notin $left) { throw 'Incorrect preview retention.' }
} finally {
    $testDir = Get-Item -LiteralPath $testRoot -Force
    if ($testDir.Parent.FullName -eq $temp -and $testDir.Name.StartsWith('peridock-retention-') -and
        !($testDir.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        !(Get-ChildItem -LiteralPath $testRoot -Attributes ReparsePoint -Recurse -Force)) {
        Remove-Item -LiteralPath $testDir.FullName -Recurse -Force
    }
}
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
