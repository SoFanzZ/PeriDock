# 参考项目与许可核对

2026-12-21 本地只读检查下列上游快照的 LICENSE、设备表和相关说明。上游的 Verified 不直接计入本项目。未复制其源码、图标、设备库或二进制，未运行第三方程序。仓库起点没有给出本项目分发许可，保留项目所有者的决定权。

| 项目及固定提交 | 许可 | 用途和边界 |
| --- | --- | --- |
| [BatteryTray](https://github.com/qu1ncky/BatteryTray/tree/6df64dd78ea3ed1946df2b3115587c4d0e889b13) | MIT，另有 THIRD_PARTY_NOTICES.md | 检查 Windows 电量属性、协议划分、被动与主动读取及休眠风险。其 Slint、图标与协议移植有各自声明。 |
| [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/e7422626ed0975726244cb2f3108bfaf81d2d02c) | GPLv3，另见 LICENSE-EXCEPTION.txt | 查设备表、HID 匹配限制与协议事实。附加许可仅限列明组件和权利范围，不据此复制实现。 |
| [Battery Hub](https://github.com/battery-hub/battery-hub/tree/b919f2fdca5d375067574776710ec71cf573e502) | MIT | 对照多设备展示与 NuPhy U1 未验证组合，不引入 Electron 依赖。 |
| [OpenFreebuds](https://github.com/melianmiko/OpenFreebuds/tree/6276ca57f362a4e99e4cb457c9504242dd55d37c) | GPLv3 | 核对华为耳机的独立部件能力。首版不用 SPP 写控制，不把总量复制给左右耳。 |
| [Wireless Device Battery Monitor](https://github.com/notjiccu/wireless-device-battery-monitor/tree/79705baa15412ad1f96bd7c9d3798b5d981c0d2a) | GPLv3 | 核对 NuPhy WH80 不同通道和校验事实。 |

### ATK 373B:1303 的匹配证据

[ATK HUB 3.2.37 设备目录](https://bpcdn.atkgear.com/hub-v3/production/3.2.37/static/filter-WLBxHWcC.js)（SHA-256 为 001C4BD14CDD68622450AA1DD35527939802BF2D91A1BCA48D30E1BB341E925A）列出了 14139:4867、接收器标志、FF04:0002 和 Wireless mouse 8k dongle-M。该系列 CompX 的在线及电量命令为 03、04。结合 [BatteryTray 协议说明](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/docs/zh/how-it-works.md) 与 [HaloBattery HID 约束](https://github.com/HeyOkay/HaloBattery/blob/e7422626ed0975726244cb2f3108bfaf81d2d02c/docs/protocols.md)，区分识别集合和 FF02:0002 的 17 字节状态交换集合。仅允许实测描述符组合，收发前复核版本与长度，在线判断成功后才问电量。未复制或执行厂商网页脚本；应用运行时不抓取网页。

### 发布包运行时

- 自包含包从实际使用的 Microsoft.NETCore.App.Runtime.win-x64 与 Microsoft.WindowsDesktop.App.Runtime.win-x64 包复制 LICENSE 和 .NET 第三方声明。依赖版本以 PeriDock.deps.json 为准。
- Microsoft.Windows.SDK.NET.Ref 是 Windows 桌面 WinRT 目标包，随应用保留必要的投影程序集。参见 [Windows SDK 许可](https://aka.ms/WinSDKLicenseURL) 与 [CsWinRT MIT](https://github.com/microsoft/CsWinRT/blob/master/LICENSE)。对应声明位于 notices/WinRT-LICENSE.txt。
- xUnit、Microsoft.NET.Test.Sdk、测试运行器和测试数据仅用于开发与 CI，不进入发布目录。

如后续实际复用代码，先锁定提交和文件，逐项复核作者、许可证、依赖与素材声明，按要求提供来源、变更、相应源码或声明；不明确时不合并。参考协议事实与复制实现分开登记。
