#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$Version
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Render only the checked-in manual. Its Markdown subset produces an XHTML fragment.
$path = (Resolve-Path -LiteralPath $Source).Path
if ($path -ne (Resolve-Path -LiteralPath "$PSScriptRoot/../docs/portable.md").Path) {
    throw 'Expected the bundled docs/portable.md source.'
}
$markdown = Get-Content -LiteralPath $path -Raw -Encoding utf8
$fragment = (ConvertFrom-Markdown -InputObject $markdown).Html
$doc = [Xml.XmlDocument]::new()
$doc.PreserveWhitespace = $true
$doc.XmlResolver = $null
$doc.LoadXml("<article>$fragment</article>")
if ($doc.SelectNodes('/article/h1').Count -ne 1 -or !$doc.SelectSingleNode('/article/h2')) {
    throw 'The manual needs a single title and at least one section.'
}
if ($doc.SelectSingleNode('//*[@src or @srcset] | //script | //iframe | //object | //embed | //style | //link | //base')) {
    throw 'The offline manual cannot include scripts or resource references.'
}
foreach ($link in $doc.SelectNodes('//*[@href]')) {
    $url = $link.GetAttribute('href')
    if ($link.Name -ne 'a' -or $url -notmatch '^https://' -or ![Uri]::IsWellFormedUriString($url, 'Absolute')) {
        throw 'Only explicit HTTPS links are supported in the manual.'
    }
    $link.SetAttribute('rel', 'noreferrer')
}

