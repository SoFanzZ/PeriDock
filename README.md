# PeriDock
Windows 10 / 11 上的无线外设电量管家。通过系统托盘查看蓝牙和 2.4 GHz 外设的电量、连接和充电状态。

**0.4.0-preview.2 · 已发布的 P2 预发布版**　[GitHub Release](https://github.com/SoFanzZ/PeriDock/releases/tag/v0.4.0-preview.2) · [该版手册](https://github.com/SoFanzZ/PeriDock/blob/v0.4.0-preview.2/docs/portable.md) · [兼容清单](docs/compatibility.md) · [测试记录](docs/validation.md)

| 选择一个版本 | 使用方式 |
| --- | --- |
| [自包含便携版 · 74.17 MiB](https://github.com/SoFanzZ/PeriDock/releases/download/v0.4.0-preview.2/PeriDock-0.4.0-preview.2-win-x64-self-contained.zip) | 推荐初次试用。无需安装，完整解压后双击 `PeriDock.exe` |
| [中文安装版 · 71.31 MiB](https://github.com/SoFanzZ/PeriDock/releases/download/v0.4.0-preview.2/PeriDock-0.4.0-preview.2-win-x64-setup.exe) | 原生 x64，仅为当前用户安装，含运行时。关闭向导后从开始菜单启动 |
| [精简便携版 · 7.09 MiB](https://github.com/SoFanzZ/PeriDock/releases/download/v0.4.0-preview.2/PeriDock-0.4.0-preview.2-win-x64-desktop-runtime.zip) | 使用已有 .NET 10 Desktop Runtime x64，完整解压后启动 |

只需下载其中一种，启动后单击时钟旁的托盘图标查看外设。安装版和便携版共用本机设置，升级前请退出托盘程序。预览包未签名，请核对 [SHA-256 清单](https://github.com/SoFanzZ/PeriDock/releases/download/v0.4.0-preview.2/PeriDock-0.4.0-preview.2-win-x64-SHA256SUMS.txt)，并阅读[已知问题](docs/known-issues.md)。

## 本地预览

主分支已更新至 **0.4.0-preview.13**。托盘数字按系统图标大小绘制，专门调整了三位数 100。任务栏将百分比与下方细条居中对齐，并为充电和告警标记留出间距。主面板、设置、悬停详情和电量历史统一了字号、图标与留白。

「我的外设」分为已连接、未连接、隐藏三个可折叠的分组。按住卡片可在同组内拖动排序。暂未适配的设备保留状态说明，统一放入隐藏组。

在「设置 → 启动与显示 → 任务栏电量」选择外设，点设备右侧的色点，可以直接选择 8 种预设色，也可以点「自定义」在原色板内调色或输入 HEX、RGB。图标和电量条同色，百分比数字自动适应背景，低电量时显示告警色。悬停可查看详情。任务栏显示与固定到托盘相互独立。

「启动与显示」提供开机自启开关。「设备与历史」可开启本机电量历史，按需保留 24 小时、7 天或 30 天。首次使用时，开机自启、任务栏显示和历史记录均默认关闭。

默认每次启动时检查一次 GitHub 发布版。点主面板的“有新版本”可直达设置底部的“版本更新”，也可以在那里关闭启动检查。点设备名旁的铅笔或聚焦卡片后按 `F2` 可快速改名。每张卡片都有可自定义的网页驱动入口，离线时隐藏电量和历史曲线，设置页提供六套配色。见[使用手册](docs/portable.md)和[本版变化](docs/preview.md)。上方 preview.2 下载包不含这些改动。

PeriDock 是 Windows 10 / Windows 11 x64 的中文托盘应用。普通用户运行，设备端只查询状态。点托盘图标查看电量，点设备可设置别名、阈值、暂停、隐藏、固定或关联连接。右键托盘可刷新、暂停全部或退出。

可选本地电量历史、按需 BLE 固件和诊断预览均可在桌面使用。未实测的 HID 试验协议默认关闭，未知设备只枚举。

**仍在开发和实机验证中。** Win10 同一托盘进程曾同时获得接收器外设的厂商读数和在线蓝牙耳机的 Windows 电量，两种包均有桌面启动记录。离线缓存不计入当前值。Win11 ARM64 的 x64 仿真已通过便携包启动及两种线程池的源码测试。关闭厂商页面后的同屏对照、Win11 原生 x64 和双系统长期验收仍待完成。

开发者可从 [GitHub Actions](https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml) 查看测试与对应提交的归档。新构建的中间附件保留 1 天，最终预览附件保留 3 天。GitHub Release 的公开下载独立保留。不同构建的文件散列可能不同，复测时请使用[发布流程](docs/distribution.md)中记录的原始文件。

### 从源码运行

安装 .NET 10 SDK（10.0.400 或同系列更高稳定版），在 Windows x64 的 PowerShell 运行。

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet build PeriDock.slnx -c Release --no-restore
dotnet test PeriDock.slnx -c Release --no-build
dotnet run --project tools/PeriDock.Probe -c Release --no-build -- --interfaces
dotnet run --project src/PeriDock.Desktop -c Release --no-build
```

使用 Probe 的 --version 可核对设置页显示的版本。--platform 只报告平台、程序与运行时版本、架构和提升状态，不枚举设备。--watch-check 独立检查两轮设备监听，不请求电量。Probe 默认仅检查系统属性和 USB 描述符。加 --names 在本机查看名称，加 --read 才进行白名单状态查询。请勿分享可能含个人信息的名称。桌面版用 --background 隐藏启动，--exit 正常退出。启动项默认关闭，设置位于当前用户 LocalAppData 下的 PeriDock 目录。

### 构建预览包

```powershell
./eng/Publish-Portable.ps1 -NoRestore
./eng/Publish-Portable.ps1 -NoRestore -FrameworkDependent
./eng/Publish-Installer.ps1
./eng/New-ReleaseDraft.ps1
```

先执行上面的还原，再用 PowerShell 7 打包。输出在 `artifacts/distribution`。安装包编译器仅在构建时下载并校验，支持[使用已下载的编译器归档](docs/distribution.md)。以上命令不启动程序、不上传文件。跨系统核对见[同包验收](docs/acceptance.md)。

本地打包成功后自动保留当前预览版和前三个历史版本。同一版本的多个格式只占一个名额。使用 `./eng/Limit-PreviewHistory.ps1 -WhatIf` 预览清理范围。需要长期留存的验收包请放在分发目录之外。

[双系统验收](docs/acceptance.md) · [适配器开发](docs/adapters.md) · [技术决策](docs/architecture.md) · [计划与进度](docs/roadmap.md) · [验证记录](docs/validation.md) · [实机兼容性](docs/compatibility.md) · [已知问题](docs/known-issues.md) · [参考与许可](docs/references.md)
