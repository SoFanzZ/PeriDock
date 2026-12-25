#Requires -Version 7.0
# Only the generated files in this checkout's distribution folder are eligible.
[CmdletBinding(SupportsShouldProcess)]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath $PSScriptRoot).Parent.FullName
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -cnotmatch '^(\d+\.\d+\.\d+)-preview\.([1-9]\d{0,4})$') { return }
$current = [version]"$($Matches[1]).$($Matches[2])"
$artifacts = Join-Path $root 'artifacts'
$folder = Join-Path $artifacts 'distribution'
foreach ($path in $root, $artifacts, $folder) {
    $dir = Get-Item -LiteralPath $path -Force
    if (!$dir.PSIsContainer -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing redirected output folder: $path"
    }
}

function Test-PreviewChecksum([IO.FileInfo]$File) {
    $checksum = Get-Item -LiteralPath ($File.FullName + '.sha256') -Force -ErrorAction SilentlyContinue
    if (!$checksum -or $checksum.PSIsContainer -or ($checksum.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $checksum.Length -gt 512 -or !$File.Length) { return $false }
    $hash = (Get-FileHash -LiteralPath $File.FullName -Algorithm SHA256).Hash
    return (Get-Content -LiteralPath $checksum.FullName -Raw).Trim() -ceq "$hash  $($File.Name)"
}

$zip = '(?:self-contained|desktop-runtime)\.zip'
$suffix = "(?:(?:$zip|setup\.exe)(?:\.sha256)?|SHA256SUMS\.txt|guide\.html|release\.md)"
$pattern = '^PeriDock-(\d+\.\d+\.\d+)-preview\.([1-9]\d{0,4})-win-x64-(' + $suffix + ')$'
$packages = foreach ($file in Get-ChildItem -LiteralPath $folder -File -Force) {
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
    if ($file.Name -cnotmatch $pattern) { continue }
    $number = [version]"$($Matches[1]).$($Matches[2])"
    if ($number -gt $current) { continue }
    [pscustomobject]@{ Version = $number; Archive = $Matches[3].EndsWith('.zip'); File = $file }
}

# Count distinct versions, never individual formats or orphaned checksums.
$archives = @($packages | Where-Object Archive)
$keep = @($archives | Select-Object -ExpandProperty Version | Sort-Object -Unique -Descending | Select-Object -First 4)
if (!$keep.Count -or $keep[0] -ne $current) { throw 'Missing current preview. Nothing removed.' }
if ($keep.Count -lt 4) { return }
$expired = @($packages | Where-Object Version -LT $keep[-1])
if (!$expired.Count) { return }
foreach ($entry in $archives) {
    if ($entry.Version -in $keep -and !(Test-PreviewChecksum $entry.File)) {
        throw "Invalid retained package checksum. Nothing removed: $($entry.File.Name)"
    }
}
foreach ($item in $expired) {
    $path = $item.File.FullName
    if ($item.File.DirectoryName -ne $folder) { throw 'Unexpected output path.' }
    if ($PSCmdlet.ShouldProcess($path, 'Remove expired PeriDock preview file')) {
        Remove-Item -LiteralPath $path -ErrorAction Stop
    }
}
