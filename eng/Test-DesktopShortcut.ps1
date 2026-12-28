#Requires -Version 7.0
# Run with two trusted packages. Does not touch the real desktop or launch any program.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Earlier,
    [Parameter(Mandatory)][string]$Newer
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$sync = "$PSScriptRoot/Sync-DesktopShortcut.ps1"
$test = Join-Path ([IO.Path]::GetTempPath()) ('PeriDock-shortcut-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $test
$paths = @{ Desktop=$test; Store=(Join-Path $test 'store') }
$link = Join-Path $test 'PeriDock.lnk'
function Get-LinkHash { return (Get-FileHash -LiteralPath $link).Hash }
try {
    $first = @{ Package=$Earlier; ExpectedSha256=(Get-FileHash -LiteralPath $Earlier).Hash }
    $second = @{ Package=$Newer; ExpectedSha256=(Get-FileHash -LiteralPath $Newer).Hash }
    & $sync @paths @first
    if (Test-Path -LiteralPath $link) { throw 'Opt-in required.' }
    & $sync @paths @first -Create
    $before = Get-LinkHash
    $failed = $false
    try { & $sync @paths -Package $Newer -ExpectedSha256 ('0' * 64) }
    catch { if ($_.Exception.Message -notmatch 'ZIP checksum mismatch') { throw }; $failed = $true }
    if (!$failed -or $before -cne (Get-LinkHash)) { throw 'Invalid package changed shortcut.' }
    & $sync @paths @second
    $after = Get-LinkHash
    if ($before -ceq $after) { throw 'Update did not switch target.' }
    & $sync @paths @second
    & $sync @paths @first
    if ($after -cne (Get-LinkHash)) { throw 'Duplicate or older build displaced new target.' }
    $unmanaged = Join-Path $test 'unmanaged'
    $null = New-Item -ItemType Directory -Path $unmanaged
    $other = Join-Path $unmanaged 'PeriDock.lnk'
    $shell = New-Object -ComObject WScript.Shell
    try {
        $item = $shell.CreateShortcut($other)
        try { $item.TargetPath = "$env:WINDIR\explorer.exe"; $item.Save() }
        finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($item) }
    } finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
    $saved = (Get-FileHash -LiteralPath $other).Hash
    $failed = $false
    try { & $sync @second -Desktop $unmanaged -Store $paths.Store -Create }
    catch { if ($_.Exception.Message -notmatch 'not managed') { throw }; $failed = $true }
    if (!$failed -or (Get-FileHash -LiteralPath $other).Hash -cne $saved) { throw 'Overwrote unrelated link.' }
    'Passed: opt-in, creation, bad checksum, upgrade, repeat, downgrade protection and unrelated link.'
} finally {
    $dir = Get-Item -LiteralPath $test
    if ($dir.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $dir.Name -match '^PeriDock-shortcut-[0-9a-f]{32}$' -and
        !($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        !(Get-ChildItem -LiteralPath $dir.FullName -Recurse -Force -Attributes ReparsePoint)) {
        Remove-Item -LiteralPath $dir.FullName -Recurse -Force
    }
}
