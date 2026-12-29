# DriverCore 鼠标电量查询 · Beta 9

本轮增加 **176 个 VID/PID 组合**，包括 81 个有线接口、91 个 2.4G 接收器和 4 个星闪接收器。与 Beta 8 的 11 条精确匹配规则合计 187 条。这里统计的是可尝试查询的连接，不能据此推算型号数量、实机成功率或市场覆盖率。同一只鼠标可能对应多个编号，同一接收器也可能配对多种鼠标。

| VID | 有线 | 接收器 | 主要系列 |
| --- | ---: | ---: | --- |
| 37B0 | 26 | 23 | LAMZU Maya、Thorn、Inca、Atlantis、Aurora 等 |
| 373E | 6 | 5 | LAMZU、Vancer、Attack Shark、Unius、CRDRAKO |
| 36A7 | 11 | 11 | WLmouse Beast、Huan、Ying、Sword、Strider |
| 33E4 | 22 | 26 | G-Wolves HTX、HSK、HTS、HTR、Fenrir 等 |
| 258A | 11 | 12 | Glorious Model O、Model D、Series One、Series 2 |
| 3770 | 2 | 1 | Hitscan Hyperlight |
| 2023 | 2 | 6 | MCHOSE A5、AX5，Noir M2 Pro，Darmoshark 4K |
| 2022 | 1 | 2 | Thunderobot ML903 |
| 3973 | 0 | 4 | Thunderobot X7s Pro、X7s Ultra（星闪） |
| 3662 | 0 | 2 | Pwnage StormBreaker、Trinity CF |
| 3842 | 0 | 1 | EVGA X20 |
| 35AB | 0 | 2 | Higround 无线鼠标 |

## 匹配和读数

- 固件产品名可能变化。新增规则核对已知正常工作模式的 USB 编号、单鼠标、独立的状态接口和 65 字节 Feature 报告。状态接口通常为 FFFF:0000，星闪四项只认 FFA0:0002。产品名用于展示和排除升级模式，不能单独授权查询。没有指针活动时不向无线接收器自动发送查询。没有增加后台轮询或配对操作。
- 一条连接只发送一种状态请求。常用的 83 命令以目标 02 查询，373E 的 0032、0054、006A 有线接口改用 00。37B0:0054 是无线接收器，仍用 02。G-Wolves 中 40 个旧接口用 8F 命令，区分有线和接收器，另 8 个接口用 83。失败时不换命令、不轮询其他地址。
- 响应必须符合对应命令、长度、状态和取值范围。首代 MCHOSE A5 的五个编号允许结果长度字段为零，同时核对页号和命令。部分 WLmouse、Hitscan 和新版 G-Wolves 在完整回显命令时允许 A2 成功状态。其他路径拒绝 A2，尤其 Aurora 接收器上它可能表示不支持。
- 未连接、忙碌、无效或尚未就绪的应答不产生电量。部分接收器以零表示未配对或休眠，为避免误报，本路径暂不将零写入历史或转换为 1%。设备真耗尽时也可能暂时没有数字。

## 选取依据与边界

1. [BatteryHub Taskbar v3.1 的 DriverCore 清单](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/drivercore.rs#L19-L40) 列出 45 个 37B0 编号。本次纳入其中 44 个，0015 继续使用原有 Aurora 路径，另按公开清单加入 0034、0036、0038、0058、005A。0050 和 0052 按[原版 BatteryHub 的有线分类](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/lamzu.cpp#L44-L52)与 [OpenMouse 的 LAMZU 清单](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/src/lamzu/index.ts)处理。002E、0048、0054 等共享接收器仍需核对实际搭配的鼠标。
2. [Taskbar 的跨品牌列表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/known_receivers.rs) 中普通 DriverCore 的 11 项全部列入，35AB 型号名参考[原版列表](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/known_receivers.cpp#L225-L228)。4 个 DriverCoreNear 编号按星闪处理。3973:0210、0211 为 X7s Pro，0214、0215 为 X7s Ultra。仅当 FFA0:0002 没有输入和输出报告且 Feature 为 65 字节、报告 ID 为 00 时才查询。0212、0213 为 X7s Pro Max，继续走独立的 NearMouse 输入输出通道。
3. [BatteryTray 的多品牌协议说明](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/compx_page.rs)与 [OpenMouse 的 Glorious 清单](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/src/glorious-core2/index.ts)提供了地址特例及连接类型。结合 Taskbar 的 [Glorious](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/glorious.rs)、[Hitscan](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/hitscan.rs)、[MCHOSE](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/mchose_a5.rs)、[WLmouse](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/wlmouse.rs) 规则核对了差异。Hitscan 1136、1300 属于升级模式。WLmouse A887、A888 为另一种传输方式，A866、A867 的资料有分歧。上述编号均未加入本路径。
4. [G-Wolves 协议](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/gwolves.rs)与 [OpenMouse 的旧版格式](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/src/drivers/gwolves/xvi-hid.ts)支持按型号选择 83 或 8F。WARG 的 3854、4219 使用另一种接口，不能按此表查询。

已核对 Taskbar 与原版 BatteryHub 的 GPL-3.0、BatteryTray 的 MIT、OpenMouse 的 AGPL-3.0 许可。这里只参考 USB 编号、接口布局和报文等协议事实，在 PeriDock 内独立实现，未引入上游源码或运行时组件。

## 验证范围

离线回放测试 `DriverCoreFamilyTests` 覆盖新增编号的匹配、请求、响应、失效状态、错误接口和资源释放。合成数据只用于检查代码行为。仍需实机确认不同固件的接口编号、厂商程序并用、休眠唤醒、充电、耗电量以及 Windows 10 和 11 的实际表现。验证时请先退出其他设备管理软件，按[测试指引](beta-testing.md)记录现象。
