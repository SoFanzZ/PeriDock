#Requires -Version 7.0
<#
.SYNOPSIS
Compare both variants after each ZIP has been checked against its own checksum.
No extraction or execution. The runtime pack only belongs in the self-contained ZIP.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DesktopRuntime,
    [Parameter(Mandatory)][string]$SelfContained,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$')][string]$Version
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. "$PSScriptRoot/PortableManifest.ps1"

$lite = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $DesktopRuntime).Path)
try {
    $full = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $SelfContained).Path)
    try {
        Assert-PeriDockRuntime $lite $false $Version
        Assert-PeriDockRuntime $full $true $Version
        # Catch an omission from the compact build as well as one from the full build.
        # Framework binaries and their additional license files are full-build only.
        foreach ($entry in $full.Entries) {
            $name = $entry.FullName
            if ($name -match '^PeriDock/((?:runtime/|tools/)?PeriDock\.[^/]+|(?:runtime/)?(?:Microsoft\.Windows\.SDK\.NET|WinRT\.Runtime)\.dll|.+\.(html|ps1|md))$' -and
                !$lite.GetEntry($name)) { throw "Missing shared file $name" }
        }
        foreach ($entry in $lite.Entries) {
            $name = $entry.FullName
            if ($name.EndsWith('/') -or $name -cmatch '^PeriDock/(?:runtime/)?PeriDock(\.Probe)?\.(deps|runtimeconfig)\.json$') { continue }
            $peer = $full.GetEntry($name)
            if (!$peer -or $peer.Length -ne $entry.Length) { throw "Different shared file $name" }
            $first = $entry.Open()
            try { $expected = (Get-FileHash -InputStream $first -Algorithm SHA256).Hash }
            finally { $first.Dispose() }
            $second = $peer.Open()
            try { $actual = (Get-FileHash -InputStream $second -Algorithm SHA256).Hash }
            finally { $second.Dispose() }
            if ($expected -cne $actual) { throw "Different shared file $name" }
        }
    } finally { $full.Dispose() }
} finally { $lite.Dispose() }
