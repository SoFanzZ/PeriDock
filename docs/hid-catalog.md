# 外设专用 HID 规则

由 PeriDock.Probe --catalog 离线生成。修改规则后请用 eng/Update-HidCatalog.ps1 更新，不要手工修改本页。

共 1375 条匹配规则，其中 A 级默认读取 2 条，B 级自动读取候选 1192 条，C 级需确认 181 条。

- B 级可关闭。174 条可自动监听，其中 15 条保留手动主动试读。监听时不发送厂商查询。Keychron 3434:D028 仅限明确标为 Keychron M6 8K、单一鼠标且无键盘和手柄的布局。
- 569 条无线规则只在对应鼠标或键盘有新活动后查询。来源不明、监控暂停或已使用绑定的有线连接时不会触发。
- 同协议匹配允许不同商品名。无线键鼠需要唯一的对应输入来源。表外的部分 CompX、Bitmouse、Raigor、Semico、VAXEE 与罗技 G 系列候选还需额外证据，不计入表中。
- 表格列出代表性接口。部分固件的报告长度、顶层用途或编号不同。厂商通道含多种报告时，只使用能独立核实编号和长度的电量报告。
- RapooVt 列出 19 字节主布局，部分固件有 13 或 16 字节只监听布局，13 字节仅限指定型号。
- 雷蛇鼠标自动读取只查电量。仅在核实主指针和独立的 91 字节无编号 Feature 后启用。MI00 一般需要 9 字节输入，007A 另支持 14 字节。已核实的 MI01 辅助指针不能触发读取。
- 罗技 HID++ 需同时核实短、长报告（10 和 11）。通用 LIGHTSPEED 先询问接收器容量及槽 1 的类型，确认单槽鼠标后才访问外设，读数前后复核身份。Bolt、Unifying 和 Nano 不自动查槽。
- 赛睿 Nova 系列仅在独立的 FF00 事件口监听。VGN V98Pro V4 接收器只收电量推送，静默、断开或重连时不补发电量命令。
- 新增有线规则需核对独立的状态报告或 Feature。检测到已知的厂商配置进程会暂缓查询。HyperX Haste 2 首次读数和明显跳变需间隔复核。
- 80 条有线 CompX（报告 ID 08）和 28 条华硕有线键鼠（无编号报告）只发送固定电量请求。迈从 A7 V3 Pro 核对 MI02 Col02 和报告 4D，八位堂 Retro 87 X 分别核对输出 81 和输入 02。
- 11 条华硕独立鼠标接收器规则允许自动查询。共享接收器不沿用此权限，只报告档位的鼠标不换算百分比。
- 9 条 NinjaStatus 自动规则仅通过 Feature 05 查询电量，包括部分 Sora V2 8K。表中 Feature 长度为整个集合的最大值，报告 04 仅核对描述符，不读写配置。
- B 级要求名称和接口匹配、Windows 设备容器有效、单一连接且热插拔监听正常。有线候选优先使用有效 Windows 电量。同用途集合有歧义、缺少必要的报告信息或系统属性冲突时不自动启用。
- 对注明允许并存的 B 级规则，两个同用途接口还须分别声明不同的独立报告编号。只使用指定长度的电量接口。
- C 级由用户确认后尝试，多槽位接收器仅限本次。D 级只识别连接，禁止厂商电量查询，单列在末尾。

同一个型号可能有多条规则，多个型号也可能共用一条。此处不统计标准蓝牙、系统电量、Windows 手柄电池接口、标准 HID 字段或只识别连接的设备。
分级说明桌面端如何开始读取。实际能否读到准确电量取决于固件、接口和连接状态。详见[实测台账](compatibility.md)与[协议依据](protocol-sources.md)。

**如何理解诊断中的读取方式**

仅在勾选硬件详情时提供 batteryMethod。以下按连接方式分类，同一协议的有线与接收器路径可能不同。字段表示接口能力，实际读取还需要授权和会话检查。

- `StandardFeature`（StandardHid）只读独立电池字段。档位保留原精度。
- `StatusReport`（Aerox、Aerox2、AjazzNl、AkkoDash、Arctis7Plus、AstroBase、AtkN9、Aurora、BeiYing、BitMouse、BlkRadio、BragiAudio、ByControl、ByKeyboard、ByV4、CherryBoard、CherryBoard2、CloudAlpha2、CloudFlight、CompX、CompXPower、CompXSingle、CounterBoard、Crociris、DeluxInfo、DriverCore、Evision、EvisionG3、EvisionHubKeys、EvisionKeys、EvisionMouse、Eweadn09、Flydigi、GameBuds、GameSirInfo、GameSirNova、Haste2、Hecate、HecateCable、HecateG5M、HecateRadio、HoltekMouse、Icarus、Iqunix、Keychron8K、KoneAir、LauncherMouse、LiftElite、MHub、MasterStatus、MchoseGlw、MchoseInfo、MchoseMc、MchoseV9、NearMouse、NinjaStatus、Nova5、Nova7、NovaHub、NovaStation、NuPhy、PulsarXs、PulseStatus、Pulsefire、QuantumRadio、QuantumUsb、Raigor、Retro87、RkMouse、RogDirect、ScyroxCard、SemicoKeyboard、SemicoKeys、SemicoMouse、SinoMouse、SonixInfo、SonixLevel、SonixPage、SonixWide、Telink、VaxeePower、VgnBoard、VgnKc2、XiberiaRadio、YjxKeyboard、YjxMouse）按已审查的状态报告查询一次。
- `StatusSequence`（Aula8K、ByShared、Centurion、CenturionF2、CloudAlpha、CloudClassic、CloudFlight2、CloudIII、CompX、CompXControl、Haste2、HidPlus、HidPlusAudio、Keychron8K、NinjaPower、Pulsefire、QuantumLegacy、RazerAudio、RazerFeature、Retro87、RogAudio、RogReceiver、Slipstream）按协议完成必要的身份确认、分步查询或专用会话。
- `PassiveReport`（AjazzNearLink、AulaG9、Incott、InphicKp、MchoseTurbo、RapooLegacy、RapooVt）监听专用状态报告，不发送查询。

若硬件详情显示 adapterConflict，多个同级候选无法区分，程序已停止冲突查询。

**按设备类型统计**

按 USB VID/PID 去重后共有 1335 组编号。可按 Ctrl+F 查型号或编号。下表按规则计数，同一接收器下的配对槽位不单独计数，不能由此推算硬件覆盖率。

| 设备类型 | 有线 | 2.4G | 星闪 | A 默认 | B 自动候选 | C 需确认 | 合计 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 鼠标 | 471 | 602 | 41 | 2 | 1073 | 39 | 1114 |
| 键盘 | 28 | 77 | 0 | 0 | 75 | 30 | 105 |
| 耳机 | 19 | 116 | 0 | 0 | 35 | 100 | 135 |
| 通用接收器 | 0 | 15 | 0 | 0 | 9 | 6 | 15 |
| 手柄 | 0 | 6 | 0 | 0 | 0 | 6 | 6 |
| 全部规则 | 518 | 816 | 41 | 2 | 1192 | 181 | 1375 |

接口按用途页、用途、输入/输出/特征字节数、接口号排列。星号表示该字段不限，0 表示必须没有该方向。加号后列出必须同时存在的辅助集合。多个产品名称满足其中之一即可，匹配不区分大小写。

