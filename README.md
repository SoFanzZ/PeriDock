# PeriDock
A lightweight, cross-brand wireless peripheral manager for Windows 10/11. Monitor battery levels, connection status, and device information for Bluetooth and 2.4GHz devices in one place.

## 本地预览

PeriDock 是 Windows 10 / Windows 11 x64 的中文托盘应用。普通用户运行，设备端只查询状态。点托盘图标查看电量，点设备可设置别名、阈值、暂停、隐藏、固定或关联连接。右键托盘可刷新、暂停全部或退出。

**仍在开发和实机验证中。** Win10 已完成一次接收器鼠标实际读取和桌面冒烟。离线蓝牙缓存不计入当前值。Win11 和双系统长期验收待测。

### 从源码运行

安装 .NET 10 SDK（10.0.400 或同系列更高稳定版），在 Windows x64 的 PowerShell 运行。

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet build PeriDock.slnx -c Release --no-restore
dotnet test PeriDock.slnx -c Release --no-build
dotnet run --project tools/PeriDock.Probe -c Release --no-build -- --interfaces
dotnet run --project src/PeriDock.Desktop -c Release --no-build
```

Probe 默认仅检查系统属性和 USB 描述符。加 --names 在本机查看名称，加 --read 才进行白名单状态查询。请勿分享可能含个人信息的名称。桌面版用 --background 隐藏启动，--exit 正常退出。启动项默认关闭，设置位于当前用户 LocalAppData 下的 PeriDock 目录。

### 生成便携包

```powershell
./eng/Publish-Portable.ps1
```

输出在 artifacts/distribution，默认包含运行时。可加 -FrameworkDependent 生成需要 .NET 10 Desktop Runtime 的小包。另见[安装与卸载](docs/portable.md)。

[双系统验收](docs/acceptance.md) · [适配器开发](docs/adapters.md) · [技术决策](docs/architecture.md) · [计划与进度](docs/roadmap.md) · [验证记录](docs/validation.md) · [实机兼容性](docs/compatibility.md) · [已知问题](docs/known-issues.md) · [参考与许可](docs/references.md)
