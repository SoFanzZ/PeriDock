# 验证台账

## 起点

2026-12-21，Windows 10 Pro 22H2 x64 19045.6466，SDK 10.0.401，运行时 10.0.12，Git 2.48.1。仓库无可复用源代码。8 个项目还原成功。环境的沙箱账户与桌面登录账户不同，PnP 的 WMI 查询拒绝访问，改由原生接口验证。Windows 11 25H2 尚待同包复测。

## M0 本机记录 · 2026-12-21

- 普通桌面会话中枚举成功，两台蓝牙设备离线但存在 Windows 属性缓存。只读验证工具未将其作为当前读数。20:10:36 +08:00 从 373B:1303 接收器得到在线、95%、未充电。未人工确认鼠标型号与官方工具状态，不计入全套验收。
- Release 编译 0 警告、0 错误。38 项无硬件测试和 3 项 Windows 测试通过。测试渲染了空状态、主页、详情、管理、设置及 1.5 倍输出。渲染使用测试数据，未作为硬件证据。
- win-x64 自包含程序在当前 Win10 上以 --smoke 隐藏运行，创建托盘与窗口句柄、执行一次发现和读取、清理资源并以 0 退出。机器已安装 .NET，尚未覆盖干净机器。此模式不能验证鼠标点击或真实弹窗。
- 本地开发沙箱的 Schannel 与桌面登录态不同。通过本地 NuGet 包缓存补齐 SDK 引用和自包含运行时，未在项目里改变用户的全局 Git 或 NuGet 配置。在线还原和审计已由 GitHub Actions 的标准还原步骤执行。

## M1 便携发布与集成

使用 eng/Publish-Portable.ps1 构建，默认包含桌面运行时。探测器共享桌面运行时引用，避免与 Win32 桌面应用发布目录中的 WindowsBase 等同名程序集冲突。打包过程对同名文件逐一校验，并核对归档入口。首个自包含包 73.92 MiB，已在解压目录确认两套可执行文件和许可文件。后续包的哈希随构建变化，见同目录的 .sha256。

CI 使用 GitHub 托管 Windows Server 2025 执行还原与 NuGet 审计、Release 构建、xUnit 和打包，保留测试记录与 ZIP。CI 不替代 Win10 / Win11 实机验收。用解压目录下的 Measure-PeriDock.ps1 可记录后台占用和有效设备计数，默认时长 8 小时。脚本在已有实例时拒绝开始，不会强行关闭其他实例。首个初始化样本与稳定阶段分开分析。

