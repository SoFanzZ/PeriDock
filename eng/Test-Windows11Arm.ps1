#Requires -Version 7.0
# Targeted CI compatibility check. Always use the same win-x64 ZIP as the build job.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$ExpectedCommit
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$archives = @(Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File -Filter 'PeriDock-*-win-x64-self-contained.zip')
if ($archives.Count -ne 1) { throw 'Expected a single self-contained archive.' }
$inputs = @{
    Package = $archives[0].FullName
    ExpectedSha256 = $ExpectedSha256
    RequireArm64Emulation = $true
}
$verify = Join-Path $PSScriptRoot 'Test-WindowsPackage.ps1'
$info = & $verify @inputs
if (!$info.SelfContained -or !$info.EmulatedTarget) { throw 'Wrong application or host.' }
$system = Get-CimInstance -ClassName Win32_OperatingSystem -Property Caption,BuildNumber,ProductType
if ($system.ProductType -ne 1 -or $system.BuildNumber -ne [Environment]::OSVersion.Version.Build) {
    throw 'Windows 11 client required.'
}
"Client: $($system.Caption), build $($system.BuildNumber), host $($info.HostArchitecture)"
$work = Join-Path ([IO.Path]::GetTempPath()) ('PeriDock-compat-' + [Guid]::NewGuid().ToString('N'))
# The hosted job owns its temporary directory and discards it after the check.
[IO.Compression.ZipFile]::ExtractToDirectory($inputs.Package, $work)
$root = Join-Path $work 'PeriDock'
$checked = & $verify @inputs -Directory $root
if (!$checked.ProductVersion.EndsWith("+$ExpectedCommit", [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The published package belongs to a different commit.'
}
$probe = Join-Path $root 'tools/PeriDock.Probe.exe'
$platform = & $probe --platform
if ($LASTEXITCODE -ne 0) { throw 'Probe could not start.' }
$platform
$runtime = $platform | ConvertFrom-Json
if ($runtime.osArchitecture -ne 'Arm64' -or $runtime.processArchitecture -ne 'X64' -or
    ([Version]$runtime.windows).Build -ne $system.BuildNumber -or
    $runtime.app -ne $checked.ProductVersion.Split('+')[0]) {
    throw 'Unexpected OS, process architecture, or application version.'
}
# Shell construction, discovery, and graceful shutdown. No user settings or simulated devices.
$result = & $verify @inputs -Directory $root -LaunchSmoke
$result | ConvertTo-Json -Compress
if (!$result.DirectoryCompared -or !$result.SmokeRequested -or $result.SmokeExitCode -ne 0) {
    throw 'Desktop check failed.'
}
$cycles = @(& $probe --watch-check)
if ($LASTEXITCODE -ne 0 -or $cycles.Count -ne 2) {
    $cycles
    throw 'Two watcher registration cycles are required.'
}
for ($index = 0; $index -lt $cycles.Count; $index++) {
    $cycles[$index]
    $round = $cycles[$index] | ConvertFrom-Json
    if ($round.cycle -ne ($index + 1) -or !$round.classic -or !$round.ble -or !$round.hid -or !$round.referencesCleared) {
        throw 'A watcher was not ready or was retained across a restart.'
    }
}
"Verified x64 package $ExpectedSha256 under Windows 11 ARM64 emulation."
'No native Windows 11 x64, visual interaction, peripheral, power or endurance acceptance is implied.'
