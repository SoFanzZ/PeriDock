# PeriDock
A lightweight, cross-brand wireless peripheral manager for Windows 10/11. Monitor battery levels, connection status, and device information for Bluetooth and 2.4GHz devices in one place.

## 本地预览

PeriDock 是 Windows 10 / Windows 11 x64 的中文托盘应用。普通用户运行，设备端只查询状态。点托盘图标查看电量，点设备可设置别名、阈值、暂停、隐藏、固定或关联连接。右键托盘可刷新、暂停全部或退出。

可选本地电量历史、按需 BLE 固件和诊断预览均可在桌面使用。未实测的 HID 试验协议默认关闭，未知设备只枚举。

**仍在开发和实机验证中。** Win10 同一托盘进程曾同时获得接收器外设的厂商读数和在线蓝牙耳机的 Windows 电量，两种包均有桌面启动记录。离线缓存不计入当前值。Win11 ARM64 的 x64 仿真已通过便携包启动及两种线程池的源码测试。关闭厂商页面后的同屏对照、Win11 原生 x64 和双系统长期验收仍待完成。

自动构建的便携包可从 [GitHub Actions](https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml) 最近一次成功的 Windows 工作流下载。解开工作流附件后，继续解压其中的 self-contained ZIP，运行 PeriDock.exe。归档保留 14 天。校验和、普通权限运行和移除步骤见[使用说明](docs/portable.md)和[双系统验收表](docs/acceptance.md)。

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

### 生成便携包

```powershell
./eng/Publish-Portable.ps1
```

用 `./eng/Test-PackageChecks.ps1` 对输出进行静态检查。跨系统核对包含在[同包验收](docs/acceptance.md)中。输出在 artifacts/distribution，默认包含运行时。可加 -FrameworkDependent 生成需要 .NET 10 Desktop Runtime 的小包。另见[安装与卸载](docs/portable.md)。

[双系统验收](docs/acceptance.md) · [适配器开发](docs/adapters.md) · [技术决策](docs/architecture.md) · [计划与进度](docs/roadmap.md) · [验证记录](docs/validation.md) · [实机兼容性](docs/compatibility.md) · [已知问题](docs/known-issues.md) · [参考与许可](docs/references.md)
