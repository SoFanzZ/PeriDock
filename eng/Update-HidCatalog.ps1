#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Check)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
$target = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.WindowsTarget
$probe = "$root/tools/PeriDock.Probe/bin/Release/$target/PeriDock.Probe.dll"
if (!(Test-Path -LiteralPath $probe -PathType Leaf)) { throw 'Run dotnet build PeriDock.slnx -c Release first.' }
$path = "$root/docs/hid-catalog.md"
$previous = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $lines = @(& dotnet $probe --catalog)
    if ($LASTEXITCODE -ne 0 -or $lines.Count -lt 8 -or $lines[0] -cne '# 外设专用 HID 规则') {
        throw 'Unexpected catalog output.'
    }
    $content = ($lines -join "`n") + "`n"
    if ($Check) {
        if (!(Test-Path -LiteralPath $path) -or [IO.File]::ReadAllText($path).ReplaceLineEndings("`n") -cne $content) {
            throw 'HID catalog is out of date. Rebuild and run ./eng/Update-HidCatalog.ps1.'
        }
    } else {
        [IO.File]::WriteAllText($path, $content, [Text.UTF8Encoding]::new($false))
    }
    Write-Output $lines[4]
} finally {
    [Console]::OutputEncoding = $previous
}
