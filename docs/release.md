# PeriDock 2.0.0

Windows 10 / 11 x64 · [支持的设备](https://github.com/SoFanzZ/PeriDock/blob/v2.0.0/docs/devices.md) · [使用手册](https://github.com/SoFanzZ/PeriDock/blob/v2.0.0/docs/portable.md) · [反馈问题](https://github.com/SoFanzZ/PeriDock/issues/new/choose)

## 下载

三个版本功能相同，任选一个即可。首次使用推荐自包含便携版。

| 版本 | 适用场景 |
| --- | --- |
| [自包含便携版](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-self-contained.zip) | 自带运行时，完整解压后运行 PeriDock.exe |
| [中文安装版](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-setup.exe) | 自带运行时，为当前用户安装并创建开始菜单快捷方式 |
| [轻量便携版](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-desktop-runtime.zip) | 适合已经安装 .NET 10 桌面运行时 x64 的电脑 |

## 主要变化

- **外设识别**　整合 Windows 电量属性、蓝牙电池服务、标准 HID 电池字段和厂商协议。支持更多产品名称和接口布局，减少无关驱动干扰读取的情况。
- **无线唤醒**　部分鼠标和键盘可在活动后按需查询。监听异常时分别恢复。读数过期后隐藏旧百分比，任务栏可短暂保留图标位置。
- **多模式连接**　同一外设的有线、2.4G 和蓝牙连接可以绑定，共用显示与提醒设置。合并查看历史时保留原连接的记录，解绑后可分别查看。
- **耳机电量**　按设备上报显示左右耳与充电盒电量。未核实的附近广播只作临时参考，不进入任务栏、历史记录或提醒。
- **诊断**　区分设备未上报、软件冲突、访问受限、回复超时和数据过期等情况。用户可以先预览适配报告，再决定是否分享。

## 升级与回退

请先从托盘退出旧版，备份整个 `%LOCALAPPDATA%\PeriDock` 文件夹。安装版运行新版安装程序，便携版解压至新文件夹。安装版与便携版共用当前用户的数据。回退到 [1.2.0](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0) 前，请退出新版并恢复升级前的备份。

## 兼容性与限制

专用协议目录收录 1,375 条规则，涵盖 587 个型号、系列及接收器条目。实际可读信息取决于连接方式、固件和系统提供的接口。部分设备需要在诊断页确认试读。

- TYPE33ES、Sora V2 和 AirPods Pro 的部分固件与使用场景仍待实物核对。NuPhy Node 75 LP 的 0043 接收器、0028 有线接口目前仅识别连接。
- 新增旧款 HyperX Cloud Flight 规则仅显示电压。原生 Windows 11 x64 同包实机验收和长期耗电对照仍待完成。详见[兼容性说明](https://github.com/SoFanzZ/PeriDock/blob/v2.0.0/docs/compatibility.md)与[已知问题](https://github.com/SoFanzZ/PeriDock/blob/v2.0.0/docs/known-issues.md)。

本版未签名。请从本仓库下载，并使用 [SHA-256 校验清单](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-SHA256SUMS.txt) 核对文件完整性。
