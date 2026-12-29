#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Check)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$docs = (Resolve-Path -LiteralPath "$PSScriptRoot/../docs").Path

# The offline catalog supplies the device names, connection modes and activation
# policy. It publishes device kinds as totals only. Keep mixed protocols explicit
# and verify every kind/link/grade subtotal before writing the reader's index.
function Get-DeviceCategory([string]$Family, [string]$Model) {
    switch -Regex ($Family) {
        '^(Icarus|HoltekMouse|AjazzNl|RkMouse|LiftElite|AkkoDash|BeiYing|Eweadn09|PulsarXs|VaxeePower|Telink)$' { return '鼠标' }
        '^(Iqunix|YjxKeyboard)$' { return '键盘' }
        '^(HecateCable|HecateRadio|BlkRadio|XiberiaRadio|QuantumUsb|QuantumRadio|QuantumLegacy|AstroBase|CloudFlight|CloudAlpha2)$' { return '耳机' }
        '^(KoneAir|MasterStatus|PulseStatus|DeluxInfo)$' { return '鼠标' }
        '^(CompXPower|BitMouse|LauncherMouse|EvisionMouse|EvisionG3|SinoMouse|Raigor|ScyroxCard|YjxMouse|Crociris|NearMouse|SemicoMouse)$' { return '鼠标' }
        '^(EvisionKeys|EvisionHubKeys|SemicoKeys)$' { return '键盘' }
        '^(Aerox2|AjazzNearLink|Aula8K|Aurora|CompX(Control|Single)?|DriverCore|Evision|NinjaStatus|NinjaPower|Haste2|HecateG5M|Incott|InphicKp|Keychron8K|Pulsefire|RapooLegacy|RapooVt|RazerFeature|VgnKc2)$' { return '鼠标' }
        '^(ByControl|ByKeyboard|ByShared|ByV4|CherryBoard2?|CounterBoard|MchoseGlw|NuPhy|Retro87|SemicoKeyboard|SonixInfo|SonixLevel|SonixPage|SonixWide|VgnBoard)$' { return '键盘' }
        '^(Arctis7Plus|AtkN9|AulaG9|BragiAudio|Centurion(F2)?|CloudAlpha|CloudClassic|CloudFlight2|CloudIII|GameBuds|Hecate|HidPlusAudio|MHub|MchoseMc|MchoseTurbo|MchoseV9|Nova5|Nova7|NovaHub|NovaStation|RazerAudio|RogAudio)$' { return '耳机' }
        '^(Flydigi|GameSirInfo|GameSirNova)$' { return '手柄' }
        '^RogReceiver$' { return '通用接收器' }
        '^(Aerox|HidPlus|MchoseInfo|RogDirect|Slipstream)$' {
            if ($Model -match '^(罗技 |Logi Bolt$)') { return '通用接收器' }
            if ($Model -match '^(Apex |Logitech (G915|PRO X TKL)|MCHOSE (G98|K87)|ROG (Azoth|Falchion|Strix Scope)|CORSAIR K65)') { return '键盘' }
            return '鼠标'
        }
        default { throw "Classify new protocol $Family before generating the index." }
    }
}

$brands = '8BitDo','AJAZZ','ASUS','ASTRO','ATK','Attack Shark','AULA','CHERRY','CORSAIR','CRDRAKO','EWEADN',
    'Flydigi','GameSir','GANSS','HECATE','Hitscan','HyperX','Incott','Inphic','JBL','Keychron','LAMZU',
    'Logitech','LunaFury','MCHOSE','Ninjutso','NuPhy','Pulsar','Rapoo','Razer','Redragon','SCYROX','SKN','Sprime','SteelSeries',
    'Vancer','VGN','VXE','Weikav','WLmouse','Zaopin','G-Wolves','Thunderobot','Pwnage','Darmoshark',
    'Noir','EVGA','Unius','Glorious','Higround','CROCIRIS','DAREU','ENDORFY','Lenovo','IQUNIX','HUAWEI','Press Play'
$brands = ($brands + 'XIBERIA','FIFINE','iKF','Picun','DaiLing','TAIDU','WAIZOWL','Orbital','Lofree',
    'UGREEN','Philips','Firewing','WALLHACK','Akko','MSI','MADLIONS','RK','NZXT','VAXEE','MACHENIKE',
    'Cougar','Teevolution','Chimera','GravaStar','iRocks','Acer','ARDOR','RAKK','Cooler Master','ROCCAT','Delux') | Sort-Object
