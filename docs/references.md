# 参考项目与许可核对

1.2.0 预览分支的外设协议、固定版本与来源列在 protocol-sources.md。许可原文见源码 eng/Protocol-LICENSES.txt 或分发包 notices/Protocol-LICENSES.txt。

## 1.0 项目主页

2026-12-26 只读对照 [BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/README.md)、[HaloBattery](https://github.com/HeyOkay/HaloBattery/blob/ee15d11bf5a360d84db7ef44b9a38930b18ec0fb/README.zh-CN.md)、[Wireless Device Battery Monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/README.md) 和 [Battery Hub](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/README.md) 的说明结构。借鉴其按用户场景列出下载选择、设备兼容性、可见操作和限制的方式。文字、界面图与程序代码均由本项目独立制作。图中合成数据与硬件验证记录分开标注。

## 软件与协议参考

2026-12-25 核对 [Wireless Device Battery Monitor 的任务栏展示说明](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/c46ba83205b33097d26b7e22fb43f7fad679c5ec) 和 [GPLv3 许可](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/LICENSE)。参考其多设备横排、窄空间布局，以及用户提供的悬停详情、状态标记和历史区间交互示例。PeriDock 独立实现设备快照、矢量图标、布局、WPF 窗口与历史存储，未复制上游代码或资源。

2026-12-21 本地只读检查下列上游快照的 LICENSE、设备表和相关说明。上游的 Verified 不直接计入本项目。未复制其源码、图标、设备库或二进制，未运行第三方程序。仓库起点没有给出本项目分发许可，保留项目所有者的决定权。

| 项目及固定提交 | 许可 | 用途和边界 |
| --- | --- | --- |
| [BatteryTray](https://github.com/qu1ncky/BatteryTray/tree/6df64dd78ea3ed1946df2b3115587c4d0e889b13) | MIT，另有 THIRD_PARTY_NOTICES.md | 检查 Windows 电量属性、协议划分、被动与主动读取及休眠风险。其 Slint、图标与协议移植有各自声明。 |
| [HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/e7422626ed0975726244cb2f3108bfaf81d2d02c) | GPLv3，另见 LICENSE-EXCEPTION.txt | 查设备表、HID 匹配限制与协议事实。附加许可仅限列明组件和权利范围，不据此复制实现。 |
| [Battery Hub](https://github.com/battery-hub/battery-hub/tree/b919f2fdca5d375067574776710ec71cf573e502) | MIT | 对照多设备展示与 NuPhy U1 未验证组合，不引入 Electron 依赖。 |
| [OpenFreebuds](https://github.com/melianmiko/OpenFreebuds/tree/6276ca57f362a4e99e4cb457c9504242dd55d37c) | GPLv3 | 核对华为耳机的独立部件能力。首版不用 SPP 写控制，不把总量复制给左右耳。 |
| [Wireless Device Battery Monitor](https://github.com/notjiccu/wireless-device-battery-monitor/tree/79705baa15412ad1f96bd7c9d3798b5d981c0d2a) | GPLv3 | 核对 NuPhy WH80 不同通道和校验事实。 |

### NuPhy Node 75 LP 的连接识别

[NuPhy Node75 LP 原厂手册](https://cdn.shopify.com/s/files/1/0268/7297/1373/files/NuPhy_Node75-LP_260225.pdf?v=1782790459)第 1 页列出点阵电量区间，第 2 页第 09 节给出各配列的电量显示快捷键。指示灯不作为软件电量来源。通用 USB 属性的标识、数值类型参考 [Microsoft System.Devices.BatteryLife](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-batterylife)。

[厂商规格](https://nuphy.com/products/nuphy-node75-low-profile-wireless-mechanical-keyboard)说明蓝牙、2.4G 和有线三种连接。[NuPhyIO 设备目录](https://drive.nuphy.io/static/js/main.558f2a63.js)列出 19F5:1030 和 U1 19F5:2620。U1 为多型号共用的接收器类型，需同时核对产品名才能标记 Node 连接。识别出接收器不会授予发送厂商请求的权限。[Battery Hub 的设备表](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1580-L1625)及[待确认清单](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/unconfirmed.js#L42-L54)只用于核对协议线索，未复制第三方实现或执行网页脚本。

### ATK 接口的匹配证据

1.1.0-preview.1 增加 [ATK HUB 3.2.37 设备目录](https://bpcdn.atkgear.com/hub-v3/production/3.2.37/static/filter-WLBxHWcC.js)中 14139:4855 对应的 ATK ARC 01 ULTIMATE+ 有线接口。核对 CompX 设备目录及本机修订号、产品名与集合，使用已有 04 电量查询，不发送接收器 03 查询。参考 [Linux 同族设备驱动字段说明](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-pulsar.c)交叉检查报告格式，仅参考协议事实，未引入第三方实现。身份不依赖厂商或产品编号推断。

[ATK HUB 3.2.37 设备目录](https://bpcdn.atkgear.com/hub-v3/production/3.2.37/static/filter-WLBxHWcC.js)（SHA-256 为 001C4BD14CDD68622450AA1DD35527939802BF2D91A1BCA48D30E1BB341E925A）列出了 14139:4867、接收器标志、FF04:0002 和 Wireless mouse 8k dongle-M。该系列 CompX 的在线及电量命令为 03、04。结合 [BatteryTray 协议说明](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/docs/zh/how-it-works.md) 与 [HaloBattery HID 约束](https://github.com/HeyOkay/HaloBattery/blob/e7422626ed0975726244cb2f3108bfaf81d2d02c/docs/protocols.md)，区分识别集合和 FF02:0002 的 17 字节状态交换集合。仅允许实测描述符组合，收发前复核版本与长度，在线判断成功后才问电量。未复制或执行厂商网页脚本；应用运行时不抓取网页。

### 蓝牙与新协议

蓝牙外观与传统设备分类取值参考 [Bluetooth SIG Assigned Numbers](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/Assigned_Numbers/out/en/index-en.html)，系统属性参考 Microsoft 的 [LE Appearance](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-aep-bluetooth-le-appearance)、[Cod.Major](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-aep-bluetooth-cod-major) 和 [Cod.Minor](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-aep-bluetooth-cod-minor)。仅读取公开属性，独立实现分类和验证。

- 对照 [SIG Assigned Numbers 的位置代码](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/Assigned_Numbers/out/en/Assigned_Numbers.pdf#page=25)与 [Windows UserDescription](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.genericattributeprofile.gattcharacteristic.userdescription?view=winrt-26100)处理耳机。Windows 可提供已缓存的特征描述。只识别完整的明确部件名称，不存储描述原文。没有通用的充电盒编号，外部电池、主电池或第三块电池都不能单独证明是充电盒。

- [Bluetooth SIG BAS 1.1](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) 与 [GATT Specification Supplement 中的 Battery Level Status](https://btprodspecificationrefs.blob.core.windows.net/gatt-specification-supplement/GATT_Specification_Supplement.pdf#page=38) 用于核对电池服务、单字节电量、可选字段和状态掩码。外接供电与实际充电分开处理。
- [BAS 1.1 §3.1.2.1](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html)、[Assigned Numbers，页 16、26、79](https://www.bluetooth.com/wp-content/uploads/Files/Specification/Assigned_Numbers.pdf#page=26) 与 [Windows PresentationFormats](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.genericattributeprofile.gattcharacteristic.presentationformats) 用于核对多电池位置。仅匹配 SIG 命名空间、无缩放 uint8 百分比和唯一描述。主电池、左、右分别为 0106、010D、010E，不从顺序猜测电池位置。
- [HaloBattery 设备表](https://github.com/HeyOkay/HaloBattery/blob/e7422626ed0975726244cb2f3108bfaf81d2d02c/docs/devices.md) 仅作为 LAMZU Maya X 和 X1 Ultimate 的型号、连接方式及协议线索。WH80 的 USB 请求和校验结合上表第五项核对。三者的 Windows 报告长度与严格回显条件应以本项目后续采样复核。只实现状态查询和纯解析，默认关闭这些未实测路径。
- 厂商入口固定到 [ATK HUB](https://hub.atk.pro/)、[LAMZU 下载页](https://lamzu.com/pages/download)公布的 [Mouse Web Driver](https://www.lamzu.net/)、[NuPhy](https://drive.nuphy.io/) 和[华为支持说明](https://consumer.huawei.com/cn/support/content/zh-cn00759662/)，不接受从设备或设置注入链接。

### USB 标准电池字段

参考 [USB-IF HID Usage Tables 1.6](https://www.usb.org/sites/default/files/hut1_6.pdf) 表 9.1 和第 9.2 节。只识别通用设备控制页的电量字段 `0x06/0x20`。按声明的逻辑上下界换算，空值保留未知，不推断充电。

Windows 互操作参考微软 [HIDP_CAPS](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_caps)、[HIDP_VALUE_CAPS](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_value_caps)、[HidP_GetValueCaps](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/nf-hidpi-hidp_getvaluecaps)、[HidD_GetFeature](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_getfeature)、[HidP_GetUsageValue](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/nf-hidpi-hidp_getusagevalue) 和 [微软公开的 SDK 头文件布局](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/shared/hidpi.h)。仅据接口约定独立实现，未复制 SDK 头文件、第三方协议实现或分发规范文件。

### Windows 手柄电量

通过微软公开的 [RawGameController](https://learn.microsoft.com/en-us/uwp/api/windows.gaming.input.rawgamecontroller) 枚举已连接的控制器，获取 [NonRoamableId](https://learn.microsoft.com/en-us/uwp/api/windows.gaming.input.rawgamecontroller.nonroamableid)。只把本机标识的摘要作为通道键。按 [BatteryReport](https://learn.microsoft.com/en-us/uwp/api/windows.devices.power.batteryreport) 和 [BatteryStatus](https://learn.microsoft.com/en-us/uwp/api/windows.system.power.batterystatus) 处理容量与状态。将满量程不超过 4 的报告降为档位是 PeriDock 的保守显示策略，未依据此规则宣称特定手柄已适配。

### 持续集成

- [GitHub 托管环境](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)、[Windows 11 ARM64 镜像](https://github.com/actions/runner-images/blob/main/images/windows/Windows11-VS2026-Arm64-Readme.md)和[微软的 x64 仿真说明](https://learn.microsoft.com/en-us/windows/arm/apps-on-arm-x86-emulation)用于设计补充检查。具体版本以每次作业返回值为准。
- 跨作业复用 ZIP 使用 [actions/download-artifact 8.0.2](https://github.com/actions/download-artifact/tree/9000827ccba6bdab643e8b6fd33ac0654aef8333)，固定到发布提交，已核对 [MIT 声明](https://github.com/actions/download-artifact/blob/9000827ccba6bdab643e8b6fd33ac0654aef8333/LICENSE)。仅构建环境使用，不随产品分发。

### 发布包运行时

- 自包含包从实际使用的 Microsoft.NETCore.App.Runtime.win-x64 与 Microsoft.WindowsDesktop.App.Runtime.win-x64 包复制 LICENSE 和 .NET 第三方声明。依赖版本以 PeriDock.deps.json 为准。
- Microsoft.Windows.SDK.NET.Ref 是 Windows 桌面 WinRT 目标包，随应用保留必要的投影程序集。参见 [Windows SDK 许可](https://aka.ms/WinSDKLicenseURL) 与 [CsWinRT MIT](https://github.com/microsoft/CsWinRT/blob/8649ee3eeb2445ca2a36d80d878ef60b96a6c65d/LICENSE)。对应声明位于 notices/WinRT-LICENSE.txt。
- xUnit、Microsoft.NET.Test.Sdk、测试运行器和测试数据仅用于开发与 CI，不进入发布目录。

### 安装向导和手册

- [NSIS 3.13 官方分发](https://sourceforge.net/projects/nsis/files/NSIS%203/3.13/)使用便携 ZIP。已核对归档内 COPYING 和 [Scoop 包清单](https://github.com/ScoopInstaller/Extras/blob/master/bucket/nsis.json) 中的版本与校验值。编译前对照 `eng/Publish-Installer.ps1` 固定的 SHA-256。向导明确选择 zlib 压缩和内置简体中文界面，随安装版附完整 `notices/NSIS-COPYING.txt`。编译器不随软件分发。另见 [NSIS 许可说明](https://nsis.sourceforge.io/License)。
- 离线手册由 PowerShell 自带的 ConvertFrom-Markdown 从项目手册生成。运行桌面程序无需 PowerShell 7。

### 更新源和下载

- [Gitee 发行版说明](https://help.gitee.com/repository/release/create)和[固定附件路径格式](https://blog.gitee.com/2022/08/18/update/)用于实现未来的国内镜像。2026-12-26 只读核对 Gitee v5 公开示例的 tag_name、prerelease、assets 与附件名称，发现部分附件无 size。未复用仓库代码，未执行附件。
- [蓝牙标准第 3.2 节](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html)与上面的 GATT 状态字段说明用于核对 2BED 的可选电量、供电和充电位。缺百分比的通知不构成电量样本。

### 开发依赖
- [Microsoft.Extensions.TimeProvider.Testing 10.0.0](https://www.nuget.org/packages/Microsoft.Extensions.TimeProvider.Testing/10.0.0) 仅作两套测试项目的私有依赖。[FakeTimeProvider](https://learn.microsoft.com/en-us/dotnet/core/extensions/timeprovider-testing) 用于确定性推进超时。检查过该包的 MIT 许可表达式及 net10.0 依赖组（空），本地离线撤销模式下 NuGet 验证作者和仓库签名通过。程序本身使用平台的 TimeProvider。

如后续实际复用代码，先锁定提交和文件，逐项复核作者、许可证、依赖与素材声明，按要求提供来源、变更、相应源码或声明；不明确时不合并。参考协议事实与复制实现分开登记。

## Windows 设备充电属性

[System.Devices.BatteryLife](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-batterylife) 与 [System.Devices.ChargingState](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-chargingstate) 在同一属性集合中分别使用编号 10 和 11 的 Byte 值。只接收 0–100 的电量和明确的充电状态值 0、1。值为 2、缺失、越界或充电位彼此矛盾时不推断充电。也检查了 [BatteryPlusCharging](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-batterypluscharging) 的范围说明，本版没有从组合档位反推精确电量。
