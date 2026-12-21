# PeriDock · Windows x64 本地预览

**当前处于实机验证阶段。** 支持目标是 Win10 22H2 和 Win11 25H2，实际验证范围见 compatibility.md 和 known-issues.md。首版不改硬件配置。文件尚未使用商业证书签名。

## 安装、启动和退出

1. 将整个 ZIP 解压到自己有写权限的固定目录，不要只复制 EXE。self-contained 包已含 .NET 运行时，desktop-runtime 包需要先安装 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0)。
2. 双击 PeriDock.exe，无需管理员权限。左键托盘图标展开或收起，右键可以刷新、暂停全部、打开设置和退出。窗口关闭按钮只收起面板。
3. 点设备查看来源、最近成功时间和原因，调整别名、排序、阈值、静音或合并。隐藏不影响监控。暂停停止主动查询和提醒。只有确认是同一台设备时才合并连接，保留所选主设备的配置；可在详情中拆分。
4. 先退出其他电量工具再核对设备。如果需要厂商工具，使用详情中的入口。操作后关闭厂商工具，再点恢复监控。连接丢失后保留上次值，过期值不参与提醒。
5. 开机启动默认关闭，在设置中选择。移动或删除程序前先关掉该开关。退出后可替换整个目录升级，保留本地配置。卸载时关闭登录启动，右键退出，再移除自己解压的目录。个人偏好与日志在 %LOCALAPPDATA%\PeriDock，可按需保留。

## 排障

在解压后的目录打开 PowerShell。关闭桌面程序后再单独使用探测工具。默认输出不包含名称、地址、序列号或设备路径。

```powershell
.\PeriDock.Probe.exe --interfaces
.\PeriDock.Probe.exe --read
.\PeriDock.exe --background
.\PeriDock.exe --exit
```

--interfaces 仅枚举，--read 仅访问已连接蓝牙的标准服务或已识别的专用状态接口。--names 供本机核对，公开前检查是否包含个人信息。--smoke 是短暂的托盘与枚举自测，不是设备适配证明。

重新进入程序时，配置格式较新会保留原文件并进入只读模式。损坏文件以 .broken- 前缀保留副本，有备份时恢复上次设置。不要把 settings.json 或其备份公开上传。