function Get-Brand([string]$Family, [string]$Model) {
    if ($Family -eq 'VgnKc2') { return 'VGN' }
    $name = $Model -replace '^无线(键盘|鼠标) · ', ''
    switch -Regex ($name) {
        '^(CompX|Evision|Raigor|Semico|Sinowealth|NearLink|YJX|Crave|Graphite|Lomz|Lunacy) ' { return 'Other' }
        '^(Aerox|Apex|Arctis|CS2) ' { return 'SteelSeries' }
        '^(ROG|TUF) ' { return 'ASUS' }
        '^(罗技|Logi) ' { return 'Logitech' }
        '^英菲克 ' { return 'Inphic' }
        '^飞智 ' { return 'Flydigi' }
        # Do not infer a brand from a shared VID/PID or a protocol name.
        '^(CompX|SONiX|MAD 8K|NK NANO|Nova Ergo Mouse|Dragonfly F2 Master\+|X2H Mini)$' { return 'Other' }
    }
    foreach ($brand in $brands) {
        if ($name -eq $brand -or $name.StartsWith("$brand ", [StringComparison]::OrdinalIgnoreCase)) { return $brand }
    }
    throw "Classify new model $Model before generating the index."
}

$kinds = [ordered]@{ '鼠标'='Mouse'; '键盘'='Keyboard'; '耳机'='Audio'; '手柄'='Gamepad'; '通用接收器'='Receiver' }
$grades = @{ 'A 默认读取'='A'; 'B 自动监听'='B'; 'B 自动查询'='B · 查询 / Query'; 'C 需确认'='C' }
$modes = '2.4G','有线','星闪'
$summary = @{}
$rules = [Collections.Generic.List[object]]::new()
$identities = [Collections.Generic.List[object]]::new()
$family = $null
foreach ($line in Get-Content -LiteralPath "$docs/hid-catalog.md" -Encoding utf8) {
    if ($line -match '^## (.+)（\d+）$') { $family = $Matches[1]; continue }
    if ($line -match '^## NuPhy (U1|3247) 接收器 · 只识别连接$') { $family = $Matches[1]; continue }
    if ($line.StartsWith('## ')) { throw "Unknown catalog section $line" }
    if (!$line.StartsWith('| ') -or $line -match '^\| (---|设备类型 |型号或系列 |产品名称 )') { continue }
    $c = $line.Trim('|').Trim() -split ' \| '
    if (!$family -and $c.Count -eq 8) {
        $summary[$c[0]] = $c[1..7] -join ','
    } elseif ($family -in 'U1','3247' -and $c.Count -eq 3) {
        $identities.Add([pscustomobject]@{ Series=$family; Model=$c[1]; Product=$c[0] })
    } elseif ($family -and $c.Count -eq 7 -and $grades.ContainsKey($c[5])) {
        $mode = ($c[1] -split ' · ')[0]
        if ($mode -notin $modes) { throw "Unknown device link $mode" }
        $rules.Add([pscustomobject]@{
            Brand=Get-Brand $family $c[0]; Kind=Get-DeviceCategory $family $c[0]
            Model=$c[0]; Mode=$mode; Grade=$grades[$c[5]]; Products=$c[3]; Hardware=$c[2]
        })
    } else { throw "Unexpected catalog row $line" }
}
if (!$identities.Count -or !$rules.Count) { throw 'Incomplete device catalog.' }
foreach ($kind in @($kinds.Keys) + '全部规则') {
    $rows = if ($kind -eq '全部规则') { $rules } else { $rules | Where-Object Kind -eq $kind }
    $counts = @(
        foreach ($mode in '有线','2.4G','星闪') { @($rows | Where-Object Mode -eq $mode).Count }
        foreach ($letter in 'A','B','C') { @($rows | Where-Object Grade -like "$letter*").Count }
        @($rows).Count
    )
    if (($counts -join ',') -cne $summary[$kind]) { throw "Incorrect device/link/grade totals for $kind." }
}

