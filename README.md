<p align="center">
  <img src="assets/logo/peridock.png" alt="PeriDock" width="84">
</p>

<h1 align="center">PeriDock</h1>

<p align="center"><strong>在 Windows 任务栏查看鼠标、键盘、耳机和手柄的电量</strong></p>

<p align="center">
  <a href="https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0"><img alt="GitHub release" src="https://img.shields.io/github/v/release/SoFanzZ/PeriDock?label=release&amp;color=007768"></a>
  <a href="https://github.com/SoFanzZ/PeriDock/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/SoFanzZ/PeriDock/total?color=007768"></a>
  <a href="https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml"><img alt="Windows CI" src="https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml/badge.svg?branch=main"></a>
  <img alt="Windows 10 and 11 x64" src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-2563a8">
</p>

<p align="center">
  <a href="https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0"><strong>下载软件</strong></a> ·
  <a href="docs/portable.md">使用手册</a> ·
  <a href="docs/devices.md">查询型号</a> ·
  <a href="https://github.com/SoFanzZ/PeriDock/issues/new/choose">反馈问题</a> ·
  <a href="README.en.md">English</a>
</p>

<p align="center">
  <img src="assets/screenshots/simulated-meters-regular-200.png" width="620" alt="深浅任务栏上的圆环和横条，左侧显示数字，右侧隐藏数字"><br>
  <sub>上方为圆环式，下方为横条式。两种样式都可以隐藏数字。图中为示例数据。</sub>
</p>

把常用外设放在任务栏，用**圆环或横条**查看剩余电量，悬停即可查看详情。蓝牙、2.4G 和有线连接可以共用一张卡片。设备离线后自动收起电量，历史记录保存在本机。

