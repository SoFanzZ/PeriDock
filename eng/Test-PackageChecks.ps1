#Requires -Version 7.0
# CI-only static checks. Never execute a packaged program on the build runner.
[CmdletBinding()]
param([string]$Folder = (Join-Path $PSScriptRoot '../artifacts/distribution'))
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$archives = @(Get-ChildItem -LiteralPath $Folder -File -Filter 'PeriDock-*-win-x64-*.zip')
if (!$archives.Count) { throw 'No packages found.' }

# Older local previews may have only the compact variant.
$pairs = @(foreach ($archive in $archives) {
    if ($archive.Name -cnotmatch '^PeriDock-(?<version>.+)-win-x64-desktop-runtime\.zip$') { continue }
    $version = $Matches.version
    $peer = Join-Path $Folder "PeriDock-$version-win-x64-self-contained.zip"
    if (Test-Path -LiteralPath $peer -PathType Leaf) {
        @{ Version = $version; DesktopRuntime = $archive.FullName; SelfContained = $peer }
    }
})
$pairCheck = Join-Path $PSScriptRoot 'Test-PortablePair.ps1'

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

    # Use a real package in the scratch directory. Never start it or touch a live recording.
    $sample = $archives | Sort-Object Length | Select-Object -First 1
    $verify = Join-Path $PSScriptRoot 'Test-WindowsPackage.ps1'
    $inputs = @{
        Package = $sample.FullName
        ExpectedSha256 = ((Get-Content -LiteralPath ($sample.FullName + '.sha256') -Raw).Trim() -split '\s+')[0]
    }
    $null = & $verify @inputs
    $expanded = Join-Path $testRoot 'expanded'
    [IO.Compression.ZipFile]::ExtractToDirectory($sample.FullName, $expanded)
    $program = Join-Path $expanded 'PeriDock'
    $records = Join-Path $program 'measurements'
    $session = [IO.Directory]::CreateDirectory((Join-Path $records '20261226-060000')).FullName
    $token = [guid]::NewGuid().ToString('N')
    foreach ($file in 'summary.json','samples.csv','monitor.json','monitor.json.tmp',"monitor.json.tmp-$token") {
        Set-Content -LiteralPath (Join-Path $session $file) -Value 'fixture'
    }
    $checked = & $verify @inputs -Directory $program
    if (!$checked.DirectoryCompared -or $checked.SmokeRequested -or $checked.UiSmokeRequested -or
        $null -ne $checked.SmokeExitCode -or $null -ne $checked.UiSmokeExitCode) {
        throw 'Expected a static directory check.'
    }
    $parsedVersion = $null
    $expectedUi = [semver]::TryParse($checked.ProductVersion, [ref]$parsedVersion) -and
        $parsedVersion -ge [semver]'1.2.0-preview.4'
    if ($checked.UiSmokeSupported -ne $expectedUi) { throw 'Unexpected UI-only capability.' }
    . "$PSScriptRoot/ProgramIdentity.ps1"
    $programHashes = Get-PeriDockProgramHashes $program
    $runtime = if (Test-Path -LiteralPath "$program/runtime/PeriDock.dll") { "$program/runtime" } else { $program }
    if ($programHashes.'PeriDock.exe' -cne (Get-FileHash -LiteralPath "$program/PeriDock.exe").Hash -or
        $programHashes.'PeriDock.dll' -cne (Get-FileHash -LiteralPath "$runtime/PeriDock.dll").Hash) {
        throw 'Measurement program hashes do not match the packaged launcher and managed entry point.'
    }
    foreach ($option in @(@{LaunchUiSmoke=$true}, @{LaunchSmoke=$true}, @{LaunchSmoke=$true; LaunchUiSmoke=$true})) {
        $message = if ($option.Count -eq 2) { 'Choose either UI-only or discovery smoke.' }
                   else { 'Smoke requires a separately extracted directory.' }
        try {
            $null = & $verify @inputs @option
            throw 'Expected smoke option guard.'
        } catch {
            if ($_.Exception.Message -ne $message) { throw }
        }
    }

    # Exercise pair failures once on a scratch copy. Leave original archives untouched.
    if ($pairs.Count) {
        $fixture = $pairs[0].Clone()
        $scratch = Join-Path $testRoot 'fixture.zip'
        Copy-Item -LiteralPath $fixture.DesktopRuntime -Destination $scratch
        (Get-Item -LiteralPath $scratch).IsReadOnly = $false
        $fixture.DesktopRuntime = $scratch
        $fixture.Version = if ($fixture.Version -eq '0.0.0') { '0.0.1' } else { '0.0.0' }
        try {
            & $pairCheck @fixture
            throw 'Accepted a version mismatch.'
        } catch {
            if ($_.Exception.Message -notlike 'Unexpected version of PeriDock in PeriDock *') { throw }
        }
        $fixture.Version = $pairs[0].Version
        # Keep the length the same so the content check has to run.
        $edit = [IO.Compression.ZipFile]::Open($scratch, [IO.Compression.ZipArchiveMode]::Update)
        try {
            $organized = $null -ne $edit.GetEntry('PeriDock/runtime/PeriDock.dll')
            $manual = if ($organized) { 'PeriDock/docs/README.md' } else { 'PeriDock/README.md' }
            $stream = $edit.GetEntry($manual).Open()
            try {
                $byte = $stream.ReadByte()
                $stream.Position = 0
                $stream.WriteByte($byte -bxor 1)
            } finally { $stream.Dispose() }
        } finally { $edit.Dispose() }
        try {
            & $pairCheck @fixture
            throw 'Accepted different shared files.'
        } catch {
            if ($_.Exception.Message -ne "Different shared file $manual") { throw }
        }
        $edit = [IO.Compression.ZipFile]::Open($scratch, [IO.Compression.ZipArchiveMode]::Update)
        try { $edit.GetEntry($manual).Delete() } finally { $edit.Dispose() }
        try {
            & $pairCheck @fixture
            throw 'Accepted missing shared documentation.'
        } catch {
            if ($_.Exception.Message -ne "Missing shared file $manual") { throw }
        }
        Copy-Item -LiteralPath $pairs[0].DesktopRuntime -Destination $scratch -Force
        (Get-Item -LiteralPath $scratch).IsReadOnly = $false
        $edit = [IO.Compression.ZipFile]::Open($scratch, [IO.Compression.ZipArchiveMode]::Update)
        # An offline publish can have the correct launcher version but stale project references.
        $manifest = if ($organized) { 'PeriDock/runtime/PeriDock.Probe.deps.json' } else { 'PeriDock/PeriDock.Probe.deps.json' }
        try {
            $entry = $edit.GetEntry($manifest)
            $reader = [IO.StreamReader]::new($entry.Open())
            try { $json = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $entry.Delete()
            $writer = [IO.StreamWriter]::new($edit.CreateEntry($manifest).Open())
            try { $writer.Write($json.Replace("PeriDock.Adapters/$($fixture.Version)", 'PeriDock.Adapters/0.0.0-stale')) }
            finally { $writer.Dispose() }
        } finally { $edit.Dispose() }
        try {
            & $pairCheck @fixture
            throw 'Accepted stale probe references.'
        } catch {
            if ($_.Exception.Message -notlike 'Unexpected version of PeriDock.Adapters in PeriDock.Probe *') { throw }
        }
        $edit = [IO.Compression.ZipFile]::Open($scratch, [IO.Compression.ZipArchiveMode]::Update)
        try { $edit.GetEntry($manifest).Delete() } finally { $edit.Dispose() }
        try {
            $null = & $verify -Package $scratch -ExpectedSha256 (Get-FileHash -LiteralPath $scratch -Algorithm SHA256).Hash
            throw 'Accepted missing probe dependencies.'
        } catch {
            if ($_.Exception.Message -ne "Missing file $($manifest.Substring(9))") { throw }
        }
        if ($organized) {
            $edit = [IO.Compression.ZipFile]::Open($scratch, [IO.Compression.ZipArchiveMode]::Update)
            try { $null = $edit.CreateEntry('PeriDock/README.md') } finally { $edit.Dispose() }
            try {
                $null = & $verify -Package $scratch -ExpectedSha256 (Get-FileHash -LiteralPath $scratch).Hash
                throw 'Accepted an extra file at the package root.'
            } catch {
                if ($_.Exception.Message -ne 'Unexpected package root file README.md') { throw }
            }
        }
    }
    foreach ($invalid in 'monitor.json.tmp-', "monitor.json.tmp-$($token.Substring(1))", "monitor.json.tmp-${token}0",
                         "monitor.json.tmp-$($token.Substring(1))z", "monitor.json.tmp-$token.exe",
                         "monitor.json-$token", "summary.json.tmp-$token", 'monitor.json.tmp.bak') {
        $extra = Join-Path $session $invalid
        Set-Content -LiteralPath $extra -Value 'fixture'
        try {
            $null = & $verify @inputs -Directory $program
            throw "Accepted unexpected measurement file $invalid"
        } catch {
            if ($_.Exception.Message -ne 'Use a clean expanded directory without extra files.') { throw }
        }
        Remove-Item -LiteralPath $extra
    }
    # A junction must be rejected both at the application root and inside measurements.
    foreach ($mount in (Join-Path $expanded 'linked-root'), (Join-Path $records '20261226-060001')) {
        $rootLink = (Split-Path -Leaf $mount) -eq 'linked-root'
        $target = if ($rootLink) { $program } else { $session }
        $directory = if ($rootLink) { $mount } else { $program }
        $junction = New-Item -ItemType Junction -Path $mount -Target $target
        try {
            $null = & $verify @inputs -Directory $directory
            throw 'Accepted a directory junction.'
        } catch {
            if ($_.Exception.Message -ne 'Unexpected link.') { throw }
        } finally {
            if ($junction.LinkType -ne 'Junction' -or $junction.FullName -ne $mount) { throw 'Unexpected test junction.' }
            Remove-Item -LiteralPath $mount
        }
    }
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
    if ($result.SmokeRequested -or $null -ne $result.SmokeExitCode -or $result.UiSmokeRequested -or
        $null -ne $result.UiSmokeExitCode -or $null -ne $result.UiSmokeSupported -or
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
}

foreach ($pair in $pairs) { & $pairCheck @pair }
