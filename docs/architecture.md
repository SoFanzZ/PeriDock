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

显示值只来自当前有效部件，失联继续显示带原时间的历史。键盘 35 分钟、其他设备 10 分钟过期。系统属性不冒充传感器时间。以蓝牙通道为单位保留最近的离线属性值，断连通知即记录，重启可恢复。重连时同值只能作缓存展示，已连接 BLE 可尝试 BAS。系统数值变化或直接读取成功后解除该通道标记。低电与紧急按设备和部件去重，状态未知时静默。设置、提醒阶段和最近证据经容量 1 的合并队列保存，原子替换并保留上一版，未来版本只读。读取文件时在同一文件句柄上限长。先核对顶层 schema 和旧版 version，按大小写不敏感处理。任一声明高于支持版本即转只读，其他冲突或损坏保留原件并尝试备份。

手动拆分恢复独立通道各自的设置。若协议给出了跨通道身份，拆分后保留其中一条连接使用原身份的固定、别名与提醒记录。其余没有独立设置的连接继承阈值、静音与暂停等选项，避免意外唤醒设备。当前真实接收器的槽位标记只在本机该接收器内有效，不用于跨通道自动归并。

## ADR 003 · 按需详情和本地数据

- 已连接 BLE 的固件读取需单独点击，按 [DIS 1.2](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/DIS_v1.2/out/en/index-en.html) 仅访问 180A 下的 Firmware Revision String 2A26。名称和 USB 修订号不参与推断。可选能力读取共享同一通道锁，信息只在当前会话有效。绝不请求序列号。
- 历史默认关闭。当前规模限制在 24 条通道部件序列，每条每 10 分钟至多一点，保留 1 或 7 天。使用独立 history-v1.json 和后台原子替换，文件上限 4 MiB。先用运行时内置 JSON，避免给有限的曲线引入额外本机数据库依赖。如以后需要长期检索，再评估 SQLite 和迁移成本。配置和历史分别写入，历史损坏不影响电量监控。
- 只记有时间依据的实测百分比。Windows 属性、档位和电压不转换成趋势点。不同部件、身份和物理连接分开，来源、充电状态改变、断连或长时间缺样后断开连线。估算只看最近 24 小时的连续明确放电段。至少 6 个采样点，覆盖 2 小时以上，至少三次下降且累计至少 5 个百分点。按该段平均下降速度外推，超过 30 天的外推不显示。只把结果作为当前使用条件下的估计。
- 诊断采用字段白名单，划分匿名序号和通道，只有版本、品牌类别、连接、错误、来源、部件数和时间区间等状态。没有原始时间戳、标识、别名、固件文本、地址、路径或电量数值。用户先预览，再在系统对话框选择本地文件。保存的是已预览的文本，无网络上传。
- 桌面和 Probe 使用会话内命名互斥对象保护同一个物理 HID 接收器，涵盖整段链路和电量查询。最后一个等待者和实际工作者退出后释放调度锁。保留最近 64 条未管理的离线连接，已配置的设备独立保留。只在窗口可见时重绘设备列表。
- 托盘面板使用 [GetDpiForWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getdpiforwindow) 和 [SetWindowPos](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos) 按物理像素在目标屏幕工作区定位。跨屏后重新计算 DPI，失败时回退主屏幕。

## ADR 004 · 隔离系统枚举和读数证据

- 系统属性、USB、经典蓝牙和 BLE 的原生调用各有独立互斥范围，沿用与设备读取相同的 QueryRunner。属性最多等待 3 秒，超时后仍可返回已配对端点，在线 BLE 仍可尝试 BAS。其他来源各 6 秒。即使原生调用无法立即中止，下一次扫描也不会在同一来源再开一个实际调用。迟到的路径表不对外发布。
- 扫描中收到连续事件时保留一次后续发现，保留显式刷新目标。暂停时取消发现，旧结果不进入新会话。
- 适配器上报的在线帧在更改接收器绑定前检查部件数量、时间、值域以及部件名的唯一性。一条通道累计最多 32 个部件，与配置校验一致。高电量突降至 0 时，复核需有更新的时间依据。单个部件待确认不影响其他部件。
- GATT 直读会记住当时被替代的系统电量。后续系统仍返回这一数值时，不让它覆盖较新的直接读数或刷新证据时间。该信息随最后一次读数保存在可选字段中，兼容旧配置，无需迁移。历史和诊断不记录该字段。

## ADR 005 · 订阅生命周期

每条物理通道的查询和订阅清理共享同一串行队列。调用者到达时限就可以返回，真实工作仍保留队列位置，迟到的资源由完成工作的一方释放。只接收当前会话成功注册后的回调。由旧会话注销的 CCCD 写入必须先结束，新会话才可建立订阅。

优先使用 GATT Notify。设备只提供 Indicate 时按其声明订阅。两者都不支持时回退轮询。Windows [事件时间](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.genericattributeprofile.gattvaluechangedeventargs)指主机收到变化的时刻，回调执行时间单独记录。无法从此字段推断外设内部采样时钟。早于当前会话或晚于处理时刻的事件被丢弃。

## ADR 006 · 更新边界和界面开销