**[试用 PeriDock 2.0 Beta 1](https://github.com/SoFanzZ/PeriDock/releases/tag/v2.0.0-beta.1)** · [试用与反馈](docs/beta-testing.md) · [重构记录](docs/refactor-2.0-round2.md) · [扩展开发](docs/extensions-v1.md)

推荐使用自包含便携包。试用前请退出旧版并备份整个 `%LOCALAPPDATA%\PeriDock`。下方仍提供正式版下载。

## 下载与安装

[PeriDock 1.2.0 正式版](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0) 面向 Windows 10 / 11 x64。三种包功能相同，**只需选一个**。不确定是否装了 .NET 时，选自包含便携版。

- **[自包含便携版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-self-contained.zip)**　自带运行时，解压即可使用。
- **[轻量便携版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-desktop-runtime.zip)**　适合已安装 .NET 10 桌面运行时 x64 的电脑。
- **[中文安装版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-setup.exe)**　自带运行时，在原生 x64 系统上为当前用户安装，创建开始菜单快捷方式。

**本版未做代码签名。** 请从本仓库下载，并在运行前核对 [SHA-256 清单](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-SHA256SUMS.txt)。便携版请完整解压到新目录，再运行 <code>PeriDock.exe</code>。

**从旧版升级**时，如果便携版启用了登录启动，请先在旧版关闭。再从托盘退出旧版，备份 <code>%LOCALAPPDATA%\PeriDock</code>。三种包共用此目录。安装版直接运行新版安装包。便携版换目录后按需重新开启登录启动。详见[版本说明](https://github.com/SoFanzZ/PeriDock/blob/v1.2.0/docs/release.md)。

## 设备兼容性

**[按型号查找外设](docs/devices.md)** · [仅识别的接收器](docs/devices.md#nuphy-receivers) · [实机读数与已知限制](docs/compatibility.md)

**蓝牙设备**只要通过 Windows 或标准蓝牙电池服务提供电量，就有机会直接显示。**有线和 2.4G 设备**还可通过标准 HID 字段、手柄接口或厂商协议读取。使用标准接口的设备无需出现在型号索引里。

本地 Beta 11 的专用协议目录按 **88 个品牌**和其他设备分组，共收录 **587 个型号、系列及接收器条目**。同一型号的不同连接方式分别标记，查型号时请对照实际使用的连接。

| 设备类型 | 目录条目 | 部分收录型号或系列 |
| --- | ---: | --- |
| 鼠标 | 419 | HyperX Pulsefire Haste 2 S、Cooler Master MM712、LunaFury TYPE33ES、G-Wolves HTR Pro、LAMZU Inca、Attack Shark R6、ATK ARC 01 ULTIMATE+、Ninjutso Sora V2、Razer Viper V3 Pro、Logitech PRO X SUPERLIGHT 2、雷柏 VT9 PRO V2、黑爵 AJ159 星闪 |
| 键盘 | 56 | Firewing K81、AJAZZ AK820 MAX、IQUNIX F97、ROG Azoth、VGN V98 PRO、NuPhy WH80、8BitDo Retro 87 X |
| 耳机 | 100 | JBL Quantum 350 / 650、HyperX Cloud Alpha 2、ASTRO A50 X、HECATE G5 Max、XIBERIA K06S、SteelSeries Arctis Nova 7、HyperX Cloud III Wireless、Logitech G733、ASTRO A20 X、迈从 V9 Turbo+ |
| 手柄 | 6 | 飞智 APEX 5、GameSir Tarantula Pro、GameSir Nova 系列 |
| 通用接收器 | 6 | Logi Bolt、ROG Omni、ROG SpeedNova 8K |

| 首字母 | 点击品牌查看型号与连接方式 |
| --- | --- |
| 0–C | [8BitDo](docs/devices.md#8bitdo) · [Acer](docs/devices.md#acer) · [AJAZZ](docs/devices.md#ajazz) · [Akko](docs/devices.md#akko) · [ARDOR](docs/devices.md#ardor) · [ASTRO](docs/devices.md#astro) · [ASUS / ROG / TUF](docs/devices.md#asus) · [ATK](docs/devices.md#atk) · [Attack Shark](docs/devices.md#attack-shark) · [AULA 狼蛛](docs/devices.md#aula) · [CHERRY](docs/devices.md#cherry) · [Chimera](docs/devices.md#chimera) · [Cooler Master](docs/devices.md#cooler-master) · [CORSAIR](docs/devices.md#corsair) · [Cougar](docs/devices.md#cougar) · [CRDRAKO](docs/devices.md#crdrako) · [CROCIRIS](docs/devices.md#crociris) |
| D–I | [DaiLing](docs/devices.md#dailing) · [DAREU](docs/devices.md#dareu) · [Darmoshark](docs/devices.md#darmoshark) · [Delux](docs/devices.md#delux) · [ENDORFY](docs/devices.md#endorfy) · [EVGA](docs/devices.md#evga) · [EWEADN](docs/devices.md#eweadn) · [FIFINE](docs/devices.md#fifine) · [Firewing](docs/devices.md#firewing) · [Flydigi 飞智](docs/devices.md#flydigi) · [G-Wolves](docs/devices.md#g-wolves) · [GameSir](docs/devices.md#gamesir) · [GANSS](docs/devices.md#ganss) · [Glorious](docs/devices.md#glorious) · [GravaStar](docs/devices.md#gravastar) · [HECATE](docs/devices.md#hecate) · [Higround](docs/devices.md#higround) · [Hitscan](docs/devices.md#hitscan) · [HUAWEI](docs/devices.md#huawei) · [HyperX](docs/devices.md#hyperx) · [iKF](docs/devices.md#ikf) · [Incott](docs/devices.md#incott) · [Inphic 英菲克](docs/devices.md#inphic) · [IQUNIX](docs/devices.md#iqunix) · [iRocks](docs/devices.md#irocks) |
| J–P | [JBL](docs/devices.md#jbl) · [Keychron](docs/devices.md#keychron) · [LAMZU](docs/devices.md#lamzu) · [Lenovo](docs/devices.md#lenovo) · [Lofree](docs/devices.md#lofree) · [Logitech 罗技](docs/devices.md#logitech) · [LunaFury](docs/devices.md#lunafury) · [MACHENIKE](docs/devices.md#machenike) · [MADLIONS](docs/devices.md#madlions) · [MCHOSE 迈从](docs/devices.md#mchose) · [MSI](docs/devices.md#msi) · [Ninjutso](docs/devices.md#ninjutso) · [Noir](docs/devices.md#noir) · [NuPhy](docs/devices.md#nuphy) · [NZXT](docs/devices.md#nzxt) · [Orbital](docs/devices.md#orbital) · [Philips](docs/devices.md#philips) · [Picun](docs/devices.md#picun) · [Press Play](docs/devices.md#press-play) · [Pulsar](docs/devices.md#pulsar) · [Pwnage](docs/devices.md#pwnage) |
| R–T | [RAKK](docs/devices.md#rakk) · [Rapoo 雷柏](docs/devices.md#rapoo) · [Razer 雷蛇](docs/devices.md#razer) · [Redragon](docs/devices.md#redragon) · [RK](docs/devices.md#rk) · [ROCCAT](docs/devices.md#roccat) · [SCYROX](docs/devices.md#scyrox) · [SKN](docs/devices.md#skn) · [Sprime](docs/devices.md#sprime) · [SteelSeries 赛睿](docs/devices.md#steelseries) · [TAIDU](docs/devices.md#taidu) · [Teevolution](docs/devices.md#teevolution) · [Thunderobot](docs/devices.md#thunderobot) |
| U–Z | [UGREEN](docs/devices.md#ugreen) · [Unius](docs/devices.md#unius) · [Vancer](docs/devices.md#vancer) · [VAXEE](docs/devices.md#vaxee) · [VGN](docs/devices.md#vgn) · [VXE](docs/devices.md#vxe) · [WAIZOWL](docs/devices.md#waizowl) · [WALLHACK](docs/devices.md#wallhack) · [Weikav](docs/devices.md#weikav) · [WLmouse](docs/devices.md#wlmouse) · [XIBERIA](docs/devices.md#xiberia) · [Zaopin](docs/devices.md#zaopin) |

[其他型号](docs/devices.md#other) · [按 USB 标识查找](docs/hid-catalog.md)

**怎么判断自己的设备能否读取？** 打开型号索引，对照 2.4G、有线或星闪一栏。**A** 默认读取，**B** 满足条件后自动尝试，**C** 需要先在设备详情中确认，**D** 仅识别接收器。收录表示已有对应规则，实际读数还取决于接口、固件和接收器版本。

<details>
<summary>自动读取范围、实机示例与测试平台</summary>

- 本地 Beta 11 共收录 1375 条匹配规则。2 条默认读取，174 条自动监听，1018 条满足条件时自动查询，181 条需确认。本轮改进了设备名称识别、休眠恢复和蓝牙电量过期处理。新增路径已通过软件回放，实物待验证。详见[各连接方式与限制](docs/compatibility.md)和 [三款软件的适配对照](docs/coverage-beta11.md)。
- 1.2.0 正式版的 456 条匹配规则中，2 条默认读取，144 条可自动监听，9 条可在核对有线接口后自动查询，301 条需要确认。可在 **设置 → 设备与历史 → 自动试读外设电量** 关闭自动试读。读取权限按连接保存。
- 符合条件的 Sora V2 1K、8K（AE8A、AE8C）和部分华硕独立接收器可在移动鼠标后自动试读。部分 AirPods、Beats 和 Fast Pair 耳机可在首页看到“附近估读（未核实）”，这类读数不写入历史，不用于提醒。以上改动待实机核对。
- Windows 10 实机曾读到 ATK ARC 01 ULTIMATE+ 的有线和 2.4G 电量、NuPhy Node 75 LP 的蓝牙电量及 HUAWEI FreeClip 2 的整体电量。Node 75 LP 的有线与 2.4G 仍无法确认电量。切换连接后不会沿用蓝牙旧读数。
- 已有 Windows 10 实机、Windows 11 ARM64 下的 x64 仿真和 Windows Server 安装测试记录。原生 Windows 11 x64、双系统多设备长时间运行及实物重连见[验收清单](docs/acceptance.md)。

</details>

## 界面预览

以下是程序实际控件，**图中设备和读数均为合成示例**。硬件实测结果见[兼容性清单](docs/compatibility.md)。

<p align="center">
  <img src="assets/screenshots/simulated-showcase-home.png" alt="分组、分耳和离线设备" width="268">
  <img src="assets/screenshots/simulated-showcase-sample.png" alt="鼠标电量历史与采样点" width="268">
  <img src="assets/screenshots/simulated-showcase-taskbar.png" alt="任务栏设备、顺序和配色" width="268">
</p>

<details>
<summary>展开看电量速览、连接管理、六套配色和任务栏样式</summary>

<p align="center">
  <img src="assets/screenshots/simulated-glance-parts-Graphite.png" alt="用快捷键速览电量与耳机分项" width="244">
  <img src="assets/screenshots/simulated-reading-bound-restore.png" alt="在有线键盘详情里恢复已绑定接收器的读取" width="288">
</p>

速览会区分精确百分比和设备上报的高、中、低档位。多种连接共用一张卡片，每条连接的读取开关仍可单独调整。

<p align="center">
  <img src="assets/screenshots/simulated-shell-standard-200.png" width="440" alt="低电量与充电标记">
</p>

<p align="center">
  <img src="assets/screenshots/simulated-showcase-manage.png" alt="管理设备" width="268">
  <img src="assets/screenshots/simulated-showcase-reminders.png" alt="低电和充电目标" width="268">
  <img src="assets/screenshots/simulated-showcase-settings.png" alt="设置与六种主题" width="268">
</p>

<p align="center">
  <img src="assets/screenshots/simulated-hover-headset.png" alt="分耳与充电盒悬停详情" width="320">
  <img src="assets/screenshots/simulated-hover-overflow.png" alt="折叠区低电提醒" width="320">
</p>

<p align="center">
  <img src="assets/screenshots/simulated-earbuds-case.png" alt="按部件筛选历史" width="315">
  <img src="assets/screenshots/simulated-picker-chestnut.png" alt="预设色与自定义调色盘" width="265">
</p>

<p align="center">
  <img src="assets/screenshots/simulated-tray-icons.png" alt="六种主题的 PeriDock 托盘图标在深浅背景下的效果" width="432">
</p>

时钟旁的 PeriDock 图标跟随“界面配色”，悬停即可查看电量和状态。

</details>

## 第一次使用

1. 在 Windows 里连好蓝牙设备，或插入接收器并唤醒外设。运行 PeriDock，单击时钟旁的托盘图标。找不到图标时展开托盘的隐藏区域。
2. 打开 **设置 → 常用 → 任务栏电量**，勾选常用设备。用箭头排序，点色点为每台设备选择颜色。
3. 默认显示横条和数字。选择 **圆环式**，可在设备图标外圈看剩余电量。两种样式都能关闭 **显示电量数字**，悬停仍可看百分比。
4. 单击设备卡片，进入 **提醒** 设置低电、紧急阈值或充电目标。按 `Ctrl+S` 保存。回到首页后，点铅笔或聚焦卡片按 `F2` 改名。
5. 想看趋势时，在 **设置 → 设备与历史** 打开记录。回到设备详情查看曲线。关闭面板后程序继续监控，右键托盘可暂停或退出。

**同一台外设有多种连接？** 在设备详情的 **显示 → 绑定连接** 中选择另一条连接。以前接过的离线设备也能选。先核对型号，再选保留哪套设置。绑定后改一次名称、配色或提醒，其他模式一起生效。误绑后 30 秒内可以撤销，之后也可以单独解绑。

## 日常能做什么

| 使用场景 | 操作 |
| --- | --- |
| 同时看多台设备 | 任务栏支持选屏、移动、紧凑布局及独立排序。悬停看详情，空间不足时查看 `+N`，折叠的低电设备也有提示 |
| 临时查看电量 | 在“设置”中为电量速览设快捷键和停留时间（1–60 秒）。速览只显示已有读数 |
| 只关心一台设备 | 在设备详情中固定托盘提示。把鼠标停在时钟旁的图标上查看该设备的电量和状态 |
| 区分耳机和充电盒 | 硬件分别上报且有明确标识时，显示左耳、右耳和盒子的独立电量。详情中可以切换部件看历史 |
| 减少打扰 | 可只静音本轮放电、稍后提醒 1 小时，充电目标可选 80%、90% 或设备确认充满 |
| 查找异常掉电 | 记录 24 小时、7 天或 30 天。悬停或用方向键查看采样点，导出 CSV。有效放电记录足够时估算续航 |
| 使用网页驱动 | 在卡片设置厂商网址，用默认浏览器打开。关闭网页后按“恢复”收回监控接口。多条接口可在详情逐条恢复 |
| 查找设备 | “管理设备”沿用首页排序，按 `Ctrl+F` 可查找别名、已绑定的型号和连接方式。右键托盘打开设备诊断，查询离线目录 |
| 备份与恢复 | 可导出偏好，恢复前预览匹配设备。在本机创建恢复点可保留更多设置 |

## 常见问题

**怎样判断能不能用轻量版？**

在 64 位 Windows 终端中输入 `dotnet --list-runtimes`。如果看到 `Microsoft.WindowsDesktop.App 10.0.x`，并且路径指向 x64 运行时，就可以选轻量版。只有 `Microsoft.NETCore.App` 还不够。找不到命令或拿不准时，自包含版可以直接解压运行。

**设备连着，为什么没有数字？**

刚重连时 Windows 可能还保留旧电量。先唤醒设备，在“管理设备”按 `F5`，然后看设备详情中的“诊断”。暂未适配的设备可从“隐藏”分组找到。离线时收起电量，已有历史会保留到期。

**已选中设备，任务栏怎么没有显示？**

需要在线有效读数和可确认的横向任务栏空位。全屏、自动隐藏、布局受限或空间不足时挂件可能收起。展开任务栏设置查看原因，或从托盘查看设备。

**为什么 100% 没有绿勾，低电时也可能没通知？**

绿勾需要设备明确报告充满。充电状态未知、数据过期、离线或静音时不会发送低电通知。Windows 通知关闭时，低电标记仍会显示。请到设备详情的“提醒”查看原因。

**怎样保留历史又暂时停止记录？**

点“暂停记录”，原记录仍会按期清理。关闭历史并确认后会清空全部设备的记录。只想清理一台时，在其详情中使用“清除本设备历史”。

## 隐私与更新

- 设备监控、提醒和历史在本机运行。开机自启、任务栏显示和历史默认关闭。诊断由用户主动导出，请检查内容后再分享。
- 默认每次启动查询一次 GitHub Releases，正式版仅提示后续正式版本。可在 **设置 → 版本更新** 关闭自动检查。请求不携带设备信息，下载完成后核对 SHA-256，再由用户安装或解压。Gitee 镜像尚未启用。
- 设置备份默认省略别名，排除网页驱动网址、历史、关联、启动项和自动更新偏好。升级回退前应另存完整数据目录。详见[隐私和安全说明](SECURITY.md)。

## 开发与贡献

[1.2.0 迭代与测试](docs/iteration-1.2.0.md) · [厂商规则目录](docs/hid-catalog.md) · [实机检查清单](docs/field-check.md)

提交适配反馈时，请附上设备完整型号、连接方式、固件版本和读数来源。请先检查诊断报告中的个人信息。

在 Windows x64 安装 .NET 10 SDK，使用 PowerShell 7 从仓库根目录执行。

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet build PeriDock.slnx -c Release --no-restore
dotnet test PeriDock.slnx -c Release --no-build
dotnet run --project src/PeriDock.Desktop -c Release --no-build
```

[贡献指南](CONTRIBUTING.md) · [架构决策](docs/architecture.md) · [适配器开发](docs/adapters.md) · [验证记录](docs/validation.md) · [构建分发](docs/distribution.md) · [更新日志](CHANGELOG.md) · [已知问题](docs/known-issues.md)

## 致谢与许可

感谢 BatteryTray、HaloBattery、Wireless Device Battery Monitor 和 Battery Hub 等项目公开的设备资料和使用示例。参考范围、运行时与依赖许可见[第三方说明](docs/references.md)。界面图片由[本项目测试](assets/README.md)生成。仓库目前尚未为自有代码指定开源许可证。