[首轮远端构建](https://github.com/SoFanzZ/PeriDock/actions/runs/50800556369) 已通过，提交 fb9fb53。Win10 本机将第一版 self-contained ZIP 解压后于 20:25:51–20:27:22 +08:00 进行短测。90.23 秒，10 个样本，12 个逻辑处理器，含冷启动的平均 CPU 0.16451%，末次工作集 86.945 MiB，私有内存 22.32 MiB，485 个句柄，正常退出。稳定阶段 1 台接收器外设有有效值，蓝牙 0 台。短测不足以判定持续增长趋势。

### M1 回归与 M2 第一批协议 · 2026-12-21

- 再次探测时同一接收器仍在，报告外设离线，未继续查询电量。未手动确认休眠或关机原因。两台蓝牙设备仍为离线。未把先前数值当作当前测量。
- 80 项无硬件测试和 3 项 Windows 测试通过，0 失败、0 跳过。新增范围包括 1,000 轮模拟断开与复现、延后提醒、错序读取、订阅迟到、共享接口交接、试验协议默认关闭、BAS 状态字段和三个 HID 协议回放。不能折算为物理断连轮次。
- 0.2.0-preview.1 依赖运行时的 ZIP 6.95 MiB，SHA-256 校验通过。解压目录执行 --smoke 返回 0。本机已装 .NET 10 Desktop Runtime。
- 仍需完成[双系统验收](acceptance.md)和[实物逐项核对](compatibility.md)。

### 接口交接的竞态修复

[提交 b9d4503 的首轮远端测试](https://github.com/SoFanzZ/PeriDock/actions/runs/50803868865) 有 1 项失败。共享接收器交接时第二个排队请求偶尔仍可进入。根因是异步取消已经标记父会话，关联令牌的回调尚未运行。新增确定性用例先阻断回调，修改前在本机重现了取消后仍进队执行。修复后取得总线锁时同时检查父令牌和当前会话归属，读取和订阅均受约束。保留原失败断言和新的时序回归。另补 BAS 状态保留位校验。限制 .NET 看到的处理器数量为 2 后，IsolationTests 连续 12 轮全部通过。

[修复后的 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50804638469) 已在 7fa0a7b 上完成还原、构建、测试和打包，原失败用例和确定性回归均通过。

### P1 本机扩展 · 2026-12-21

加入可选电量曲线、样本门槛、脱敏诊断预览和按需 BLE 固件读取。验证历史过期与清空、断连断线、别名等敏感字段不进入导出、两个独立查询者的互斥、负坐标显示器边界、固件失败不影响电池及历史图 WPF 渲染。所有设备功能数据仅用测试夹具验证，未记为新增型号。资源统计脚本另有独立合成计数器检查。

本轮本地 Release 构建 0 警告、0 错误。xUnit 98 项无硬件测试和 10 项 Windows 测试全部通过，另有 1 个合成资源统计脚本通过。两种 0.3.0-preview.1 预构建 ZIP 均已校验 SHA-256，在本机解压后以 --smoke 隐藏启动并正常退出。正式测试产物从已同步的提交重建，具体哈希随包提供。

### 后台验证与资源回收

21:02:00 +08:00 起，在本机通过 .NET 10.0.12 自包含的 0.3.0-preview.1 预构建目录运行 120.26 秒，13 个采样点，12 个逻辑处理器，含冷启动平均 CPU 0.12126%，正常退出。稳定阶段 11 个样本均有 1 台接收器外设有效、0 台蓝牙有效。与之前的离线观测合看，外设后来再次报告在线。中间未持续观察，不能归因为确定的休眠或真实唤醒。内存和句柄趋势尚待长测。

PowerShell 7.7 的采样和汇总均已执行。Windows PowerShell 5.1 对两个脚本的语法解析成功，实际调用被本机的脚本执行策略拒绝，未更改策略。桌面与 Probe 两个 EXE 均无需 PowerShell。

0.3.0-preview.2 把 .NET Recommended 分析设为默认，保留 CA1416 和警告视为错误。Debug 与 Release 各构建成功，0 警告、0 错误。每种配置运行相同的 109 个 xUnit 用例，99 个无硬件测试、10 个 Windows 契约或 WPF 测试，全部通过。资源计数器脚本的合成校验另计。自动化已覆盖通知服务抛错。另加强启动失败和注销时的资源回收，真实 Windows 注销仍需手动复测。

### 0.3.0-preview.2 验收候选

[源代码 aeb8f49](https://github.com/SoFanzZ/PeriDock/commit/aeb8f49bfa0cccf10a199e7b715a27336907ca50) 的 [GitHub Actions](https://github.com/SoFanzZ/PeriDock/actions/runs/50808219516) 还原、分析构建、测试、资源统计脚本和自包含打包均通过。以下 SHA-256 仅对应本地 ZIP。两包均已核对压缩数据完整性、x64、asInvoker、解压后逐文件内容和版本。桌面、探测器与库合计 8 个项目 EXE / DLL 在两种包中逐字节相同，运行时依赖方式不同。

| 本地验收样本 | SHA-256 | 结果 |
| --- | --- | --- |
| self-contained，291 文件，74.05 MiB | 285FAA8E0B72736500F15F234E6BE3EC0903EC926E6BD1719ADD37FD60EC1DC1 | Win10 解压自测返回 0，Probe 参数检查通过 |
| desktop-runtime，24 文件，7.02 MiB | DD1DA8B4B8ADDF949C52ADF03306C592CCC7A29329D80E1841AD6F67800A73B2 | Win10 先按 SHA-256 逐文件比对，自测返回 0，Probe 参数检查通过 |

打包检查脚本在 6 份本地构建样本上均通过，同时逐份验证错误校验值和缺少解压目录时拒绝启动。两台机器的同包命令和测试步骤见[验收说明](acceptance.md)。

[双包 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50809713863) 已通过，后续每次推送都会检查自包含和精简产物。补充五通道逻辑时钟用例后，本机 Debug 和 Release 各通过 110 项测试，0 失败、0 跳过。应用与探测工具的源代码相对 aeb8f49 不变。

### 0.3.0-preview.2 · 中断前的 Win10 记录

本地 2026-12-21 21:16:35–22:27:37（UTC+8），自包含包，12 个逻辑处理器，目标间隔 60 秒。72 次采样覆盖 4,261.334 秒。测量会话中断，没有正常退出摘要，未拼接后续记录。总 CPU 均值 0.04409%。首 5 分钟后 67 个样本均有心跳，25 个样本有接收器外设的有效电量，覆盖 7 个不同证据时间，蓝牙在线电量为 0 个。不同时间不能代替不同电量档位或人工操作核验。

稳定段句柄 534–1,200，私有内存 23.117–111.301 MiB。前后窗口中位数分别为 623 与 1,030.5 个句柄、25.947 与 107.192 MiB 私有内存。中间有阶跃，旧版未记录面板和 GC 状态。不能证明原因、稳定性或泄漏。该段数据不计入 8 小时验收。两组原定一小时的无硬件进程对照也中断于第 25 次采样，另行重新测量。

### 多通道调度回放

[ScheduleScenarioTests](https://github.com/SoFanzZ/PeriDock/blob/main/tests/PeriDock.Tests/ScheduleScenarioTests.cs) 以一分钟为步长，模拟第 0 到第 480 分钟。两条通道共用接收器，另有 BLE 键盘、固定 Windows 缓存的经典蓝牙耳机和独立的忙碌接口。健康鼠标按 3 分钟周期共查询 161 次，键盘按 15 分钟周期共 33 次，含起点。第二槽位离线的一小时内只在第 60、63、69、81、96、111 分钟复查。共享接收器并发冲突为 0，重复缓存不进入曲线，低电只提醒一次。全部使用合成数据，不能作为 5 台设备 8 小时性能或硬件验收证据。

### 0.3.0-preview.3 · 数据可靠性复查

[上一轮 110 项 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50811121286) 通过。本轮先在旧代码复现 7 个失败用例。分别涉及损坏帧改变子设备、同一零值报文重复确认、其他部件更新使待确认值回到面板、累计部件超过持久化上限、重启后系统缓存盖过直读、设备变化事件积压、暂停未取消发现。修复后再补配置往返和 Windows 来源隔离。Debug 与 Release 均通过 121 项（108 项无硬件业务测试、13 项 Windows 契约与界面测试），0 警告、0 错误。脚本统计回归通过。

在进程范围设置 `DOTNET_PROCESSOR_COUNT=2`，再分别设置 `DOTNET_ThreadPool_UseWindowsThreadPool=0` 和 `1`，对下列子集各重复 3 轮，全部通过。

```powershell
dotnet test PeriDock.slnx -c Release --no-build --filter "FullyQualifiedName~Discovery|FullyQualifiedName~IsolationTests|FullyQualifiedName~EvidenceTests"
```

故障测试替换原生入口，覆盖属性源挂起、取消后的 HID 工作、蓝牙经典通道拒绝访问。它们只证明调度和兜底逻辑，实机兼容等级不变。

### 0.3.0-preview.3 · 回调与计数器

[枚举隔离 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50814388773) 已通过。新增测试先复现 4 项故障。注册超时后收到迟到更新，超时资源释放前下一任务开始，快速重连和旧订阅注销发生重叠，注册失败后仍收到回调。修复后，Debug、Release 在默认和 Windows 线程池下均通过相同的 134 项测试（112 项业务测试和 22 项 Windows 测试）。

- 新增通知模式选择、旧事件过期、独立命名空间的单实例信号和临时异步文件句柄测试。没有模拟真实设备的通过结论。
- 两项测量测试验证只导出汇总值，更新只看当前有效部件，已有文件不覆盖。脚本检查覆盖新旧格式、托管计数器和不一致的测量时长。旧版 120 秒样本可正常重读，仍标为覆盖不足。
- 两个独立的无硬件控制台进程各执行 8 轮，间隔 90 秒，每轮 4 个持续 80 毫秒的工作项。默认线程池从首轮后的 236 个句柄到末轮 340 个，Windows 线程池从 232 到 258。均无第 0 代回收。这只说明低频短任务有线程池相关开销，无法证明桌面程序长期表现。

### 0.3.0-preview.3 · 身份、暂停和面板开销

[通知与计数器 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50815971045) 已通过。后续先复现相似型号误匹配、普通轮询反复重建列表、暂停恢复沿用试验权限。加强地址冲突校验、监控中断处理和布局更新后，本机独立输出目录还原、构建及 Debug 和 Release 全部通过。每种配置均在两个线程池下运行相同的 146 项（114 项业务测试，32 项 Windows 测试），0 警告、0 错误。一次原目录重复构建因并行的工作线程基准锁定自身 EXE 而失败，改用独立产物目录后成功。无需停止在测进程。

同机合成布局对照取 4 轮中的后 3 轮中位数。每轮准备 120 帧、每帧 5 张有固定 ID 的测试卡片，调用视图模型和 WPF 布局，未调用设备层。基线每轮更换列表 120 次，优化后 0 次。下表测 UI 线程累计分配和进程 CPU 时间，不能换算成常驻内存或 8 小时 CPU 百分比。

| 版本 | 每轮 UI 线程分配 | 进程 CPU 时间 |
| --- | --- | --- |
| 优化前临时测试程序 | 125.609 MiB | 2140.6 ms |
| 复用卡片后，同一测试程序 | 21.870 MiB | 671.9 ms |
| 仓库内可重跑的布局工具 | 21.874 MiB | 734.4 ms |

```powershell
dotnet run --project tools/PeriDock.Benchmarks -c Release --no-build -- --panel
```

线程池对照用 `--workers`，每轮间隔 90 秒，共 8 轮。加 `--hour` 改为 41 轮。开发过程中要并行编译时，先把这个工具发布到独立目录再运行。测试结束前保留该目录。计时和分配随运行环境变化，持续集成只断言行身份和最终数据。

```powershell
dotnet publish tools/PeriDock.Benchmarks -r win-x64 -c Release --self-contained false -o artifacts/workers
$env:DOTNET_ThreadPool_UseWindowsThreadPool = '1'
./artifacts/workers/PeriDock.Benchmarks.exe --workers
```

在新开的 PowerShell 会话中将环境变量改为 `0` 可以对照默认实现。测试只对当前终端的子进程生效。

### 0.3.0-preview.3 · 连接切换和首条通知

[身份与布局 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50818322968) 通过。旧代码先复现扫描中途移除、同路径快速拔插、注册早期首帧遗漏、暂时失败后无法手动重试。新用例还覆盖注册期突发 33 条消息、过期回调、多部件部分成功后拒绝或取消、暂停空状态和只复查可见离线接收器。

本机 Debug 和 Release 各在默认和 Windows 线程池下通过相同的 160 项（121 项业务测试、39 项 Windows 测试），0 警告、0 错误。另将进程可见的处理器数设为 2，发现、隔离、证据、订阅、通知和调度用例在两种线程池下各重复 3 轮通过。合成性能报表测试通过。以上为模拟时序和契约检查，实际拔插、蓝牙射频与通知送达仍按验收表单列。

### 0.3.0-preview.3 · 校时回归

[连接边界 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50820788625) 通过。测试使用可独立前进的计时器与可调整的日期时钟，没有更改 Windows 系统时间。新用例分两批复现 7 个问题。日期校正会影响轮询和复查频率，未来的旧数据可能挡住新值或使零值无法再次确认，已过期的低电量与重连后未变化的系统缓存也可能再次进入当前值。另核查通知时刻和面板时间异常提示。

修复后本地 128 项业务测试和 41 项 Windows 测试在 Debug、Release 和两类线程池的 4 种组合中分别通过，构建 0 个警告、0 个错误。首次尝试用例时的失败属于可控时钟回放。

### 0.3.0-preview.3 · 资源统计与中断保护

[校时回归 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50822051781) 通过。本次新增面板切换计数，不记录操作内容。测量工具会排除可见、未知或区间内打开又收起面板的样本对，单独计算纯托盘区间。旧文件缺少可见性字段时保留空值。

先用总时长 8 小时且只有 3 个点的合成记录复现预热期空档遗漏。修复后会识别 28,740 秒空档，标明覆盖不足。新增中断模式只读取 CSV，不创建退出摘要。4 种组合分别通过 170 项 xUnit 测试（128 项业务、42 项 Windows），合成统计测试通过。实机中断段按上方的部分数据单列。

### 0.3.0-preview.3 · Win10 便携包核对

[提交 4e1273c](https://github.com/SoFanzZ/PeriDock/commit/4e1273cc17fced735045a8511dae994ea6b79c47) 的 [Windows CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50840072561) 通过。预览包由本地已同步工作树构建。两种归档逐文件校验通过，桌面、探测器与四个库共 8 份项目二进制散列相同。在 Windows 10 Pro 22H2 x64 开发机上分别隐式创建面板和托盘、执行一次发现与读取、正常退出。两包 Probe 帮助可执行。本地归档与 CI 归档应分别核对校验值。

| 本地 ZIP | SHA-256 | 文件数 | 自测退出码 |
| --- | --- | --- | --- |
| 自包含，74.08 MiB | C5B5477AB1312B9A0F298F02CF30D867A1EF26A98BE52C2EC9074AC798EF95EE | 291 | 0 |
| 依赖 Desktop Runtime，7.04 MiB | 656D7E8E3F5DEE9B194C943C2F9A522113309330B1DDCC7343CB1EEFC0586E19 | 24 | 0 |

2026-12-21 23:58:56（UTC+8）单独执行自包含 Probe --read。USB、经典蓝牙、BLE 枚举正常。接收器报告外设在线，实读 **80%，未充电**，供电来源未知。该协议的时间由主机在查询后记录，无法据此推断传感器内部更新时间。经典耳机和 BLE 键盘均离线，系统缓存未计为当前读数。未确认品牌工具是否同时运行。桌面长期测量启动时 Elevated 为 false。

### 五通道恢复对照

[MonitorSoak](../tools/PeriDock.Benchmarks/MonitorSoak.cs) 限开发工具，使用固定逻辑时钟、内存中的虚拟设备和无系统弹窗的通知接收器。每次运行 481 个步骤，涵盖同一接收器的两个槽位、支持订阅的键盘、只有系统缓存的耳机和间歇占用的独立接收器。每 48 步插入一次键盘移除和一次全局暂停，向已注销的回调注入过期值。检验当前值、独立通道、低电提醒次数、互斥和订阅回收。

快速模式在两种线程池分别通过 10 次重连、10 次恢复、10 次提醒、21 个订阅回收和 0 个并发冲突。CI 只跑快速模式。慢速模式在逻辑步骤之间按实际分钟节奏等待，用于观察运行时回收。两种模式都不访问设备、不使用真实用户配置、不计入实机 A9 或 A10。

```powershell
dotnet run --project tools/PeriDock.Benchmarks -c Release -- --soak
dotnet publish tools/PeriDock.Benchmarks -c Release -r win-x64 --self-contained false -o artifacts/soak
./artifacts/soak/PeriDock.Benchmarks.exe --soak --real-time
```

### 0.3.0-preview.4 · 面板和版本可追溯性

[五通道对照 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50841360363) 已通过。在 Win10 运行中的 preview.3 上，记录到面板可见性切换。自动化工具未返回可操作的独立窗口，无法核实实际鼠标路径或托盘点击，A2 仍待测。

在测试进程内通过真实 WPF 绑定找到设备卡片和按钮，执行其命令并检查参数。未载入的详情、设置控件从主页面的可视树排除。覆盖刷新、暂停、重试、保存、编辑中刷新不丢别名、切换诊断预览和返回。初版对“主页面没有详情控件”的断言失败，改用条件模板后通过。额外检查设置页、脱敏报告和 Probe 呈现同一预览编号，不输出提交元数据。

每组分别启动 3 个进程运行 --panel，含 120 帧 × 4 轮合成布局。创建 MainWindow 时 UI 线程分配字节数的中位数由 2,817,192 降为 1,829,088（约 35.1%）。末轮句柄分别为 516 和 367。该测试只构造一个窗口并离屏渲染，未启动实际托盘或访问硬件，不能据此推断常驻内存。Debug 和 Release 在两类线程池各通过相同 171 项测试（129 项业务、42 项 Windows），0 警告、0 错误。Probe --version 与 --help 返回成功。

### 0.3.0-preview.4 · 记录归属检查

[页面和版本 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50842471467) 通过。本机用 Release 输出、preview.3 自包含和精简目录分别运行 Test-MeasurementReport.ps1 -ProgramDirectory。已覆盖主 DLL 不匹配、适配器不匹配、运行期间文件变化及 CPU 汇总异常。8 份既有 ZIP 的静态与反例测试通过。

用原 ZIP 重新解压 preview.1，120 秒真实采样只通过 DesktopDllOnly 核对。把相同记录指向 preview.3 目录时被拒绝。未改动原始数据或补写结束摘要。

### 0.3.0-preview.4 · 配置和拆分回归

[记录归属 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50843666147) 通过。使用临时目录和模拟设备复现以下问题，未更改用户设置。

- 旧版别名或键包含截断的 UTF-16 字符会导致迁移异常。版本字段大小写和重复声明可能使新版配置被替换。修复后验证原件保留、备份不被改写及旧版大小写兼容，存储测试 23 项通过。
- 模拟设备两个连接，暂停后拆分并强制刷新，修复前读取次数从 2 增到 4。修复后保持 2 次，重建监控并调换发现顺序后仍暂停，固定项和别名各只有一个。手动合并撤销仍恢复独立设置。此用例不证明真实设备具备可跨连接识别的身份。
- Debug 和 Release 分别在默认与 Windows 线程池通过相同的 183 项测试（141 项业务、42 项 Windows）。Release 构建零警告，资源报告反例通过。

### 0.3.0-preview.4 · 多电池状态一致性

[配置和拆分 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50844487873) 通过。依据[蓝牙规范与 Windows API](references.md)新增 11 项测试。回放覆盖混排、重复、缺失、非 SIG 描述、2BED 标识冲突、标签丢失、历史键、通知去重和详情显示。完整读取缺失低电部件时，保留上次电量与原时间，移出低电提醒及最低值。部分通知不会清掉别的电池。

Debug 和 Release 在两类线程池各通过相同 194 项测试（151 项业务、43 项 Windows），Release 构建零警告、零错误。两种线程池的快速五通道回放均关闭 21 次订阅，未发现同一总线重叠查询。探测工具可输出枚举化的位置，未使用在线耳机核验，不能据此确认具体型号。

### 2026-12-22 · Win10 同一进程的两类有效设备

本地时间 UTC+8。preview.3 自包含包的正常后台模式，Win10 Pro 22H2 19045.6466。依据本机设置中已保存的来源、百分比与证据时间，同一分钟采样中的通道计数、最后证据秒交叉核对。未上传配置、原始采样或设备标识。

| 时间 | 现象 | 判定 |
| --- | --- | --- |
| 00:18:08 | 经典蓝牙已连接，Windows 仍返回此前离线的 60% | preview.3 误把首次在线重读列为有效。剔除此点 |
| 00:19:37 | Windows 属性更新为 100% | 首个有别于缓存的系统电量，未提供传感器时间 |
| 00:24:58 与 00:25:23 | 同一 ZIP 的 Probe 仅枚举，确认经典蓝牙耳机在线及已登记的 HUAWEI FreeClip 2 名称匹配，Windows 均为 100% | 同一数值复核，不重复计为独立电量点。BLE 键盘仍离线 |
| 00:28:37 | 373B:1303 接收器新取得 80% | 厂商读数，与耳机独立 |
| 00:29:06 | 同一进程上次刷新于 00:28:37，采样记录有效蓝牙 1、接收器 1，时间分别对应上述 100% 和 80% | 证明后台同时持有两个有效值。面板处于隐藏状态，未核对网页、厂商工具与界面，A3 未通过验收 |

### 0.3.0-preview.4 · 蓝牙重连缓存

[多部件 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50845514011) 通过。将约 89 秒的缓存窗口抽象为先后事件。回归用例修复前实际得到 60 而预期为空。修复后标注“等系统更新”，变为 100 后再参与排序。还检查快速重连、重启、连接期间恢复到上一次读数、真实 0%、BLE 直接复核零值、设置读写和面板展示。未主动断开任何设备。新版仍待相同实物重连验证。

Debug 和 Release 在默认及 Windows 线程池均通过相同 200 项测试（156 项业务、44 项 Windows），Release 零警告、零错误。快速五通道回放在两种线程池下均通过。

### 0.3.0-preview.4 · 平台核验入口

[蓝牙缓存 CI](https://github.com/SoFanzZ/PeriDock/actions/runs/50846850381) 已通过。本机运行新版 Probe --platform，Win10 19045、.NET 10.0.12、X64 宿主与 X64 进程，未提升。8 份旧包均通过静态校验，错配校验值、缺少解压目录和 x64 误作 ARM64 主机的反例均被拒绝。Win11 兼容性作业另列。

### 2026-12-22 · Win11 ARM64 补充记录

[首次同工作流取包自检](https://github.com/SoFanzZ/PeriDock/actions/runs/50847849509/job/156938018608) 通过。构建作业使用 Windows Server，第二个作业使用 Windows 11 Enterprise 客户端 26200、ARM64 宿主、x64 进程，.NET 10.0.16。进程已提升。归档与解压目录 292 个文件逐个比对通过，桌面 --smoke 退出 0。未以此替代原生 x64 及普通用户验收。

- 提交 1d465f2，工作流归档 PeriDock-win-x64-20，自包含 ZIP SHA-256 为 05E995084049E104D23D636988D0C378FF01D4A5FD26328869B45902BA356980。精简 ZIP 为 B8B525D83FB254F4DE5886A9CFACDAF734C0E6B552DAB58755473BCA8BA02E6C。
- 本机 Win10 从 GitHub 取回同一归档，核对总长度、外层与内层 SHA-256、逐文件内容及提交号。两种包的 8 个项目二进制文件完全一致。两边 Probe --platform 均启动，未提权，宿主与进程为 x64。自包含包报告运行时 10.0.16，精简包使用本机 10.0.12。此处尚未运行同包 Win10 桌面自检。
- 后续 Win11 作业在原始便携包自检完成后，另外使用 x64 SDK 还原和执行源码测试。源码测试和原压缩包的启动结果分别记录。

### 2026-12-22 · 接收器队列回收竞态

[构建 21](https://github.com/SoFanzZ/PeriDock/actions/runs/50849138931) 在 Windows 线程池复测时报 ReceiverLocksDrainOnlyAfterLastLateWorkAndAllWaiters 失败，后续 ARM64 作业跳过。旧流程第二轮只输出失败方法，无法从该次日志判定是哪一条断言。新流程保留两轮测试的详细结果。

本机重放同一顺序，取消等候第一个请求的调用方，第二个请求排队，最后允许第一项工作真正返回。每种线程池 200,000 次，另穿插每批 256 个独立总线的回收。修复前默认线程池出现 15 次、Windows 线程池出现 2 次最后一个请求返回后总线计数仍非零，未观察到重叠执行。修复后同一驱动各运行 200,000 次，以上计数均为 0。仓库内可重复的独立工具另在两种线程池各跑 200,000 次，均通过。属于模拟并发，未访问硬件。

```powershell
dotnet run --project tools/PeriDock.Benchmarks -c Release -- --handoff --stress
```

不加 --stress 执行 4096 轮，持续集成覆盖两类线程池。增加等待者被取消时不得释放前序占用的回归。Debug 和 Release 两种线程池均通过 201 项测试（157 项业务、44 项 Windows），快速五通道回放通过。此前本机从 cddfba1 构建的 preview.4 两个 ZIP 可复现旧代码，只作对照。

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