- 同一刷新内只构造一次设备快照，提醒、托盘、历史和面板使用相同的时间与有效值。后台只在有窗口展示时绑定行。WPF 按稳定设备 ID 保留行对象，只有列表顺序、成员或可见性变化时才重新绑定集合。数值更新走属性通知，保留键入中的编辑。
- 蓝牙电量先核对地址。按容器兜底时发现地址冲突、容器含多个地址或电量不一致，放弃该系统属性。在线 BLE 仍可按需读取标准服务。HID 只在完整产品名与描述符同时符合时进入相应入口。试验协议不会跨越停止侦听的时段。
- [权限观测](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-token_elevation)只在显式测量模式启动时查询当前执行身份是否提升，访问范围为 Query。结果可为空。无需记录账户名或身份标识。该值不证明系统中没有预装运行时。
- 用 [PeriDock.Benchmarks](../tools/PeriDock.Benchmarks) 隔离测试界面布局与空闲工作线程，两种回放都不访问设备，不进入发布包。真实进程测量和回放分开记账。

## ADR 007 · 在连接边界隔离回调

- 设备增加和属性变化合并后重扫。[移除事件](https://learn.microsoft.com/en-us/uwp/api/windows.devices.enumeration.devicewatcher.removed)和[变更字段](https://learn.microsoft.com/en-us/uwp/api/windows.devices.enumeration.deviceinformationupdate)中明确的蓝牙断连立即使对应会话失效。平台只向应用层提供与枚举一致的匿名接口键。扫描中途收到的移除记录只作用于本轮。同路径再次出现时重新建连，不能继承试验通道许可。
- 主面板打开时，可以提前复查接收器在位且子设备明确离线的可见普通通道。离上次尝试至少一分钟，暂停、隐藏、未授权、试验通道和蓝牙不触发。后台退避不变。
- 一个订阅尝试对应一个回调身份。确认前最多暂存最近 32 个事件，只有拿到有效订阅才依序应用。中途拒绝、超时或移除都丢弃。多个声明可通知的电池部件有一项配置失败就撤销本次配置，退回正常轮询。暂时失败允许手动重试。只读特征不写 CCCD，同一连接不反复试探缺失的通知能力。

## ADR 008 · 调度和时间戳

应用使用 [TimeProvider 计时器](https://learn.microsoft.com/en-us/dotnet/api/system.timeprovider.getelapsedtime?view=net-10.0)计算实际经过时长。扫描间隔、查询退避、面板复查冷却和蓝牙订阅时长与系统日期分开。所有展示、诊断和跨进程数据仍使用原始读数的绝对时间。

已取得的读数同时检查绝对时间和本进程中经过的时长。时钟回拨后，未来的数据不参与排序和提醒，不能挡住新的实测值。重复系统属性保留首次证据，断连后重新读到同一缓存也不能延长有效期。单调计时器只在本进程使用，不写入配置文件。重新启动时仍需依赖系统时钟与实际读取。

## ADR 009 · 可复核的资源样本

测量功能只在指定 --measure 时启用。应用发布匿名心跳，采样脚本独立读取进程资源。用可见性切换计数剔除两个采样点之间短暂打开面板的时段。即使没有结束摘要，仍可只读统计剩余 CSV。缺失的退出、权限和界面状态不会推定为成功、普通权限或空闲。

## ADR 010 · 独立计时对照

开发工具的五通道回放固定逻辑时钟，使默认线程池和 Windows 线程池接收相同的输入。快速模式在构建时验证不变量，按分钟执行的版本另外记录进程资源、回收和订阅次数。回放程序只在工具目录运行，不随便携包分发。

## ADR 011 · 按需创建页面

首页复用设备列表。设置和设备详情通过一个 WPF 内容控件按导航状态选择模板，离开时卸下表单。输入值保存在视图模型里，遥测刷新不会重建当前编辑的页面。程序和探测器共用公开版本号。诊断只允许三段版本号及已知的预览序号，不包含构建后缀或代码版本散列。

## ADR 012 · 测量与版本对应

默认不启用测量。启用后，在计时区间外核对关键文件的 SHA-256。精简版固定 10 项，自包含版再核对 coreclr 和 PresentationFramework。复查只从程序目录中预先指定的文件读取，报告内容不能指定读取路径。完整 ZIP 仍独立执行归档与逐文件对照。旧记录只有主 DLL 证据，保留其较低的核验范围。

## ADR 013 · 接收器队列交接

每条总线有独立信号量，所有者和排队者各持一个引用。队列交接时，释放信号量与移除前一位使用者的引用都在同一把短锁内。等待被取消的调用只退还引用。真正的设备 I/O 和等待都在锁外进行。已经超时的调用在原生工作完成前仍占用该总线。

## 资料

[WinRT 桌面目标框架](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/winrt-apis-desktop-apps) · [.NET 安装与支持范围](https://learn.microsoft.com/en-us/dotnet/core/install/windows) · [Win10 版本](https://learn.microsoft.com/en-us/windows/release-health/release-information) · [Win11 版本](https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information) · [设备容器](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/devpkey-device-containerid) · [DeviceWatcher](https://learn.microsoft.com/en-us/uwp/api/windows.devices.enumeration.devicewatcher) · [GATT Client](https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/gatt-client) · [BAS 1.1](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) · [键鼠集合](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/keyboard-and-mouse-hid-client-drivers) · [HID 读取](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/obtaining-hid-reports) · [托盘通知](https://learn.microsoft.com/en-us/windows/win32/shell/notification-area)。
