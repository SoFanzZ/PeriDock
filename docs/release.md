# PeriDock 1.2.0

PeriDock 1.2.0 支持自动读取更多外设的电量，并可将同一设备的蓝牙、2.4G 和有线连接合并到一张卡片。切换连接时保留设备名称、配色和提醒设置，电量以当前连接的有效读数为准。

**Windows 10 / 11 x64** · 简体中文 · 安装版与便携版功能相同

## 下载与安装

| Windows x64 | 适用情况 |
| --- | --- |
| [中文安装版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-setup.exe) | 日常使用推荐。自带运行时，安装到当前用户目录，提供开始菜单快捷方式和卸载入口 |
| [自包含便携版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-self-contained.zip) | 无需安装 .NET。解压到新目录后运行 `PeriDock.exe` |
| [轻量便携版](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-desktop-runtime.zip) | 已安装 .NET 10 桌面运行时 x64。功能与前两种相同 |

**本版未签名。** 请从本仓库下载，运行前核对 [SHA-256 清单](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-SHA256SUMS.txt)。[下载离线手册](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-guide.html) · [设备兼容性](https://github.com/SoFanzZ/PeriDock/blob/v1.2.0/docs/compatibility.md) · [反馈问题](https://github.com/SoFanzZ/PeriDock/issues/new/choose)

## 本版更新

- **连接后自动检查电量。** 蓝牙和常规读取照常工作。适配目录中有 144 条规则可自动监听专用报告，9 条可在核对有线接口后自动查询。其余试验协议需要确认。可在“设置 → 设备与历史”关闭自动试读，也能单独停用某条连接。
- **同一台外设只留一张卡片。** 在详情的“显示”中绑定蓝牙、有线和 2.4G。以前接过的离线连接也可以选择。别名、图标、颜色和提醒共用，读取授权与曲线分开。误绑后 30 秒内可撤销，也可按名称单独解绑。
- **电量和充电标记更可靠。** 无法判断归属的 USB 读数会被忽略。蓝牙设备只报告停止充电时，先收起充电前的旧值，再检查该部件的新电量。左耳在充电时，右耳仍能独立触发低电提醒。仅有档位或电压时按原单位显示。
- **日常查看更方便。** 管理设备与首页共用排序，可按别名或绑定型号搜索。支持自定义电量速览快捷键与 1–60 秒停留时间。任务栏沿用圆环和横条，可选显示数字。可只静音一次放电周期。
- **调整设置更安心。** 可创建本机恢复点。打开网页驱动时可选择让出对应接口，切换或重连接口后会重新核对。设备详情刷新电量时保留正在编辑的内容。

## 升级与回退

1. 旧便携版若开启了登录启动，先关闭该选项。右键托盘图标退出旧版，另存整个 `%LOCALAPPDATA%\PeriDock` 目录。仅导出偏好不会包含历史、绑定与网页驱动网址。
2. 安装版直接运行新安装程序。便携版完整解压到新文件夹，避免覆盖旧程序。三种版本共用同一个数据目录，首次启动后核对设备列表和任务栏选择。
3. 按需重新开启登录启动。较早的版本可能以只读模式打开新版设置。回退时先退出程序，另存新版数据，再使用升级前的副本。

## 兼容性与已知限制

- 当前目录有 456 条厂商 HID 匹配规则。相同型号的不同连接、固件和接收器可能表现不同。规则数无法换算成硬件覆盖率。
- ATK ARC 01 ULTIMATE+ 的有线和 2.4G 连接、本机 Node 75 LP 的蓝牙、FreeClip 2 的蓝牙整体电量曾读到实物数据。Node 75 LP 有线 0028 和接收器 0043 仍没有可靠电量。FreeClip 2 未接入私有协议，分耳与充电盒仅在设备独立上报并标明位置时显示。
- Windows 11 原生 x64、双系统同包多设备长稳、整机休眠恢复、多屏混合缩放、实体充放电对照和 Windows 通知点击仍待实测。任务栏需要横向可见的系统任务栏和足够空间。
- [验证记录](https://github.com/SoFanzZ/PeriDock/blob/v1.2.0/docs/iteration-1.2.0.md) · [实机检查清单](https://github.com/SoFanzZ/PeriDock/blob/v1.2.0/docs/field-check.md) · [已知问题](https://github.com/SoFanzZ/PeriDock/blob/v1.2.0/docs/known-issues.md)
