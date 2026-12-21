# 设计决策与边界

## 2026-12-21 · ADR 001

项目名沿用仓库 PeriDock。起点是 main 上的 c3db9c1，仅有项目简介和 Visual Studio 忽略规则，无既有采集代码。采用 C#、.NET 10、WPF、MVVM 和 xUnit。普通用户单实例、托盘常驻、窗口按需显示。需要硬件设置时交还接口，跳转到固定的厂商入口。首版只读状态，无浏览器、云账号、注入、驱动、自动配对或固件操作。

| 决策 | 依据与代价 |
| --- | --- |
| 桌面与平台使用 net10.0-windows10.0.22621.0，最低 API 10.0.19041.0 | 本机 Win10 Pro 22H2 x64 19045.6466，SDK 10.0.401，运行时 10.0.12，Windows 合约包 10.0.22621.57。保留 CA1416 为错误。更高版本 API 必须守卫，视觉效果用两套系统共有的 WPF 能力。 |
| Win10 22H2 x64 与 Win11 25H2 x64 等级相同 | 两者使用同一 win-x64 自包含产物和相同验收表。编译成功不代表两套环境实机通过。微软的 Win10 支持范围有限，需定期复测运行时补丁。 |
| 一个进程，组合根注入内置适配器 | 不需要动态加载不可信插件。通过接口隔离异步、存储、时间和传输。测试工具和桌面共享同一采集实现。 |
| 系统蓝牙属性优先，已连接 BLE 才可访问 BAS | 属性可能是缓存，保留首次观察和采样时间的区别。服务缺失不强连，多个服务独立编号。 |
| HID 先读描述符，按白名单选择专用接口 | 不能只凭品牌或 VID 发送查询。未匹配时不读输入报告，不写报告，不把接收器当成鼠标。 |
| WPF + 系统托盘 | 无常驻 WebView。Windows 自身管理勿扰和通知权限，降级后仍可查面板。配置原子替换并保留备份，诊断采用固定字段。 |

## 依赖方向

- Core 只含身份、通道、能力、部件、状态与端口契约，目标 net10.0。
- Application 依赖 Core。负责会话、选择可信值、刷新、分组、设置、告警。
- Adapters 依赖 Core。只处理型号、协议和传输抽象，允许在无设备环境回放。
- Windows 实现系统发现、蓝牙、HID 和系统服务。向应用提供实现。
- Desktop 负责生命周期、托盘和视图模型。Probe 为独立命令行入口。
- Tests 分为无硬件业务测试和 Windows 平台契约测试。只有真实设备记录可提升兼容等级。

## ADR 002 · 故障隔离与能耗

经典蓝牙、BLE 和 USB 分别执行有截止时间的发现，共享一次蓝牙 PnP 属性快照。局部失败保持其他通道可用。DeviceWatcher 事件合并 650 毫秒，约一分钟兜底发现，发现不等同于发厂商命令。正常鼠标 3 分钟、键盘 15 分钟，已订阅的短周期设备降到 8 分钟。离线蓝牙无主动查询。接收器子设备离线只复查链路，3–15 分钟退避。忙碌、拒绝与未响应独立退避，最长 60 分钟。

Application 为每条连接维护会话，每个实际接收器共享一把异步锁。查询 6 秒上限，HID 单次交换另有 800 毫秒预算。即使原生工作延迟结束，仍持有接收器锁，过期回复不写入新会话。强制刷新、系统属性变化、订阅推送、移除和换绑分别校验来源。交接给官方工具先等待旧任务退出，只暂停对应接口。锁屏、睡眠和手动暂停独立计数。

显示值只来自当前有效部件，失联继续显示带原时间的历史。键盘 35 分钟、其他设备 10 分钟过期。系统属性不冒充传感器时间。低电与紧急按设备和部件去重，状态未知时静默。设置、提醒阶段和最近证据经容量 1 的合并队列保存，原子替换并保留上一版，未来版本只读。

## 资料

[WinRT 桌面目标框架](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/winrt-apis-desktop-apps) · [.NET 安装与支持范围](https://learn.microsoft.com/en-us/dotnet/core/install/windows) · [Win10 版本](https://learn.microsoft.com/en-us/windows/release-health/release-information) · [Win11 版本](https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information) · [设备容器](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/devpkey-device-containerid) · [DeviceWatcher](https://learn.microsoft.com/en-us/uwp/api/windows.devices.enumeration.devicewatcher) · [GATT Client](https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/gatt-client) · [BAS 1.1](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) · [键鼠集合](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/keyboard-and-mouse-hid-client-drivers) · [HID 读取](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/obtaining-hid-reports) · [托盘通知](https://learn.microsoft.com/en-us/windows/win32/shell/notification-area)。
