<p align="center">
  <img src="assets/logo/peridock.png" alt="PeriDock" width="84">
</p>

<h1 align="center">PeriDock</h1>

<p align="center"><strong>在任务栏查看鼠标、键盘和耳机电量</strong></p>

<p align="center">
  <a href="https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0"><img alt="GitHub release" src="https://img.shields.io/github/v/release/SoFanzZ/PeriDock?label=release&amp;color=007768"></a>
  <a href="https://github.com/SoFanzZ/PeriDock/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/SoFanzZ/PeriDock/total?color=007768"></a>
  <a href="https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml"><img alt="Windows CI" src="https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml/badge.svg?branch=main"></a>
  <img alt="Windows 10 and 11 x64" src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-2563a8">
</p>

<p align="center">
  <a href="https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0"><strong>下载软件</strong></a> ·
  <a href="docs/portable.md">使用手册</a> ·
  <a href="docs/compatibility.md">设备兼容性</a> ·
  <a href="https://github.com/SoFanzZ/PeriDock/issues/new/choose">反馈问题</a> ·
  <a href="README.en.md">English</a>
</p>

<p align="center">
  <img src="assets/screenshots/simulated-meters-regular-200.png" width="620" alt="深浅任务栏上的圆环和横条，左侧显示数字，右侧隐藏数字"><br>
  <sub>上方为圆环式，下方为横条式。两种样式都可以隐藏数字。图中为示例数据。</sub>
</p>

PeriDock 是一个 Windows 托盘工具，集中查看蓝牙、2.4G 和有线外设的电量。可读范围取决于设备和连接方式。任务栏可用**横条或圆环**显示剩余电量，百分比数字可单独开关。离线设备自动收起电量。

## 下载与安装

[PeriDock 1.2.0 正式版](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0) 面向 Windows 10 / 11 x64。三种包功能相同，**只需选一个**。不确定是否装了 .NET 时，选自包含便携版。

- **[自包含便携版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-self-contained.zip)**　自带运行时，解压即可使用。
- **[轻量便携版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-desktop-runtime.zip)**　适合已安装 .NET 10 桌面运行时 x64 的电脑。
- **[中文安装版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-setup.exe)**　自带运行时，在原生 x64 系统上为当前用户安装，创建开始菜单快捷方式。

**本版未做代码签名。** 请从本仓库下载，并在运行前核对 [SHA-256 清单](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-SHA256SUMS.txt)。便携版请完整解压到新目录，再运行 <code>PeriDock.exe</code>。

**从旧版升级**时，如果便携版启用了登录启动，请先在旧版关闭。再从托盘退出旧版，备份 <code>%LOCALAPPDATA%\PeriDock</code>。三种包共用此目录。安装版直接运行新版安装包。便携版换目录后按需重新开启登录启动。详见[版本说明](https://github.com/SoFanzZ/PeriDock/blob/v1.2.0/docs/release.md)。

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

## 哪些设备可用

| 类型 | 已有证据和边界 |
| --- | --- |
| 蓝牙鼠标、键盘和耳机 | 支持 Windows 电量属性和标准 BLE 电池服务。本机曾核对蓝牙键盘的面板、任务栏与悬停读数 |
| HUAWEI FreeClip 2 | Windows 10 曾提供在线总电量。未接入专有协议，尚无实机分耳、充电盒读数 |
| ATK ARC 01 ULTIMATE+ | 曾从 2.4G 接收器和有线连接分别读到电量，充电标记按鼠标上报显示。跨系统与精度对照待测 |
| NuPhy Node 75 LP | 蓝牙可读。有线 0028 仅确认连接，2.4G 0043 只能识别接收器。后两者均不显示蓝牙旧电量 |
| USB 键鼠、耳机和手柄 | 可使用来源明确的 Windows 电量属性，部分设备另有标准 HID 电池字段、专用协议或系统手柄接口。只有档位或电压时不换算百分比 |

**插上后会自动读取吗？** 常规读取和符合条件的自动试读默认开启。456 条匹配规则中有 2 条常规读取、144 条只监听、9 条符合条件时可自动查询，另外 301 条需要确认。自动候选仍需通过接口与设备检查。规则数量不能换算成实机覆盖率。

在 **设置 → 设备与历史 → 自动试读外设电量** 关闭自动试读，不会影响常规读取或已选的“始终读取”“始终监听”。多模式设备的试读权限按连接保存。当前显示蓝牙电量时，也可在详情中单独管理同组的接收器。

完整列表按[型号和连接方式](docs/compatibility.md)记录。目标为 Windows 10 22H2 与 Windows 11 25H2 原生 x64。目前有 Windows 10 实机、Windows 11 ARM64 下运行 x64 包，以及 Windows Server 安装回归记录。Windows 11 原生 x64、双系统多设备长稳及实物恢复等项目仍需[同包验收](docs/acceptance.md)。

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

ROG 共享接收器、Logitech、HyperX、Corsair 和多部件耳机等仍需按型号与修订逐一核对。标准 HID 电池字段独立于厂商规则。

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
