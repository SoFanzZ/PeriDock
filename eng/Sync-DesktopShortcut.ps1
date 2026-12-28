#Requires -Version 7.0
# Explicit opt-in for a developer's checkout. Never scan downloads or modify application settings.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedSha256,
    [switch]$Create,
    [string]$Desktop = [Environment]::GetFolderPath('DesktopDirectory'),
    [string]$Store = (Join-Path $PSScriptRoot '../artifacts/desktop')
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Store = [IO.Path]::GetFullPath($Store)
$Desktop = [IO.Path]::GetFullPath($Desktop)
$linkPath = Join-Path $Desktop 'PeriDock.lnk'
$marker = 'PeriDock · 跟随本地版本更新'
if (!$Create -and (!(Test-Path -LiteralPath $linkPath -PathType Leaf) -or !(Test-Path -LiteralPath $Store))) { return }

function Get-PeriDockBuildOrder([string]$Value) {
    if ($Value -cnotmatch '^(\d+\.\d+\.\d+)(?:-(preview|beta|rc)\.([1-9]\d*))?(?:\+[a-f0-9]{40})?$') {
        throw "Unsupported desktop version: $Value"
    }
    $stage = switch ($Matches[2]) { 'preview' { 0 } 'beta' { 1 } 'rc' { 2 } default { 3 } }
    $number = [int]$Matches[3]
    if ($number -gt 99999) { throw 'Unsupported build number.' }
    return [version]"$($Matches[1]).$($stage * 100000 + $number)"
}

function Read-PeriDockShortcut([string]$Path) {
    $link = $shell.CreateShortcut($Path)
    try {
        return [pscustomobject]@{
            Path = $link.TargetPath
            Directory = $link.WorkingDirectory
            Arguments = $link.Arguments
            Description = $link.Description
        }
    } finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) }
}

if (!(Test-Path -LiteralPath $Desktop -PathType Container)) { throw 'Desktop folder missing.' }
if ($Create) { $null = New-Item -ItemType Directory -Path $Store -Force }
if ((Get-Item -LiteralPath $Store -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Redirected desktop store.' }
$lock = [IO.File]::Open((Join-Path $Store '.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
$shell = $null
$tempLink = Join-Path $Desktop ("PeriDock-" + [guid]::NewGuid().ToString('N') + '.lnk')
try {
    $shell = New-Object -ComObject WScript.Shell
    $existing = Test-Path -LiteralPath $linkPath
    if ($existing) {
        if ((Get-Item -LiteralPath $linkPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Redirected shortcut.' }
        $old = Read-PeriDockShortcut $linkPath
        $relative = [IO.Path]::GetRelativePath($Store, $old.Path)
        if ($old.Description -cne $marker -or $old.Arguments -or
            $relative -cnotmatch '^([0-9a-z.-]+)-[A-F0-9]{16}\\PeriDock\\PeriDock\.exe$') {
            throw 'Existing shortcut is not managed by this checkout.'
        }
        $previous = Get-PeriDockBuildOrder $Matches[1]
        $before = (Get-FileHash -LiteralPath $linkPath).Hash
    } elseif (!$Create) { return }

    $name = [IO.Path]::GetFileName($Package)
    if ($name -cnotmatch '^PeriDock-(.+)-win-x64-(desktop-runtime|self-contained)\.zip$') { throw 'Unexpected package name.' }
    $version = $Matches[1]
    $next = Get-PeriDockBuildOrder $version
    if ($existing -and $next -lt $previous) { return }
    $hash = $ExpectedSha256.ToUpperInvariant()
    $folder = Join-Path $Store ($version + '-' + $hash.Substring(0,16))
    $app = Join-Path $folder 'PeriDock'
    $exe = Join-Path $app 'PeriDock.exe'
    $verify = @{ Package = $Package; ExpectedSha256 = $hash }
    $null = & "$PSScriptRoot/Test-WindowsPackage.ps1" @verify
    if (!(Test-Path -LiteralPath $folder)) {
        [IO.Compression.ZipFile]::ExtractToDirectory($Package, $folder)
    }
    if ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Redirected build folder.' }
    $info = & "$PSScriptRoot/Test-WindowsPackage.ps1" @verify -Directory $app
    if (!$info.DirectoryCompared -or $info.ProductVersion.Split('+')[0] -cne $version) { throw 'Unexpected build.' }
    if ($existing -and $old.Path -eq $exe -and $old.Directory -eq $app) { return }
    $link = $shell.CreateShortcut($tempLink)
    try {
        $link.TargetPath = $exe
        $link.WorkingDirectory = $app
        $link.IconLocation = "$exe,0"
        $link.Description = $marker
        $link.WindowStyle = 1
        $link.Save()
    } finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) }
    $check = Read-PeriDockShortcut $tempLink
    if ($check.Path -ne $exe -or $check.Directory -ne $app -or $check.Arguments -or $check.Description -cne $marker) {
        throw 'Shortcut verification failed.'
    }
    if ($existing) {
        if ((Get-FileHash -LiteralPath $linkPath).Hash -cne $before) { throw 'Shortcut changed during update.' }
        [IO.File]::Move($tempLink, $linkPath, $true)
    } else { [IO.File]::Move($tempLink, $linkPath) }
    Write-Output "PeriDock shortcut: $linkPath -> $exe"
} finally {
    if ($shell) { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
    $lock.Dispose()
    if (Test-Path -LiteralPath $tempLink) { Remove-Item -LiteralPath $tempLink }
}
