#Requires -Version 7.0
# Static checks only. No application startup, installation, registry or hardware access.
[CmdletBinding()]
param(
    [string]$Folder = (Join-Path $PSScriptRoot '../artifacts/distribution'),
    [switch]$RequireExactSet,
    [ValidatePattern('\A[0-9A-Fa-f]{40}\z')][string]$PublisherThumbprint
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($PSBoundParameters.ContainsKey('PublisherThumbprint')) {
    . "$PSScriptRoot/Publisher.ps1"
    Assert-PeriDockThumbprint $PublisherThumbprint
}
$root = (Resolve-Path "$PSScriptRoot/..").Path
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$base = "PeriDock-$version-win-x64"
$folder = (Resolve-Path -LiteralPath $Folder).Path
if ($RequireExactSet) {
    $expected = @('setup.exe','self-contained.zip','desktop-runtime.zip',
        'setup.exe.sha256','self-contained.zip.sha256','desktop-runtime.zip.sha256',
        'guide.html','release.md','SHA256SUMS.txt') | ForEach-Object { "$base-$_" }
    $assets = @(Get-ChildItem -LiteralPath $folder -Force)
    if ($assets.Count -ne $expected.Count -or @($assets | Where-Object {
        $_.PSIsContainer -or $_.Name -cnotin $expected -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
    }).Count) { throw 'Expected exactly the nine release files and no other content.' }
}
$lines = @(Get-Content -LiteralPath "$folder/$base-SHA256SUMS.txt")
$notes = Get-Content -LiteralPath "$folder/$base-release.md" -Raw
$source = (Get-Content -LiteralPath "$root/docs/release.md" -Raw -Encoding utf8).TrimEnd().Replace("`r`n", "`n")
if ($lines.Count -ne 3 -or !$notes.Replace("`r`n", "`n").StartsWith($source, [StringComparison]::Ordinal) -or
    !$source.StartsWith("# PeriDock $version`n", [StringComparison]::Ordinal)) { throw 'Unexpected release metadata.' }
$guide = Get-Content -LiteralPath "$folder/$base-guide.html" -Raw
if (!$guide.Contains("离线使用手册 · $version") -or $guide -match '<(script|iframe|embed)\b|<[^>]+\s(src|srcset)=' -or
    !$guide.Contains("default-src 'none'") -or !$guide.Contains('href="#section-1"')) {
    throw 'Offline manual lost its version, navigation or resource restrictions.'
}
# Check actual destinations in the generated body, including repeated Chinese heading slugs.
$body = [System.Xml.XmlDocument]::new()
$body.XmlResolver = $null
$start = $guide.IndexOf('<body ', [StringComparison]::Ordinal)
$end = $guide.LastIndexOf('</body>', [StringComparison]::Ordinal)
if ($start -lt 0 -or $end -le $start) { throw 'Missing manual body.' }
$body.LoadXml($guide.Substring($start, $end - $start + 7))
$ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($element in $body.SelectNodes('//*[@id]')) {
    if (!$ids.Add($element.GetAttribute('id'))) { throw 'Duplicate manual anchor.' }
}
foreach ($link in $body.SelectNodes('//a[starts-with(@href,"#")]')) {
    if (!$ids.Contains($link.GetAttribute('href').Substring(1))) { throw 'Missing manual anchor.' }
}
$toc = $body.SelectNodes('/body/main/nav/ol/li/a')
$compactToc = $body.SelectNodes('/body/main/nav/details/ol/li/a')
if ($compactToc.Count -ne $toc.Count -or $body.SelectSingleNode('/body/main/nav/details/ol').InnerXml -cne
    $body.SelectSingleNode('/body/main/nav/ol').InnerXml) { throw 'Compact contents must match the desktop list.' }
$sections = $body.SelectNodes('/body/main/article/h2')
if (!$sections.Count -or $toc.Count -ne $sections.Count) { throw 'Manual section count mismatch.' }
for ($i = 0; $i -lt $toc.Count; $i++) {
    if ($toc[$i].GetAttribute('href') -cne ('#' + $sections[$i].GetAttribute('id')) -or
        $toc[$i].InnerText -cne $sections[$i].InnerText) { throw 'Manual link targets the wrong section.' }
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
    if ($suffix -eq 'setup.exe') {
        if ($PublisherThumbprint) { Assert-PeriDockPublisher $file $PublisherThumbprint }
        continue
    }
    if ($suffix -eq 'self-contained.zip' -and $metadata.Comments -cne "PeriDock ZIP SHA256 $hash") {
        throw 'Installer does not identify the archived self-contained build.'
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        if ($PublisherThumbprint) { Assert-PeriDockArchivePublisher $zip $PublisherThumbprint }
        foreach ($docName in 'compatibility','known-issues','validation','references','acceptance','distribution','v1-progress') {
            if (!$zip.GetEntry("PeriDock/docs/$docName.md")) { throw "Missing $docName.md in $name" }
        }
        $config = [IO.StreamReader]::new($zip.GetEntry('PeriDock/runtime/PeriDock.runtimeconfig.json').Open())
        try { $options = ($config.ReadToEnd() | ConvertFrom-Json -AsHashtable).runtimeOptions.configProperties }
        finally { $config.Dispose() }
        if ($options['System.Threading.ThreadPool.UseWindowsThreadPool'] -isnot [bool] -or
            !$options['System.Threading.ThreadPool.UseWindowsThreadPool']) { throw 'Missing desktop worker pool configuration.' }
        $reader = [IO.StreamReader]::new($zip.GetEntry('PeriDock/docs/guide.html').Open())
        try {
            if ($reader.ReadToEnd() -cne $guide) { throw "Different manual in $name" }
        } finally { $reader.Dispose() }
    } finally { $zip.Dispose() }
}
& "$PSScriptRoot/Test-PortablePair.ps1" -Version $version -DesktopRuntime "$folder/$base-desktop-runtime.zip" -SelfContained "$folder/$base-self-contained.zip"
if ($RequireExactSet) {
    # Machine-readable inventory of the CI artifacts, recorded before publishing.
    foreach ($asset in $assets | Sort-Object Name) {
        $sha = (Get-FileHash -LiteralPath $asset.FullName -Algorithm SHA256).Hash
        Write-Output "PeriDockAsset $sha $($asset.Length) $($asset.Name)"
    }
}
Write-Output "Release assets match $version. No installation performed."
