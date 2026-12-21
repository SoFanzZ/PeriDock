#Requires -Version 7.0
# Static checks only. No application startup, installation, registry or hardware access.
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$base = "PeriDock-$version-win-x64"
$folder = "$root/artifacts/distribution"
$lines = @(Get-Content -LiteralPath "$folder/$base-SHA256SUMS.txt")
$notes = Get-Content -LiteralPath "$folder/$base-release.md" -Raw
if ($lines.Count -ne 3 -or !$notes.Contains("# PeriDock $version")) { throw 'Unexpected preview metadata.' }
$guide = Get-Content -LiteralPath "$folder/$base-guide.html" -Raw
if (!$guide.Contains("离线使用手册 · $version") -or $guide -match '<(script|iframe|embed)\b|<[^>]+\s(src|srcset)=' -or
    !$guide.Contains("default-src 'none'") -or !$guide.Contains('href="#section-1"')) {
    throw 'Offline manual lost its version, navigation or resource restrictions.'
}
$metadata = (Get-Item -LiteralPath "$folder/$base-setup.exe").VersionInfo
if ($metadata.ProductName -cne 'PeriDock' -or $metadata.ProductVersion -cne $version) {
    throw 'Unexpected installer metadata.'
}
foreach ($suffix in 'setup.exe','self-contained.zip','desktop-runtime.zip') {
    $name = "$base-$suffix"
    $file = Join-Path $folder $name
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    $line = "$hash  $name"
    if ($line -cnotin $lines -or !$notes.Contains($line) -or
        (Get-Content -LiteralPath "$file.sha256" -Raw).Trim() -cne $line) { throw "Unexpected checksum for $name" }
    if ($suffix -eq 'setup.exe') { continue }
    if ($suffix -eq 'self-contained.zip' -and $metadata.Comments -cne "PeriDock ZIP SHA256 $hash") {
        throw 'Installer does not identify the archived self-contained build.'
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        $reader = [IO.StreamReader]::new($zip.GetEntry('PeriDock/guide.html').Open())
        try {
            if ($reader.ReadToEnd() -cne $guide) { throw "Different manual in $name" }
        } finally { $reader.Dispose() }
    } finally { $zip.Dispose() }
}
Write-Output "Preview assets match $version. No installation performed."