# The renderer may use section-N for any Chinese heading, including h3. Give only
# table-of-contents destinations this prefix, otherwise a link can jump to an earlier FAQ.
foreach ($heading in $doc.SelectNodes('//h1 | //h3 | //h4 | //h5 | //h6')) {
    $heading.RemoveAttribute('id')
}
$links = [Collections.Generic.List[string]]::new()
foreach ($heading in $doc.SelectNodes('/article/h2')) {
    $id = 'section-' + ($links.Count + 1)
    $heading.SetAttribute('id', $id)
    $heading.SetAttribute('tabindex', '-1')
    $label = [Net.WebUtility]::HtmlEncode($heading.InnerText)
    $links.Add("<li><a href=`"#$id`">$label</a></li>")
}
$release = [Net.WebUtility]::HtmlEncode($Version)
$page = @"
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="referrer" content="no-referrer">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>PeriDock 使用手册 · $release</title>
<style>
* { box-sizing: border-box }
body { margin: 0; color: #142e42; font: 16px/1.85 "Segoe UI", "Microsoft YaHei UI", sans-serif; overflow-wrap: anywhere }
header { background: #153a35; color: white; border-bottom: 3px solid #39c3a4 }
.bar, main { max-width: 70rem; margin: auto; padding-inline: 4% }
.bar { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: .4rem; padding-block: 1rem }
.bar strong { display: flex; align-items: center; gap: .6rem; font-size: 1.25rem; letter-spacing: -.02em }
.bar strong::before { content: ""; width: 1.35rem; height: .7rem; border: 2px solid; border-radius: .27rem; background: linear-gradient(90deg, #60e2c8 63%, transparent 63%) content-box; padding: 2px }
.bar span { font-size: .9rem; color: #d1f1ea }
main { display: grid; grid-template-columns: 17rem minmax(0,1fr); gap: 4%; padding-block: 2.5rem }
a { color: #006c5c; text-underline-offset: .21em }
a:hover { text-decoration-thickness: 2px }
a:focus-visible { outline: 2px solid currentColor; outline-offset: 3px }
nav { position: sticky; top: 1rem; align-self: start; max-height: calc(100vh - 2rem); overflow: auto; padding: 1rem; border: 1px solid #dce5e9; border-radius: .9rem; background: #f5faf9 }
nav details { display: none }
nav ol { padding-left: 1.6rem; margin: .45rem 0 0; list-style: decimal-leading-zero }
nav li::marker { color: #586f82; font-size: .82rem }
nav a { display: block; padding: .32rem .25rem; font-size: .95rem; text-decoration: none }
nav a:hover { text-decoration: underline; background: #e5f4ef; border-radius: .35rem }
article { min-width: 0; counter-reset: section }
h1, h2, h3 { line-height: 1.45; text-wrap: balance; scroll-margin-top: 1rem }
h1 { font-size: clamp(1.55rem, 3.6vw, 2.1rem); margin: 0 0 1rem }
h2 { counter-increment: section; margin: 2.35rem 0 1rem; padding-top: 1.35rem; border-top: 1px solid #dce5e9; font-size: 1.35rem }
h2::before { content: counter(section,decimal-leading-zero); color: #007664; margin-right: .7rem; font-size: .84em }
h2:target { color: #007664 }
h3 { margin: 1.6rem 0 .5rem; font-size: 1.08rem }
p { margin: .7rem 0 }
article ul, article ol { padding-left: 1.6rem }
article li { padding-left: .25rem; margin-block: .48rem }
article li::marker { color: #007664; font-weight: bold }
code { font: .93em/1.65 Consolas, "Microsoft YaHei UI", monospace; color: #075849; background: #e3f5ee; padding: .1em .28em; border-radius: .25em }
pre { white-space: pre-wrap; padding: 1rem; color: white; background: #142e42; border-radius: .6rem }
pre code { color: inherit; background: none; padding: 0 }
footer { margin: 2rem 0 0; border-top: 1px solid #dce5e9; padding-top: 1rem }
@media screen and (prefers-color-scheme: dark) {
  :root { color-scheme: dark }
  body { color: #e5eaf2; background: #15171c }
  header { background: #1c282a }
  nav, pre { background: #22252d }
  nav, h2, footer { border-color: #393f4c }
  nav a:hover { background: #303742 }
  nav li::marker { color: #a8b5c5 }
  a, h2::before, h2:target, article li::marker { color: #76dbc6 }
  code { color: #97e2cf; background: #203c39 }
  pre code { color: inherit; background: none }
}
@media (max-width: 50rem) {
  main { display: block; padding-block: 1rem }
  nav { position: static; max-height: none; margin-bottom: 1.3rem; padding: .7rem 1rem }
  nav > strong, nav > ol { display: none }
  nav details { display: block }
  nav summary { cursor: pointer; font-weight: 600; color: inherit }
  nav summary:focus-visible { outline: 2px solid currentColor; outline-offset: 3px }
  .bar { gap: .2rem 1rem; padding-block: .8rem }
  .bar span { font-size: .81rem }
}
@media (forced-colors: active) {
  a { text-decoration: underline }
  pre, code { border: 1px solid CanvasText }
  pre code { border: none }
}
@media print {
  body { font-size: 10.5pt; line-height: 1.6 }
  main { display: block; padding: 0 }
  .bar { padding: 0 }
  header, .bar span, pre, code { color: black; background: none; border: none }
  nav, footer, .skip { display: none }
  h1, h2, h3 { break-after: avoid }
  pre, li { break-inside: avoid }
  a[href^="https://"]::after { content: " (" attr(href) ")"; font-size: .85em }
}
.skip:not(:focus) { position: absolute; clip-path: inset(50%); width: 1px; height: 1px; overflow: hidden }
</style>
</head>
<body id="top">
<a href="#content" class="skip">跳到正文</a>
<header><div class="bar"><strong>PeriDock</strong><span>离线使用手册 · $release</span></div></header>
<main>
<nav aria-label="章节目录"><strong>目录</strong><ol>
$($links -join [Environment]::NewLine)
</ol>
<details><summary>章节目录 · $($links.Count) 节</summary>
<ol>
$($links -join [Environment]::NewLine)
</ol></details>
</nav>
<article id="content" tabindex="-1">
$($doc.DocumentElement.InnerXml)
<footer><a href="#top">返回顶部 ↑</a></footer>
</article>
</main>
</body>
</html>
"@
Set-Content -LiteralPath $Destination -Value ($page -replace '\r?\n', [Environment]::NewLine) -Encoding utf8NoBOM