# Each row represents a catalog display name. Keep model-bearing USB aliases
# searchable when a generic receiver or series name hides the actual model.
$aliases = @{
    'LunaFury TYPE33'='TYPE33ES / TYPE33EL / TYPE33EP / TYPE33EVO'
    'LunaFury LUNA33'='Luna33-W / Luna33-B'
    '无线键盘 · MCHOSE'='MCHOSE G98 V2'
    'MCHOSE 无线鼠标'='MCHOSE A7 V3 Ultra+ / MCHOSE K5 Ultra'
    'GameSir Nova 系列'='GameSir Nova 2 / GameSir Nova 2 Lite'
    'GameSir Super Nova'='GameSir NovaPro'
    'Keychron Link-KM'='Keychron M6'
    'Keychron Ultra-Link 8K'='Keychron M6 8K / Keychron M4 8K / Keychron M5'
    'Keychron TurboLink 8K'='Keychron G6 HE'
    'SKN Link-KM'='JZM5 mouse'
    'Incott 8K'='incott 029 pro 8K wireless mouse / Incott G23'
    'Rapoo VT3 Pro 系列'='Rapoo VT3 Pro Max'
    '飞智 黑武士 5 Pro'='Flydigi Vader 5 Pro'
    'AJAZZ AK820 MAX'='AJAZZ AK820MAX ULTRA / AJAZZ AK820MAX U'
    'VXE V87'='VXE V87 RGB'
}
$models = @($rules | Group-Object Model)
$receivers = @($identities | Group-Object Model)
$byBrand = $models | Group-Object { $_.Group[0].Brand } -AsHashTable -AsString
foreach ($brand in $brands + 'Other') {
    if (!$byBrand.ContainsKey($brand)) { throw "No products found for $brand." }
}
foreach ($model in $aliases.Keys) {
    $names = @($rules | Where-Object Model -eq $model | ForEach-Object { $_.Products -split ' / ' })
    foreach ($name in ($aliases[$model] -split ' / ')) {
        if ($name -cnotin $names) { throw "Check product name $name for $model." }
    }
}

$labels = @{
    'ASUS'='ASUS / ROG / TUF'; 'AULA'='AULA 狼蛛'; 'Flydigi'='Flydigi 飞智'
    'Inphic'='Inphic 英菲克'; 'Logitech'='Logitech 罗技'; 'MCHOSE'='MCHOSE 迈从'
    'Rapoo'='Rapoo 雷柏'; 'Razer'='Razer 雷蛇'; 'SteelSeries'='SteelSeries 赛睿'; 'Other'='其他 / Other'
}
$links = foreach ($brand in $brands + 'Other') {
    $anchor = $brand.ToLowerInvariant().Replace(' ', '-')
    $label = if ($labels.ContainsKey($brand)) { $labels[$brand] } else { $brand }
    "[$label](#$anchor)"
}
$intro = @"
# 外设型号索引 · Device index

按 **Ctrl+F** 搜索型号，或点击品牌。找到当前连接方式对应的列，查看电量读取方式。同款外设的有线和 2.4G 模式可能不同。

Use **Ctrl+F** to find a model or choose a brand. Check the column for the connection you use. A device can have different rules for USB and wireless.