## Aerox（10）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Apex Pro TKL Wireless Gen 3 | 有线 | 1038:1646 | Apex Pro TKL Wireless Gen 3 | FFC0:0001 65/65/642 MI3 OUT 00 → IN 00 + FFC1:0001 65/0/0 MI4 | B 自动查询 | [#4748](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4748) |
| SteelSeries Aerox 3 Wireless | 2.4G | 1038:1838 | SteelSeries Aerox 3 Wireless | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#5165](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5165) |
| SteelSeries Aerox 3 Wireless | 有线 | 1038:183A | SteelSeries Aerox 3 Wireless | FFC0:0001 65/65/513 MI3 OUT 00 → IN 00 + FFC1:0001 65/0/0 MI4 | B 自动查询 | [#612](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/612) |
| SteelSeries Prime Wireless | 2.4G | 1038:1840 | SteelSeries Prime Wireless | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#1441](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1441) |
| SteelSeries Prime Mini Wireless | 2.4G | 1038:1848 | SteelSeries Prime Mini Wireless | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#418](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/418) |
| SteelSeries Aerox 5 Wireless | 2.4G | 1038:1852 | SteelSeries Aerox 5 Wireless | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#2570](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2570) |
| Aerox 5 WL Lightfall Edition | 2.4G | 1038:185C | Aerox 5 WL Lightfall Edition | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#3747](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3747) |
| Aerox 5 WL Diablo IV Edition | 2.4G | 1038:1860 | Aerox 5 WL Diablo IV Edition | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#2333](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2333) |
| Aerox 9 Wireless WOW Edition | 2.4G | 1038:1874 | Aerox 9 Wireless WOW Edition | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#2217](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2217) |
| CS2 Dragon Lore WL Mouse | 2.4G | 1038:1878 | CS2 Dragon Lore WL Mouse | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#1124](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1124) |

## Aerox2（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Aerox 3 Wireless Gen 2 | 2.4G | 1038:1890 | Aerox 3 Wireless Gen 2 | FFC0:0001 65/65/513 MI3 + FFC1:0001 65/0/0 MI4 | C 需确认 | [#426](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/426) |

## AjazzNearLink（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| AJAZZ AJ159 NearLink | 星闪 | 7768:6426 | AJAZZ AJ159 NearLink / AJAZZ NearLink | FFB2:0001 64/64/0 MI1 + FFB3:0001 10/10/0 MI1 | B 自动监听 | [#3352](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3352) |

## AjazzNl（14）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:ED00 | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:ED05 | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:ED08 | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:ED0A | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:ED0C | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:ED1C | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:ED1E | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:ED26 | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:FC08 | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:FC0A | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:FC0C | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:FC1C | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:FC1E | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ AJ200 / AJ200P | 2.4G | 363C:FC26 | 同协议匹配 | FFA0:0002 128/128/0 MI＊ OUT 0B → IN 0A · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## AkkoDash（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Akko V9 Dash Pro | 2.4G | 38EE:000C | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Akko Dash V9 Ultra | 2.4G | 38EE:000F | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## Arctis7Plus（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Arctis 7+ | 2.4G | 1038:220E | Arctis 7+ | FFC0:0001 65/65/515 MI3 + FF00:0001 65/65/0 MI5 | C 需确认 | [#342](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/342) |

## AstroBase（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ASTRO A50 X | 2.4G | 046D:0B0B | 同协议匹配 | FF32:0074 64/64/＊ MI＊ · 报告 ID 02 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| ASTRO A50 Gen 5 | 2.4G | 046D:0B1C | 同协议匹配 | FF32:0074 64/64/＊ MI＊ · 报告 ID 02 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## AtkN9（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ATK N9V2 ULTIMATE | 2.4G | 373B:1262 | ATK N9V2 ULTIMATE dongle | FF90:0001 64/64/0 MI0 + FF82:0001 64/64/0 MI0 | C 需确认 | [#1097](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1097) |
| ATK N9V2 PRO | 2.4G | 373B:12D4 | ATK N9V2 PRO dongle | FF90:0001 64/64/0 MI0 + FF82:0001 64/64/0 MI0 | C 需确认 | [#1621](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1621) |
| ATK N9V2 Ultra | 2.4G | 373B:12D6 | ATK N9V2 Ultra dongle | FF90:0001 64/64/0 MI0 + FF82:0001 64/64/0 MI0 | C 需确认 | [#3240](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3240) |

## Aula8K（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| AULA 8K | 2.4G | 320F:22A0 | AULA-8K Dongle | FF1C:0092 64/64/0 MI1 + FF02:0001 0/0/21 MI2 | C 需确认 | [#2320](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2320) |
| AULA V9 Pro+ | 2.4G | 320F:22BA | AULA-V9Pro+ | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 + FF02:0001 0/0/21 MI2 · 仅活动后查询 | B 自动查询 | [#1420](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1420) |

## AulaG9（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| AULA G9 | 2.4G | 38A6:0021 | AULA G9 | FFAB:0000 64/＊/＊ MI＊ | B 自动监听 | aula-g9 |
| AULA G9 | 2.4G | 38A6:0030 | AULA G9 | FFAB:0000 64/＊/＊ MI＊ | B 自动监听 | aula-g9 |

## Aurora（5）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| WLmouse Beast X Pro | 有线 | 36A7:A871 | WLMOUSE BEAST X PRO | FFFF:0000 0/0/65 MI2 · Feature 00 独占 65 字节 | B 自动查询 | [#469](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/469) |
| 无线鼠标 · WLmouse 1K | 2.4G | 36A7:A882 | WLMOUSE 1K RECEIVER | FFFF:0000 0/0/65 MI2 | C 需确认 | [#406](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/406) |
| LAMZU Maya X | 有线 | 373E:001C | LAMZU MAYA X | FFFF:0000 0/0/65 MI2 · Feature 00 独占 65 字节 | B 自动查询 | aurora |
| LAMZU Maya X | 2.4G | 373E:001E | LAMZU MAYA X / LAMZU MAYA X 8K DONGLE | FFFF:0000 ＊/＊/65 MI2 | C 需确认 | aurora |
| LAMZU Maya 8K | 2.4G | 37B0:0015 | LAMZU MAYA 8K Receiver | FFFF:0000 0/0/65 MI2 | C 需确认 | [#2477](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2477) |

## BeiYing（13）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| RK M3 | 2.4G | 372E:1019 | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| MACHENIKE L9 X1 | 2.4G | 372E:101F | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| MACHENIKE L9 X1 | 有线 | 372E:1020 | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| EWEADN 无线鼠标 | 2.4G | 372E:1026 | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| EWEADN S9 系列 | 有线 | 372E:1027 | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| EWEADN S9 系列 | 有线 | 372E:1029 | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| RK M3 | 有线 | 372E:102A | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| EWEADN 无线鼠标 | 2.4G | 372E:1033 | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| EWEADN 无线鼠标 | 2.4G | 372E:103D | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| MACHENIKE L9 X1 | 有线 | 372E:104F | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| EWEADN 无线鼠标 | 2.4G | 372E:1055 | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| EWEADN S9 系列 | 有线 | 372E:105E | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| EWEADN S9 系列 | 有线 | 372E:108D | 同协议匹配 | FF00:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |

## BitMouse（100）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ATK / VXE Bitmouse | 有线 | 373B:11DB | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:11DC | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1211 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1213 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1214 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1215 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1216 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1222 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1223 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1224 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:123A | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:124C | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:124D | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1251 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1263 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1264 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1268 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:127B | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1287 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1288 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:128F | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1290 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1291 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1299 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:129A | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:129E | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12A3 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:12AF | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12B1 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:12CD | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12CE | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12D0 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:12D1 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12D2 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12D8 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12D9 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12DC | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12DE | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12E1 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12E3 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:12EA | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12EC | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:12F1 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:12F5 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1300 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1301 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1302 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1304 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1305 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1306 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1307 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1308 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:130B | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:130E | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:130F | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1310 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1311 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1312 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1314 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1315 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1324 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1325 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1326 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1331 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1332 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1337 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1338 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:133C | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:133D | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:133E | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:133F | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1343 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1344 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1345 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1346 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1347 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1348 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:134B | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:134C | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:134D | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:134E | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:134F | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1350 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1357 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:135A | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:135B | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:135C | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:135D | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:135E | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1366 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1367 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1368 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1369 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1371 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1372 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1374 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 2.4G | 373B:1375 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1376 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:137E | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE Bitmouse | 有线 | 373B:1385 | 同协议匹配 | FF05:0001 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## BlkRadio（17）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| XIBERIA S21GS Pro | 2.4G | 0D8C:0331 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| iKF V11 Max | 2.4G | 0D8C:0334 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Lunacy Louder | 2.4G | 0D8C:033B | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| MCHOSE V9 Pro | 2.4G | 0D8C:0343 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA K03S Wireless 7.1 | 2.4G | 0D8C:0347 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Picun G2 Pro | 2.4G | 0D8C:035A | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| TAIDU THS326 | 2.4G | 0D8C:035B | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Graphite 2 Pro | 2.4G | 0D8C:0379 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| MCHOSE G9 Pro | 2.4G | 0D8C:05C7 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VXE V1 | 2.4G | 10D6:0019 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CORSAIR HS35 V3 Wireless | 2.4G | 1B1C:2A13 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Lomz Clear W | 2.4G | 2B0D:0168 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| FIFINE AmpliGame HT6 | 2.4G | 3142:00C3 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Crave Pro Wireless | 2.4G | 3299:2725 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DaiLing G3 / G4 | 2.4G | 3654:4255 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AULA A7 | 2.4G | 38A6:0002 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AULA A8 | 2.4G | 38A6:0020 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## BragiAudio（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| CORSAIR VIRTUOSO XT | 2.4G | 1B1C:0A64 | CORSAIR VIRTUOSO XT Wireless Gaming Receiver | FF42:0001 64/64/0 MI3 + FF42:0002 64/0/0 MI3 | C 需确认 | [#2491](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2491) |
| CORSAIR HS80 RGB | 2.4G | 1B1C:0A73 | CORSAIR HS80 RGB Wireless Gaming Receiver | FF42:0001 64/64/0 MI3 + FF42:0002 64/0/0 MI3 | C 需确认 | [#904](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/904) |

## ByControl（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| 无线键盘 · MCHOSE | 2.4G | 41E4:2004 | MCHOSE 2.4G Wireless / MCHOSE G98 V2 | FF02:0002 20/20/0 MI1 + FF01:0001 0/0/8 MI1 | C 需确认 | [#4892](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4892) |

## ByKeyboard（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| VGN V98Pro V3 | 2.4G | 258A:024F | VGN V98Pro V3 2.4G Dongle | FF02:0002 20/20/0 MI1 + FF01:0001 0/0/8 MI1 | C 需确认 | [#5086](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5086) |
| VGN V87 V2 | 2.4G | 258A:027B | VGN V87 V2 2.4G Dongle | FF02:0002 20/20/0 MI1 + FF01:0001 0/0/8 MI1 | C 需确认 | [#1708](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1708) |
| VGN N75 V2 | 2.4G | 391D:2A01 | VGN N75 V2 2.4G Dongle | FF02:0002 20/20/0 MI1 + FF01:0001 0/0/8 MI1 | C 需确认 | [#2866](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2866) |
| VGN V108 | 2.4G | 391D:2A02 | VGN V108 2.4G Dongle | FF02:0002 20/20/0 MI1 + FF01:0001 0/0/8 MI1 | C 需确认 | [#1294](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1294) |

## ByShared（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| 无线键盘 · CompX | 2.4G | 3554:FA09 | 2.4G Wireless Receiver | FF02:0002 20/20/0 MI1 + FF04:0002 0/0/8 MI1 | C 需确认 | [#5286](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5286) |

## ByV4（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| VGN V98Pro V4 8K | 有线 | 391D:200B | VGN V98Pro V4 8K | FF60:0061 64/64/0 MI3 OUT 09 → IN 09 · 必须同时匹配键盘接口 | B 自动查询 | [#3768](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3768) |
| VGN V98Pro V4 8K | 2.4G | 391D:2A03 | VGN V98Pro V4 8K 2.4G Dongle | FF60:0061 64/64/0 MI3 · 自动只监听 | B 自动监听 | [#4945](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4945) |
| VGN V98Pro V4 | 2.4G | 391D:2A04 | VGN V98Pro V4 2.4G Dongle | FF60:0061 64/64/0 MI1 · 自动只监听 | B 自动监听 | [#4558](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4558) |

## Centurion（5）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Logitech PRO X 2 LIGHTSPEED | 2.4G | 046D:0AF7 | PRO X 2 LIGHTSPEED | FFA0:0001 64/64/0 MI3 OUT 51 → IN 51 + FF13:0001 62/62/0 MI3 | C 需确认 | [#1250](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1250) |
| Logitech G522 LIGHTSPEED | 2.4G | 046D:0B18 | G522 LIGHTSPEED - Wireless Mode | FFA0:0001 64/64/0 MI3 OUT 50 → IN 50 + FF13:0001 62/62/0 MI3 | C 需确认 | [#1147](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1147) |
| Logitech G325 LIGHTSPEED | 2.4G | 046D:0B21 | G325 LIGHTSPEED - Wireless Mode | FFA0:0001 64/64/0 MI3 OUT 50 → IN 50 + FF13:0001 62/62/0 MI3 | C 需确认 | [#205](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/205) |
| ASTRO A20 X | 2.4G | 046D:0B35 | A20 X HID | FFA0:0001 64/64/0 MI5 OUT 50 → IN 50 + FF13:0001 62/62/0 MI5 | C 需确认 | [#711](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/711) |
| Logitech PRO X 3 LIGHTSPEED | 2.4G | 046D:0B45 | PRO X3 LIGHTSPEED | FFA0:0001 64/64/0 MI3 OUT 50 → IN 50 + FF13:0001 62/62/0 MI3 | C 需确认 | [#718](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/718) |

## CenturionF2（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Logitech G735 | 2.4G | 046D:0AD8 | G735 Gaming Headset | FF03:0001 271/271/271 MI0 OUT F2 → IN F2 + FF00:0001 46/0/257 MI0 | C 需确认 | [#806](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/806) |

## CherryBoard（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| CHERRY MX 3.0S Wireless | 2.4G | 046A:00EA | MX 3.0S Dongle | FF1C:0092 64/64/0 MI1（允许并存 9 字节） | C 需确认 | cherry-3 |
| CHERRY PIXIU 75 | 2.4G | 046A:01E4 | PIXIU75 Dongle | FF1C:0092 64/64/0 MI1 | C 需确认 | [#2744](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2744) |

## CherryBoard2（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| CHERRY MX 2.0S WL Pro | 2.4G | 046A:01E0 | MX 2.0S Pro Dongle | FF1C:0092 64/64/0 MI1 | C 需确认 | [#4358](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4358) |

## CloudAlpha（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Cloud Alpha Wireless | 2.4G | 03F0:098D | HyperX Cloud Alpha Wireless | FF43:0202 31/31/0 MI3 | C 需确认 | [#532](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/532) |
| HyperX Cloud Alpha Wireless | 2.4G | 0951:1743 | HyperX Cloud Alpha Wireless | FF43:0202 31/31/0 MI＊ | C 需确认 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| HyperX Cloud Alpha Wireless | 2.4G | 0951:1765 | HyperX Cloud Alpha Wireless | FF43:0202 31/31/0 MI＊ | C 需确认 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |

## CloudAlpha2（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Cloud Alpha 2 Wireless | 2.4G | 03F0:08BE | 同协议匹配 | FF13:FF00 64/64/0 MI＊ | C 需确认 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |

## CloudClassic（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Cloud Flight S | 2.4G | 0951:16EA | HyperX Cloud Flight S | FF13:0001 62/62/0 MI5 OUT 06 → IN 0B | C 需确认 | [#796](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/796) |
| HyperX Cloud II Wireless | 2.4G | 0951:1718 | HyperX Cloud II Wireless | FF13:0001 62/62/0 MI3 OUT 06 → IN 0B | C 需确认 | [#573](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/573) |

## CloudFlight（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Cloud Flight Wireless | 2.4G | 03F0:0E90 | 同协议匹配 | FF53 或 FF90:0303 · 20/20 · 仅电压 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HyperX Cloud Flight Wireless | 2.4G | 0951:16C4 | 同协议匹配 | FF53 或 FF90:0303 · 20/20 · 仅电压 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HyperX Cloud Flight Wireless | 2.4G | 0951:1723 | 同协议匹配 | FF53 或 FF90:0303 · 20/20 · 仅电压 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HyperX Cloud Flight Wireless | 2.4G | 0951:1749 | 同协议匹配 | FF53 或 FF90:0303 · 20/20 · 仅电压 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## CloudFlight2（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Cloud Flight 2 Wireless | 2.4G | 03F0:0AC1 | HyperX Cloud Flight 2 Wireless | FF90:FF00 64/64/0 MI3 + FF13:0001 62/62/0 MI3 · 自动只监听 | B 自动监听 | [#592](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/592) |

## CloudIII（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Cloud III Wireless | 2.4G | 03F0:05B7 | HyperX Cloud III Wireless | FF13:0001 62/62/0 MI3 | C 需确认 | [#4714](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4714) |
| HyperX Cloud III Wireless | 2.4G | 03F0:0FCC | HyperX Cloud III Wireless | FF13:0001 62/62/0 MI3 | C 需确认 | [#692](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/692) |

## CompX（26）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| 无线鼠标 · VGN | 2.4G | 3554:F503 | VGN Mouse 2.4G Receiver / VGN Mouse | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#1968](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1968) |
| VGN Dragonfly F1 MOBA | 2.4G | 3554:F505 | VGN Dragonfly F1 MOBA | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#3076](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3076) |
| Pulsar X2 V2 | 2.4G | 3554:F508 | X2 V2 | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [VigilWatt](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/pulsar.md) |
| X2H Mini | 2.4G | 3554:F508 | X2H Mini | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#3726](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3726) |
| 无线鼠标 · LAMZU Pro 1K | 2.4G | 3554:F50D | LAMZU Pro 1K Receiver | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#2105](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2105) |
| LAMZU THORN | 有线 | 3554:F50F | LAMZU THORN | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [#3456](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3456) |
| 无线鼠标 · LAMZU 4K | 2.4G | 3554:F510 | LAMZU 4K Receiver | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#4036](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4036) |
| Nova Ergo Mouse | 有线 | 3554:F511 | Nova Ergo Mouse | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [#2912](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2912) |
| Zaopin Z1 Pro | 2.4G | 3554:F524 | Zaopin Z1 Pro | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#1713](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1713) |
| Redragon Axe Pro | 2.4G | 3554:F5D5 | Redragon Axe pro | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#2818](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2818) |
| Redragon Netherbane Pro | 2.4G | 3554:F5D5 | Redragon Netherbane PRO | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#712](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/712) |
| SCYROX V6 | 有线 | 3554:F5F6 | SCYROX V6 | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [#1930](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1930) |
| 无线鼠标 · SCYROX 8K | 2.4G | 3554:F5F7 | SCYROX 8K Dongle | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#1148](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1148) |
| Dragonfly F2 Master+ | 2.4G | 3554:FB56 | Dragonfly F2 Master+ | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#2311](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2311) |
| 无线鼠标 · HECATE | 2.4G | 35BB:D3FB · 0102 | HECATE Wireless Receiver | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | C 需确认 | [VigilWatt](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/hecate.md) |
| 无线鼠标 · Pulsar 8K | 2.4G | 3710:5406 | Pulsar 8K Dongle | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#454](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/454) |
| ATK F1 PRO MAX | 有线 | 373B:1015 | ATK F1 PRO MAX | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [VigilWatt ATK](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md) |
| 无线鼠标 · MAD 8K | 2.4G | 373B:1040 | MAD 8K DONGLE | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#841](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/841) |
| VXE R1 Nearlink | 有线 | 373B:10C7 | VXE R1 Nearlink | FF02:0002 17/17/0 MI1（允许并存 20 字节） OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [VigilWatt ATK](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md) |
| 无线鼠标 · ATK 接收器 L | 2.4G | 373B:11D9 | Wireless mouse 8k dongle-L | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#3183](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3183) |
| ATK F1 ULTIMATE 2.0 | 有线 | 373B:11E4 | ATK F1 ULTIMATE 2.0 | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [#3481](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3481) |
| ATK A9 Air+ | 有线 | 373B:1293 | ATK A9 Air+ | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [VigilWatt ATK](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md) |
| ATK F1 V3 ULTIMATE+ | 有线 | 373B:12A9 | ATK F1 V3 ULTIMATE+ | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [VigilWatt ATK](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md) |
| ATK ARC 01 ULTIMATE+ | 有线 | 373B:12F7 · 0200 | ATK ARC 01  ULTIMATE+ / ATK ARC 01 ULTIMATE+ | FF02:0002 17/17/0 MI1 + FF04:0002 0/0/8 MI1 | A 默认读取 | atk-arc |
| 无线鼠标 · ATK 接收器 M | 2.4G | 373B:1303 · 0120 | Wireless mouse 8k dongle-M | FF02:0002 17/17/0 MI1 + FF04:0002 ＊/＊/8 MI1 | A 默认读取 | atk-arc |
| Hitscan Hyperlight | 有线 | 3770:0100 | Hitscan Hyperlight | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 | B 自动查询 | [#3433](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3433) |

## CompXControl（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| 无线鼠标 · ATK 8K | 2.4G | 373B:101B | ATK Mouse 8K Dongle | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#2656](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2656) |
| 无线鼠标 · NK NANO | 2.4G | 373B:10C9 | NK mouse NANO dongle | FF02:0002 17/17/0 MI1（允许并存 20 字节） + FF04:0002 0/0/8 MI1 | C 需确认 | [#1958](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1958) |
| 无线鼠标 · ATK 接收器 L | 2.4G | 373B:1278 | Wireless mouse 8k dongle-L | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [#1619](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1619) |

## CompXPower（193）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| CompX 鼠标 | 2.4G | 046A:0330 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| iRocks M49R | 2.4G | 14A5:C018 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CORSAIR SABRE v2 Pro 系列 | 有线 | 1B1C:2B25 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CORSAIR SABRE v2 Pro 系列 | 有线 | 1B1C:2B28 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CORSAIR SABRE v2 Pro 系列 | 有线 | 1B1C:2B29 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Corsair CompX | 2.4G | 1B1C:2B2A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Corsair CompX | 2.4G | 1B1C:2B34 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CORSAIR SABRE v2 Pro CF | 2.4G | 1B1C:2B35 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 25AA:400F | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1108 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1112 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1114 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1115 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1118 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 有线 | 260D:1143 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1154 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1156 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1175 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| DAREU CompX | 有线 | 260D:1196 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1219 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1227 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1257 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1261 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1288 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| DAREU CompX | 2.4G | 260D:1334 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ENDORFY CompX | 2.4G | 3299:00A6 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ENDORFY CompX | 2.4G | 3299:00A7 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:2619 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:2719 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:3519 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:3619 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves 8K | 2.4G | 33E4:3854 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:4219 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:4718 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:4719 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5219 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5418 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5419 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5618 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5619 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 有线 | 3554:F502 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:F506 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:F507 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F509 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:F50A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F50B | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Chimera V2 | 2.4G | 3554:F512 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 3554:F514 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 8K 有线鼠标 | 有线 | 3554:F515 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 3554:F517 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F520 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Teevolution Terra Pro | 2.4G | 3554:F523 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 有线 | 3554:F526 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F527 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F52D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F539 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F53C | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F53E | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F545 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F548 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| GravaStar Mercury X Pro 系列 | 有线 | 3554:F549 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 3554:F54B | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Redragon M916 Pro 4K | 2.4G | 3554:F54C | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 有线 | 3554:F54D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Redragon M916 Pro 4K | 有线 | 3554:F54E | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 3554:F54F | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F553 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F55D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Redragon M991 系列 | 有线 | 3554:F55E | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Redragon M916 Pro 4K | 2.4G | 3554:F55F | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 3554:F567 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F575 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| GravaStar Mercury X Pro 系列 | 有线 | 3554:F576 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| GravaStar 无线鼠标 | 2.4G | 3554:F577 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 3554:F57C | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:F57D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F58A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:F58C | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F58E | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:F58F | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 8K 有线鼠标 | 有线 | 3554:F59A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 3554:F5A9 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F5AC | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F5BC | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F5C4 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:F5CA | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:F5CC | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Cougar Revenger Pro / Pro 4K | 2.4G | 3554:F5DC | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Cougar Revenger Pro 4K | 有线 | 3554:F5DE | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Cougar Revenger Pro / Pro 4K | 2.4G | 3554:F5DF | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 3554:F5E4 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB07 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB08 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB09 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB0A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB14 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB16 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB23 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB2A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB35 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB36 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB3D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB3E | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB3F | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB40 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB43 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB44 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB49 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB4A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB4B | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB50 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB51 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB52 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB53 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB54 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB55 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB58 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 3554:FB59 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB5A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3554:FB5C | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 有线 | 35BB:D010 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 2.4G | 35BB:D011 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 有线 | 35BB:D012 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 2.4G | 35BB:D013 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 有线 | 35BB:D016 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 2.4G | 35BB:D017 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 有线 | 35BB:D018 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 2.4G | 35BB:D019 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 有线 | 35BB:D3FA | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 有线 | 35BB:D3FC | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE CompX | 有线 | 35BB:D3FD | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Pwnage Symm 3 | 2.4G | 3662:2012 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Pulsar X2 / X2N CrazyLight | 有线 | 3710:3414 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar CompX | 有线 | 3710:3415 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Pulsar X2 / X2N CrazyLight | 有线 | 3710:3510 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar X2 / X2N CrazyLight | 有线 | 3710:3524 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar CompX | 2.4G | 3710:5501 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Pulsar LED 8K Dongle | 2.4G | 3710:5502 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar CompX | 2.4G | 3710:5504 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3738:00AE | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3738:00B0 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3738:00B1 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 3738:00B2 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK X1 Pro Max | 有线 | 373B:1017 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| ATK / VXE CompX | 2.4G | 373B:101A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE CompX | 有线 | 373B:103F | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK MAD R+ | 有线 | 373B:104B | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| ATK / VXE CompX | 2.4G | 373B:104D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE CompX | 2.4G | 373B:1085 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK A9 Plus / A9 Mini+ | 有线 | 373B:1115 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| ATK / VXE CompX | 2.4G | 373B:111A | 同协议匹配 | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE CompX | 有线 | 373B:11B6 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE CompX | 2.4G | 373B:11F4 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE CompX | 2.4G | 373B:1272 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VXE R1 Pro Max | 有线 | 373B:1273 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| ATK / VXE CompX | 2.4G | 373B:1279 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VXE CompX | 2.4G | 373B:1286 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK A9 Plus / A9 Mini+ | 有线 | 373B:128E | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| ATK F1 V3 Ultimate+ / LEVIATAN+ | 有线 | 373B:129D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| ATK F1 V3 Ultimate+ / LEVIATAN+ | 有线 | 373B:12A7 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| ATK 8K Dongle-H | 2.4G | 373B:12CC | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Hitscan Hyperlight | 2.4G | 3770:0200 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Hitscan Hyperlight 8K | 2.4G | 3770:0300 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| CompX 鼠标 | 2.4G | 379A:0CEC | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:0CEF | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:0CF0 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3308 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3319 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3328 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3331 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3608 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3901 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3904 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3906 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3907 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:3930 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 379A:A202 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 391D:1005 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 391D:101D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 391D:102D | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 391D:1032 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 391D:1034 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 391D:1035 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 391D:1036 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 391D:1038 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 391D:1039 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 391D:1A05 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 391D:1A1A | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 391D:1A2F | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 391D:1A30 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 391D:1A31 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 2.4G | 391D:1A32 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CompX 鼠标 | 有线 | 391D:1A33 | 同协议匹配 | FF02:0002 17/17/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## CompXSingle（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| 无线鼠标 · ATK NANO L | 2.4G | 373B:11FE | Wireless mouse 8k NANO dongle-L | FF02:0002 17/17/0 MI1 OUT 08 → IN 08 + FF04:0002 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [VigilWatt ATK](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md) |

## CounterBoard（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ATK V75X | 有线 | 320F:5055 | ATK V75X | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 必须同时匹配键盘接口 | B 自动查询 | atk-1a |
| ATK V75X | 2.4G | 320F:5088 | ATK V75X 2.4G Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | atk-1a |
| AJAZZ AK992 | 2.4G | 320F:50C3 | AJAZZ AK992 / AJAZZ AK992 Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | ak992 |
| ATK Z87 | 2.4G | 373B:1012 | ATK Z87 Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [#1194](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1194) |

## Crociris（6）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| CROCIRIS X7 系列 | 有线 | 36F9:AA10 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CROCIRIS X7 系列 | 2.4G | 36F9:AA20 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CROCIRIS X7 系列 | 有线 | 36F9:AA21 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CROCIRIS X7 系列 | 2.4G | 36F9:AA22 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CROCIRIS X7 系列 | 有线 | 36F9:AA23 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CROCIRIS X7 系列 | 有线 | 36F9:AA25 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## DeluxInfo（5）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Lenovo Legion M6X | 2.4G | 17EF:61AF | 同协议匹配 | FF00:0001 ＊/＊/33 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Lenovo Legion M6X Pro | 2.4G | 17EF:61B7 | 同协议匹配 | FF00:0001 ＊/＊/33 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Lenovo Legion M6X Pro | 2.4G | 17EF:61B8 | 同协议匹配 | FF00:0001 ＊/＊/33 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Delux M800 / M800 Pro / Ninjutso Sora | 有线 | 248A:5B2E | 同协议匹配 | FF00:0001 ＊/＊/33 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Delux M800 / M800 Pro / Ninjutso Sora | 2.4G | 248A:5B2F | 同协议匹配 | FF00:0001 ＊/＊/33 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## DriverCore（204）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Thunderobot ML903 | 2.4G | 2022:2865 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Thunderobot ML903 | 有线 | 2022:2867 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Thunderobot ML903 | 2.4G | 2022:2869 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Darmoshark 4K Dock | 2.4G | 2023:F006 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| MCHOSE A5 Pro / Pro Max | 2.4G | 2023:F013 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| MCHOSE A5 Pro / Pro Max | 2.4G | 2023:F015 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| MCHOSE A5 Pro | 有线 | 2023:F017 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| MCHOSE A5 Pro Max | 2.4G | 2023:F018 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| MCHOSE A5 Pro Max | 有线 | 2023:F019 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| MCHOSE AX5 | 2.4G | 2023:F024 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Noir M2 Pro | 2.4G | 2023:F038 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O Wireless | 有线 | 258A:2011 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D Wireless | 有线 | 258A:2012 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O- Wireless | 有线 | 258A:2013 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D- Wireless | 有线 | 258A:2014 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O PRO Wireless | 有线 | 258A:2015 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Series One PRO | 有线 | 258A:2018 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O 2 PRO | 有线 | 258A:2019 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D 2 PRO | 有线 | 258A:201A | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O 2 PRO 4K/8K | 有线 | 258A:201B | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D 2 PRO 4K/8K | 有线 | 258A:201C | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Series 2 PRO | 有线 | 258A:201D | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O Wireless | 2.4G | 258A:2022 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D Wireless | 2.4G | 258A:2023 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O- Wireless | 2.4G | 258A:2024 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D- Wireless | 2.4G | 258A:2025 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O PRO Wireless | 2.4G | 258A:2027 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D PRO Wireless | 2.4G | 258A:2029 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Series One PRO | 2.4G | 258A:2031 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O 2 PRO | 2.4G | 258A:2033 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D 2 PRO | 2.4G | 258A:2034 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model O 2 PRO 4K/8K | 2.4G | 258A:2035 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Model D 2 PRO 4K/8K | 2.4G | 258A:2036 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Glorious Series 2 PRO | 2.4G | 258A:2039 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HT-S ACE | 有线 | 33E4:001A | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HT-S ACE | 2.4G | 33E4:00AA | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Fenrir Max Asym | 有线 | 33E4:1619 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves VUK Mini | 有线 | 33E4:2119 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:2619 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Mini | 有线 | 33E4:2708 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTX Mini | 2.4G | 33E4:2717 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:2719 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Fenrir | 有线 | 33E4:3508 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves Fenrir | 2.4G | 33E4:3517 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:3519 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Fenrir Pro | 有线 | 33E4:3608 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves Fenrir Pro | 2.4G | 33E4:3617 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:3619 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Fenrir Max | 有线 | 33E4:3708 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves Fenrir Max | 2.4G | 33E4:3717 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTM Plus | 有线 | 33E4:3808 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves 3817 Receiver | 2.4G | 33E4:3817 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves 8K | 2.4G | 33E4:3854 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves VUK | 有线 | 33E4:3908 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves VUK | 2.4G | 33E4:3917 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:4219 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:4718 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves Lycan / Fenrir / HTX Mini / WARG | 有线 | 33E4:4719 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5219 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTS Ultra | 有线 | 33E4:5308 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTS Ultra | 2.4G | 33E4:5317 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTS Plus ACE | 2.4G | 33E4:5403 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTS Plus ACE | 有线 | 33E4:5404 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTS Plus | 2.4G | 33E4:5407 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTS Plus | 有线 | 33E4:5408 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTS Plus | 2.4G | 33E4:5417 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5418 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5419 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTXU | 有线 | 33E4:5608 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTXU | 2.4G | 33E4:5617 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5618 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro | 有线 | 33E4:5619 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| G-Wolves HTX ACE | 2.4G | 33E4:5703 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTX ACE | 有线 | 33E4:5704 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTX | 2.4G | 33E4:5707 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTX | 有线 | 33E4:5708 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTX | 2.4G | 33E4:5717 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Pro ACE | 2.4G | 33E4:5803 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Pro ACE | 有线 | 33E4:5804 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Pro | 2.4G | 33E4:5807 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Pro | 有线 | 33E4:5808 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Pro | 2.4G | 33E4:5817 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Plus ACE | 2.4G | 33E4:5903 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Plus ACE | 有线 | 33E4:5904 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Plus | 2.4G | 33E4:5907 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Plus | 有线 | 33E4:5908 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Plus | 2.4G | 33E4:5917 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Pro 2.0 | 有线 | 33E4:6808 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Pro 2.0 | 2.4G | 33E4:6817 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Lite | 2.4G | 33E4:7203 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HSK Lite | 有线 | 33E4:7204 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTR | 有线 | 33E4:7704 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTR Pro | 有线 | 33E4:7708 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTR | 2.4G | 33E4:7713 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HTR Pro | 2.4G | 33E4:7717 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HT-S2 | 有线 | 33E4:7904 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HT-S2 Pro | 有线 | 33E4:7908 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HT-S2 | 2.4G | 33E4:7913 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| G-Wolves HT-S2 Pro | 2.4G | 33E4:7917 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Higround wireless mouse | 2.4G | 35AB:0004 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Higround wireless mouse | 2.4G | 35AB:0005 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Pwnage StormBreaker | 2.4G | 3662:2004 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Pwnage Trinity CF | 2.4G | 3662:2006 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X V2 | 2.4G | 36A7:A856 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X V2 | 有线 | 36A7:A857 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Huan M | 有线 | 36A7:A859 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast G | 2.4G | 36A7:A860 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast G | 有线 | 36A7:A861 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Huan / Huan M | 2.4G | 36A7:A863 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Huan | 有线 | 36A7:A864 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X Mini Pro | 2.4G | 36A7:A868 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X Mini Pro | 有线 | 36A7:A869 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X Pro | 2.4G | 36A7:A870 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Strider | 2.4G | 36A7:A872 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Strider | 有线 | 36A7:A873 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Ying | 2.4G | 36A7:A874 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Ying | 有线 | 36A7:A875 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Sword X 8K | 2.4G | 36A7:A878 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Sword X 8K | 有线 | 36A7:A879 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X Max | 2.4G | 36A7:A880 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X Max | 有线 | 36A7:A881 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X 8K | 2.4G | 36A7:A883 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X 8K | 有线 | 36A7:A884 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X Mini | 2.4G | 36A7:A885 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| WLmouse Beast X Mini | 有线 | 36A7:A886 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Vancer Akitsu 3395 | 有线 | 373E:0009 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Vancer Akitsu 3395 | 2.4G | 373E:000A | Vancer Akitsu Mouse | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [OpenMouse](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/vancer-akitsu.md) |
| LAMZU Maya X V2 | 2.4G | 373E:0016 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya X | 2.4G | 373E:001D | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Attack Shark R6 | 有线 | 373E:0021 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Attack Shark R6 | 2.4G | 373E:0022 | R6 Mouse 2.4G | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [#887](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/887) |
| LunaFury LUNA33 | 有线 | 373E:0032 | Luna33-W / Luna33-B / LUNA33 | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [LunaFury](https://mouse.lunafury.games/) |
| LunaFury LUNA33 | 2.4G | 373E:0033 | Luna33-W / Luna33-B / LUNA33 | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [LunaFury](https://mouse.lunafury.games/) |
| Vancer Akitsu 3950 | 有线 | 373E:0038 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Vancer Akitsu 3950 | 2.4G | 373E:0039 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Attack Shark R8 | 有线 | 373E:003A | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Attack Shark R8 | 2.4G | 373E:003B | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Unius Black Lotus | 有线 | 373E:003C | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Unius Black Lotus | 2.4G | 373E:003D | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Attack Shark R5 Ultra | 有线 | 373E:0046 | R5 Ultra Mouse | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [BatteryHub #14](https://github.com/champion3k/batteryhub-rust/issues/14) |
| Attack Shark R5 Ultra | 2.4G | 373E:0047 | R5 Ultra Mouse 2.4G | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [#4028](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4028) |
| LunaFury TYPE33 | 有线 | 373E:0054 | TYPE33ES / TYPE33EL / TYPE33EP / TYPE33EVO / TYPE33 | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [LunaFury](https://mouse.lunafury.games/) |
| Vancer Akitsu Medium 3950 | 有线 | 373E:0066 | Vancer Akitsu Mouse | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [OpenMouse](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/vancer-akitsu.md) |
| Vancer Akitsu Medium 3950 | 2.4G | 373E:0067 | Vancer Akitsu Mouse | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [OpenMouse](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/vancer-akitsu.md) |
| CRDRAKO KO-ONE 8K | 有线 | 373E:006A | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| CRDRAKO KO-ONE 8K | 2.4G | 373E:006B | CRDRAKO KO-ONE 8K RECEIVER | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [#1268](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1268) |
| LunaFury TYPE33 | 2.4G | 373E:0084 | TYPE33ES / TYPE33EL / TYPE33EP / TYPE33EVO / TYPE33 | FFFF:0000 0/0/65 MI2 · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [LunaFury](https://mouse.lunafury.games/) |
| Hitscan Hyperlight X | 有线 | 3770:0136 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Hitscan Hyperlight N | 有线 | 3770:0194 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Hitscan 8K Dongle | 2.4G | 3770:0300 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Aurora 8K Receiver | 2.4G | 37B0:0001 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Aurora 1K Receiver | 2.4G | 37B0:0003 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Tachi | 有线 | 37B0:0005 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Paro Aurora | 有线 | 37B0:0007 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Inca | 有线 | 37B0:0009 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Tachi | 2.4G | 37B0:000B | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Tachi | 2.4G | 37B0:000C | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Paro Aurora | 2.4G | 37B0:000D | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Paro Aurora | 2.4G | 37B0:000E | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Inca | 2.4G | 37B0:000F | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Inca | 2.4G | 37B0:0010 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya | 有线 | 37B0:0011 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya | 2.4G | 37B0:0013 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Thorn | 有线 | 37B0:0017 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Thorn | 2.4G | 37B0:0019 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Thorn | 2.4G | 37B0:001B | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Tachi Lite | 有线 | 37B0:001C | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Tachi Lite | 2.4G | 37B0:001E | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya X V2 | 有线 | 37B0:001F | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Thorn V2 | 有线 | 37B0:0021 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Thorn V2 | 2.4G | 37B0:0023 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Atlantis OG Champion | 有线 | 37B0:0025 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Atlantis OG Champion | 2.4G | 37B0:0027 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Atlantis Mini | 有线 | 37B0:0028 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Atlantis Mini | 2.4G | 37B0:002A | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Atlantis Mini | 2.4G | 37B0:002B | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya M | 有线 | 37B0:002C | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU 8K Receiver V2 | 2.4G | 37B0:002E | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Thorn V2 | 有线 | 37B0:0030 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Thorn V2 | 2.4G | 37B0:0032 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU DM198 | 有线 | 37B0:0034 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Aurora 54H20 Receiver | 2.4G | 37B0:0036 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU DM198 OP | 有线 | 37B0:0038 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya X | 有线 | 37B0:003A | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya X | 2.4G | 37B0:003B | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya | 有线 | 37B0:003C | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Atlantis Mini | 有线 | 37B0:003E | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Atlantis Mini | 2.4G | 37B0:003F | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Thorn V2 | 有线 | 37B0:0040 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Orcus | 有线 | 37B0:0042 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya X | 有线 | 37B0:0044 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Mini | 有线 | 37B0:0046 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU LM20 8K Receiver | 2.4G | 37B0:0048 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya | 有线 | 37B0:0050 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Maya M | 有线 | 37B0:0052 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU LM20 8K Receiver | 2.4G | 37B0:0054 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Orcus V2 | 有线 | 37B0:0056 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU LX11 | 有线 | 37B0:0058 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| LAMZU Inca V2 | 有线 | 37B0:005A | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| EVGA X20 | 2.4G | 3842:2402 | 同协议匹配 | FFFF:0000 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Thunderobot X7s Pro | 星闪 | 3973:0210 | 同协议匹配 | FFA0:0002 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Thunderobot X7s Pro | 星闪 | 3973:0211 | 同协议匹配 | FFA0:0002 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Thunderobot X7s Ultra | 星闪 | 3973:0214 | 同协议匹配 | FFA0:0002 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |
| Thunderobot X7s Ultra | 星闪 | 3973:0215 | 同协议匹配 | FFA0:0002 0/0/65 MI＊ · 单鼠标，Feature 00 独占 65 字节 · 仅活动后查询 | B 自动查询 | [DriverCore](drivercore-beta9.md) |

## Evision（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ATK X1 Ultimate | 有线 | 373B:108B | ATK X1 ULTIMATE / X1 ULTIMATE / ATK X1 / X1 | FFB2:0001 64/64/＊ MI＊ OUT 04 → IN 04 · 仅 ATK X1 ULTIMATE 或 X1 ULTIMATE，Feature 长度为 0 | B 自动查询 | x1 |
| ATK X1 Ultimate | 星闪 | 373B:108C | ATK X1 ULTIMATE / X1 ULTIMATE / ATK X1 / X1 | FFB3:0001 64/64/＊ MI＊ | C 需确认 | x1 |

## EvisionG3（10）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HECATE G 系列 | 2.4G | 320F:7062 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 2.4G | 320F:7063 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 2.4G | 320F:7064 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 2.4G | 320F:7065 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 2.4G | 320F:7067 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 2.4G | 320F:706A | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 有线 | 320F:706B | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 2.4G | 320F:706E | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 2.4G | 320F:706F | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G 系列 | 2.4G | 35BB:D00F | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## EvisionHubKeys（9）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ATK / VGN Evision 键盘 | 2.4G | 320F:22FB | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VGN Evision 键盘 | 2.4G | 320F:22FC | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VGN Evision 键盘 | 2.4G | 320F:22FD | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VGN Evision 键盘 | 2.4G | 320F:22FE | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VGN Evision 键盘 | 有线 | 373B:1013 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VGN Evision 键盘 | 有线 | 373B:1028 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VGN Evision 键盘 | 2.4G | 373B:1029 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VGN Evision 键盘 | 2.4G | 373B:1186 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK / VGN Evision 键盘 | 2.4G | 373B:305F | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## EvisionKeys（24）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Evision 键盘 | 2.4G | 17EF:614B | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 17EF:61A2 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 24AE:407B | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 2717:50A9 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 320F:22AA | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 320F:50A0 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 320F:50BD | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 320F:50C1 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 320F:50E5 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 320F:511C | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 320F:5125 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 320F:5152 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3233:0018 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3233:001A | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3233:001C | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3738:00BB | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3738:00BD | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3738:00C1 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3738:00C3 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3738:00C5 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3738:00C7 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 3783:9001 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 键盘 | 2.4G | 379A:0903 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Lofree Hyzen 67 | 2.4G | 388D:0025 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## EvisionMouse（29）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Evision 鼠标 | 2.4G | 12D1:10D1 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 17EF:6197 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 17EF:6198 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 17EF:627F | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:221D | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:222F | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 有线 | 320F:225A | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:225B | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:225F | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:2260 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:2261 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 有线 | 320F:226D | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Redragon Evision | 2.4G | 320F:226F | 同协议匹配 | FF1C:0092 32/32/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 有线 | 320F:2271 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:2275 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:227C | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:2284 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 有线 | 320F:2289 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:228A | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:2298 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:22AF | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:22B5 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 320F:22B6 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Evision 鼠标 | 2.4G | 3662:0002 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| WLmouse Evision 鼠标 | 2.4G | 36A7:A887 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| WALLHACK M-001 | 2.4G | 3879:1110 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Evision 鼠标 | 2.4G | 38EE:000D | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Akko Evision 鼠标 | 2.4G | 38EE:0024 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Akko Evision 鼠标 | 2.4G | 38EE:0028 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## Eweadn09（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| EWEADN A5 同协议接收器 | 2.4G | 258A:0138 | 同协议匹配 | FF02:0002 8/0/520 MI1 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## Flydigi（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| 飞智 黑武士 5 Pro | 2.4G | 37D7:2401 | Flydigi Vader 5 Pro | FFA0:0001 33/33/0 MI1 或 MI2 OUT 00 → IN 00 + FFEE:0000 64/64/64 MI3 | C 需确认 | [#1356](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1356) |
| 飞智 APEX 5 | 2.4G | 37D7:2501 | Flydigi APEX5 Wireless | FFA0:0001 32/32/0 MI2 OUT 03 → IN 04 + FFEE:0001 0/13/0 MI2 | C 需确认 | [#950](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/950) |
| 飞智 APEX 6 | 2.4G | 37D7:2502 | Flydigi APEX 6 | FFA0:0001 33/33/0 MI2 OUT 00 → IN 00 + FFEE:0000 64/64/64 MI3 | C 需确认 | [#1347](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1347) |

## GameBuds（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Arctis GameBuds | 2.4G | 1038:230A | Arctis GameBuds | FFC0:0001 65/65/515 MI3 + FF00:0001 65/65/0 MI5 | C 需确认 | [#1443](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1443) |
| Arctis GameBuds X | 2.4G | 1038:2317 | Arctis GameBuds X | FFC0:0001 65/65/515 MI3 + FF00:0001 65/65/0 MI5 | C 需确认 | [#2747](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2747) |

## GameSirInfo（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| GameSir Super Nova | 2.4G | 3537:103E | GameSir NovaPro / GameSir Super Nova | FFA0:0001 64/32/0 MI1 OUT 07 → IN 06 | C 需确认 | [#2785](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2785) |
| GameSir Tarantula Pro | 2.4G | 3537:103E | GameSir Tarantula Pro | FFA0:0001 64/32/0 MI1 OUT 07 → IN 06 | C 需确认 | [#1871](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1871) |

## GameSirNova（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| GameSir Nova 系列 | 2.4G | 3537:1098 | XBOX 360 For Windows / GameSir Nova 2 / GameSir Nova 2 Lite | FF7A:0001 65/65/0 MI2 OUT 00 → IN 00 + 0001:0006 9/2/0 MI1 | C 需确认 | [#1169](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1169) |

## Haste2（5）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Pulsefire Saga Pro | 2.4G | 03F0:06BF | HyperX Pulsefire Saga Pro | FF00:0001 64/64/64 MI3 | C 需确认 | [#3316](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3316) |
| HyperX Pulsefire Haste 2 Core Wireless | 2.4G | 03F0:0AB5 | HyperX Pulsefire Haste 2 Core Wireless | FF00:0001 64/64/64 MI2 | C 需确认 | [#2350](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2350) |
| HyperX Pulsefire Haste 2 Wireless | 有线 | 03F0:0D97 | HyperX Pulsefire Haste 2 Wireless | FF00:0001 64/64/64 MI2 OUT 50 → IN 51 · 两个方向均须独占报告号 | B 自动查询 | [#376](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/376) |
| HyperX Pulsefire Haste 2 Mini | 2.4G | 03F0:0DA0 | HyperX Pulsefire Haste 2 Mini | FF90:FF00 64/64/64 MI2 | C 需确认 | [#401](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/401) |
| HyperX Pulsefire Haste 2 Wireless | 2.4G | 03F0:0F98 | HyperX Pulsefire Haste 2 Wireless | FF00:0001 64/64/64 MI2 | C 需确认 | [#2120](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2120) |

## Hecate（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HECATE G5 Max | 2.4G | 35BB:A00B | HECATE G5 Max / HECATE G5 Max无线版 | FF02:0002 64/64/0 MI3 · 报告 ID D0 | C 需确认 | [#498](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/498) |
| HECATE G3 Max | 2.4G | 35BB:A226 | HECATE G3 Max / HECATE G3 Max无线版 | FF02:0002 64/64/0 MI3 · 报告 ID D0 | C 需确认 | [#3423](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3423) |

## HecateCable（11）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HECATE G5 Max | 有线 | 35BB:A211 | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G3 | 有线 | 35BB:A21F | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G3 Max | 有线 | 35BB:A225 | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G5 Max | 有线 | 35BB:A229 | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G3 Max | 有线 | 35BB:A22A | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G4 Max | 有线 | 35BB:A22C | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE V5 Max | 有线 | 35BB:A232 | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE V3 Max | 有线 | 35BB:A234 | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G2 Max | 有线 | 35BB:A238 | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G5 Max V2 | 有线 | 35BB:A23E | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G2 Max | 有线 | 35BB:A249 | 同协议匹配 | FF02:0002 64/64/0 MI＊ OUT E0 → IN E0 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## HecateG5M（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HECATE G5M Pro | 2.4G | 35BB:D00B | HECATE G5M Pro | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 | C 需确认 | [VigilWatt](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/hecate.md) |

## HecateRadio（15）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HECATE G5 | 2.4G | 35BB:A008 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE AIR 3 | 2.4G | 35BB:A213 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE GX03 Ultra | 2.4G | 35BB:A217 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G3 | 2.4G | 35BB:A220 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE GX05 Master | 2.4G | 35BB:A221 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G5 Max | 2.4G | 35BB:A228 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| HECATE G3 Max | 2.4G | 35BB:A22B | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G4 Max | 2.4G | 35BB:A22D | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE GX07 Ultra | 2.4G | 35BB:A22F | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE V5 Max | 2.4G | 35BB:A233 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE V3 Max | 2.4G | 35BB:A235 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G2 Max | 2.4G | 35BB:A239 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G5 Max V2 | 2.4G | 35BB:A23F | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE G2 Max | 2.4G | 35BB:A24A | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HECATE SX50 | 2.4G | 35BB:A250 | 同协议匹配 | FF02:0002 64/64/0 MI＊ · 报告 ID D0 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## HidPlus（27）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Logitech G903 | 有线 | 046D:C086 | Logitech G903 Wired/Wireless Gaming Mouse | FF00:0002 20/20/0 MI1 + FF00:0001 7/7/0 MI1 · 双向 11 和 10 | B 自动查询 | myfinder-2153 |
| Logitech G PRO Wireless | 有线 | 046D:C088 | G Pro Wireless Gaming Mouse | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | myfinder-3447 |
| Logitech G502 LIGHTSPEED | 有线 | 046D:C08D | G502 LIGHTSPEED Wireless Gaming Mouse | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | myfinder-3568 |
| Logitech G903 HERO | 有线 | 046D:C091 | G903 LIGHTSPEED Wireless Gaming Mouse w/ HERO | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | [#3647](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3647) |
| Logitech G PRO X SUPERLIGHT | 有线 | 046D:C094 | PRO X Wireless | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | myfinder-2555 |
| Logitech PRO 2 LIGHTSPEED | 有线 | 046D:C09A | PRO 2 MOUSE | FF43:0302 20/20/0 MI2 + FF43:0301 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | myfinder-3118 |
| Logitech PRO X SUPERLIGHT 2 | 有线 | 046D:C09B | PRO X 2 / PRO X SUPERLIGHT 2 | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | [#2880](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2880) |
| Logitech PRO X SUPERLIGHT 2c | 有线 | 046D:C09F | PRO X SUPERLIGHT 2c | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | myfinder-1986 |
| Logitech G305 X SUPERLIGHT | 有线 | 046D:C0A4 | G305 X SUPERLIGHT | FF43:0302 20/20/0 MI2 + FF43:0301 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | [#2633](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2633) |
| Logitech G304 X LIGHTSPEED | 有线 | 046D:C0A7 | G304 X LIGHTSPEED | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | myfinder-2773 |
| Logitech PRO X3 SUPERSTRIKE | 有线 | 046D:C0A9 | X3 SUPERSTRIKE | FF43:0302 20/20/0 MI2 + FF43:0301 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | [#873](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/873) |
| Logitech G915 TKL | 有线 | 046D:C343 | G915 TKL LIGHTSPEED Wireless RGB Mechanical Gaming Keyboard / G915 TKL | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | [#1180](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1180) |
| Logitech PRO X TKL | 有线 | 046D:C352 | PRO X TKL / PRO X TKL LIGHTSPEED | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 | B 自动查询 | logi-tkl |
| 罗技 Unifying | 2.4G · 6 槽 | 046D:C52B | USB Receiver / Logitech USB Receiver | FF00:0001 7/7/0 MI2 + FF00:0002 20/20/0 MI2 | C 需确认 | hidpp |
| 罗技 Unifying | 2.4G · 6 槽 | 046D:C532 | USB Receiver / Logitech USB Receiver | FF00:0001 7/7/0 MI2 + FF00:0002 20/20/0 MI2 | C 需确认 | hidpp |
| 罗技 Nano | 2.4G · 2 槽 | 046D:C534 | USB Receiver | FF00:0001 7/7/0 MI1 + FF00:0002 20/20/0 MI1 | C 需确认 | [#5246](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5246) |
| 罗技 LIGHTSPEED | 2.4G | 046D:C539 | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | hidpp |
| 罗技 LIGHTSPEED | 2.4G | 046D:C53A | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | hidpp |
| 罗技 LIGHTSPEED | 2.4G | 046D:C53D | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | hidpp |
| 罗技 LIGHTSPEED | 2.4G | 046D:C53F | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | hidpp |
| 罗技 LIGHTSPEED | 2.4G | 046D:C541 | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | hidpp |
| 罗技 LIGHTSPEED | 2.4G | 046D:C543 | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | myfinder-4503 |
| 罗技 LIGHTSPEED | 2.4G | 046D:C545 | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | hidpp |
| 罗技 LIGHTSPEED | 2.4G | 046D:C547 | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | hidpp |
| Logi Bolt | 2.4G · 6 槽 | 046D:C548 | USB Receiver / Logi Bolt Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 | C 需确认 | hidpp |
| 罗技 LIGHTSPEED | 2.4G | 046D:C54D | USB Receiver / Logitech USB Receiver | FF00:0002 20/20/0 MI2 + FF00:0001 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | hidpp |
| Logitech PRO X3 SUPERSTRIKE | 2.4G | 046D:C54F | USB Receiver / Logitech Pro X3 Superstrike / GPROX SUPERSTRIKE X3 | FF43:0302 20/20/0 MI2 + FF43:0301 7/7/0 MI2 · 双向 11 和 10 · 仅单槽鼠标 · 仅活动后查询 | B 自动查询 | [#495](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/495) |

## HidPlusAudio（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Logitech PRO X Wireless | 2.4G | 046D:0AAA | PRO X | FF43:0202 20/20/0 MI3 + FF99:0001 0/18/5 MI3 | C 需确认 | [#3197](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3197) |
| Logitech PRO X Wireless | 2.4G | 046D:0ABA | PRO X Wireless Gaming Headset / PRO X Lightspeed Wireless Gaming Headset | FF43:0202 20/20/0 MI3 + FF00:0001 64/64/64 MI3 | C 需确认 | [#1103](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1103) |
| Logitech G733 | 2.4G | 046D:0AFE | G733 Gaming Headset | FF43:0202 20/20/0 MI3 + FF13:0001 62/62/0 MI3 | C 需确认 | [#2152](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2152) |

## HoltekMouse（9）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| CHERRY MW 5500 | 2.4G | 046A:0133 | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| MADLIONS MAD G | 有线 | 373B:100D | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| MADLIONS MAD G | 2.4G | 373B:100F | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| MADLIONS MAD G | 2.4G | 373B:1010 | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK X1 | 有线 | 373B:10D8 | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK U2 Pro | 有线 | 373B:10EC | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK Holtek 鼠标 | 2.4G | 373B:10F0 | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| ATK A9 Pro | 有线 | 373B:112D | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| ATK 8K Nano | 2.4G | 373B:1178 | 同协议匹配 | FF10:0001 65/65/9 MI＊ Feature 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## Icarus（12）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HUAWEI Mouse CD28S | 星闪 | 12D1:10DB | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| HUAWEI Mouse GT | 星闪 | 12D1:10DD | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| HUAWEI 星闪鼠标 | 星闪 | 12D1:10E3 | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| HUAWEI 星闪鼠标 | 星闪 | 12D1:10E5 | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AJAZZ 星闪鼠标 | 星闪 | 7768:6425 | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Inphic IN9 SLE | 星闪 | 7768:642C | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AJAZZ 星闪鼠标 | 星闪 | 7768:642D | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AJAZZ 星闪鼠标 | 星闪 | 7768:642E | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Press Play ICARUS V2 | 星闪 | 7768:6434 | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AJAZZ 星闪鼠标 | 星闪 | 7768:6438 | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AJAZZ 星闪鼠标 | 星闪 | 7768:6D25 | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AJAZZ 星闪鼠标 | 星闪 | 7768:6D26 | 同协议匹配 | FFB2:0001 64/64/0 MI＊ OUT 06 → IN 06 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## Incott（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Incott 8K | 2.4G | 093A:522C | incott 8K wireless mouse / incott 029 pro 8K wireless mouse / Incott G23 | FF05:0001 33/33/9 MI3 + FF01:0001 0/0/64 MI2 | B 自动监听 | [#584](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/584) |

## InphicKp（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| 英菲克 KP 8K | 2.4G | 1D57:FA65 | Inphic KP 8K | FF00:0001 5/0/0 MI2 + FF01:0002 64/64/0 MI2 | B 自动监听 | [VigilWatt](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/inphic.md) |

## Iqunix（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| IQUNIX F97 系列 | 2.4G | 320F:5048 | 同协议匹配 | FF1C:0092 64/64/0 MI＊ OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## Keychron8K（7）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Keychron Link-KM | 2.4G | 3434:D026 | Keychron Link-KM / Keychron M6 | FFC1:0001 64/64/0 MI1 + 008C:0001 33/33/0 MI1 | C 需确认 | [#1229](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1229) |
| Keychron Ultra-Link 8K | 2.4G | 3434:D028 | Keychron Ultra-Link 8K / Keychron M6 8K / Keychron M4 8K / Keychron M5 / Keychron M5 Wireless Ergonomic Mouse | FFC1:0001 64/64/0 MI4 + 008C:0001 33/33/0 MI3 · 仅 M6 8K 单鼠标监听 | B 自动监听 | [#1611](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1611) |
| Keychron M5 8K | 有线 | 3434:D048 | Keychron M5 8K | FFC1:0001 64/64/0 MI4 OUT B3 → IN B4 + 008C:0001 33/33/0 MI3 · 两个方向均须独占报告号 | B 自动查询 | [#2498](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2498) |
| Keychron TurboLink 8K | 2.4G | 3434:D05A | Keychron TurboLink 8K / Keychron G6 HE | FFC1:0001 64/64/0 MI1 + 008C:0001 33/33/0 MI2 | C 需确认 | [#420](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/420) |
| Keychron G6 HE 8K | 有线 | 3434:D09D | Keychron G6 HE 8K | FFC1:0001 64/64/0 MI2 + 008C:0001 33/33/0 MI3 | C 需确认 | [#1555](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1555) |
| SKN Ultra-Link 8K | 2.4G | 362D:D028 | Ultra-Link 8K | FFC1:0001 64/64/0 MI4 + 008C:0001 33/33/0 MI3 | C 需确认 | [#2842](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2842) |
| SKN Link-KM | 2.4G | 362D:D107 | Wireless Link-KM / JZM5 mouse | FFC1:0001 64/64/0 MI1 + 008C:0001 33/33/0 MI1 | C 需确认 | [#5000](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5000) |

## KoneAir（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ROCCAT Kone Pro Air | 2.4G | 1E7D:2C8E | 同协议匹配 | FF00:0001 65/65/＊ MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| ROCCAT Kone Pro Air | 有线 | 1E7D:2C92 | 同协议匹配 | FF13:0001 65/65/＊ MI1 OUT 00 → IN 00 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## LauncherMouse（19）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Darmoshark Launcher | 2.4G | 0DB0:E52E | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:0723 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:0724 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:0725 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| WAIZOWL OGM | 2.4G | 1915:0728 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Darmoshark Launcher | 有线 | 1915:072D | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:0734 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:073A | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:073E | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Orbital Pathfinder | 2.4G | 1915:0746 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:074E | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| WAIZOWL OGM | 2.4G | 1915:07A0 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:07A3 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:0801 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Darmoshark M3 ULTRA | 2.4G | 1915:0805 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:0809 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Orbital Pathfinder | 2.4G | 1915:080C | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:0810 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Darmoshark Launcher | 2.4G | 1915:3301 | 同协议匹配 | FF0A:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## LiftElite（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| NZXT Lift Elite | 2.4G | 1E71:2101 | 同协议匹配 | FFCA:0001 64/64/0 MI＊ OUT 4E → IN 4E · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NZXT Lift Elite | 有线 | 1E71:2129 | 同协议匹配 | FFCA:0001 64/64/0 MI＊ OUT 4E → IN 4E | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## MHub（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| MCHOSE X9 | 2.4G | 3837:6045 | MCHOSE X9 | FF90:0001 64/64/0 MI0 + FF21:0001 2/16/16 MI0 | C 需确认 | [#437](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/437) |

## MasterStatus（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Cooler Master MM731 | 有线 | 2516:0167 | 同协议匹配 | FF0A:0001 33/33/＊ MI3 OUT 00 → IN 00 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Cooler Master MM712 | 有线 | 2516:0169 | 同协议匹配 | FF0A:0001 33/33/＊ MI3 OUT 00 → IN 00 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Cooler Master MM712 / MM731 | 2.4G | 2516:01B7 | 同协议匹配 | FF0A:0001 33/33/＊ MI3 OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## MchoseGlw（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| MCHOSE G87 V2 | 有线 | 3837:2015 | MCHOSE G87 V2 | 0001:0000 65/65/0 MI1 | C 需确认 | [#3385](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3385) |
| MCHOSE G75 V2 | 2.4G | 3837:3033 | MCHOSE G75 V2 2.4G | FF31:0074 65/65/0 MI2 + 0001:0000 65/65/0 MI1 | C 需确认 | [#5143](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5143) |
| MCHOSE G87 V2 | 2.4G | 3837:3033 | MCHOSE G87 V2 2.4G | FF31:0074 65/65/0 MI2 + 0001:0000 65/65/0 MI1 | C 需确认 | [#5237](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5237) |
| MCHOSE K99 V3 | 2.4G | 3837:3033 | MCHOSE K99 V3 2.4G | FF31:0074 65/65/0 MI2 + 0001:0000 65/65/0 MI1 | C 需确认 | [#4468](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4468) |

## MchoseInfo（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| MCHOSE G98 V3 | 2.4G | 3837:1015 | MCHOSE G98 V3 2.4G | FF80:0001 64/64/0 MI2 + FF81:0001 64/64/0 MI4 | C 需确认 | [#574](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/574) |
| MCHOSE K87 V3 | 2.4G | 3837:1015 | MCHOSE K87 V3 2.4G | FF80:0001 64/64/0 MI2 + FF81:0001 64/64/0 MI4 | C 需确认 | [#2695](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2695) |
| MCHOSE 无线鼠标 | 2.4G | 3837:1018 | MCHOSE A7 V3 Ultra+ / MCHOSE K5 Ultra | FF01:0001 64/64/64 MI＊ + FF0B:00C4 61/61/61 MI＊ | C 需确认 | [HaloBattery #618](https://github.com/HeyOkay/HaloBattery/issues/618) |
| MCHOSE A7 V3 Pro | 有线 | 3837:4031 | MCHOSE A7 V3 Pro | FF01:0001 64/64/＊ MI2 · 报告 ID 4D OUT 4D → IN 4D | B 自动查询 | [#5081](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5081) |

## MchoseMc（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| MCHOSE V9 Pro 2 | 2.4G | 3837:6011 | MCHOSE V9 Pro 2 | FF07:0222 64/64/0 MI3 · 自动只监听 | B 自动监听 | [#485](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/485) |

## MchoseTurbo（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| MCHOSE V9 Turbo+ | 2.4G | 3837:600A | MCHOSE V9 Turbo+ | FF90:0001 64/64/0 MI0 + FF82:0001 64/64/0 MI0 | B 自动监听 | [#506](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/506) |
| MCHOSE V9 Turbo | 2.4G | 3837:600D | MCHOSE V9 Turbo | FF90:0001 64/64/0 MI0 + FF82:0001 64/64/0 MI0 | B 自动监听 | [#897](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/897) |

## MchoseV9（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| MCHOSE V9 Pro | 2.4G | 291D:385D | MCHOSE V9 PRO | FF90:0001 64/64/0 MI0 + FF21:0001 2/2/16 MI0 · 自动只监听 | B 自动监听 | [#407](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/407) |

## NearMouse（24）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| CHERRY M50 Wireless | 星闪 | 046A:01D3 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| NearLink 鼠标 | 星闪 | 12D1:10D8 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 24AE:186A | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AJAZZ G03 / G04 系列 | 星闪 | 363C:ED00 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ G03 / G04 系列 | 星闪 | 363C:FF93 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ G03 / G04 系列 | 星闪 | 363C:FF99 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ G03 / G04 系列 | 星闪 | 363C:FF9B | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ G03 / G04 系列 | 星闪 | 363C:FF9D | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| AJAZZ G03 / G04 系列 | 星闪 | 363C:FF9F | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0014 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0023 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0024 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 有线 | 369B:0043 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0044 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:00B3 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:00F3 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0114 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0123 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0144 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0184 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 369B:0304 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 3973:0212 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | 3973:0213 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| NearLink 鼠标 | 星闪 | A8A9:2222 | 同协议匹配 | FFA0:0002 64/64/0 MI＊ OUT A0 → IN A1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## NinjaPower（5）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Ninjutso Sora V3 | 有线 | 093A:E010 | Ninjutso Sora V3 / Sora V3 | FF01:0001 0/0/16 MI2 · Feature 06 自动仅查电量 | B 自动查询 | [Ninjutso](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/ninjutso.cpp) |
| Ninjutso Ten / Ten Air | 有线 | 093A:E020 | Ninjutso Ten / Ninjutso Ten Air / Ninjutso TenAir | FF01:0001 0/0/16 MI2 · Feature 06 自动仅查电量 | B 自动查询 | [Ninjutso](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/ninjutso.cpp) |
| Ninjutso Ten / Ten Air | 有线 | 093A:EA01 | Ninjutso Ten / Ninjutso Ten Air / Ninjutso TenAir | FF01:0001 0/0/16 MI2 · Feature 06 自动仅查电量 | B 自动查询 | [Ninjutso](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/ninjutso.cpp) |
| Ninjutso Ten / Ten Air | 2.4G | 093A:EB01 | Ninjutso Ten / Ninjutso Ten Air / Ninjutso TenAir / Ninjutso Ten Receiver / Ninjutso Ten Air Receiver / Ninjutso TenAir Receiver / Ninjutso Ten Dongle / Ninjutso Ten Air Dongle / Ninjutso TenAir Dongle | FF01:0001 0/0/16 MI2 · 仅活动后查询 | B 自动查询 | [Ninjutso](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/ninjutso.cpp) |
| Ninjutso Sora V3 | 2.4G | 093A:EB02 | Ninjutso Sora V3 / Sora V3 / Ninjutso Sora V3 Receiver / Sora V3 Receiver / Ninjutso Sora V3 Dongle / Sora V3 Dongle | FF01:0001 0/0/16 MI2 · 仅活动后查询 | B 自动查询 | [Ninjutso](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/ninjutso.cpp) |

## NinjaStatus（14）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Sprime PM1 | 有线 | 1915:AC11 | Sprime PM1 / Sprime PM1 Wired | FFA0:0001 0/0/704 MI1 | B 自动查询 | [Sprime](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/sprime.cpp) |
| Sprime PM1 | 有线 | 1915:AC12 | Sprime PM1 / Sprime PM1 Wired | FFA0:0001 0/0/704 MI1 | B 自动查询 | [Sprime](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/sprime.cpp) |
| Sprime PM1 | 有线 | 1915:AC13 | Sprime PM1 / Sprime PM1 Wired | FFA0:0001 0/0/704 MI1 | B 自动查询 | [Sprime](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/sprime.cpp) |
| Sprime PM1 | 2.4G | 1915:AC1C | Sprime PM1 / Sprime PM1 Receiver / Sprime PM1 Dongle / Sprime PM1 8K / Sprime PM1 8K Receiver | FFA0:0001 0/0/704 MI1 · 仅活动后查询 | B 自动查询 | [Sprime](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/sprime.cpp) |
| Sprime PM1 | 2.4G | 1915:AD8C | Sprime PM1 / Sprime PM1 Receiver / Sprime PM1 Dongle / Sprime PM1 8K / Sprime PM1 8K Receiver | FFA0:0001 0/0/704 MI1 · 仅活动后查询 | B 自动查询 | [Sprime](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/sprime.cpp) |
| Ninjutso Sora V2 | 有线 | 1915:AE11 | Ninjutso Sora V2 | FFA0:0001 0/0/704 MI1 | B 自动查询 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |
| Ninjutso Sora V2 | 有线 | 1915:AE12 | Ninjutso Sora V2 / Ninjutso Sora V2 Wired | FFA0:0001 0/0/704 MI1 | C 需确认 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |
| Ninjutso Sora V2 | 有线 | 1915:AE13 | Ninjutso Sora V2 / Ninjutso Sora V2 Wired | FFA0:0001 0/0/704 MI1 | C 需确认 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |
| Ninjutso Sora V2 | 有线 | 1915:AE14 | Ninjutso Sora V2 / Ninjutso Sora V2 Wired | FFA0:0001 0/0/704 MI1 | C 需确认 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |
| Ninjutso Sora V2 | 有线 | 1915:AE15 | Ninjutso Sora V2 / Ninjutso Sora V2 Wired | FFA0:0001 0/0/704 MI1 | C 需确认 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |
| Ninjutso Sora V2 | 有线 | 1915:AE16 | Ninjutso Sora V2 / Ninjutso Sora V2 Wired | FFA0:0001 0/0/704 MI1 | C 需确认 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |
| Ninjutso Sora V2 | 2.4G | 1915:AE1C | Ninjutso Sora V2 / Ninjutso Sora V2 Receiver / Ninjutso Sora V2 Dongle / Ninjutso Sora V2 1K / Ninjutso Sora V2 1K Receiver / Ninjutso Sora V2 1K Dongle / Ninjutso Sora V2 Receiver 1K / Ninjutso Sora V2 Wireless Mouse / Sora V2 / Sora V2 Receiver / Sora V2 Dongle / Sora V2 1K Receiver | FFA0:0001 0/0/704 MI1 | B 自动查询 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |
| Ninjutso Sora V2 8K | 2.4G | 1915:AE8A | Ninjutso Sora V2 8K / Ninjutso Sora V2 8K Receiver / Ninjutso Sora V2 8K Dongle / Ninjutso Sora V2 Receiver 8K / Ninjutso Sora V2 Receiver / Sora V2 8K / Sora V2 8K Receiver / Sora V2 8K Dongle / Ninjutso Sora V2 / Ninjutso Sora V2 Dongle / Sora V2 / Sora V2 Receiver / Sora V2 Dongle | FFA0:0001 0/0/74 MI1 · 仅活动后查询 | B 自动查询 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |
| Ninjutso Sora V2 8K | 2.4G | 1915:AE8C | Ninjutso Sora V2 8K / Ninjutso Sora V2 8K Receiver / Ninjutso Sora V2 8K Dongle / Ninjutso Sora V2 Receiver 8K / Ninjutso Sora V2 Receiver / Sora V2 8K / Sora V2 8K Receiver / Sora V2 8K Dongle / Ninjutso Sora V2 / Ninjutso Sora V2 Dongle / Sora V2 / Sora V2 Receiver / Sora V2 Dongle | FFA0:0001 0/0/74 MI1 · 仅活动后查询 | B 自动查询 | [Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251) |

## Nova5（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| SteelSeries Arctis Nova 5X | 2.4G | 1038:2264 | SteelSeries Arctis Nova 5X | FFC0:0001 65/65/515 MI3 + FF00:0001 65/65/0 MI5 · 仅监听独立 FF00 事件接口 · 自动只监听 | B 自动监听 | [#2678](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2678) |
| Arctis Nova 3P Wireless | 2.4G | 1038:2269 | Arctis Nova 3P Wireless | FFC0:0001 65/65/1025 MI3 + FF00:0001 65/65/0 MI5 · 仅监听独立 FF00 事件接口 · 自动只监听 | B 自动监听 | [#2482](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2482) |
| Arctis Nova 3X Wireless | 2.4G | 1038:226D | Arctis Nova 3X Wireless | FFC0:0001 65/65/1025 MI3 + FF00:0001 65/65/0 MI5 · 仅监听独立 FF00 事件接口 · 自动只监听 | B 自动监听 | [#4100](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4100) |

## Nova7（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Arctis Nova 7 | 2.4G | 1038:22A1 | Arctis Nova 7 | FFC0:0001 65/65/515 MI3 + FF00:0001 65/65/0 MI5 · 仅监听独立 FF00 事件接口 · 自动只监听 | B 自动监听 | [#3295](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3295) |
| Arctis Nova 7X | 2.4G | 1038:22A5 | Arctis Nova 7X | FFC0:0001 65/65/515 MI3 + FF00:0001 65/65/0 MI5 · 仅监听独立 FF00 事件接口 · 自动只监听 | B 自动监听 | [#4053](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4053) |
| Arctis Nova 7P | 2.4G | 1038:22A7 | Arctis Nova 7P | FFC0:0001 65/65/515 MI3 + FF00:0001 65/65/0 MI5 · 仅监听独立 FF00 事件接口 · 自动只监听 | B 自动监听 | [#4183](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4183) |

## NovaHub（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Arctis Nova Elite | 2.4G | 1038:2270 | Arctis Nova Elite | FFC0:0001 64/64/1036 MI3 + FF00:0001 64/64/64 MI3 · 仅监听独立 FF00 事件接口 · 自动只监听 | B 自动监听 | [#1975](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1975) |
| Arctis Nova Pro Omni | 2.4G | 1038:2290 | Arctis Nova Pro Omni | FFC0:0001 64/64/1036 MI3 + FF00:0001 64/64/64 MI3 · 仅监听独立 FF00 事件接口 · 自动只监听 | B 自动监听 | [#848](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/848) |

## NovaStation（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| SteelSeries Arctis Nova Pro Wireless | 2.4G | 1038:12E0 | Arctis Nova Pro Wireless / SteelSeries Arctis Nova Pro Wireless | FFC0:0001 64/64/1024 MI4 + FF00:0001 64/64/64 MI4 | C 需确认 | nova-pro |
| SteelSeries Arctis Nova Pro Wireless | 2.4G | 1038:12E5 | Arctis Nova Pro Wireless / SteelSeries Arctis Nova Pro Wireless | FFC0:0001 64/64/1024 MI4 + FF00:0001 64/64/64 MI4 | C 需确认 | [#1182](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1182) |
| SteelSeries Arctis Nova Pro Wireless | 2.4G | 1038:225D | Arctis Nova Pro Wireless / SteelSeries Arctis Nova Pro Wireless | FFC0:0001 64/64/1024 MI4 + FF00:0001 64/64/64 MI4 | C 需确认 | [#347](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/347) |

## NuPhy（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| NuPhy WH80 | 有线 | 19F5:A011 · 0116 | NUPHY WH80 / WH80 | 0001:0000 65/65/＊ MI1 OUT 00 → IN 00 · 仅 NuPhy WH80 完整名称及 7 个集合 | B 自动查询 | wh80 |

## PulsarXs（8）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Pulsar X2 V3 / X2A V3 / X2 V3 eS | 有线 | 3710:3402 | 同协议匹配 | FFFF:0001 65/65/65 MI3 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar X2 V3 / X2A V3 / X2 V3 eS | 有线 | 3710:3404 | 同协议匹配 | FFFF:0001 65/65/65 MI3 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar X2 V3 / X2A V3 / X2 V3 eS | 有线 | 3710:3406 | 同协议匹配 | FFFF:0001 65/65/65 MI3 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar XS-1 系列 | 有线 | 3710:3409 | 同协议匹配 | FFFF:0001 65/65/65 MI3 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar XS-1 系列 | 有线 | 3710:3410 | 同协议匹配 | FFFF:0001 65/65/65 MI3 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar X2 V3 / Xlite V4 接收器 | 2.4G | 3710:5402 | 同协议匹配 | FFFF:0001 65/65/65 MI3 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar X2 V3 / Xlite V4 接收器 | 2.4G | 3710:5403 | 同协议匹配 | FFFF:0001 65/65/65 MI3 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar Feinmann F01 | 2.4G | 3710:5404 | 同协议匹配 | FFFF:0001 65/65/65 MI3 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |

## PulseStatus（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Pulsefire Haste 2 S | 有线 | 03F0:0AB8 | 同协议匹配 | FF90:FF00 64/64/＊ MI＊ OUT 50 → IN 51 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| HyperX Pulsefire Haste 2 S | 2.4G | 03F0:0BB8 | 同协议匹配 | FF90:FF00 64/64/＊ MI＊ OUT 50 → IN 51 · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| HyperX Pulsefire Haste 2 Pro | 2.4G | 03F0:0CBD | 同协议匹配 | FF00:0001 64/64/＊ MI＊ OUT 50 → IN 51 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## Pulsefire（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| HyperX Pulsefire Haste Wireless | 2.4G | 03F0:028E | HyperX Pulsefire Haste Wireless | FF00:0001 65/65/0 MI2 | C 需确认 | [#1009](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1009) |
| HyperX Pulsefire Haste Wireless | 有线 | 03F0:048E | HyperX Pulsefire Haste Wireless | FF00:0001 65/65/0 MI2 OUT 00 → IN 00 | B 自动查询 | [#1009](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1009) |
| HyperX Pulsefire Dart | 2.4G | 0951:16E1 | HyperX Pulsefire Dart | FF00:0001 65/65/65 MI2 | C 需确认 | [#514](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/514) |

## QuantumLegacy（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| JBL Quantum 610 Wireless | 2.4G | 0ECB:205C | 同协议匹配 | MI05 · GET Feature 68 → 49 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| JBL Quantum 810 Wireless | 2.4G | 0ECB:2069 | 同协议匹配 | MI05 · GET Feature 68 → 49 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| JBL Quantum 350 Wireless | 2.4G | 0ECB:206B | 同协议匹配 | MI03 · GET Feature 68 → 49 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| JBL Quantum 360 Wireless | 2.4G | 0ECB:2115 | 同协议匹配 | MI05 · GET Feature 68 → 49 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## QuantumRadio（7）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| JBL Quantum 650 Wireless | 2.4G | 0ECB:2125 | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 950 Wireless | 2.4G | 0ECB:2127 | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 650X Wireless | 2.4G | 0ECB:213B | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 950X Wireless | 2.4G | 0ECB:213E | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 520 Wireless | 2.4G | 0ECB:218D | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 850 Wireless | 2.4G | 0ECB:219A | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 520X Wireless | 2.4G | 0ECB:21A7 | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | C 需确认 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## QuantumUsb（7）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| JBL Quantum 650 Wireless | 有线 | 0ECB:2126 | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 950 Wireless | 有线 | 0ECB:2128 | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 650X Wireless | 有线 | 0ECB:213D | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 950X Wireless | 有线 | 0ECB:2140 | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 520 Wireless | 有线 | 0ECB:218E | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 850 Wireless | 有线 | 0ECB:219B | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| JBL Quantum 520X Wireless | 有线 | 0ECB:21A9 | 同协议匹配 | FF12:0001 64/64/64 MI＊ Feature 88 → IN 86 OUT 87 → IN 86 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## Raigor（36）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Raigor 鼠标 | 2.4G | 03F0:0066 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 03F0:6241 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 03F0:6341 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 046A:C124 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 056E:01C8 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 056E:10AD | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 09DA:0025 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 145F:0326 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 145F:0343 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 17EF:6242 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 1956:3005 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 1EA7:0002 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 1EA7:0064 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 1EA7:0066 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 1EA7:0067 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 1EA7:0169 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 2717:5023 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 276D:1101 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 276D:1902 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 276D:2068 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 276D:3501 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 276D:3507 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| UGREEN 无线鼠标 | 2.4G | 2B89:0043 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Raigor 鼠标 | 2.4G | 2B89:0912 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 2B89:6206 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 2B89:6209 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 3044:EAC6 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 3285:0F04 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 32C2:0012 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 32C2:0018 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Raigor 鼠标 | 2.4G | 32C2:0025 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 32C2:0064 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 32C2:0066 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 32C2:FF00 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 339B:4702 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Raigor 鼠标 | 2.4G | 3938:1283 | 同协议匹配 | FFB5:0001 8/8/0 MI＊ OUT B5 → IN B5 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## RapooLegacy（12）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Rapoo VT9 Air | 2.4G | 24AE:1200 | Rapoo VT9 Air / Rapoo Gaming Device | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | rapoo-bb |
| Rapoo VT9 Pro | 2.4G | 24AE:1205 | Rapoo VT9 Pro / Rapoo VT9Pro / Rapoo Gaming Device / Rapoo VT9 Pro 4K / Rapoo VT9Pro 4K | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | rapoo-bb |
| Rapoo VT9 Pro | 2.4G | 24AE:1211 | Rapoo VT9 Pro / Rapoo VT9Pro / Rapoo Gaming Device | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | rapoo-bb |
| Rapoo VT3 Pro | 2.4G | 24AE:1215 | Rapoo VT3 Pro / Rapoo VT3Pro / Rapoo Gaming Device | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | rapoo-bb |
| Rapoo VT1 Pro Max | 2.4G | 24AE:1233 | Rapoo VT1 Pro Max / Rapoo VT1Pro Max / Rapoo Gaming Device | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | rapoo-bb |
| Rapoo VT1 Pro Max | 2.4G | 24AE:1235 | Rapoo VT1 Pro Max / Rapoo VT1Pro Max / Rapoo Gaming Device | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | rapoo-bb |
| Rapoo VT3 Pro 系列 | 2.4G | 24AE:1244 | Rapoo VT3Pro / Rapoo VT3 Pro Max / Rapoo VT3Pro Max / Rapoo Gaming Device | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | [#2258](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2258) |
| Rapoo VT9 Pro | 2.4G | 24AE:1601 | Rapoo VT9 Pro / Rapoo VT9Pro / Rapoo Gaming Device / HID MOUSE DEVICE / HID KEYBOARD DEVICE | FF00:0002 7/7/0 MI1（允许并存 12 字节） | B 自动监听 | rapoo-bb |
| Rapoo VT9 Pro | 2.4G | 24AE:185A | Rapoo VT9 Pro / Rapoo VT9Pro / Rapoo Gaming Device | FF00:0002 7/7/0 MI1 | B 自动监听 | rapoo-bb |
| Rapoo MT760 | 2.4G | 24AE:1870 | Rapoo MT760 / Rapoo Gaming Device | FF00:0002 7/7/0 MI1 | B 自动监听 | rapoo-bb |
| Rapoo VT3 Pro | 有线 | 24AE:4415 | Rapoo VT3 Pro / Rapoo VT3Pro / Rapoo Gaming Device | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | rapoo-bb |
| Rapoo VT1 Pro Max | 有线 | 24AE:4433 | Rapoo VT1 Pro Max / Rapoo VT1Pro Max / Rapoo Gaming Device | FF00:0002 7/7/0 MI1（允许并存 10 字节） | B 自动监听 | rapoo-bb |

## RapooVt（140）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Rapoo VT0 | 2.4G | 24AE:1410 | Rapoo Gaming Device / Rapoo VT0 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S | 2.4G | 24AE:1411 | Rapoo Gaming Device / Rapoo VT3S | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 | 2.4G | 24AE:1412 | Rapoo Gaming Device / Rapoo VT3 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 | 2.4G | 24AE:1413 | Rapoo Gaming Device / Rapoo VT7 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 | 2.4G | 24AE:1414 | Rapoo Gaming Device / Rapoo VT9 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT1 | 2.4G | 24AE:1415 | Rapoo Gaming Device / Rapoo VT1 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 MAX | 2.4G | 24AE:1416 | Rapoo Gaming Device / Rapoo VT7 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 MAX | 2.4G | 24AE:1417 | Rapoo Gaming Device / Rapoo VT3 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 MAX | 2.4G | 24AE:1418 | Rapoo Gaming Device / Rapoo VT9 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT0 MAX | 2.4G | 24AE:1420 | Rapoo Gaming Device / Rapoo VT0 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S MAX | 2.4G | 24AE:1421 | Rapoo Gaming Device / Rapoo VT3S MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 | 2.4G | 24AE:1422 | Rapoo Gaming Device / Rapoo VT2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 MAX | 2.4G | 24AE:1423 | Rapoo Gaming Device / Rapoo VT2 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT1 MAX | 2.4G | 24AE:1444 | Rapoo Gaming Device / Rapoo VT1 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT0 MAX MASTER | 2.4G | 24AE:144A | Rapoo Gaming Device / Rapoo VT0 MAX MASTER | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S MAX MASTER | 2.4G | 24AE:144B | Rapoo Gaming Device / Rapoo VT3S MAX MASTER | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT6 | 2.4G | 24AE:1451 | Rapoo Gaming Device / Rapoo VT6 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT6 MAX | 2.4G | 24AE:1452 | Rapoo Gaming Device / Rapoo VT6 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S V2 | 2.4G | 24AE:1453 | Rapoo Gaming Device / Rapoo VT9S V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S V2 | 2.4G | 24AE:1459 | Rapoo Gaming Device / Rapoo VT7S V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT4 V2 | 2.4G | 24AE:145B | Rapoo Gaming Device / Rapoo VT4 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2S V2 | 2.4G | 24AE:145D | Rapoo Gaming Device / Rapoo VT2S V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 V2 | 2.4G | 24AE:1460 | Rapoo Gaming Device / Rapoo VT7 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 V2 | 2.4G | 24AE:1462 | Rapoo Gaming Device / Rapoo VT3 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S V2 | 2.4G | 24AE:1464 | Rapoo Gaming Device / Rapoo VT3S V2 | FF00:0002 19/19/0 MI1 | B 自动监听 | rapoo-vt |
| Rapoo VT9 V2 | 2.4G | 24AE:1466 | Rapoo Gaming Device / Rapoo VT9 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 V2 | 2.4G | 24AE:1468 | Rapoo Gaming Device / Rapoo VT2 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT1S V2 | 2.4G | 24AE:146A | Rapoo Gaming Device / Rapoo VT1S V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT8 V2 | 2.4G | 24AE:146C | Rapoo Gaming Device / Rapoo VT8 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 MAX MASTER V2 | 2.4G | 24AE:146D | Rapoo Gaming Device / Rapoo VT3 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S MAX MASTER V2 | 2.4G | 24AE:146E | Rapoo Gaming Device / Rapoo VT3S MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 MAX MASTER V2 | 2.4G | 24AE:1470 | Rapoo Gaming Device / Rapoo VT7 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S MAX MASTER V2 | 2.4G | 24AE:1471 | Rapoo Gaming Device / Rapoo VT7S MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 MAX MASTER V2 | 2.4G | 24AE:1473 | Rapoo Gaming Device / Rapoo VT9 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S MAX MASTER V2 | 2.4G | 24AE:1474 | Rapoo Gaming Device / Rapoo VT9S MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 MAX MASTER V2 | 2.4G | 24AE:1475 | Rapoo Gaming Device / Rapoo VT2 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2S MAX MASTER V2 | 2.4G | 24AE:1476 | Rapoo Gaming Device / Rapoo VT2S MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT4 MAX MASTER V2 | 2.4G | 24AE:1477 | Rapoo Gaming Device / Rapoo VT4 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT8 MAX MASTER V2 | 2.4G | 24AE:1478 | Rapoo Gaming Device / Rapoo VT8 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT0 Air MAX | 2.4G | 24AE:14A1 | Rapoo Gaming Device / Rapoo VT0 Air MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S Air Max | 2.4G | 24AE:14A2 | Rapoo Gaming Device / Rapoo VT3S Air Max | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2K MAX | 2.4G | 24AE:14A4 | Rapoo Gaming Device / Rapoo VT2K MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 PRO V2 | 2.4G | 24AE:14A5 | Rapoo Gaming Device / Rapoo VT3 PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S PRO V2 | 2.4G | 24AE:14A6 | Rapoo Gaming Device / Rapoo VT3S PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 PRO V2 | 2.4G | 24AE:14A7 | Rapoo Gaming Device / Rapoo VT7 PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S PRO V2 | 2.4G | 24AE:14A8 | Rapoo Gaming Device / Rapoo VT7S PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 PRO V2 | 2.4G | 24AE:14A9 | Rapoo Gaming Device / Rapoo VT9 PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S PRO V2 | 2.4G | 24AE:14AA | Rapoo Gaming Device / Rapoo VT9S PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S MAX V2 | 2.4G | 24AE:1B01 | Rapoo Gaming Device / Rapoo VT9S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S MAX V2 | 2.4G | 24AE:1B02 | Rapoo Gaming Device / Rapoo VT7S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT4 MAX V2 | 2.4G | 24AE:1B03 | Rapoo Gaming Device / Rapoo VT4 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2S MAX V2 | 2.4G | 24AE:1B04 | Rapoo Gaming Device / Rapoo VT2S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 MAX V2 | 2.4G | 24AE:1B05 | Rapoo Gaming Device / Rapoo VT7 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 MAX V2 | 2.4G | 24AE:1B06 | Rapoo Gaming Device / Rapoo VT3 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S MAX V2 | 2.4G | 24AE:1B07 | Rapoo Gaming Device / Rapoo VT3S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 MAX V2 | 2.4G | 24AE:1B08 | Rapoo Gaming Device / Rapoo VT9 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 MAX V2 | 2.4G | 24AE:1B09 | Rapoo Gaming Device / Rapoo VT2 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT1S MAX V2 | 2.4G | 24AE:1B0A | Rapoo Gaming Device / Rapoo VT1S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT8 MAX V2 | 2.4G | 24AE:1B0B | Rapoo Gaming Device / Rapoo VT8 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 Air MAX V2 | 2.4G | 24AE:1B0C | Rapoo Gaming Device / Rapoo VT3 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S Air MAX V2 | 2.4G | 24AE:1B0D | Rapoo Gaming Device / Rapoo VT3S Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 Air MAX V2 | 2.4G | 24AE:1B0E | Rapoo Gaming Device / Rapoo VT7 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S Air MAX V2 | 2.4G | 24AE:1B0F | Rapoo Gaming Device / Rapoo VT7S Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 Air MAX V2 | 2.4G | 24AE:1B10 | Rapoo Gaming Device / Rapoo VT9 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S Air MAX V2 | 2.4G | 24AE:1B11 | Rapoo Gaming Device / Rapoo VT9S Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 Air MAX V2 | 2.4G | 24AE:1B12 | Rapoo Gaming Device / Rapoo VT2 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2S Air MAX V2 | 2.4G | 24AE:1B13 | Rapoo Gaming Device / Rapoo VT2S Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT4 Air MAX V2 | 2.4G | 24AE:1B14 | Rapoo Gaming Device / Rapoo VT4 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT8 Air MAX V2 | 2.4G | 24AE:1B15 | Rapoo Gaming Device / Rapoo VT8 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 RT V2 | 2.4G | 24AE:1B20 | Rapoo Gaming Device / Rapoo VT2 RT V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT0 | 有线 | 24AE:4610 | Rapoo Gaming Device / Rapoo VT0 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S | 有线 | 24AE:4611 | Rapoo Gaming Device / Rapoo VT3S | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 | 有线 | 24AE:4612 | Rapoo Gaming Device / Rapoo VT3 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 | 有线 | 24AE:4613 | Rapoo Gaming Device / Rapoo VT7 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 | 有线 | 24AE:4614 | Rapoo Gaming Device / Rapoo VT9 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT1 | 有线 | 24AE:4615 | Rapoo Gaming Device / Rapoo VT1 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 MAX | 有线 | 24AE:4616 | Rapoo Gaming Device / Rapoo VT7 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 MAX | 有线 | 24AE:4617 | Rapoo Gaming Device / Rapoo VT3 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 MAX | 有线 | 24AE:4618 | Rapoo Gaming Device / Rapoo VT9 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT0 MAX | 有线 | 24AE:4620 | Rapoo Gaming Device / Rapoo VT0 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S MAX | 有线 | 24AE:4621 | Rapoo Gaming Device / Rapoo VT3S MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 | 有线 | 24AE:4622 | Rapoo Gaming Device / Rapoo VT2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 MAX | 有线 | 24AE:4623 | Rapoo Gaming Device / Rapoo VT2 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT1 MAX | 有线 | 24AE:4644 | Rapoo Gaming Device / Rapoo VT1 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT0 MAX MASTER | 有线 | 24AE:464A | Rapoo Gaming Device / Rapoo VT0 MAX MASTER | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S MAX MASTER | 有线 | 24AE:464B | Rapoo Gaming Device / Rapoo VT3S MAX MASTER | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT6 | 有线 | 24AE:4651 | Rapoo Gaming Device / Rapoo VT6 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT6 MAX | 有线 | 24AE:4652 | Rapoo Gaming Device / Rapoo VT6 MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S V2 | 有线 | 24AE:4653 | Rapoo Gaming Device / Rapoo VT9S V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S V2 | 有线 | 24AE:4659 | Rapoo Gaming Device / Rapoo VT7S V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT4 V2 | 有线 | 24AE:465B | Rapoo Gaming Device / Rapoo VT4 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2S V2 | 有线 | 24AE:465D | Rapoo Gaming Device / Rapoo VT2S V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 V2 | 有线 | 24AE:4660 | Rapoo Gaming Device / Rapoo VT7 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 V2 | 有线 | 24AE:4662 | Rapoo Gaming Device / Rapoo VT3 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S V2 | 有线 | 24AE:4664 | Rapoo Gaming Device / Rapoo VT3S V2 | FF00:0002 19/19/0 MI1 | B 自动监听 | rapoo-vt |
| Rapoo VT9 V2 | 有线 | 24AE:4666 | Rapoo Gaming Device / Rapoo VT9 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 V2 | 有线 | 24AE:4668 | Rapoo Gaming Device / Rapoo VT2 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT1S V2 | 有线 | 24AE:466A | Rapoo Gaming Device / Rapoo VT1S V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT8 V2 | 有线 | 24AE:466C | Rapoo Gaming Device / Rapoo VT8 V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 MAX MASTER V2 | 有线 | 24AE:466D | Rapoo Gaming Device / Rapoo VT3 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S MAX MASTER V2 | 有线 | 24AE:466E | Rapoo Gaming Device / Rapoo VT3S MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 MAX MASTER V2 | 有线 | 24AE:4670 | Rapoo Gaming Device / Rapoo VT7 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S MAX MASTER V2 | 有线 | 24AE:4671 | Rapoo Gaming Device / Rapoo VT7S MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 MAX MASTER V2 | 有线 | 24AE:4673 | Rapoo Gaming Device / Rapoo VT9 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S MAX MASTER V2 | 有线 | 24AE:4674 | Rapoo Gaming Device / Rapoo VT9S MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 MAX MASTER V2 | 有线 | 24AE:4675 | Rapoo Gaming Device / Rapoo VT2 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2S MAX MASTER V2 | 有线 | 24AE:4676 | Rapoo Gaming Device / Rapoo VT2S MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT4 MAX MASTER V2 | 有线 | 24AE:4677 | Rapoo Gaming Device / Rapoo VT4 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT8 MAX MASTER V2 | 有线 | 24AE:4678 | Rapoo Gaming Device / Rapoo VT8 MAX MASTER V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT0 Air MAX | 有线 | 24AE:46A1 | Rapoo Gaming Device / Rapoo VT0 Air MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S Air Max | 有线 | 24AE:46A2 | Rapoo Gaming Device / Rapoo VT3S Air Max | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2K MAX | 有线 | 24AE:46A4 | Rapoo Gaming Device / Rapoo VT2K MAX | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 PRO V2 | 有线 | 24AE:46A5 | Rapoo Gaming Device / Rapoo VT3 PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S PRO V2 | 有线 | 24AE:46A6 | Rapoo Gaming Device / Rapoo VT3S PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 PRO V2 | 有线 | 24AE:46A7 | Rapoo Gaming Device / Rapoo VT7 PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S PRO V2 | 有线 | 24AE:46A8 | Rapoo Gaming Device / Rapoo VT7S PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 PRO V2 | 有线 | 24AE:46A9 | Rapoo Gaming Device / Rapoo VT9 PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S PRO V2 | 有线 | 24AE:46AA | Rapoo Gaming Device / Rapoo VT9S PRO V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S MAX V2 | 有线 | 24AE:4B01 | Rapoo Gaming Device / Rapoo VT9S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S MAX V2 | 有线 | 24AE:4B02 | Rapoo Gaming Device / Rapoo VT7S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT4 MAX V2 | 有线 | 24AE:4B03 | Rapoo Gaming Device / Rapoo VT4 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2S MAX V2 | 有线 | 24AE:4B04 | Rapoo Gaming Device / Rapoo VT2S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 MAX V2 | 有线 | 24AE:4B05 | Rapoo Gaming Device / Rapoo VT7 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 MAX V2 | 有线 | 24AE:4B06 | Rapoo Gaming Device / Rapoo VT3 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S MAX V2 | 有线 | 24AE:4B07 | Rapoo Gaming Device / Rapoo VT3S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 MAX V2 | 有线 | 24AE:4B08 | Rapoo Gaming Device / Rapoo VT9 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 MAX V2 | 有线 | 24AE:4B09 | Rapoo Gaming Device / Rapoo VT2 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT1S MAX V2 | 有线 | 24AE:4B0A | Rapoo Gaming Device / Rapoo VT1S MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT8 MAX V2 | 有线 | 24AE:4B0B | Rapoo Gaming Device / Rapoo VT8 MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3 Air MAX V2 | 有线 | 24AE:4B0C | Rapoo Gaming Device / Rapoo VT3 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT3S Air MAX V2 | 有线 | 24AE:4B0D | Rapoo Gaming Device / Rapoo VT3S Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7 Air MAX V2 | 有线 | 24AE:4B0E | Rapoo Gaming Device / Rapoo VT7 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT7S Air MAX V2 | 有线 | 24AE:4B0F | Rapoo Gaming Device / Rapoo VT7S Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9 Air MAX V2 | 有线 | 24AE:4B10 | Rapoo Gaming Device / Rapoo VT9 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT9S Air MAX V2 | 有线 | 24AE:4B11 | Rapoo Gaming Device / Rapoo VT9S Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 Air MAX V2 | 有线 | 24AE:4B12 | Rapoo Gaming Device / Rapoo VT2 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2S Air MAX V2 | 有线 | 24AE:4B13 | Rapoo Gaming Device / Rapoo VT2S Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT4 Air MAX V2 | 有线 | 24AE:4B14 | Rapoo Gaming Device / Rapoo VT4 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT8 Air MAX V2 | 有线 | 24AE:4B15 | Rapoo Gaming Device / Rapoo VT8 Air MAX V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |
| Rapoo VT2 RT V2 | 有线 | 24AE:4B20 | Rapoo Gaming Device / Rapoo VT2 RT V2 | FF00:0002 19/＊/＊ MI＊ | B 自动监听 | rapoo-vt |

## RazerAudio（6）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Razer BlackShark V2 HyperSpeed | 2.4G | 1532:0565 | Razer BlackShark V2 HS 2.4 | FF14:0001 64/64/9 MI3 + FF13:0001 62/62/0 MI3 | C 需确认 | [#1891](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1891) |
| Razer Kraken V4 | 2.4G | 1532:056C | Razer Kraken V4 / Razer Kraken V4 - Chat | FF14:0001 64/64/9 MI5 + FF13:0001 62/62/0 MI5 | C 需确认 | [#472](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/472) |
| Razer BlackShark V2 HyperSpeed | 有线 | 1532:056E | Razer BlackShark V2 HS USB | FF14:0001 64/64/9 MI3 OUT 02 → IN 02 + FF13:0001 62/62/0 MI3 · 自动仅查电量，USB 直连 | B 自动查询 | [#3901](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3901) |
| Razer Barracuda X Chroma | 2.4G | 1532:0574 | Razer Barracuda X Chroma | FF14:0001 64/64/9 MI3 + FF13:0001 62/62/0 MI3 | C 需确认 | [#405](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/405) |
| Razer BlackShark V3 | 2.4G | 1532:057A | BlackShark V3 HID | FF14:0001 64/64/0 MI5 + FF13:0001 62/62/0 MI5 · 自动只监听 | B 自动监听 | [#1150](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1150) |
| Razer BlackShark V3 PS | 2.4G | 1532:101E | BlackShark V3 PS HID | FF14:0001 64/64/0 MI5 + FF13:0001 62/62/0 MI5 | C 需确认 | [#2795](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2795) |

## RazerFeature（58）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Razer Lancehead Wireless | 2.4G | 1532:006F | Razer Lancehead Wireless / Lancehead Wireless / Razer Lancehead Wireless Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Lancehead Wireless | 有线 | 1532:0070 | Razer Lancehead Wireless / Lancehead Wireless | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Mamba Wireless | 2.4G | 1532:0072 | Razer Mamba Wireless / Mamba Wireless / Razer Mamba Wireless Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Mamba Wireless | 有线 | 1532:0073 | Razer Mamba Wireless / Mamba Wireless | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Pro Click | 2.4G | 1532:0077 | Razer Pro Click / Pro Click / Razer Pro Click Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Viper Ultimate | 有线 | 1532:007A | Razer Viper Ultimate / Viper Ultimate | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Viper Ultimate | 2.4G | 1532:007B | Razer Viper Ultimate / Viper Ultimate / Razer Viper Ultimate Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer DeathAdder V2 Pro | 有线 | 1532:007C | Razer DeathAdder V2 Pro / DeathAdder V2 Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer DeathAdder V2 Pro | 2.4G | 1532:007D | Razer DeathAdder V2 Pro / DeathAdder V2 Pro / Razer DeathAdder V2 Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Pro Click | 有线 | 1532:0080 | Razer Pro Click / Pro Click | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Basilisk X HyperSpeed | 2.4G | 1532:0083 | Razer Basilisk X HyperSpeed / Basilisk X HyperSpeed / Razer Basilisk X HyperSpeed Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Basilisk Ultimate | 有线 | 1532:0086 | Razer Basilisk Ultimate / Basilisk Ultimate | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Basilisk Ultimate | 2.4G | 1532:0088 | Razer Basilisk Ultimate / Basilisk Ultimate / Razer Basilisk Ultimate Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Naga Pro | 有线 | 1532:008F | Razer Naga Pro / Naga Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Naga Pro | 2.4G | 1532:0090 | Razer Naga Pro / Naga Pro / Razer Naga Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Orochi V2 | 2.4G | 1532:0094 | Razer Orochi V2 / Orochi V2 / Razer Orochi V2 Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Pro Click Mini | 2.4G | 1532:009A | Razer Pro Click Mini / Pro Click Mini / Razer Pro Click Mini Dongle / ProClickM | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer DeathAdder V2 X HyperSpeed | 2.4G | 1532:009C | Razer DeathAdder V2 X HyperSpeed / DeathAdder V2 X HyperSpeed / Razer DeathAdder V2 X HyperSpeed Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Viper Mini SE | 有线 | 1532:009E | Razer Viper Mini SE / Viper Mini SE | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Viper Mini SE | 2.4G | 1532:009F | Razer Viper Mini SE / Viper Mini SE / Razer Viper Mini SE Dongle / Razer Viper Mini Signature Edition | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Viper V2 Pro | 有线 | 1532:00A5 | Razer Viper V2 Pro / Viper V2 Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Viper V2 Pro | 2.4G | 1532:00A6 | Razer Viper V2 Pro / Viper V2 Pro / Razer Viper V2 Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Naga V2 Pro | 有线 | 1532:00A7 | Razer Naga V2 Pro / Naga V2 Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Naga V2 Pro | 2.4G | 1532:00A8 | Razer Naga V2 Pro / Naga V2 Pro / Razer Naga V2 Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Basilisk V3 Pro | 有线 | 1532:00AA | Razer Basilisk V3 Pro / Basilisk V3 Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Basilisk V3 Pro | 2.4G | 1532:00AB | Razer Basilisk V3 Pro / Basilisk V3 Pro / Razer Basilisk V3 Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Cobra Pro | 有线 | 1532:00AF | Razer Cobra Pro / Cobra Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Cobra Pro | 2.4G | 1532:00B0 | Razer Cobra Pro / Cobra Pro / Razer Cobra Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Naga V2 HyperSpeed | 2.4G | 1532:00B4 | Razer Naga V2 HyperSpeed / Naga V2 HyperSpeed / Razer Naga V2 HyperSpeed Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer DeathAdder V3 Pro | 有线 | 1532:00B6 | Razer DeathAdder V3 Pro / DeathAdder V3 Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer DeathAdder V3 Pro | 2.4G | 1532:00B7 | Razer DeathAdder V3 Pro / DeathAdder V3 Pro / Razer DeathAdder V3 Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Viper V3 HyperSpeed | 2.4G | 1532:00B8 | Razer Viper V3 HyperSpeed / Viper V3 HyperSpeed / Razer Viper V3 HyperSpeed Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Basilisk V3 X HyperSpeed | 2.4G | 1532:00B9 | Razer Basilisk V3 X HyperSpeed / Basilisk V3 X HyperSpeed / Razer Basilisk V3 X HyperSpeed Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer DeathAdder V4 Pro | 有线 | 1532:00BE | Razer DeathAdder V4 Pro / DeathAdder V4 Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer DeathAdder V4 Pro | 2.4G | 1532:00BF | Razer DeathAdder V4 Pro / DeathAdder V4 Pro / Razer DeathAdder V4 Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Viper V3 Pro | 有线 | 1532:00C0 | Razer Viper V3 Pro / Viper V3 Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Viper V3 Pro | 2.4G | 1532:00C1 | Razer Viper V3 Pro / Viper V3 Pro / Razer Viper V3 Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer DeathAdder V3 Pro | 有线 | 1532:00C2 | Razer DeathAdder V3 Pro / DeathAdder V3 Pro | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer DeathAdder V3 Pro | 2.4G | 1532:00C3 | Razer DeathAdder V3 Pro / DeathAdder V3 Pro / Razer DeathAdder V3 Pro Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer DeathAdder V3 HyperSpeed | 有线 | 1532:00C4 | Razer DeathAdder V3 HyperSpeed / DeathAdder V3 HyperSpeed | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer DeathAdder V3 HyperSpeed | 2.4G | 1532:00C5 | Razer DeathAdder V3 HyperSpeed / DeathAdder V3 HyperSpeed / Razer DeathAdder V3 HyperSpeed Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Pro Click V2 Vertical | 有线 | 1532:00C7 | Razer Pro Click V2 Vertical / Pro Click V2 Vertical / Razer Pro Click V2 Vertical Edition | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Pro Click V2 Vertical | 2.4G | 1532:00C8 | Razer Pro Click V2 Vertical / Pro Click V2 Vertical / Razer Pro Click V2 Vertical Dongle / Razer Pro Click V2 Vertical Edition | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Basilisk V3 Pro 35K | 有线 | 1532:00CC | Razer Basilisk V3 Pro 35K / Basilisk V3 Pro 35K | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Basilisk V3 Pro 35K | 2.4G | 1532:00CD | Razer Basilisk V3 Pro 35K / Basilisk V3 Pro 35K / Razer Basilisk V3 Pro 35K Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Pro Click V2 | 有线 | 1532:00D0 | Razer Pro Click V2 / Pro Click V2 | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Pro Click V2 | 2.4G | 1532:00D1 | Razer Pro Click V2 / Pro Click V2 / Razer Pro Click V2 Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Basilisk Mobile | 有线 | 1532:00D3 | Razer Basilisk Mobile / Basilisk Mobile | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Basilisk Mobile | 2.4G | 1532:00D4 | Razer Basilisk Mobile / Basilisk Mobile / Razer Basilisk Mobile Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Basilisk V3 Pro 35K Phantom Green | 有线 | 1532:00D6 | Razer Basilisk V3 Pro 35K Phantom Green / Basilisk V3 Pro 35K Phantom Green / Razer Basilisk V3 Pro 35K | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Basilisk V3 Pro 35K Phantom Green | 2.4G | 1532:00D7 | Razer Basilisk V3 Pro 35K Phantom Green / Basilisk V3 Pro 35K Phantom Green / Razer Basilisk V3 Pro 35K Phantom Green Dongle / Razer Basilisk V3 Pro 35K | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Cobra HyperSpeed | 有线 | 1532:00DA | Razer Cobra HyperSpeed / Cobra HyperSpeed | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Cobra HyperSpeed | 2.4G | 1532:00DB | Razer Cobra HyperSpeed / Cobra HyperSpeed / Razer Cobra HyperSpeed Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Viper V3 Pro SE | 有线 | 1532:00DE | Razer Viper V3 Pro SE / Viper V3 Pro SE | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Viper V3 Pro SE | 2.4G | 1532:00DF | Razer Viper V3 Pro SE / Viper V3 Pro SE / Razer Viper V3 Pro SE Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Orochi V2 | 2.4G | 1532:00E0 | Razer Orochi V2 / Orochi V2 / Razer Orochi V2 Dongle | 0001:0002 ＊/0/91 MI0 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |
| Razer Viper V4 Pro | 有线 | 1532:00E5 | Razer Viper V4 Pro / Viper V4 Pro | 000C:0001 0/0/91 MI3 · Feature 00 · 自动仅查电量 | B 自动查询 | razer-feature |
| Razer Viper V4 Pro | 2.4G | 1532:00E6 | Razer Viper V4 Pro / Viper V4 Pro / Razer Viper V4 Pro Dongle | 000C:0001 0/0/91 MI3 · Feature 00 · 自动仅查电量 · 仅活动后查询 | B 自动查询 | razer-feature |

## Retro87（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| 8BitDo Retro 87 X | 有线 | 2DC8:2028 | 8BitDo Retro 87 Keyboard X | FFA0:0001 64/64/0 MI2 OUT 81 → IN 02 + 0001:0006 9/2/0 MI1 | B 自动查询 | [#1236](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1236) |
| 8BitDo Retro 87 X | 2.4G | 2DC8:202E | 8BitDo Retro 87 Adapter X | FFA0:0001 64/64/0 MI2 OUT 81 → IN 02 + 0001:0006 9/2/0 MI1 | C 需确认 | [#763](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/763) |

## RkMouse（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| RK MG6 Pro | 有线 | 2E3C:00A5 | 同协议匹配 | FF00:0001 65/65/0 MI＊ OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| RK MG6 Pro | 2.4G | 2E3C:00A6 | 同协议匹配 | FF00:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| RK MG6 Pro | 有线 | 2E3C:00E5 | 同协议匹配 | FF00:0001 65/65/0 MI＊ OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| RK MG6 Pro | 2.4G | 2E3C:00E6 | 同协议匹配 | FF00:0001 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## RogAudio（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ROG Cetra SpeedNova | 2.4G | 0B05:1AD3 | ROG CETRA TRUE WIRELESS SPEEDNOVA | FF00:0001 64/64/0 MI3 OUT CC → IN CC + FF13:0001 62/62/0 MI3 | C 需确认 | [#1023](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1023) |
| ROG Delta II | 2.4G | 0B05:1AFA | ROG DELTA II (2.4GHz) | FF00:0001 64/64/0 MI3 OUT CC → IN CC + FF13:0001 62/62/0 MI3 | C 需确认 | [#1028](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1028) |
| ROG Pelta | 2.4G | 0B05:1B84 | ROG PELTA (2.4GHz) | FF00:0001 64/64/0 MI3 OUT CC → IN CC + FF07:0212 63/61/63 MI3 | C 需确认 | [#95](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/95) |
| ROG Cetra Open Wireless | 2.4G | 0B05:1CAC | ROG CETRA OPEN WIRELESS | FF00:0001 64/64/0 MI3 OUT CC → IN CC + FF13:0001 62/62/0 MI3 | C 需确认 | [#486](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/486) |

## RogDirect（51）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ROG Gladius II Wireless | 2.4G | 0B05:18A0 | ROG Gladius II Wireless | FF01:0001 65/65/0 MI2 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Strix Carry | 2.4G | 0B05:18B4 | ROG Strix Carry | FF01:0001 65/65/0 MI1 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Chakram | 有线 | 0B05:18E3 | ROG Chakram | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Chakram | 2.4G | 0B05:18E5 | ROG Chakram | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Pugio II | 有线 | 0B05:1906 | ROG Pugio II | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Pugio II | 2.4G | 0B05:1908 | ROG Pugio II | FF01:0001 65/65/0 MI0 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Falchion | 有线 | 0B05:193C | ROG Falchion | FF00:0001 65/65/0 MI1 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Falchion | 2.4G | 0B05:193E | ROG Falchion | FF00:0001 65/65/0 MI1 · 报告 ID 00 | C 需确认 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Strix Impact II Wireless | 有线 | 0B05:1947 | ROG Strix Impact II Wireless | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Strix Impact II Wireless | 2.4G | 0B05:1949 | ROG Strix Impact II Wireless | FF01:0001 65/65/0 MI0 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [#1563](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1563) |
| ROG Keris Wireless | 有线 | 0B05:195E | ROG Keris Wireless | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Keris Wireless | 2.4G | 0B05:1960 | ROG Keris Wireless | FF01:0001 65/65/0 MI0 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Spatha X | 有线 | 0B05:1977 | ROG Spatha X | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Spatha X | 2.4G | 0B05:1979 | ROG Spatha X | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Gladius III Wireless | 有线 | 0B05:197D | ROG Gladius III Wireless | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Gladius III Wireless | 2.4G | 0B05:197F | ROG Gladius III Wireless | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| TUF Gaming M4 Wireless | 2.4G | 0B05:19F4 | TUF Gaming M4 Wireless | FF01:0001 65/65/0 MI0 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [#2151](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2151) |
| ROG Chakram X | 有线 | 0B05:1A18 | ROG Chakram X | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Chakram X | 2.4G | 0B05:1A1A | ROG Chakram X | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ASUS MD200 | 2.4G | 0B05:1A24 | ASUS MOUSE MD200 | FF01:0001 65/65/0 MI2 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [#1223](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1223) |
| ROG Keris Wireless EVA Edition | 有线 | 0B05:1A57 | ROG Keris Wireless EVA Edition | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Keris Wireless EVA Edition | 2.4G | 0B05:1A59 | ROG Keris Wireless EVA Edition | FF01:0001 65/65/0 MI0 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Keris Wireless AimPoint | 有线 | 0B05:1A66 | ROG Keris Wireless AimPoint | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Keris Wireless AimPoint | 2.4G | 0B05:1A68 | ROG Keris Wireless AimPoint | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Gladius III Wireless AimPoint | 有线 | 0B05:1A70 | ROG Gladius III Wireless AimPoint | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Gladius III Wireless AimPoint | 2.4G | 0B05:1A72 | ROG Gladius III Wireless AimPoint | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Azoth | 有线 | 0B05:1A83 | ROG Azoth | FF00:0001 65/65/0 MI1 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Azoth | 2.4G | 0B05:1A85 | ROG Azoth | FF00:0001 65/65/0 MI1 · 报告 ID 00 | C 需确认 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ASUS TX Gaming Mouse | 2.4G | 0B05:1A8D | ASUS TX Gaming Mouse | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Harpe Ace Aim Lab Edition | 有线 | 0B05:1A92 | ROG Harpe Ace Aim Lab Edition | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Harpe Ace Aim Lab Edition | 2.4G | 0B05:1A94 | ROG Harpe Ace Aim Lab Edition | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Strix Scope II 96 Wireless | 有线 | 0B05:1AAE | ROG Strix Scope II 96 Wireless | FF00:0001 65/65/0 MI1 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ASUS TX Gaming Mini | 有线 | 0B05:1AF3 | ASUS TX Gaming Mini | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ASUS TX Gaming Mini | 2.4G | 0B05:1AF5 | ASUS TX Gaming Mini | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Falchion RX Low Profile | 有线 | 0B05:1B04 | ROG Falchion RX Low Profile | FF00:0001 65/65/0 MI1 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Gladius III Wireless AimPoint EVA-02 Edition | 有线 | 0B05:1B0A | ROG Gladius III Wireless AimPoint EVA-02 Edition | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Gladius III Wireless AimPoint EVA-02 Edition | 2.4G | 0B05:1B0C | ROG Gladius III Wireless AimPoint EVA-02 Edition | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Keris II Ace | 有线 | 0B05:1B16 | ROG Keris II Ace | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Azoth Extreme | 有线 | 0B05:1B3F | ROG Azoth Extreme | FF00:0001 65/65/0 MI1 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Harpe Ace Mini | 有线 | 0B05:1B63 | ROG Harpe Ace Mini | FF01:0001 64/64/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Harpe Ace Extreme | 有线 | 0B05:1B67 | ROG Harpe Ace Extreme | FF01:0001 65/65/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Strix Scope II 96 RX Wireless | 有线 | 0B05:1B78 | ROG Strix Scope II 96 RX Wireless | FF00:0001 65/65/0 MI1 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Keris II Origin | 有线 | 0B05:1C0C | ROG Keris II Origin | FF01:0001 64/64/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Azoth X | 有线 | 0B05:1C24 | ROG Azoth X | FF00:0001 65/65/0 MI1 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Azoth X | 2.4G | 0B05:1C25 | ROG Azoth X | FF00:0001 65/65/0 MI1 · 报告 ID 00 | C 需确认 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| TUF Gaming Mini Miku Edition | 2.4G | 0B05:1C57 | TUF GAMING MINI WL MOUSE MIKU / ASUS TUF GAMING Mini Wireless Mouse Hatsune Miku Edition | FF01:0001 65/65/0 MI0 · 报告 ID 00 · 仅活动后查询 | B 自动查询 | [#594](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/594) |
| ROG Harpe II Ace | 有线 | 0B05:1C69 | ROG Harpe II Ace | FF01:0001 64/64/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ASUS ProArt Mouse MD301 | 2.4G | 0B05:1CD3 | ASUS ProArt Mouse MD301 | FF01:0001 65/65/0 MI3 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ASUS ProArt Mouse MD301 | 有线 | 0B05:1CD5 | ASUS ProArt Mouse MD301 | FF01:0001 65/65/0 MI3 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Azoth Extreme SE | 有线 | 0B05:1CEF | ROG Azoth Extreme SE | FF00:0001 65/65/0 MI1 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |
| ROG Keris II Origin KJP | 有线 | 0B05:1D4C | ROG Keris II Origin KJP | FF01:0001 64/64/0 MI0 · 报告 ID 00 | B 自动查询 | [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207) |

## RogReceiver（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| ROG Omni | 2.4G · 2 槽 | 0B05:1ACE | ROG OMNI RECEIVER | FF02:0001 64/64/0 MI2 · 报告 ID 01 + FF00:0001 64/64/0 MI2 · 报告 ID 02 + FF01:0001 64/64/0 MI2 · 报告 ID 03 | C 需确认 | [#1500](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1500) |
| ROG SpeedNova 8K | 2.4G · 2 槽 | 0B05:1AD0 | ROG SPEEDNOVA 8K RECEIVER | FF02:0001 64/64/0 MI2 · 报告 ID 01 + FF00:0001 64/64/0 MI2 · 报告 ID 02 + FF01:0001 64/64/0 MI2 · 报告 ID 03 | C 需确认 | [#140](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/140) |

## ScyroxCard（15）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| SCYROX 鼠标 | 有线 | 395A:0003 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 2.4G | 395A:0004 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 有线 | 395A:0005 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 有线 | 395A:0007 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 2.4G | 395A:0008 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 有线 | 395A:0009 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 2.4G | 395A:000A | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 有线 | 395A:000B | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 2.4G | 395A:000C | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 有线 | 395A:000D | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 2.4G | 395A:000E | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 有线 | 395A:000F | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 2.4G | 395A:0010 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 有线 | 395A:0011 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| SCYROX 鼠标 | 2.4G | 395A:0012 | 同协议匹配 | FF00:0002 64/64/0 MI＊ OUT 08 → IN 08 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## SemicoKeyboard（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Attack Shark X98 | 2.4G | 1A2C:8FFF | X98 ATTACK SHARK / ATTACK SHARK X98 | FF02:0002 65/65/0 MI0 + FF01:FF01 4/0/0 MI3 | C 需确认 | [#818](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/818) |

## SemicoKeys（4）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Semico 键盘 | 2.4G | 1A2C:8FF0 | 同协议匹配 | FF02:0002 65/65/0 MI0 OUT 00 → IN 00 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Semico 键盘 | 有线 | 1A2C:A034 | 同协议匹配 | FF02:0002 65/65/0 MI0 OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Semico 键盘 | 有线 | 1A2C:A036 | 同协议匹配 | FF02:0002 65/65/0 MI0 OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Semico 键盘 | 2.4G | 1A2C:A047 | 同协议匹配 | FF02:0002 65/65/0 MI0 OUT 00 → IN 00 · 键盘 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## SemicoMouse（2）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| MSI VERSA 300 Wireless | 2.4G | 0DB0:CBE2 | 同协议匹配 | FF02:0002 65/65/0 MI0 OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| Lenovo MK9 Pro | 2.4G | 17EF:61E7 | 同协议匹配 | FF02:0002 65/65/0 MI0 OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## SinoMouse（7）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Sinowealth 鼠标 | 2.4G | 145F:0320 | 同协议匹配 | FF00:0001 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Sinowealth 鼠标 | 2.4G | 17EF:6166 | 同协议匹配 | FF00:0001 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Sinowealth 鼠标 | 2.4G | 17EF:617E | 同协议匹配 | FF00:0001 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Sinowealth 鼠标 | 2.4G | 17EF:618B | 同协议匹配 | FF00:0001 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Sinowealth 鼠标 | 2.4G | 258A:002E | 同协议匹配 | FF00:0001 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Sinowealth 鼠标 | 2.4G | 258A:002F | 同协议匹配 | FF00:0001 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Sinowealth 鼠标 | 2.4G | 258A:009A | 同协议匹配 | FF00:0001 0/0/8 MI1 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## Slipstream（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| CORSAIR HARPOON RGB Wireless | 2.4G | 1B1C:1B65 | CORSAIR HARPOON RGB WIRELESS Gaming Dongle | FF42:0001 65/65/0 MI1 · 报告 ID 00 + FF42:0002 65/0/0 MI2 | C 需确认 | [#1692](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1692) |
| CORSAIR K65 PLUS Wireless | 2.4G | 1B1C:2B07 | K65 PLUS Wireless Receiver / CORSAIR K65 PLUS Wireless Receiver | FF42:0001 65/65/0 MI1 · 报告 ID 00 + FF42:0002 65/0/0 MI2 | C 需确认 | [#668](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/668) |
| CORSAIR K65 PLUS Wireless | 有线 | 1B1C:2B11 | CORSAIR K65 PLUS WIRELESS Keyboard | FF42:0001 65/65/0 MI1 · 报告 ID 00 + FF42:0002 65/0/0 MI2 | C 需确认 | [#3920](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3920) |

## SonixInfo（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| EWEADN X87 | 2.4G | 0C45:FEFE | EWEADN X87 / EWEADN X87 Dongle | FF60:0061 33/33/0 MI3（允许并存 65 字节） | C 需确认 | x87 |

## SonixLevel（5）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| AULA F108 Pro | 2.4G | 05AC:024F | F108Pro Dongle | FF60:0061 33/33/0 MI3 OUT 00 → IN 00 | C 需确认 | [VigilWatt](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/ganss.md) |
| GANSS GS3075T | 2.4G | 05AC:024F | GS3075T 2.4G | FF60:0061 33/33/0 MI3 OUT 00 → IN 00 + FF59:0061 65/65/0 MI4 | C 需确认 | [#4963](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4963) |
| GANSS GS3104T-Pro | 2.4G | 05AC:024F | GS3104T-PRO 2.4G | FF60:0061 33/33/0 MI3 OUT 00 → IN 00 + FF59:0061 65/65/0 MI4 | C 需确认 | [#5124](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5124) |
| 无线键盘 · SONiX | 2.4G | 0C45:FDFD | 2.4G Dongle | FF60:0061 33/33/0 MI3（允许并存 65 字节） + FF60:0061 65/65/0 MI4（允许并存 33 字节） | C 需确认 | [#4946](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4946) |
| 无线键盘 · SONiX | 2.4G | 0C45:FEFE | 2.4G Dongle | FF60:0061 33/33/0 MI3（允许并存 65 字节） + FF60:0061 65/65/0 MI4（允许并存 33 字节） | C 需确认 | [#4526](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4526) |

## SonixPage（3）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| AJAZZ AK820 MAX | 2.4G | 0C45:FEFC | AJAZZ AK820MAX / AJAZZ AK820MAX ULTRA / AJAZZ AK820MAX U | FF80:0001 33/33/0 MI2 OUT 00 → IN 00 + FF70:0071 65/65/0 MI3 · 键盘 · 仅活动后查询 | B 自动查询 | [#3159](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3159) |
| AULA F87 Pro V2C | 2.4G | 0C45:FEFC | AULA F87ProV2C Dongle | FF80:0001 33/33/0 MI3 OUT 00 → IN 00 + FF70:0071 65/65/0 MI4 · 键盘 · 仅活动后查询 | B 自动查询 | [#1291](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1291) |
| AJAZZ AK820 MAX Plus | 2.4G | 0C45:FEFE · 0138 | AJAZZ AK820MAX | FF60:0061 33/33/0 MI3 OUT 00 → IN 00 + FF59:0061 65/65/0 MI4 | C 需确认 | [#2854](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2854) |

## SonixWide（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Weikav NUT75 | 2.4G | 0C45:FEF9 | NUT75 2.4G | FF60:0061 65/65/0 MI3 + FF70:0071 65/65/0 MI4 | C 需确认 | [#4878](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4878) |

## Telink（5）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Acer OMR404 | 2.4G | 248A:FF41 | 同协议匹配 | 008C:0001 33/33/1001 MI＊ Feature 51 · 21 字节 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| ARDOR GAMING Fury Plus | 2.4G | 248A:FF43 | 同协议匹配 | 008C:0001 33/33/1001 MI＊ Feature 51 · 21 字节 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| RAKK Kaptan | 2.4G | 248A:FF4B | 同协议匹配 | 008C:0001 33/33/1001 MI＊ Feature 51 · 21 字节 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| MACHENIKE L7 Mix | 2.4G | 248A:FF4C | 同协议匹配 | 008C:0001 33/33/1001 MI1 Feature 51 · 21 字节 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| MACHENIKE L7 Mix | 有线 | 248A:FF4E | 同协议匹配 | 008C:0001 33/33/1001 MI2 Feature 51 · 21 字节 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## VaxeePower（20）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| VAXEE 1K / 4K / 8K | 2.4G | 3057:0005 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE 1K / 4K / 8K | 2.4G | 3057:1001 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE 1K / 4K / 8K | 2.4G | 3057:1002 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE XE / AX / XE-S-L / XE V2 | 有线 | 3057:1003 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE NP-01 / NP-01S 系列 | 有线 | 3057:1004 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE XE / AX / XE-S-L / XE V2 | 有线 | 3057:1005 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE NP-01 / NP-01S 系列 | 有线 | 3057:1006 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE XE / AX / XE-S-L / XE V2 | 有线 | 3057:1008 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE x Ninjutso Sora | 有线 | 3057:1009 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE E1 | 有线 | 3057:1010 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE NP-01 / NP-01S 系列 | 有线 | 3057:1011 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE XE / AX / XE-S-L / XE V2 | 有线 | 3057:1012 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE NP-01 / NP-01S 系列 | 有线 | 3057:1013 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE NP-01 / NP-01S 系列 | 有线 | 3057:1014 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE NP-01 / NP-01S 系列 | 有线 | 3057:1015 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE 1K / 4K / 8K | 2.4G | 3057:2001 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| VAXEE 1K / 4K / 8K | 2.4G | 3057:2002 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Pulsar eS 接收器 | 2.4G | 3710:5602 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ · 仅活动后查询 | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar eS Xlite / X2 | 有线 | 3710:9604 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |
| Pulsar eS Xlite / X2 | 有线 | 3710:9605 | 同协议匹配 | FF05:0001 ＊/＊/64 MI＊ | B 自动查询 | [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers) |

## VgnBoard（14）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| VGN N75 PRO | 有线 | 320F:5055 | VGN N75 PRO | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 必须同时匹配键盘接口 | B 自动查询 | vgn-1a |
| VGN S99 | 有线 | 320F:5055 | VGN S99 | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 必须同时匹配键盘接口 | B 自动查询 | vgn-1a |
| VGN V98 PRO | 有线 | 320F:5055 | VGN V98pro / VGN V98 PRO | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 自动仅限 VGN V98pro，带空格的旧名称需确认 | B 自动查询 | vgn-1a |
| VGN V98pro V2 | 有线 | 320F:5055 | VGN V98pro V2 | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 必须同时匹配键盘接口 | B 自动查询 | vgn-1a |
| VGN VXE75 | 有线 | 320F:5055 | VGN VXE75 | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 必须同时匹配键盘接口 | B 自动查询 | vgn-1a |
| VGN VXE75 V2 | 有线 | 320F:5055 | VGN VXE75 V2 | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 必须同时匹配键盘接口 | B 自动查询 | vgn-1a |
| VXE V87 | 有线 | 320F:5055 | VXE V87 / VXE V87 RGB | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 必须同时匹配键盘接口 | B 自动查询 | vgn-1a |
| VGN N75 PRO | 2.4G | 320F:5088 | VGN N75 PRO 2.4G Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | vgn-1a |
| VGN S99 | 2.4G | 320F:5088 | VGN S99 2.4G Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | vgn-1a |
| VGN V98 PRO | 2.4G | 320F:5088 | VGN V98 PRO 2.4G Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | vgn-1a |
| VGN V98pro V2 | 2.4G | 320F:5088 | VGN V98pro V2 2.4G Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | vgn-1a |
| VGN VXE75 | 2.4G | 320F:5088 | VGN VXE75 2.4G Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | vgn-1a |
| VGN VXE75 V2 | 2.4G | 320F:5088 | VGN VXE75 V2 2.4G Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | vgn-1a |
| VXE V87 | 2.4G | 320F:5088 | VXE V87 2.4G Dongle | FF1C:0092 64/64/0 MI1 OUT 04 → IN 04 · 键盘 · 仅活动后查询 | B 自动查询 | vgn-1a |

## VgnKc2（5）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Dragonfly F1 V5 Turbo+ | 有线 | 391D:1026 | Dragonfly F1 V5 Turbo+ | FFC1:0001 64/64/0 MI1 OUT B3 → IN B4 · 两个方向均须独占报告号 | B 自动查询 | [VigilWatt VGN](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/vgn.md) |
| Dragonfly 3 Turbo | 2.4G | 391D:1A20 | Dragonfly 3 Turbo | FFC1:0001 64/64/0 MI1 OUT B3 → IN B4 + 008C:0001 33/33/0 MI2 | C 需确认 | [#1264](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1264) |
| Dragonfly 3 Turbo+ | 2.4G | 391D:1A21 | Dragonfly 3 Turbo+ | FFC1:0001 64/64/0 MI1 OUT B3 → IN B4 + 008C:0001 33/33/0 MI2 | C 需确认 | [#2222](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2222) |
| Dragonfly F1 V5 Turbo | 2.4G | 391D:1A22 | Dragonfly F1 V5 Turbo | FFC1:0001 64/64/0 MI1 OUT B3 → IN B4 + 008C:0001 33/33/0 MI2 | C 需确认 | [#3735](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3735) |
| Dragonfly F1 V5 Turbo+ | 2.4G | 391D:1A23 | Dragonfly F1 V5 Turbo+ | FFC1:0001 64/64/0 MI1 OUT B3 → IN B4 + 008C:0001 33/33/0 MI2 | C 需确认 | [#1082](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1082) |

## XiberiaRadio（12）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| XIBERIA DM01 Max | 2.4G | 36F9:C004 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA WG600S | 2.4G | 36F9:C006 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA WG800 | 2.4G | 36F9:C007 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA K03S | 2.4G | 36F9:C009 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA K03S | 2.4G | 36F9:C010 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA WG550 | 2.4G | 36F9:D009 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA T10 | 2.4G | 36F9:F001 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA K06S | 2.4G | 36F9:F002 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA T7 | 2.4G | 36F9:F008 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| CROCIRIS T7 GT | 2.4G | 36F9:F009 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA K03S | 2.4G | 36F9:F016 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| XIBERIA K03S V2 Pro | 2.4G | 36F9:F027 | 同协议匹配 | FF90:0001 64/64/0 MI＊ · 报告 ID 55 | C 需确认 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## YjxKeyboard（1）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| Firewing K81 | 2.4G | A8A6:3353 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 键盘 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |

## YjxMouse（9）

| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |
| --- | --- | --- | --- | --- | --- | --- |
| YJX 鼠标 | 2.4G | 04E8:7021 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| YJX 鼠标 | 2.4G | 1209:3A88 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| YJX 鼠标 | 2.4G | 1209:5A87 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| YJX 鼠标 | 2.4G | 25AA:2010 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| Philips Evnia 鼠标 | 2.4G | 25AA:2012 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| YJX 鼠标 | 有线 | 3837:418C | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| YJX 鼠标 | 2.4G | 3837:4245 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |
| AJAZZ YJX 鼠标 | 2.4G | A8A4:2266 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers) |
| YJX 鼠标 | 2.4G | A8A8:3355 | 同协议匹配 | FF01:0010 65/65/0 MI＊ OUT 00 → IN 00 · 仅活动后查询 | B 自动查询 | [Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers) |

## NuPhy U1 接收器 · 只识别连接

D 级。19F5:2620 由多个键盘共用。以下名称可用于手动绑定，不代表键盘在线，不能查询电量，也不计入上方规则总数。
新增条目要求完整匹配六个接口集合。原 Node 75 LP 保留按名称和设备编号识别的行为。

| 产品名称 | 显示名称 | 接口记录 |
| --- | --- | --- |
| Node 75 LP Dongle | NuPhy Node 75 LP | [#5221](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5221) |
| Node 75 LP ISO Dongle | NuPhy Node 75 LP ISO | [#3627](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3627) |
| Node 75 HP Dongle | NuPhy Node 75 HP | [#4591](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4591) |
| Node 75 HP JIS Dongle | NuPhy Node 75 HP JIS | [#3688](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3688) |
| Node 100 LP Dongle | NuPhy Node 100 LP | [#4744](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4744) |
| NuPhy Node 100 LP Dongle | NuPhy Node 100 LP | [#5137](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5137) |
| Node 100 HP Dongle | NuPhy Node 100 HP | [#4952](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4952) |
| Air65 V3 Dongle | NuPhy Air65 V3 | [#5158](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5158) |
| Air75 V3 Dongle | NuPhy Air75 V3 | [#5042](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5042) |
| Air75 V3 JIS Dongle | NuPhy Air75 V3 JIS | [#4685](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4685) |
| Air100 V3 Dongle | NuPhy Air100 V3 | [#5328](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5328) |
| Kick75 IO Dongle | NuPhy Kick75 IO | [#4433](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4433) |
| NuPhy Kick75 IO Dongle | NuPhy Kick75 IO | [#5331](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5331) |

## NuPhy 3247 接收器 · 只识别连接

D 级。19F5:3247 要求完整匹配产品名称和六个接口集合。只用于手动绑定，不读取任何报告。

| 产品名称 | 显示名称 | 接口记录 |
| --- | --- | --- |
| NuPhy Halo96 V2 Dongle | NuPhy Halo96 V2 | [#347](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/347) |
| NuPhy Halo75 V2 Dongle | NuPhy Halo75 V2 | [#1747](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1747) |
| NuPhy Gem80 Dongle | NuPhy Gem80 | [#1652](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1652) |
| NuPhy Air60 V2 Dongle | NuPhy Air60 V2 | [#3789](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3789) |
| NuPhy Air75 V2 Dongle | NuPhy Air75 V2 | [#2380](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2380) |
