# 验证台账

## 起点

2026-12-21，Windows 10 Pro 22H2 x64 19045.6466，SDK 10.0.401，运行时 10.0.12，Git 2.48.1。仓库无可复用源代码。8 个项目还原成功。环境的沙箱账户与桌面登录账户不同，PnP 的 WMI 查询拒绝访问，改由原生接口验证。Windows 11 25H2 尚待同包复测。

## M0 本机记录 · 2026-12-21

- 普通桌面会话中枚举成功，两台蓝牙设备离线但存在 Windows 属性缓存。只读验证工具未将其作为当前读数。20:10:36 +08:00 从 373B:1303 接收器得到在线、95%、未充电。未人工确认鼠标型号与官方工具状态，不计入全套验收。
- Release 编译 0 警告、0 错误。38 项无硬件测试和 3 项 Windows 测试通过。测试渲染了空状态、主页、详情、管理、设置及 1.5 倍输出。渲染使用测试数据，未作为硬件证据。
- win-x64 自包含程序在当前 Win10 上以 --smoke 隐藏运行，创建托盘与窗口句柄、执行一次发现和读取、清理资源并以 0 退出。机器已安装 .NET，尚未覆盖干净机器。此模式不能验证鼠标点击或真实弹窗。
- 本地开发沙箱的 Schannel 与桌面登录态不同。通过本地 NuGet 包缓存补齐 SDK 引用和自包含运行时，未在项目里改变用户的全局 Git 或 NuGet 配置。在线审计仍需单独执行。

## M1 便携发布与集成

使用 eng/Publish-Portable.ps1 构建，默认包含桌面运行时。探测器共享桌面运行时引用，避免与 Win32 桌面应用发布目录中的 WindowsBase 等同名程序集冲突。打包过程对同名文件逐一校验，并核对归档入口。首个自包含包 73.92 MiB，已在解压目录确认两套可执行文件和许可文件。后续包的哈希随构建变化，见同目录的 .sha256。

CI 使用 GitHub 托管 Windows Server 2025 执行还原与 NuGet 审计、Release 构建、xUnit 和打包，保留测试记录与 ZIP。CI 不替代 Win10 / Win11 实机验收。用解压目录下的 Measure-PeriDock.ps1 可记录后台占用和有效设备计数，默认时长 8 小时。脚本在已有实例时拒绝开始，不会强行关闭其他实例。首个初始化样本与稳定阶段分开分析。

### 重跑

在仓库根目录用 PowerShell 执行。

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet build PeriDock.slnx -c Release --no-restore
dotnet test PeriDock.slnx -c Release --no-build
dotnet publish src/PeriDock.Desktop -c Release -r win-x64 --self-contained true --no-restore -o artifacts/app
dotnet publish tools/PeriDock.Probe -c Release -r win-x64 --self-contained true --no-restore -o artifacts/probe
.\artifacts\probe\PeriDock.Probe.exe --interfaces
.\artifacts\probe\PeriDock.Probe.exe --read
$p = Start-Process .\artifacts\app\PeriDock.exe -ArgumentList '--smoke' -PassThru -Wait
$p.ExitCode
```