$($links -join ' · ') · [NuPhy 仅识别 / Identification only](#nuphy-receivers)

## 如何查看 · Reading the list

| 标记 | 读取方式 | How it works |
| :---: | --- | --- |
| **A** | 匹配后默认读取 | Read by default on a match |
| **B** | 条件满足时自动监听。标有“查询”的设备会发送状态请求，部分接收器等到对应鼠标或键盘活动后才查。可在设置中关闭 | Listens automatically after checks. “Query” sends status requests. Some receivers require input from the corresponding mouse or keyboard. Optional in Settings |
| **C** | 用户确认后尝试读取。多槽接收器的授权仅本次有效 | Try after confirmation. Multi-slot receivers require a new confirmation each session |
| **D** | 仅识别接收器，可用于绑定。无法据此判断外设在线或读取电量 | Receiver identification and binding only. No device presence or battery status |
| — | 该连接没有专用规则，仍可能通过系统或标准接口读取 | No dedicated rule for this connection. Standard interfaces may still work |

**$($brands.Count) 个品牌分组**及其他设备，共 $($models.Count) 个型号、系列和接收器条目，对应 $($rules.Count) 条专用电量规则。同名条目合并显示，括号内为部分 USB 产品名称。**分级仅表示读取方式。** 实际能否读到电量取决于固件、接口和连接状态。

**$($brands.Count) brand groups** plus other devices. The $($models.Count) model, series and receiver entries combine $($rules.Count) battery rules by display name. Parentheses show selected USB names. **Grades describe how reading starts.** Results depend on the firmware, interface and connection.

[接口、硬件编号与来源 / USB IDs and sources](hid-catalog.md) · [实机记录 / Hardware checks](compatibility.md) · [反馈设备 / Report a device](https://github.com/SoFanzZ/PeriDock/issues/new/choose)

## 读取范围与实机记录 · Coverage and observations

蓝牙、Windows 电量属性、标准 HID 和手柄电池接口按设备上报的信息读取，适用型号不限于下表。以下连接曾在 Windows 10 上读到电量。

Bluetooth, Windows battery properties, standard HID fields and gamepad APIs can work beyond this list. These readings were observed on Windows 10.

| 设备 / Device | 曾读到电量 / Observed | 说明 / Details |
| --- | --- | --- |
| ATK ARC 01 ULTIMATE+ | USB、2.4G | 无线样本使用 ATK 接收器 M / The wireless sample used ATK receiver M |
| NuPhy Node 75 LP | 蓝牙 / Bluetooth | 有线和 2.4G 暂无电量 / No reading over USB or 2.4G |
| HUAWEI FreeClip 2 | 蓝牙 / Bluetooth | 整体电量 / Combined level only |

## 专用电量规则 · Device-specific battery rules
"@
$lines = [Collections.Generic.List[string]]::new()
$lines.Add($intro)
foreach ($brand in $brands + 'Other') {
    $entries = $byBrand[$brand]
    $lines.Add("")
    $lines.Add("### $brand")
    $lines.Add("")
    if ($brand -eq 'ATK') {
        $lines.Add('ARC 01 ULTIMATE+ 的 2.4G 实物记录见下表「ATK 接收器 M」。该规则按接收器匹配。')
        $lines.Add('')
        $lines.Add('For the ARC 01 ULTIMATE+ wireless sample, see ATK 接收器 M below. The rule matches the receiver.')
        $lines.Add('')
    }
    if ($brand -eq 'NuPhy') {
        $lines.Add('[查看仅识别的 2.4G 接收器 / See identification-only 2.4G receivers](#nuphy-receivers)')
        $lines.Add('')
    }
    $hasNearLink = '星闪' -in $entries.Group.Mode
    $header = '| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |'
    $divider = '| --- | --- | :---: | :---: |'
    if ($hasNearLink) { $header += ' 星闪 / NearLink |'; $divider += ' :---: |' }
    $lines.Add($header)
    $lines.Add($divider)
    foreach ($entry in ($entries | Sort-Object -Culture en-US Name)) {
        $model = $entry.Name
        $kind = $entry.Group[0].Kind
        if (@($entry.Group | Where-Object { $_.Kind -ne $kind -or $_.Brand -ne $brand }).Count) {
            throw "Ambiguous display name $model."
        }
        $cells = foreach ($mode in $modes) {
            if (!$hasNearLink -and $mode -eq '星闪') { continue }
            $levels = @($entry.Group | Where-Object Mode -eq $mode | Select-Object -ExpandProperty Grade -Unique)
            if ($levels.Count -gt 1) {
                # Distinct revisions of the same model may have different permissions.
                $variants = $entry.Group | Where-Object Mode -eq $mode
                foreach ($variant in ($variants | Group-Object Hardware)) {
                    if (@($variant.Group.Grade | Select-Object -Unique).Count -gt 1) {
                        throw "Conflicting grades for $model on $mode ($($variant.Name))."
                    }
                }
                ($variants | Group-Object Grade | ForEach-Object {
                    "$($_.Name) ($($_.Group.Hardware -join ', '))"
                }) -join '<br>'
            } elseif ($levels.Count) { $levels[0] } else { '—' }
        }
        if ($aliases.ContainsKey($model)) { $model += " ($($aliases[$model]))" }
        $lines.Add("| $model | $kind / $($kinds[$kind]) | $($cells -join ' | ') |")
    }
}

$lines.Add(@"

## NuPhy receivers

**仅识别 / Identification only** · $($identities.Count) 个接收器名称对应 $($receivers.Count) 个键盘型号。仅限 2.4G 接收器识别和绑定，不计入电量规则。绑定后也不会沿用蓝牙旧电量。

$($identities.Count) receiver names map to $($receivers.Count) keyboard models. These 2.4G receivers can be identified and bound. They do not supply battery readings or reuse old Bluetooth levels.

| 型号 / Model | 2.4G | 接收器名称 / Receiver name |
| --- | :---: | --- |
"@)
foreach ($entry in ($receivers | Sort-Object -Culture en-US Name)) {
    $lines.Add("| $($entry.Name) | D | $($entry.Group.Product -join ' / ') |")
}
$lines.Add('')
$lines.Add('<!-- Generated from hid-catalog.md by eng/Update-DeviceList.ps1. Run with -Check to verify. -->')
$content = ($lines -join [char]10).ReplaceLineEndings([char]10) + [char]10
$path = "$docs/devices.md"
if ($Check) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or [IO.File]::ReadAllText($path).ReplaceLineEndings([char]10) -cne $content) {
        throw 'Device list is out of date. Run ./eng/Update-DeviceList.ps1.'
    }
} else {
    [IO.File]::WriteAllText($path, $content, [Text.UTF8Encoding]::new($false))
}
"$($rules.Count) battery rules, $($models.Count) model/series entries, $($brands.Count) brands plus other devices, $($receivers.Count) identification-only models."
