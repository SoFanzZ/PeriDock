#Requires -Version 7.0
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -cnotmatch '^\d+\.\d+\.\d+(?:-(?:preview|beta)\.[1-9]\d{0,4})?$') { throw 'Unexpected release version.' }
$notes = Get-Content -LiteralPath "$root/docs/release.md" -Raw -Encoding utf8
if (!$notes.StartsWith("# PeriDock $version`n") -and !$notes.StartsWith("# PeriDock $version`r`n")) {
    throw 'Please update docs/release.md for this build.'
}
$base = "PeriDock-$version-win-x64"
$folder = Join-Path $root 'artifacts/distribution'
$info = (Get-Item -LiteralPath "$folder/$base-setup.exe").VersionInfo
if ($info.ProductVersion -cne $version) { throw 'Installer version mismatch.' }
$checksums = foreach ($suffix in 'setup.exe','self-contained.zip','desktop-runtime.zip') {
    $name = "$base-$suffix"
    $item = Get-Item -LiteralPath (Join-Path $folder $name)
    $digest = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
    $line = "$digest  $name"
    if ($suffix -eq 'self-contained.zip' -and $info.Comments -cne "PeriDock ZIP SHA256 $digest") {
        throw 'The installer was built from a different self-contained ZIP.'
    }
    if ((Get-Content -LiteralPath "$($item.FullName).sha256" -Raw).Trim() -cne $line) {
        throw "Stale checksum for $name"
    }
    $line
}
# Loose copy for reading before installation. Do not regenerate it from a different checkout.
$zip = [IO.Compression.ZipFile]::OpenRead("$folder/$base-self-contained.zip")
try {
    $entry = $zip.GetEntry('PeriDock/docs/guide.html')
    if (!$entry) { throw 'Missing offline guide.' }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, "$folder/$base-guide.html", $true)
} finally { $zip.Dispose() }
Set-Content -LiteralPath "$folder/$base-SHA256SUMS.txt" -Value $checksums -Encoding ascii
$draft = @"
$($notes.TrimEnd())

## 文件校验

在下载目录打开 PowerShell，用 Get-FileHash -Algorithm SHA256 和实际文件名核对下列值。校验值随每次构建生成。

``````text
$($checksums -join [Environment]::NewLine)
``````
"@
Set-Content -LiteralPath "$folder/$base-release.md" -Value $draft -Encoding utf8NoBOM
Write-Output "Prepared local draft $folder/$base-release.md"
