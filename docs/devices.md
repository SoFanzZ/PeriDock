# 外设型号索引 · Device index

按 **Ctrl+F** 搜索型号，或点击品牌。找到当前连接方式对应的列，查看电量读取方式。同款外设的有线和 2.4G 模式可能不同。

Use **Ctrl+F** to find a model or choose a brand. Check the column for the connection you use. A device can have different rules for USB and wireless.

[8BitDo](#8bitdo) · [Acer](#acer) · [AJAZZ](#ajazz) · [Akko](#akko) · [ARDOR](#ardor) · [ASTRO](#astro) · [ASUS / ROG / TUF](#asus) · [ATK](#atk) · [Attack Shark](#attack-shark) · [AULA 狼蛛](#aula) · [CHERRY](#cherry) · [Chimera](#chimera) · [Cooler Master](#cooler-master) · [CORSAIR](#corsair) · [Cougar](#cougar) · [CRDRAKO](#crdrako) · [CROCIRIS](#crociris) · [DaiLing](#dailing) · [DAREU](#dareu) · [Darmoshark](#darmoshark) · [Delux](#delux) · [ENDORFY](#endorfy) · [EVGA](#evga) · [EWEADN](#eweadn) · [FIFINE](#fifine) · [Firewing](#firewing) · [Flydigi 飞智](#flydigi) · [G-Wolves](#g-wolves) · [GameSir](#gamesir) · [GANSS](#ganss) · [Glorious](#glorious) · [GravaStar](#gravastar) · [HECATE](#hecate) · [Higround](#higround) · [Hitscan](#hitscan) · [HUAWEI](#huawei) · [HyperX](#hyperx) · [iKF](#ikf) · [Incott](#incott) · [Inphic 英菲克](#inphic) · [IQUNIX](#iqunix) · [iRocks](#irocks) · [JBL](#jbl) · [Keychron](#keychron) · [LAMZU](#lamzu) · [Lenovo](#lenovo) · [Lofree](#lofree) · [Logitech 罗技](#logitech) · [LunaFury](#lunafury) · [MACHENIKE](#machenike) · [MADLIONS](#madlions) · [MCHOSE 迈从](#mchose) · [MSI](#msi) · [Ninjutso](#ninjutso) · [Noir](#noir) · [NuPhy](#nuphy) · [NZXT](#nzxt) · [Orbital](#orbital) · [Philips](#philips) · [Picun](#picun) · [Press Play](#press-play) · [Pulsar](#pulsar) · [Pwnage](#pwnage) · [RAKK](#rakk) · [Rapoo 雷柏](#rapoo) · [Razer 雷蛇](#razer) · [Redragon](#redragon) · [RK](#rk) · [ROCCAT](#roccat) · [SCYROX](#scyrox) · [SKN](#skn) · [Sprime](#sprime) · [SteelSeries 赛睿](#steelseries) · [TAIDU](#taidu) · [Teevolution](#teevolution) · [Thunderobot](#thunderobot) · [UGREEN](#ugreen) · [Unius](#unius) · [Vancer](#vancer) · [VAXEE](#vaxee) · [VGN](#vgn) · [VXE](#vxe) · [WAIZOWL](#waizowl) · [WALLHACK](#wallhack) · [Weikav](#weikav) · [WLmouse](#wlmouse) · [XIBERIA](#xiberia) · [Zaopin](#zaopin) · [其他 / Other](#other) · [NuPhy 仅识别 / Identification only](#nuphy-receivers)

## 如何查看 · Reading the list

| 标记 | 读取方式 | How it works |
| :---: | --- | --- |
| **A** | 匹配后默认读取 | Read by default on a match |
| **B** | 条件满足时自动监听。标有“查询”的设备会发送状态请求，部分接收器等到对应鼠标或键盘活动后才查。可在设置中关闭 | Listens automatically after checks. “Query” sends status requests. Some receivers require input from the corresponding mouse or keyboard. Optional in Settings |
| **C** | 用户确认后尝试读取。多槽接收器的授权仅本次有效 | Try after confirmation. Multi-slot receivers require a new confirmation each session |
| **D** | 仅识别接收器，可用于绑定。无法据此判断外设在线或读取电量 | Receiver identification and binding only. No device presence or battery status |
| — | 该连接没有专用规则，仍可能通过系统或标准接口读取 | No dedicated rule for this connection. Standard interfaces may still work |

**88 个品牌分组**及其他设备，共 587 个型号、系列和接收器条目，对应 1375 条专用电量规则。同名条目合并显示，括号内为部分 USB 产品名称。**分级仅表示读取方式。** 实际能否读到电量取决于固件、接口和连接状态。

**88 brand groups** plus other devices. The 587 model, series and receiver entries combine 1375 battery rules by display name. Parentheses show selected USB names. **Grades describe how reading starts.** Results depend on the firmware, interface and connection.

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

### 8BitDo

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| 8BitDo Retro 87 X | 键盘 / Keyboard | C | B · 查询 / Query |

### Acer

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Acer OMR404 | 鼠标 / Mouse | B · 查询 / Query | — |

### AJAZZ

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB | 星闪 / NearLink |
| --- | --- | :---: | :---: | :---: |
| AJAZZ AJ159 NearLink | 鼠标 / Mouse | — | — | B |
| AJAZZ AJ200 / AJ200P | 鼠标 / Mouse | B · 查询 / Query | — | — |
| AJAZZ AK820 MAX (AJAZZ AK820MAX ULTRA / AJAZZ AK820MAX U) | 键盘 / Keyboard | B · 查询 / Query | — | — |
| AJAZZ AK820 MAX Plus | 键盘 / Keyboard | C | — | — |
| AJAZZ AK992 | 键盘 / Keyboard | B · 查询 / Query | — | — |
| AJAZZ G03 / G04 系列 | 鼠标 / Mouse | — | — | B · 查询 / Query |
| AJAZZ YJX 鼠标 | 鼠标 / Mouse | B · 查询 / Query | — | — |
| AJAZZ 星闪鼠标 | 鼠标 / Mouse | — | — | B · 查询 / Query |

### Akko

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Akko Dash V9 Ultra | 鼠标 / Mouse | B · 查询 / Query | — |
| Akko Evision 鼠标 | 鼠标 / Mouse | B · 查询 / Query | — |
| Akko V9 Dash Pro | 鼠标 / Mouse | B · 查询 / Query | — |

### ARDOR

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| ARDOR GAMING Fury Plus | 鼠标 / Mouse | B · 查询 / Query | — |

### ASTRO

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| ASTRO A20 X | 耳机 / Audio | C | — |
| ASTRO A50 Gen 5 | 耳机 / Audio | C | — |
| ASTRO A50 X | 耳机 / Audio | C | — |

### ASUS

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| ASUS MD200 | 鼠标 / Mouse | B · 查询 / Query | — |
| ASUS ProArt Mouse MD301 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ASUS TX Gaming Mini | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ASUS TX Gaming Mouse | 鼠标 / Mouse | B · 查询 / Query | — |
| ROG Azoth | 键盘 / Keyboard | C | B · 查询 / Query |
| ROG Azoth Extreme | 键盘 / Keyboard | — | B · 查询 / Query |
| ROG Azoth Extreme SE | 键盘 / Keyboard | — | B · 查询 / Query |
| ROG Azoth X | 键盘 / Keyboard | C | B · 查询 / Query |
| ROG Cetra Open Wireless | 耳机 / Audio | C | — |
| ROG Cetra SpeedNova | 耳机 / Audio | C | — |
| ROG Chakram | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Chakram X | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Delta II | 耳机 / Audio | C | — |
| ROG Falchion | 键盘 / Keyboard | C | B · 查询 / Query |
| ROG Falchion RX Low Profile | 键盘 / Keyboard | — | B · 查询 / Query |
| ROG Gladius II Wireless | 鼠标 / Mouse | B · 查询 / Query | — |
| ROG Gladius III Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Gladius III Wireless AimPoint | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Gladius III Wireless AimPoint EVA-02 Edition | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Harpe Ace Aim Lab Edition | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Harpe Ace Extreme | 鼠标 / Mouse | — | B · 查询 / Query |
| ROG Harpe Ace Mini | 鼠标 / Mouse | — | B · 查询 / Query |
| ROG Harpe II Ace | 鼠标 / Mouse | — | B · 查询 / Query |
| ROG Keris II Ace | 鼠标 / Mouse | — | B · 查询 / Query |
| ROG Keris II Origin | 鼠标 / Mouse | — | B · 查询 / Query |
| ROG Keris II Origin KJP | 鼠标 / Mouse | — | B · 查询 / Query |
| ROG Keris Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Keris Wireless AimPoint | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Keris Wireless EVA Edition | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Omni | 通用接收器 / Receiver | C | — |
| ROG Pelta | 耳机 / Audio | C | — |
| ROG Pugio II | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Spatha X | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG SpeedNova 8K | 通用接收器 / Receiver | C | — |
| ROG Strix Carry | 鼠标 / Mouse | B · 查询 / Query | — |
| ROG Strix Impact II Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| ROG Strix Scope II 96 RX Wireless | 键盘 / Keyboard | — | B · 查询 / Query |
| ROG Strix Scope II 96 Wireless | 键盘 / Keyboard | — | B · 查询 / Query |
| TUF Gaming M4 Wireless | 鼠标 / Mouse | B · 查询 / Query | — |
| TUF Gaming Mini Miku Edition | 鼠标 / Mouse | B · 查询 / Query | — |

### ATK

ARC 01 ULTIMATE+ 的 2.4G 实物记录见下表「ATK 接收器 M」。该规则按接收器匹配。

For the ARC 01 ULTIMATE+ wireless sample, see ATK 接收器 M below. The rule matches the receiver.

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB | 星闪 / NearLink |
| --- | --- | :---: | :---: | :---: |
| ATK / VGN Evision 键盘 | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query | — |
| ATK / VXE Bitmouse | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query | — |
| ATK / VXE CompX | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query | — |
| ATK 8K Dongle-H | 鼠标 / Mouse | B · 查询 / Query | — | — |
| ATK 8K Nano | 鼠标 / Mouse | B · 查询 / Query | — | — |
| ATK A9 Air+ | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK A9 Plus / A9 Mini+ | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK A9 Pro | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK ARC 01 ULTIMATE+ | 鼠标 / Mouse | — | A | — |
| ATK F1 PRO MAX | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK F1 ULTIMATE 2.0 | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK F1 V3 ULTIMATE+ | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK F1 V3 Ultimate+ / LEVIATAN+ | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK Holtek 鼠标 | 鼠标 / Mouse | B · 查询 / Query | — | — |
| ATK MAD R+ | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK N9V2 PRO | 耳机 / Audio | C | — | — |
| ATK N9V2 ULTIMATE | 耳机 / Audio | C | — | — |
| ATK N9V2 Ultra | 耳机 / Audio | C | — | — |
| ATK U2 Pro | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK V75X | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query | — |
| ATK X1 | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK X1 Pro Max | 鼠标 / Mouse | — | B · 查询 / Query | — |
| ATK X1 Ultimate | 鼠标 / Mouse | — | B · 查询 / Query | C |
| ATK Z87 | 键盘 / Keyboard | B · 查询 / Query | — | — |
| 无线鼠标 · ATK 8K | 鼠标 / Mouse | B · 查询 / Query | — | — |
| 无线鼠标 · ATK NANO L | 鼠标 / Mouse | B · 查询 / Query | — | — |
| 无线鼠标 · ATK 接收器 L | 鼠标 / Mouse | B · 查询 / Query | — | — |
| 无线鼠标 · ATK 接收器 M | 鼠标 / Mouse | A | — | — |

### Attack Shark

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Attack Shark R5 Ultra | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Attack Shark R6 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Attack Shark R8 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Attack Shark X98 | 键盘 / Keyboard | C | — |

### AULA

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| AULA 8K | 鼠标 / Mouse | C | — |
| AULA A7 | 耳机 / Audio | C | — |
| AULA A8 | 耳机 / Audio | C | — |
| AULA F108 Pro | 键盘 / Keyboard | C | — |
| AULA F87 Pro V2C | 键盘 / Keyboard | B · 查询 / Query | — |
| AULA G9 | 耳机 / Audio | B | — |
| AULA V9 Pro+ | 鼠标 / Mouse | B · 查询 / Query | — |

### CHERRY

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB | 星闪 / NearLink |
| --- | --- | :---: | :---: | :---: |
| CHERRY M50 Wireless | 鼠标 / Mouse | — | — | B · 查询 / Query |
| CHERRY MW 5500 | 鼠标 / Mouse | B · 查询 / Query | — | — |
| CHERRY MX 2.0S WL Pro | 键盘 / Keyboard | C | — | — |
| CHERRY MX 3.0S Wireless | 键盘 / Keyboard | C | — | — |
| CHERRY PIXIU 75 | 键盘 / Keyboard | C | — | — |

### Chimera

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Chimera V2 | 鼠标 / Mouse | B · 查询 / Query | — |

### Cooler Master

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Cooler Master MM712 | 鼠标 / Mouse | — | B · 查询 / Query |
| Cooler Master MM712 / MM731 | 鼠标 / Mouse | B · 查询 / Query | — |
| Cooler Master MM731 | 鼠标 / Mouse | — | B · 查询 / Query |

### CORSAIR

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Corsair CompX | 鼠标 / Mouse | B · 查询 / Query | — |
| CORSAIR HARPOON RGB Wireless | 鼠标 / Mouse | C | — |
| CORSAIR HS35 V3 Wireless | 耳机 / Audio | C | — |
| CORSAIR HS80 RGB | 耳机 / Audio | C | — |
| CORSAIR K65 PLUS Wireless | 键盘 / Keyboard | C | C |
| CORSAIR SABRE v2 Pro CF | 鼠标 / Mouse | B · 查询 / Query | — |
| CORSAIR SABRE v2 Pro 系列 | 鼠标 / Mouse | — | B · 查询 / Query |
| CORSAIR VIRTUOSO XT | 耳机 / Audio | C | — |

### Cougar

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Cougar Revenger Pro / Pro 4K | 鼠标 / Mouse | B · 查询 / Query | — |
| Cougar Revenger Pro 4K | 鼠标 / Mouse | — | B · 查询 / Query |

### CRDRAKO

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| CRDRAKO KO-ONE 8K | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### CROCIRIS

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| CROCIRIS T7 GT | 耳机 / Audio | C | — |
| CROCIRIS X7 系列 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### DaiLing

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| DaiLing G3 / G4 | 耳机 / Audio | C | — |

### DAREU

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| DAREU CompX | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### Darmoshark

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Darmoshark 4K Dock | 鼠标 / Mouse | B · 查询 / Query | — |
| Darmoshark Launcher | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Darmoshark M3 ULTRA | 鼠标 / Mouse | B · 查询 / Query | — |

### Delux

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Delux M800 / M800 Pro / Ninjutso Sora | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### ENDORFY

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| ENDORFY CompX | 鼠标 / Mouse | B · 查询 / Query | — |

### EVGA

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| EVGA X20 | 鼠标 / Mouse | B · 查询 / Query | — |

### EWEADN

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| EWEADN A5 同协议接收器 | 鼠标 / Mouse | B · 查询 / Query | — |
| EWEADN S9 系列 | 鼠标 / Mouse | — | B · 查询 / Query |
| EWEADN X87 | 键盘 / Keyboard | C | — |
| EWEADN 无线鼠标 | 鼠标 / Mouse | B · 查询 / Query | — |

### FIFINE

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| FIFINE AmpliGame HT6 | 耳机 / Audio | C | — |

### Firewing

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Firewing K81 | 键盘 / Keyboard | B · 查询 / Query | — |

### Flydigi

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| 飞智 APEX 5 | 手柄 / Gamepad | C | — |
| 飞智 APEX 6 | 手柄 / Gamepad | C | — |
| 飞智 黑武士 5 Pro (Flydigi Vader 5 Pro) | 手柄 / Gamepad | C | — |

### G-Wolves

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| G-Wolves 3817 Receiver | 鼠标 / Mouse | B · 查询 / Query | — |
| G-Wolves 8K | 鼠标 / Mouse | B · 查询 / Query | — |
| G-Wolves Fenrir | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves Fenrir Max | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves Fenrir Max Asym | 鼠标 / Mouse | — | B · 查询 / Query |
| G-Wolves Fenrir Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HSK Lite | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HSK Plus | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HSK Plus ACE | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HSK Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HSK Pro 2.0 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HSK Pro ACE | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HT-S ACE | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HT-S2 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HT-S2 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTM Plus | 鼠标 / Mouse | — | B · 查询 / Query |
| G-Wolves HTR | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTR Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTS Plus | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTS Plus ACE | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTS Ultra | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTX | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTX ACE | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTX Mini | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 鼠标 / Mouse | — | B · 查询 / Query |
| G-Wolves HTXU | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 鼠标 / Mouse | — | B · 查询 / Query |
| G-Wolves VUK | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| G-Wolves VUK Mini | 鼠标 / Mouse | — | B · 查询 / Query |

### GameSir

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| GameSir Nova 系列 (GameSir Nova 2 / GameSir Nova 2 Lite) | 手柄 / Gamepad | C | — |
| GameSir Super Nova (GameSir NovaPro) | 手柄 / Gamepad | C | — |
| GameSir Tarantula Pro | 手柄 / Gamepad | C | — |

### GANSS

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| GANSS GS3075T | 键盘 / Keyboard | C | — |
| GANSS GS3104T-Pro | 键盘 / Keyboard | C | — |

### Glorious

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Glorious Model D 2 PRO | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Model D 2 PRO 4K/8K | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Model D PRO Wireless | 鼠标 / Mouse | B · 查询 / Query | — |
| Glorious Model D Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Model D- Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Model O 2 PRO | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Model O 2 PRO 4K/8K | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Model O PRO Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Model O Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Model O- Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Series 2 PRO | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Glorious Series One PRO | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### GravaStar

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| GravaStar Mercury X Pro 系列 | 鼠标 / Mouse | — | B · 查询 / Query |
| GravaStar 无线鼠标 | 鼠标 / Mouse | B · 查询 / Query | — |

### HECATE

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| HECATE AIR 3 | 耳机 / Audio | C | — |
| HECATE CompX | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| HECATE G 系列 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| HECATE G2 Max | 耳机 / Audio | C | B · 查询 / Query |
| HECATE G3 | 耳机 / Audio | C | B · 查询 / Query |
| HECATE G3 Max | 耳机 / Audio | C | B · 查询 / Query |
| HECATE G4 Max | 耳机 / Audio | C | B · 查询 / Query |
| HECATE G5 | 耳机 / Audio | C | — |
| HECATE G5 Max | 耳机 / Audio | C | B · 查询 / Query |
| HECATE G5 Max V2 | 耳机 / Audio | C | B · 查询 / Query |
| HECATE G5M Pro | 鼠标 / Mouse | C | — |
| HECATE GX03 Ultra | 耳机 / Audio | C | — |
| HECATE GX05 Master | 耳机 / Audio | C | — |
| HECATE GX07 Ultra | 耳机 / Audio | C | — |
| HECATE SX50 | 耳机 / Audio | C | — |
| HECATE V3 Max | 耳机 / Audio | C | B · 查询 / Query |
| HECATE V5 Max | 耳机 / Audio | C | B · 查询 / Query |
| 无线鼠标 · HECATE | 鼠标 / Mouse | C | — |

### Higround

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Higround wireless mouse | 鼠标 / Mouse | B · 查询 / Query | — |

### Hitscan

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Hitscan 8K Dongle | 鼠标 / Mouse | B · 查询 / Query | — |
| Hitscan Hyperlight | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Hitscan Hyperlight 8K | 鼠标 / Mouse | B · 查询 / Query | — |
| Hitscan Hyperlight N | 鼠标 / Mouse | — | B · 查询 / Query |
| Hitscan Hyperlight X | 鼠标 / Mouse | — | B · 查询 / Query |

### HUAWEI

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB | 星闪 / NearLink |
| --- | --- | :---: | :---: | :---: |
| HUAWEI Mouse CD28S | 鼠标 / Mouse | — | — | B · 查询 / Query |
| HUAWEI Mouse GT | 鼠标 / Mouse | — | — | B · 查询 / Query |
| HUAWEI 星闪鼠标 | 鼠标 / Mouse | — | — | B · 查询 / Query |

### HyperX

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| HyperX Cloud Alpha 2 Wireless | 耳机 / Audio | C | — |
| HyperX Cloud Alpha Wireless | 耳机 / Audio | C | — |
| HyperX Cloud Flight 2 Wireless | 耳机 / Audio | B | — |
| HyperX Cloud Flight S | 耳机 / Audio | C | — |
| HyperX Cloud Flight Wireless | 耳机 / Audio | C | — |
| HyperX Cloud II Wireless | 耳机 / Audio | C | — |
| HyperX Cloud III Wireless | 耳机 / Audio | C | — |
| HyperX Pulsefire Dart | 鼠标 / Mouse | C | — |
| HyperX Pulsefire Haste 2 Core Wireless | 鼠标 / Mouse | C | — |
| HyperX Pulsefire Haste 2 Mini | 鼠标 / Mouse | C | — |
| HyperX Pulsefire Haste 2 Pro | 鼠标 / Mouse | B · 查询 / Query | — |
| HyperX Pulsefire Haste 2 S | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| HyperX Pulsefire Haste 2 Wireless | 鼠标 / Mouse | C | B · 查询 / Query |
| HyperX Pulsefire Haste Wireless | 鼠标 / Mouse | C | B · 查询 / Query |
| HyperX Pulsefire Saga Pro | 鼠标 / Mouse | C | — |

### iKF

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| iKF V11 Max | 耳机 / Audio | C | — |

### Incott

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Incott 8K (incott 029 pro 8K wireless mouse / Incott G23) | 鼠标 / Mouse | B | — |

### Inphic

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB | 星闪 / NearLink |
| --- | --- | :---: | :---: | :---: |
| Inphic IN9 SLE | 鼠标 / Mouse | — | — | B · 查询 / Query |
| 英菲克 KP 8K | 鼠标 / Mouse | B | — | — |

### IQUNIX

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| IQUNIX F97 系列 | 键盘 / Keyboard | B · 查询 / Query | — |

### iRocks

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| iRocks M49R | 鼠标 / Mouse | B · 查询 / Query | — |

### JBL

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| JBL Quantum 350 Wireless | 耳机 / Audio | C | — |
| JBL Quantum 360 Wireless | 耳机 / Audio | C | — |
| JBL Quantum 520 Wireless | 耳机 / Audio | C | B · 查询 / Query |
| JBL Quantum 520X Wireless | 耳机 / Audio | C | B · 查询 / Query |
| JBL Quantum 610 Wireless | 耳机 / Audio | C | — |
| JBL Quantum 650 Wireless | 耳机 / Audio | C | B · 查询 / Query |
| JBL Quantum 650X Wireless | 耳机 / Audio | C | B · 查询 / Query |
| JBL Quantum 810 Wireless | 耳机 / Audio | C | — |
| JBL Quantum 850 Wireless | 耳机 / Audio | C | B · 查询 / Query |
| JBL Quantum 950 Wireless | 耳机 / Audio | C | B · 查询 / Query |
| JBL Quantum 950X Wireless | 耳机 / Audio | C | B · 查询 / Query |

### Keychron

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Keychron G6 HE 8K | 鼠标 / Mouse | — | C |
| Keychron Link-KM (Keychron M6) | 鼠标 / Mouse | C | — |
| Keychron M5 8K | 鼠标 / Mouse | — | B · 查询 / Query |
| Keychron TurboLink 8K (Keychron G6 HE) | 鼠标 / Mouse | C | — |
| Keychron Ultra-Link 8K (Keychron M6 8K / Keychron M4 8K / Keychron M5) | 鼠标 / Mouse | B | — |

### LAMZU

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| LAMZU 8K Receiver V2 | 鼠标 / Mouse | B · 查询 / Query | — |
| LAMZU Atlantis Mini | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU Atlantis OG Champion | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU Aurora 1K Receiver | 鼠标 / Mouse | B · 查询 / Query | — |
| LAMZU Aurora 54H20 Receiver | 鼠标 / Mouse | B · 查询 / Query | — |
| LAMZU Aurora 8K Receiver | 鼠标 / Mouse | B · 查询 / Query | — |
| LAMZU DM198 | 鼠标 / Mouse | — | B · 查询 / Query |
| LAMZU DM198 OP | 鼠标 / Mouse | — | B · 查询 / Query |
| LAMZU Inca | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU Inca V2 | 鼠标 / Mouse | — | B · 查询 / Query |
| LAMZU LM20 8K Receiver | 鼠标 / Mouse | B · 查询 / Query | — |
| LAMZU LX11 | 鼠标 / Mouse | — | B · 查询 / Query |
| LAMZU Maya | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU Maya 8K | 鼠标 / Mouse | C | — |
| LAMZU Maya M | 鼠标 / Mouse | — | B · 查询 / Query |
| LAMZU Maya X | 鼠标 / Mouse | B · 查询 / Query (373E:001D, 37B0:003B)<br>C (373E:001E) | B · 查询 / Query |
| LAMZU Maya X V2 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU Mini | 鼠标 / Mouse | — | B · 查询 / Query |
| LAMZU Orcus | 鼠标 / Mouse | — | B · 查询 / Query |
| LAMZU Orcus V2 | 鼠标 / Mouse | — | B · 查询 / Query |
| LAMZU Paro Aurora | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU Tachi | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU Tachi Lite | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU THORN | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LAMZU Thorn V2 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| 无线鼠标 · LAMZU 4K | 鼠标 / Mouse | B · 查询 / Query | — |
| 无线鼠标 · LAMZU Pro 1K | 鼠标 / Mouse | B · 查询 / Query | — |

### Lenovo

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Lenovo Legion M6X | 鼠标 / Mouse | B · 查询 / Query | — |
| Lenovo Legion M6X Pro | 鼠标 / Mouse | B · 查询 / Query | — |
| Lenovo MK9 Pro | 鼠标 / Mouse | B · 查询 / Query | — |

### Lofree

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Lofree Hyzen 67 | 键盘 / Keyboard | B · 查询 / Query | — |

### Logitech

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Logi Bolt | 通用接收器 / Receiver | C | — |
| Logitech G PRO Wireless | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech G PRO X SUPERLIGHT | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech G304 X LIGHTSPEED | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech G305 X SUPERLIGHT | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech G325 LIGHTSPEED | 耳机 / Audio | C | — |
| Logitech G502 LIGHTSPEED | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech G522 LIGHTSPEED | 耳机 / Audio | C | — |
| Logitech G733 | 耳机 / Audio | C | — |
| Logitech G735 | 耳机 / Audio | C | — |
| Logitech G903 | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech G903 HERO | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech G915 TKL | 键盘 / Keyboard | — | B · 查询 / Query |
| Logitech PRO 2 LIGHTSPEED | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech PRO X 2 LIGHTSPEED | 耳机 / Audio | C | — |
| Logitech PRO X 3 LIGHTSPEED | 耳机 / Audio | C | — |
| Logitech PRO X SUPERLIGHT 2 | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech PRO X SUPERLIGHT 2c | 鼠标 / Mouse | — | B · 查询 / Query |
| Logitech PRO X TKL | 键盘 / Keyboard | — | B · 查询 / Query |
| Logitech PRO X Wireless | 耳机 / Audio | C | — |
| Logitech PRO X3 SUPERSTRIKE | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| 罗技 LIGHTSPEED | 通用接收器 / Receiver | B · 查询 / Query | — |
| 罗技 Nano | 通用接收器 / Receiver | C | — |
| 罗技 Unifying | 通用接收器 / Receiver | C | — |

### LunaFury

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| LunaFury LUNA33 (Luna33-W / Luna33-B) | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| LunaFury TYPE33 (TYPE33ES / TYPE33EL / TYPE33EP / TYPE33EVO) | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### MACHENIKE

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| MACHENIKE L7 Mix | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| MACHENIKE L9 X1 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### MADLIONS

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| MADLIONS MAD G | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### MCHOSE

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| MCHOSE A5 Pro | 鼠标 / Mouse | — | B · 查询 / Query |
| MCHOSE A5 Pro / Pro Max | 鼠标 / Mouse | B · 查询 / Query | — |
| MCHOSE A5 Pro Max | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| MCHOSE A7 V3 Pro | 鼠标 / Mouse | — | B · 查询 / Query |
| MCHOSE AX5 | 鼠标 / Mouse | B · 查询 / Query | — |
| MCHOSE G75 V2 | 键盘 / Keyboard | C | — |
| MCHOSE G87 V2 | 键盘 / Keyboard | C | C |
| MCHOSE G9 Pro | 耳机 / Audio | C | — |
| MCHOSE G98 V3 | 键盘 / Keyboard | C | — |
| MCHOSE K87 V3 | 键盘 / Keyboard | C | — |
| MCHOSE K99 V3 | 键盘 / Keyboard | C | — |
| MCHOSE V9 Pro | 耳机 / Audio | B (291D:385D)<br>C (0D8C:0343) | — |
| MCHOSE V9 Pro 2 | 耳机 / Audio | B | — |
| MCHOSE V9 Turbo | 耳机 / Audio | B | — |
| MCHOSE V9 Turbo+ | 耳机 / Audio | B | — |
| MCHOSE X9 | 耳机 / Audio | C | — |
| MCHOSE 无线鼠标 (MCHOSE A7 V3 Ultra+ / MCHOSE K5 Ultra) | 鼠标 / Mouse | C | — |
| 无线键盘 · MCHOSE (MCHOSE G98 V2) | 键盘 / Keyboard | C | — |

### MSI

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| MSI VERSA 300 Wireless | 鼠标 / Mouse | B · 查询 / Query | — |

### Ninjutso

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Ninjutso Sora V2 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query (1915:AE11)<br>C (1915:AE12, 1915:AE13, 1915:AE14, 1915:AE15, 1915:AE16) |
| Ninjutso Sora V2 8K | 鼠标 / Mouse | B · 查询 / Query | — |
| Ninjutso Sora V3 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Ninjutso Ten / Ten Air | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### Noir

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Noir M2 Pro | 鼠标 / Mouse | B · 查询 / Query | — |

### NuPhy

[查看仅识别的 2.4G 接收器 / See identification-only 2.4G receivers](#nuphy-receivers)

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| NuPhy WH80 | 键盘 / Keyboard | — | B · 查询 / Query |

### NZXT

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| NZXT Lift Elite | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### Orbital

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Orbital Pathfinder | 鼠标 / Mouse | B · 查询 / Query | — |

### Philips

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Philips Evnia 鼠标 | 鼠标 / Mouse | B · 查询 / Query | — |

### Picun

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Picun G2 Pro | 耳机 / Audio | C | — |

### Press Play

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB | 星闪 / NearLink |
| --- | --- | :---: | :---: | :---: |
| Press Play ICARUS V2 | 鼠标 / Mouse | — | — | B · 查询 / Query |

### Pulsar

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Pulsar CompX | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Pulsar eS Xlite / X2 | 鼠标 / Mouse | — | B · 查询 / Query |
| Pulsar eS 接收器 | 鼠标 / Mouse | B · 查询 / Query | — |
| Pulsar Feinmann F01 | 鼠标 / Mouse | B · 查询 / Query | — |
| Pulsar LED 8K Dongle | 鼠标 / Mouse | B · 查询 / Query | — |
| Pulsar X2 / X2N CrazyLight | 鼠标 / Mouse | — | B · 查询 / Query |
| Pulsar X2 V2 | 鼠标 / Mouse | B · 查询 / Query | — |
| Pulsar X2 V3 / X2A V3 / X2 V3 eS | 鼠标 / Mouse | — | B · 查询 / Query |
| Pulsar X2 V3 / Xlite V4 接收器 | 鼠标 / Mouse | B · 查询 / Query | — |
| Pulsar XS-1 系列 | 鼠标 / Mouse | — | B · 查询 / Query |
| 无线鼠标 · Pulsar 8K | 鼠标 / Mouse | B · 查询 / Query | — |

### Pwnage

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Pwnage StormBreaker | 鼠标 / Mouse | B · 查询 / Query | — |
| Pwnage Symm 3 | 鼠标 / Mouse | B · 查询 / Query | — |
| Pwnage Trinity CF | 鼠标 / Mouse | B · 查询 / Query | — |

### RAKK

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| RAKK Kaptan | 鼠标 / Mouse | B · 查询 / Query | — |

### Rapoo

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Rapoo MT760 | 鼠标 / Mouse | B | — |
| Rapoo VT0 | 鼠标 / Mouse | B | B |
| Rapoo VT0 Air MAX | 鼠标 / Mouse | B | B |
| Rapoo VT0 MAX | 鼠标 / Mouse | B | B |
| Rapoo VT0 MAX MASTER | 鼠标 / Mouse | B | B |
| Rapoo VT1 | 鼠标 / Mouse | B | B |
| Rapoo VT1 MAX | 鼠标 / Mouse | B | B |
| Rapoo VT1 Pro Max | 鼠标 / Mouse | B | B |
| Rapoo VT1S MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT1S V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2 | 鼠标 / Mouse | B | B |
| Rapoo VT2 Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2 MAX | 鼠标 / Mouse | B | B |
| Rapoo VT2 MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2 MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2 RT V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2 V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2K MAX | 鼠标 / Mouse | B | B |
| Rapoo VT2S Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2S MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2S MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT2S V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3 | 鼠标 / Mouse | B | B |
| Rapoo VT3 Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3 MAX | 鼠标 / Mouse | B | B |
| Rapoo VT3 MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3 MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3 Pro | 鼠标 / Mouse | B | B |
| Rapoo VT3 PRO V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3 Pro 系列 (Rapoo VT3 Pro Max) | 鼠标 / Mouse | B | — |
| Rapoo VT3 V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3S | 鼠标 / Mouse | B | B |
| Rapoo VT3S Air Max | 鼠标 / Mouse | B | B |
| Rapoo VT3S Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3S MAX | 鼠标 / Mouse | B | B |
| Rapoo VT3S MAX MASTER | 鼠标 / Mouse | B | B |
| Rapoo VT3S MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3S MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3S PRO V2 | 鼠标 / Mouse | B | B |
| Rapoo VT3S V2 | 鼠标 / Mouse | B | B |
| Rapoo VT4 Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT4 MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT4 MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT4 V2 | 鼠标 / Mouse | B | B |
| Rapoo VT6 | 鼠标 / Mouse | B | B |
| Rapoo VT6 MAX | 鼠标 / Mouse | B | B |
| Rapoo VT7 | 鼠标 / Mouse | B | B |
| Rapoo VT7 Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7 MAX | 鼠标 / Mouse | B | B |
| Rapoo VT7 MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7 MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7 PRO V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7 V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7S Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7S MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7S MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7S PRO V2 | 鼠标 / Mouse | B | B |
| Rapoo VT7S V2 | 鼠标 / Mouse | B | B |
| Rapoo VT8 Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT8 MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT8 MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT8 V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9 | 鼠标 / Mouse | B | B |
| Rapoo VT9 Air | 鼠标 / Mouse | B | — |
| Rapoo VT9 Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9 MAX | 鼠标 / Mouse | B | B |
| Rapoo VT9 MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9 MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9 Pro | 鼠标 / Mouse | B | — |
| Rapoo VT9 PRO V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9 V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9S Air MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9S MAX MASTER V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9S MAX V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9S PRO V2 | 鼠标 / Mouse | B | B |
| Rapoo VT9S V2 | 鼠标 / Mouse | B | B |

### Razer

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Razer Barracuda X Chroma | 耳机 / Audio | C | — |
| Razer Basilisk Mobile | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Basilisk Ultimate | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Basilisk V3 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Basilisk V3 Pro 35K | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Basilisk V3 Pro 35K Phantom Green | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Basilisk V3 X HyperSpeed | 鼠标 / Mouse | B · 查询 / Query | — |
| Razer Basilisk X HyperSpeed | 鼠标 / Mouse | B · 查询 / Query | — |
| Razer BlackShark V2 HyperSpeed | 耳机 / Audio | C | B · 查询 / Query |
| Razer BlackShark V3 | 耳机 / Audio | B | — |
| Razer BlackShark V3 PS | 耳机 / Audio | C | — |
| Razer Cobra HyperSpeed | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Cobra Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer DeathAdder V2 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer DeathAdder V2 X HyperSpeed | 鼠标 / Mouse | B · 查询 / Query | — |
| Razer DeathAdder V3 HyperSpeed | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer DeathAdder V3 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer DeathAdder V4 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Kraken V4 | 耳机 / Audio | C | — |
| Razer Lancehead Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Mamba Wireless | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Naga Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Naga V2 HyperSpeed | 鼠标 / Mouse | B · 查询 / Query | — |
| Razer Naga V2 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Orochi V2 | 鼠标 / Mouse | B · 查询 / Query | — |
| Razer Pro Click | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Pro Click Mini | 鼠标 / Mouse | B · 查询 / Query | — |
| Razer Pro Click V2 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Pro Click V2 Vertical | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Viper Mini SE | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Viper Ultimate | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Viper V2 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Viper V3 HyperSpeed | 鼠标 / Mouse | B · 查询 / Query | — |
| Razer Viper V3 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Viper V3 Pro SE | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Razer Viper V4 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### Redragon

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Redragon Axe Pro | 鼠标 / Mouse | B · 查询 / Query | — |
| Redragon Evision | 鼠标 / Mouse | B · 查询 / Query | — |
| Redragon M916 Pro 4K | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Redragon M991 系列 | 鼠标 / Mouse | — | B · 查询 / Query |
| Redragon Netherbane Pro | 鼠标 / Mouse | B · 查询 / Query | — |

### RK

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| RK M3 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| RK MG6 Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### ROCCAT

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| ROCCAT Kone Pro Air | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### SCYROX

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| SCYROX V6 | 鼠标 / Mouse | — | B · 查询 / Query |
| SCYROX 鼠标 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| 无线鼠标 · SCYROX 8K | 鼠标 / Mouse | B · 查询 / Query | — |

### SKN

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| SKN Link-KM (JZM5 mouse) | 鼠标 / Mouse | C | — |
| SKN Ultra-Link 8K | 鼠标 / Mouse | C | — |

### Sprime

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Sprime PM1 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### SteelSeries

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Aerox 3 Wireless Gen 2 | 鼠标 / Mouse | C | — |
| Aerox 5 WL Diablo IV Edition | 鼠标 / Mouse | C | — |
| Aerox 5 WL Lightfall Edition | 鼠标 / Mouse | C | — |
| Aerox 9 Wireless WOW Edition | 鼠标 / Mouse | C | — |
| Apex Pro TKL Wireless Gen 3 | 键盘 / Keyboard | — | B · 查询 / Query |
| Arctis 7+ | 耳机 / Audio | C | — |
| Arctis GameBuds | 耳机 / Audio | C | — |
| Arctis GameBuds X | 耳机 / Audio | C | — |
| Arctis Nova 3P Wireless | 耳机 / Audio | B | — |
| Arctis Nova 3X Wireless | 耳机 / Audio | B | — |
| Arctis Nova 7 | 耳机 / Audio | B | — |
| Arctis Nova 7P | 耳机 / Audio | B | — |
| Arctis Nova 7X | 耳机 / Audio | B | — |
| Arctis Nova Elite | 耳机 / Audio | B | — |
| Arctis Nova Pro Omni | 耳机 / Audio | B | — |
| CS2 Dragon Lore WL Mouse | 鼠标 / Mouse | C | — |
| SteelSeries Aerox 3 Wireless | 鼠标 / Mouse | C | B · 查询 / Query |
| SteelSeries Aerox 5 Wireless | 鼠标 / Mouse | C | — |
| SteelSeries Arctis Nova 5X | 耳机 / Audio | B | — |
| SteelSeries Arctis Nova Pro Wireless | 耳机 / Audio | C | — |
| SteelSeries Prime Mini Wireless | 鼠标 / Mouse | C | — |
| SteelSeries Prime Wireless | 鼠标 / Mouse | C | — |

### TAIDU

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| TAIDU THS326 | 耳机 / Audio | C | — |

### Teevolution

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Teevolution Terra Pro | 鼠标 / Mouse | B · 查询 / Query | — |

### Thunderobot

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB | 星闪 / NearLink |
| --- | --- | :---: | :---: | :---: |
| Thunderobot ML903 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query | — |
| Thunderobot X7s Pro | 鼠标 / Mouse | — | — | B · 查询 / Query |
| Thunderobot X7s Ultra | 鼠标 / Mouse | — | — | B · 查询 / Query |

### UGREEN

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| UGREEN 无线鼠标 | 鼠标 / Mouse | B · 查询 / Query | — |

### Unius

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Unius Black Lotus | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### Vancer

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Vancer Akitsu 3395 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Vancer Akitsu 3950 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| Vancer Akitsu Medium 3950 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |

### VAXEE

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| VAXEE 1K / 4K / 8K | 鼠标 / Mouse | B · 查询 / Query | — |
| VAXEE E1 | 鼠标 / Mouse | — | B · 查询 / Query |
| VAXEE NP-01 / NP-01S 系列 | 鼠标 / Mouse | — | B · 查询 / Query |
| VAXEE x Ninjutso Sora | 鼠标 / Mouse | — | B · 查询 / Query |
| VAXEE XE / AX / XE-S-L / XE V2 | 鼠标 / Mouse | — | B · 查询 / Query |

### VGN

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Dragonfly 3 Turbo | 鼠标 / Mouse | C | — |
| Dragonfly 3 Turbo+ | 鼠标 / Mouse | C | — |
| Dragonfly F1 V5 Turbo | 鼠标 / Mouse | C | — |
| Dragonfly F1 V5 Turbo+ | 鼠标 / Mouse | C | B · 查询 / Query |
| VGN Dragonfly F1 MOBA | 鼠标 / Mouse | B · 查询 / Query | — |
| VGN N75 PRO | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query |
| VGN N75 V2 | 键盘 / Keyboard | C | — |
| VGN S99 | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query |
| VGN V108 | 键盘 / Keyboard | C | — |
| VGN V87 V2 | 键盘 / Keyboard | C | — |
| VGN V98 PRO | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query |
| VGN V98pro V2 | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query |
| VGN V98Pro V3 | 键盘 / Keyboard | C | — |
| VGN V98Pro V4 | 键盘 / Keyboard | B | — |
| VGN V98Pro V4 8K | 键盘 / Keyboard | B | B · 查询 / Query |
| VGN VXE75 | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query |
| VGN VXE75 V2 | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query |
| 无线鼠标 · VGN | 鼠标 / Mouse | B · 查询 / Query | — |

### VXE

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| VXE R1 Nearlink | 鼠标 / Mouse | — | B · 查询 / Query |
| VXE R1 Pro Max | 鼠标 / Mouse | — | B · 查询 / Query |
| VXE V1 | 耳机 / Audio | C | — |
| VXE V87 (VXE V87 RGB) | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query |

### WAIZOWL

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| WAIZOWL OGM | 鼠标 / Mouse | B · 查询 / Query | — |

### WALLHACK

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| WALLHACK M-001 | 鼠标 / Mouse | B · 查询 / Query | — |

### Weikav

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Weikav NUT75 | 键盘 / Keyboard | C | — |

### WLmouse

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| WLmouse Beast G | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Beast X 8K | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Beast X Max | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Beast X Mini | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Beast X Mini Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Beast X Pro | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Beast X V2 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Evision 鼠标 | 鼠标 / Mouse | B · 查询 / Query | — |
| WLmouse Huan | 鼠标 / Mouse | — | B · 查询 / Query |
| WLmouse Huan / Huan M | 鼠标 / Mouse | B · 查询 / Query | — |
| WLmouse Huan M | 鼠标 / Mouse | — | B · 查询 / Query |
| WLmouse Strider | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Sword X 8K | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| WLmouse Ying | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query |
| 无线鼠标 · WLmouse 1K | 鼠标 / Mouse | C | — |

### XIBERIA

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| XIBERIA DM01 Max | 耳机 / Audio | C | — |
| XIBERIA K03S | 耳机 / Audio | C | — |
| XIBERIA K03S V2 Pro | 耳机 / Audio | C | — |
| XIBERIA K03S Wireless 7.1 | 耳机 / Audio | C | — |
| XIBERIA K06S | 耳机 / Audio | C | — |
| XIBERIA S21GS Pro | 耳机 / Audio | C | — |
| XIBERIA T10 | 耳机 / Audio | C | — |
| XIBERIA T7 | 耳机 / Audio | C | — |
| XIBERIA WG550 | 耳机 / Audio | C | — |
| XIBERIA WG600S | 耳机 / Audio | C | — |
| XIBERIA WG800 | 耳机 / Audio | C | — |

### Zaopin

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB |
| --- | --- | :---: | :---: |
| Zaopin Z1 Pro | 鼠标 / Mouse | B · 查询 / Query | — |

### Other

| 型号或系列 / Model or series | 类型 / Type | 2.4G | 有线 / USB | 星闪 / NearLink |
| --- | --- | :---: | :---: | :---: |
| CompX 8K 有线鼠标 | 鼠标 / Mouse | — | B · 查询 / Query | — |
| CompX 鼠标 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query | — |
| Crave Pro Wireless | 耳机 / Audio | C | — | — |
| Dragonfly F2 Master+ | 鼠标 / Mouse | B · 查询 / Query | — | — |
| Evision 键盘 | 键盘 / Keyboard | B · 查询 / Query | — | — |
| Evision 鼠标 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query | — |
| Graphite 2 Pro | 耳机 / Audio | C | — | — |
| Lomz Clear W | 耳机 / Audio | C | — | — |
| Lunacy Louder | 耳机 / Audio | C | — | — |
| NearLink 鼠标 | 鼠标 / Mouse | — | B · 查询 / Query | B · 查询 / Query |
| Nova Ergo Mouse | 鼠标 / Mouse | — | B · 查询 / Query | — |
| Raigor 鼠标 | 鼠标 / Mouse | B · 查询 / Query | — | — |
| Semico 键盘 | 键盘 / Keyboard | B · 查询 / Query | B · 查询 / Query | — |
| Sinowealth 鼠标 | 鼠标 / Mouse | B · 查询 / Query | — | — |
| X2H Mini | 鼠标 / Mouse | B · 查询 / Query | — | — |
| YJX 鼠标 | 鼠标 / Mouse | B · 查询 / Query | B · 查询 / Query | — |
| 无线键盘 · CompX | 键盘 / Keyboard | C | — | — |
| 无线键盘 · SONiX | 键盘 / Keyboard | C | — | — |
| 无线鼠标 · MAD 8K | 鼠标 / Mouse | B · 查询 / Query | — | — |
| 无线鼠标 · NK NANO | 鼠标 / Mouse | C | — | — |

## NuPhy receivers

**仅识别 / Identification only** · 18 个接收器名称对应 16 个键盘型号。仅限 2.4G 接收器识别和绑定，不计入电量规则。绑定后也不会沿用蓝牙旧电量。

18 receiver names map to 16 keyboard models. These 2.4G receivers can be identified and bound. They do not supply battery readings or reuse old Bluetooth levels.

| 型号 / Model | 2.4G | 接收器名称 / Receiver name |
| --- | :---: | --- |
| NuPhy Air100 V3 | D | Air100 V3 Dongle |
| NuPhy Air60 V2 | D | NuPhy Air60 V2 Dongle |
| NuPhy Air65 V3 | D | Air65 V3 Dongle |
| NuPhy Air75 V2 | D | NuPhy Air75 V2 Dongle |
| NuPhy Air75 V3 | D | Air75 V3 Dongle |
| NuPhy Air75 V3 JIS | D | Air75 V3 JIS Dongle |
| NuPhy Gem80 | D | NuPhy Gem80 Dongle |
| NuPhy Halo75 V2 | D | NuPhy Halo75 V2 Dongle |
| NuPhy Halo96 V2 | D | NuPhy Halo96 V2 Dongle |
| NuPhy Kick75 IO | D | Kick75 IO Dongle / NuPhy Kick75 IO Dongle |
| NuPhy Node 100 HP | D | Node 100 HP Dongle |
| NuPhy Node 100 LP | D | Node 100 LP Dongle / NuPhy Node 100 LP Dongle |
| NuPhy Node 75 HP | D | Node 75 HP Dongle |
| NuPhy Node 75 HP JIS | D | Node 75 HP JIS Dongle |
| NuPhy Node 75 LP | D | Node 75 LP Dongle |
| NuPhy Node 75 LP ISO | D | Node 75 LP ISO Dongle |

<!-- Generated from hid-catalog.md by eng/Update-DeviceList.ps1. Run with -Check to verify. -->
