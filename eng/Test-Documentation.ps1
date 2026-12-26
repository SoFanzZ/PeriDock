#Requires -Version 7.0
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
# Catch stale release notes before running both Windows build jobs.
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ((Get-Content -LiteralPath "$root/docs/release.md" -TotalCount 1 -Encoding utf8) -cne "# PeriDock $version") {
    throw "Expected docs/release.md to start with # PeriDock $version"
}
$pages = Get-ChildItem -File -Path "$root/*.md","$root/docs/*.md","$root/assets/README.md","$root/.github/*.md"
$references = @{}
$count = 0
$snippets = 0
foreach ($page in $pages) {
    $html = (ConvertFrom-Markdown -LiteralPath $page.FullName).Html
    # Parse the rendered code users can copy. Never execute examples from a pull request.
    foreach ($block in [regex]::Matches($html, '(?is)<code class="language-powershell">(.+?)</code>')) {
        $source = [Net.WebUtility]::HtmlDecode($block.Groups[1].Value)
        $errors = $null
        $null = [System.Management.Automation.Language.Parser]::ParseInput($source, [ref]$null, [ref]$errors)
        if ($errors.Count) { throw "PowerShell syntax in $($page.Name) -> $($errors[0].Message)" }
        $snippets++
    }
    $links = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($match in [regex]::Matches($html, '(?:href|src)="([^"]+)"')) {
        $url = [Net.WebUtility]::HtmlDecode($match.Groups[1].Value)
        $null = $links.Add($url)
        if ($url.StartsWith('https://', [StringComparison]::OrdinalIgnoreCase) -or $url.StartsWith('#')) { continue }
        $relative = [Uri]::UnescapeDataString($url.Split([char[]]'#?')[0])
        $candidate = [IO.Path]::GetFullPath($relative, $page.DirectoryName)
        if (!$candidate.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
            !(Test-Path -LiteralPath $candidate)) {
            throw "Broken local link in $($page.Name) -> $url"
        }
        # Windows file lookup can succeed even when the checkout link would fail on GitHub.
        $current = $root
        foreach ($segment in [IO.Path]::GetRelativePath($root, $candidate).Split([IO.Path]::DirectorySeparatorChar)) {
            if ($segment -eq '.') { continue }
            if ($segment -cnotin (Get-ChildItem -LiteralPath $current -Name -Force)) {
                throw "Path case mismatch in $($page.Name) -> $url"
            }
            $current = Join-Path $current $segment
        }
        $count++
    }
    if ($page.DirectoryName -eq $root) { $references[$page.Name] = $links }
}

$zh = $references['README.md']
$en = $references['README.en.md']
foreach ($link in 'assets/logo/peridock.png','docs/portable.md','docs/compatibility.md','CHANGELOG.md','CONTRIBUTING.md','SECURITY.md',
    'https://github.com/SoFanzZ/PeriDock/issues/new/choose') {
    if (!$zh.Contains($link) -or !$en.Contains($link)) { throw "Missing README entry $link" }
}
foreach ($image in Get-ChildItem -LiteralPath "$root/assets/screenshots" -Filter '*.png' -File) {
    $link = "assets/screenshots/$($image.Name)"
    if (!$zh.Contains($link) -or !$en.Contains($link)) { throw "Unreferenced UI example $link" }
}
$downloads = @($zh | Where-Object { $_ -match '/releases/download/' })
$other = @($en | Where-Object { $_ -match '/releases/download/' })
if ($downloads.Count -ne $other.Count -or @($downloads | Where-Object { $_ -cnotin $other }).Count) {
    throw 'English and Chinese package links differ.'
}
if ($downloads.Count) {
    $versions = foreach ($url in $downloads) {
        if ($url -cnotmatch '^https://github\.com/SoFanzZ/PeriDock/releases/download/v(?<version>[\d.]+(?:-preview\.\d+)?)/PeriDock-\k<version>-win-x64-(?<asset>desktop-runtime\.zip|self-contained\.zip|setup\.exe|SHA256SUMS\.txt)$') {
            throw "Unexpected package link $url"
        }
        $Matches.version
    }
    if ($version -notmatch '-preview\.' -and @($versions | Where-Object { $_ -cne $version }).Count) {
        throw 'Stable downloads must match the release version.'
    }
    if ($downloads.Count -ne 4 -or @($versions | Sort-Object -Unique).Count -ne 1) {
        throw 'Expected the three matching Windows packages and checksums.'
    }
}
if (!$snippets) { throw 'No PowerShell examples found.' }
Write-Output "Verified $count local references across $($pages.Count) files, $snippets PowerShell snippets and $($downloads.Count) matching release links."
