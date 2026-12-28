#Requires -Version 7.0
[CmdletBinding()]
param([string]$PortableDirectory)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
# Catch stale release notes before running both Windows build jobs.
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ((Get-Content -LiteralPath "$root/docs/release.md" -TotalCount 1 -Encoding utf8) -cne "# PeriDock $version") {
    throw "Expected docs/release.md to start with # PeriDock $version"
}
# Only the current summaries describe the shipped catalog. Historical validation
# entries intentionally keep the counts observed in their original build.
$catalog = Get-Content -LiteralPath "$root/docs/hid-catalog.md" -Raw -Encoding utf8
if ($catalog -notmatch '(?m)^\| 全部规则 (?:\| \d+ ){6}\| (\d+) \|\r?$') {
    throw 'Cannot read the generated HID catalog total.'
}
$ruleCount = $Matches[1]
foreach ($summary in @(
    @('README.md', '(\d+) 条匹配规则'),
    @('README.en.md', '(\d+) matching rules'),
    @('docs/compatibility.md', '(\d+) 条厂商 HID 规则')
)) {
    $file, $pattern = $summary
    $first = [regex]::Match((Get-Content -LiteralPath "$root/$file" -Raw -Encoding utf8), $pattern)
    if (!$first.Success -or $first.Groups[1].Value -cne $ruleCount) {
        throw "Check the current HID rule count in $file (expected $ruleCount)."
    }
}
if (!$PortableDirectory) {
    & "$PSScriptRoot/Update-DeviceList.ps1" -Check
    $index = Get-Content -LiteralPath "$root/docs/devices.md" -Raw -Encoding utf8
    $anchors = @([regex]::Matches($index, '(?m)^#{2,3} ([a-zA-Z0-9 -]+)\r?$') |
        ForEach-Object { $_.Groups[1].Value.ToLowerInvariant().Replace(' ', '-') })
    $categories = [ordered]@{ Mouse='鼠标|Mice'; Keyboard='键盘|Keyboards'; Audio='耳机|Headsets';
        Gamepad='手柄|Gamepads'; Receiver='通用接收器|Receivers' }
    foreach ($readme in 'README.md','README.en.md') {
        $body = Get-Content -LiteralPath "$root/$readme" -Raw -Encoding utf8
        $total = 0
        foreach ($category in $categories.Keys) {
            $count = [regex]::Matches($index, "(?m)^\| [^|]+ \| [^|]+ / $category \|").Count
            if (!$count -or $body -cnotmatch "(?m)^\| ($($categories[$category])) \| $count \|") {
                throw "Check $category count in $readme (expected $count)."
            }
            $total += $count
        }
        if ($body -cnotmatch "\*\*$total (个型号|models,)") { throw "Check model count in $readme (expected $total)." }
        $links = @([regex]::Matches($body, '\(docs/devices\.md#([^)]+)\)') | ForEach-Object { $_.Groups[1].Value })
        if (Compare-Object -ReferenceObject ($anchors | Sort-Object -Unique) -DifferenceObject ($links | Sort-Object -Unique) -CaseSensitive) {
            throw "Check brand and receiver links in $readme."
        }
    }
}
if ($PortableDirectory) {
    # Check links in the actual package layout. Source-tree links can pass
    # in a checkout even when their target is not shipped.
    $root = (Resolve-Path -LiteralPath $PortableDirectory).Path
    $manuals = if (Test-Path -LiteralPath "$root/docs" -PathType Container) { "$root/docs" } else { $root }
    $pages = @(Get-ChildItem -LiteralPath $manuals,(Join-Path $root 'notices') -Filter '*.md' -File)
    if ('README.md' -cnotin $pages.Name -or
        (Get-Content -LiteralPath "$manuals/release.md" -TotalCount 1 -Encoding utf8) -cne "# PeriDock $version") {
        throw 'Missing portable manual or stale release notes.'
    }
} else {
    $pages = Get-ChildItem -File -Path "$root/*.md","$root/docs/*.md","$root/assets/README.md","$root/.github/*.md"
}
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

if ($PortableDirectory) {
    Write-Output "Verified $count portable references across $($pages.Count) documents and $snippets PowerShell snippets."
    return
}
$zh = $references['README.md']
$en = $references['README.en.md']
foreach ($link in 'assets/logo/peridock.png','docs/portable.md','docs/devices.md','docs/compatibility.md','CHANGELOG.md','CONTRIBUTING.md','SECURITY.md',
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
        if ($url -cnotmatch '^https://github\.com/SoFanzZ/PeriDock/releases/download/v(?<version>[\d.]+(?:-(?:preview|beta)\.\d+)?)/PeriDock-\k<version>-win-x64-(?<asset>desktop-runtime\.zip|self-contained\.zip|setup\.exe|SHA256SUMS\.txt)$') {
            throw "Unexpected package link $url"
        }
        $Matches.version
    }
    if ($version -notmatch '-(?:preview|beta)\.' -and @($versions | Where-Object { $_ -cne $version }).Count) {
        throw 'Stable downloads must match the release version.'
    }
    if ($downloads.Count -ne 4 -or @($versions | Sort-Object -Unique).Count -ne 1) {
        throw 'Expected the three matching Windows packages and checksums.'
    }
}
if (!$snippets) { throw 'No PowerShell examples found.' }
Write-Output "Verified $count local references across $($pages.Count) files, $snippets PowerShell snippets and $($downloads.Count) matching release links."
