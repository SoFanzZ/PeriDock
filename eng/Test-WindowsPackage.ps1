#Requires -Version 7.0
<#
.SYNOPSIS
Checks the exact PeriDock x64 ZIP and optionally an already extracted trusted copy.
.DESCRIPTION
The default has no hardware or application side effects. Supply the documented SHA-256 from a trusted
source. Both launch modes require -Directory and verify the complete directory first. Choose at most one.
-LaunchUiSmoke loads hidden views only on builds that support --smoke-ui. It never falls back to discovery.
-LaunchSmoke runs the legacy desktop check including device discovery and refresh.
No setup, extraction, policy changes, startup registration or network access.
The default host must be x64. -RequireArm64Emulation accepts only an ARM64 compatibility host,
retains the x64 executable checks and reports the actual host separately.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256,
    [string]$Directory,
    [ValidatePattern('^\d{8}-\d{6}$')][string]$MeasurementId,
    [switch]$RequireArm64Emulation,
    [switch]$LaunchSmoke,
    [switch]$LaunchUiSmoke
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$hostArch = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
if ($RequireArm64Emulation) {
    if (!$IsWindows -or $hostArch -ne 'Arm64' -or [Environment]::OSVersion.Version.Build -lt 22000) {
        throw 'Expected a Windows 11 ARM64 compatibility host.'
    }
} elseif (!$IsWindows -or $hostArch -ne 'X64') {
    throw 'This validation targets Windows x64.'
}
if ($LaunchSmoke -and $LaunchUiSmoke) { throw 'Choose either UI-only or discovery smoke.' }
if (($LaunchSmoke -or $LaunchUiSmoke) -and !$Directory) { throw 'Smoke requires a separately extracted directory.' }
if ($MeasurementId -and !$Directory) { throw 'Matching a recording requires an extracted directory.' }
$expected = $ExpectedSha256.ToUpperInvariant()
$zipPath = (Resolve-Path -LiteralPath $Package).Path
if ((Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash -ne $expected) { throw 'ZIP checksum mismatch.' }
$root = if ($Directory) { (Resolve-Path -LiteralPath $Directory).Path }
if ($root -and ((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Unexpected link.'
}
$paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    # This verifier is also used offline with the older, flat-layout ZIPs.
    $organized = $null -ne $archive.GetEntry('PeriDock/runtime/PeriDock.dll')
    $runtime = if ($organized) { 'runtime/' } else { '' }
    $probe = if ($organized) { 'tools/PeriDock.Probe.exe' } else { 'PeriDock.Probe.exe' }
    $appSet = @('PeriDock.exe',$probe) + @('PeriDock.dll','PeriDock.Probe.dll','PeriDock.Windows.dll',
        'PeriDock.Adapters.dll','PeriDock.Application.dll','PeriDock.Core.dll' | ForEach-Object { "$runtime$_" })
    foreach ($entry in $archive.Entries) {
        if (!$entry.FullName.StartsWith('PeriDock/', [StringComparison]::Ordinal) -or
            $entry.FullName -match '[:\\]|(^|/)\.\.?(/|$)|//') { throw 'Unexpected archive path.' }
        $name = $entry.FullName.Substring(9)
        if ($name.EndsWith('/')) { continue }
        if (!$paths.Add($name)) { throw 'Duplicate file in ZIP.' }
        if ($name -match '(\.pdb|\.log|\.trx|tests\.dll)$|xunit|testhost|TimeProvider\.Testing|PeriDock\.Benchmarks|simulated-.*\.png' -or
            $name -match '(^|/)(fixtures/|measurements/|settings\.json|history-v1\.json|monitor\.json|samples\.csv)') {
            throw 'Unexpected development files in ZIP.'
        }
        if ($organized -and $name -cnotmatch '^(?:PeriDock\.exe$|(?:docs|notices|tools|runtime)/)') {
            throw "Unexpected package root file $name"
        }
        if ($name -in @('PeriDock.exe',$probe)) {
            $stream = $entry.Open()
            $buffer = [IO.MemoryStream]::new()
            try {
                if ($entry.Length -gt 4MB) { throw 'Unexpected executable size.' }
                $stream.CopyTo($buffer)
                $data = $buffer.ToArray()
                $contents = [Text.Encoding]::UTF8.GetString($data)
                if ($organized) {
                    $target = if ($name -eq $probe) { '..\runtime\PeriDock.Probe.dll' } else { 'runtime\PeriDock.dll' }
                    if (!$contents.Contains($target + [char]0)) { throw "Incorrect runtime binding for $name" }
                }
                $offset = [BitConverter]::ToInt32($data, 60)
                # PE optional header, Subsystem: preserve the GUI desktop
                # launcher and the console probe when rebinding their DLL paths.
                $subsystem = if ($name -eq $probe) { 3 } else { 2 }
                if ([BitConverter]::ToUInt16($data, 0) -ne 0x5A4D -or
                    [BitConverter]::ToUInt32($data, $offset) -ne 0x4550 -or
                    [BitConverter]::ToUInt16($data, $offset + 4) -ne 0x8664 -or
                    [BitConverter]::ToUInt16($data, $offset + 24 + 68) -ne $subsystem -or
                    $contents -notmatch 'requestedExecutionLevel\s+level="asInvoker"') {
                    throw 'Expected x64 asInvoker application.'
                }
            } finally { $buffer.Dispose(); $stream.Dispose() }
        }
        if (!$root) { continue }
        $path = Join-Path $root $name
        $item = Get-Item -LiteralPath $path -Force
        if ($item.Length -ne $entry.Length -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Extracted file has unexpected attributes or length.'
        }
        $stream = $entry.Open()
        try {
            if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne
                (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash) { throw 'Extracted file mismatch.' }
        } finally { $stream.Dispose() }
    }
    $manuals = if ($organized) {
        @('docs/README.md','docs/guide.html','docs/compatibility.html','docs/devices.md',
          'tools/Measure-PeriDock.ps1','tools/Get-MeasurementReport.ps1','tools/ProgramIdentity.ps1')
    } else { @('README.md') }
    $components = @('PeriDock.deps.json','PeriDock.runtimeconfig.json','PeriDock.Probe.deps.json',
        'PeriDock.Probe.runtimeconfig.json','WinRT.Runtime.dll' | ForEach-Object { "$runtime$_" })
    foreach ($required in $appSet + $manuals + $components + @('notices/WinRT-LICENSE.txt')) {
        if (!$paths.Contains($required)) { throw "Missing file $required" }
    }
    $selfContained = $paths.Contains("${runtime}coreclr.dll")
    if ($selfContained) {
        foreach ($required in "${runtime}PresentationFramework.dll",'notices/dotnet-LICENSE.txt',
            'notices/dotnet-THIRD-PARTY.txt','notices/desktop-LICENSE.txt') {
            if (!$paths.Contains($required)) { throw "Missing file $required" }
        }
    }
} finally { $archive.Dispose() }

$version = $null
$uiSupported = $null
if ($root) {
    # Older samplers used monitor.json.tmp. New samplers append a GUID in "N" format.
    $recordingFile = '\Ameasurements/[0-9]{8}-[0-9]{6}/(?:summary\.json|samples\.csv|monitor\.json(?:\.tmp(?:-[0-9a-fA-F]{32})?)?)\z'
    foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -Force) {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link.' }
        if ($file.PSIsContainer) { continue }
        $relative = [IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
        if (!$paths.Contains($relative) -and $relative -cnotmatch $recordingFile) {
            throw 'Use a clean expanded directory without extra files.'
        }
    }
    $versions = @($appSet | ForEach-Object { (Get-Item -LiteralPath (Join-Path $root $_)).VersionInfo.ProductVersion } | Sort-Object -Unique)
    if ($versions.Count -ne 1 -or $versions[0] -notmatch '^\d+\.\d+\.\d+(-[a-zA-Z0-9.]+)?(\+[a-f0-9]{40})?$') {
        throw 'Inconsistent assembly versions.'
    }
    $version = $versions[0]
    # Older versions ignore an unknown switch and may start a real monitor.
    # Some development builds also predate the switch within the same preview.
    # Check the trusted assembly without loading it. Latin-1 maps bytes 1:1
    # so the UTF-16 literal can start at either offset inside the metadata.
    $uiSupported = $false
    $desktop = Get-Item -LiteralPath (Join-Path $root "${runtime}PeriDock.dll")
    $parsed = $null
    if ([semver]::TryParse($version, [ref]$parsed) -and $parsed -ge [semver]'1.2.0-preview.4' -and $desktop.Length -le 8MB) {
        $bytes = [Text.Encoding]::GetEncoding(28591)
        $marker = $bytes.GetString([Text.Encoding]::Unicode.GetBytes('--smoke-ui'))
        $uiSupported = $bytes.GetString([IO.File]::ReadAllBytes($desktop.FullName)).Contains($marker)
    }
    if ($LaunchUiSmoke -and !$uiSupported) { throw 'UI-only smoke is unsupported by this build. No launch.' }
}
$measurement = $null
if ($MeasurementId) {
    $dataDirectory = Join-Path (Join-Path $root 'measurements') $MeasurementId
    $measurement = & (Join-Path $PSScriptRoot 'Get-MeasurementReport.ps1') -Directory $dataDirectory -VerifyProgram $root
}
$exitCode = $null
if ($LaunchSmoke -or $LaunchUiSmoke) {
    if (Get-Process -Name PeriDock -ErrorAction SilentlyContinue) { throw 'Existing PeriDock session detected. No launch.' }
    $argument = if ($LaunchUiSmoke) { '--smoke-ui' } else { '--smoke' }
    $app = Start-Process -FilePath (Join-Path $root 'PeriDock.exe') -ArgumentList $argument -WorkingDirectory $root -WindowStyle Hidden -PassThru
    try {
        if (!$app.WaitForExit(45000)) { throw 'Smoke timed out. No process was forcibly stopped.' }
        $exitCode = $app.ExitCode
    } finally { $app.Dispose() }
}
[pscustomobject]@{
    Windows = [Environment]::OSVersion.Version.ToString()
    Architecture = 'x64'
    HostArchitecture = $hostArch
    EmulatedTarget = [bool]$RequireArm64Emulation
    ProductVersion = $version
    Sha256 = $expected
    Files = $paths.Count
    SelfContained = $selfContained
    DirectoryCompared = [bool]$root
    AsInvokerManifest = $true
    Recording = $measurement
    SmokeRequested = [bool]$LaunchSmoke
    SmokeExitCode = if ($LaunchSmoke) { $exitCode }
    UiSmokeSupported = $uiSupported
    UiSmokeRequested = [bool]$LaunchUiSmoke
    UiSmokeExitCode = if ($LaunchUiSmoke) { $exitCode }
}
if ($null -ne $exitCode -and $exitCode -ne 0) { throw "Desktop smoke returned $exitCode" }
