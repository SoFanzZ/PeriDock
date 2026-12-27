#Requires -Version 7.0
[CmdletBinding()]
param([string]$Probe)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
if (-not $Probe) {
    $target = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.WindowsTarget
    $Probe = "$root/tools/PeriDock.Probe/bin/Release/$target/PeriDock.Probe.exe"
}
if (!(Test-Path -LiteralPath $Probe -PathType Leaf)) { throw 'Build PeriDock.Probe first.' }
$samples = "$root/samples/extensions"
$PSNativeCommandUseErrorActionPreference = $false
foreach ($case in 'status', 'listen', 'rejected') {
    $response = Get-Content -LiteralPath "$samples/$case.json" -Raw -Encoding utf8 | & $Probe --validate-rule
    $code = $LASTEXITCODE
    if ($case -eq 'rejected') {
        if ($code -ne 2 -or $response -cnotmatch '^Rejected') { throw "Unexpected acceptance of $case." }
    } elseif ($code -ne 0 -or $response -cnotmatch '^Accepted') { throw "Rule rejected: $case." }
}
& node "$samples/widget.mjs" --self-test
if ($LASTEXITCODE) { throw 'Widget consumer checks failed.' }
$preview = @(& $Probe --widget-sample | & node "$samples/widget.mjs")
if ($LASTEXITCODE -or $preview.Count -ne 2 -or $preview[0] -cne 'Sample [######----] 64%' -or
    $preview[1] -cne 'Sample [          ] Disconnected') { throw 'Unexpected widget stream.' }
Write-Output 'Offline extension checks passed. Two fixtures accepted, one forbidden field rejected, gauge cleared on disconnect.'
