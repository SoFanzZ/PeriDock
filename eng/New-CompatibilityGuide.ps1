#Requires -Version 7.0
# Optional offline companion. No devices, settings, driver downloads or network calls.
[CmdletBinding()]
param([string]$Destination)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if (!$Destination) {
    $null = New-Item -ItemType Directory -Path "$root/artifacts" -Force
    $Destination = "$root/artifacts/PeriDock-$version-compatibility.html"
}
if ([IO.Path]::GetExtension($Destination) -ine '.html') { throw 'Expected an HTML output path.' }
$summary = @(& "$PSScriptRoot/Get-CompatibilityCoverage.ps1")
$rows = [Collections.Generic.List[object]]::new()
function Add-GuideRow($section, $model, $link, $id, $state, $extra, $family, $layout) {
    $rows.Add([ordered]@{section=$section; model=$model; link=$link; id=$id; state=$state; extra=$extra; family=$family; layout=$layout})
}
$links = @{Cable='有线'; Receiver='2.4G'; BluetoothLE='蓝牙'; Bluetooth='蓝牙'; GamepadWireless='无线'; GamepadWired='有线'; NearLink='星闪'; Usb='USB'}
$states = @{Compared='通过对照'; Observed='曾读到'; Pending='待验证'; Blocked='暂受阻'}
$samples = Import-Csv -LiteralPath "$root/docs/hardware-samples.csv" -Encoding utf8
foreach ($sample in $samples | Where-Object result -ne 'Unclassified' | Sort-Object model,link,revision -Unique) {
    $id = if ($sample.revision -eq 'Unknown') { '' } else { $sample.revision -replace '-Unknown$','' -replace '-', ' · ' }
    Add-GuideRow '实物记录' $sample.model $links[$sample.link] $id $states[$sample.result] $sample.source '' ''
}
if ($rows.Count -ne $summary[0].Samples) { throw 'Resolve duplicate hardware records before building the guide.' }
$family = ''
$expected = 0
$count = 0
$names = 0
$totals = @{}
foreach ($line in Get-Content -LiteralPath "$root/docs/hid-catalog.md" -Encoding utf8) {
    if ($line -match '^\| 全部规则 \| (\d+) \| (\d+) \| (\d+) \| (\d+) \| (\d+) \| (\d+) \| (\d+) \|$') {
        $totals = @{'有线'=$Matches[1]; '2.4G'=$Matches[2]; '星闪'=$Matches[3]; 'A'=$Matches[4]; 'B'=$Matches[5]; 'C'=$Matches[6]}
        if ([int]$Matches[7] -ne $expected) { throw 'Conflicting HID rule totals.' }
        continue
    }
    if ($line -match '^共 (\d+) 条匹配规则') { $expected = [int]$Matches[1]; continue }
    if ($line -match '^## (.+)（\d+）$') { $family = $Matches[1]; continue }
    if ($line -match '^## NuPhy (U1|3247) ') { $family = "NuPhy $($Matches[1])"; continue }
    if (!$family -or !$line.StartsWith('| ') -or $line -match '^\| (---|型号或系列 |产品名称 )') { continue }
    $c = $line.Trim('|').Trim() -split ' \| '
    if ($family -in 'NuPhy U1','NuPhy 3247' -and $c.Count -eq 3) {
        $hardware = if ($family -eq 'NuPhy U1') { '19F5:2620' } else { '19F5:3247' }
        Add-GuideRow '仅识别' $c[1] '2.4G' $hardware 'D 仅识别' $c[0] $family ''
        $names++
    } elseif ($c.Count -eq 7 -and $c[5] -cin 'A 默认读取','B 自动监听','B 自动查询','C 需确认') {
        $mode = $c[1] -split ' · ', 2
        $details = if ($mode.Count -gt 1) { "$family · $($mode[1])" } else { $family }
        Add-GuideRow '查询规则' $c[0] $mode[0] $c[2] $c[5] $c[3] $details $c[4]
        $count++
    } else { throw "Unexpected HID catalog format in $family." }
}
if (!$expected -or $count -ne $expected -or !$names -or !$totals.Count) { throw 'Incomplete compatibility index.' }
foreach ($key in $totals.Keys) {
    $actual = @($rows | Where-Object { $_.section -eq '查询规则' -and $key -in $_.link,$_.state.Substring(0,1) }).Count
    if ($actual -ne [int]$totals[$key]) { throw "Inconsistent guide count for $key." }
}
$payload = [ordered]@{version=$version; rows=$rows; rules=$count; names=$names; samples=$summary[0].Samples}
$json = ConvertTo-Json -InputObject $payload -Compress -Depth 5 -EscapeHandling EscapeHtml
$html = [IO.File]::ReadAllText("$PSScriptRoot/compatibility-guide.html")
if ($html.Split('@@INDEX@@').Length -ne 2) { throw 'Invalid compatibility template.' }
[IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination),
    $html.Replace('@@INDEX@@', $json), [Text.UTF8Encoding]::new($false))
"Created $Destination ($count rules, $names identification entries, $($summary[0].Samples) sample connections)."
