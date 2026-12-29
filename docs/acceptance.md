# 双系统实机验收

每个候选版本单独留档。两台机器使用同一份 self-contained ZIP，核对 SHA-256，记录完整构建号、处理器逻辑数量、适配器与驱动、供电方式、应用版本和固件。表中的“待测”包括只有非同包、合成测试或部分前置证据的情况。当前进展见[验证台账](validation.md)。

2.0.0 的原生双系统、真实设备续航和同包验收仍待完成。请按[2.0 验收计划](coverage-beta11.md)记录新样本。下文的历史验收目标为 [1.2.0 正式版](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0)的自包含 ZIP。请核对[分发记录](distribution.md)。本机离线测试、Windows Server 安装与 Windows 11 ARM64 上的 x64 仿真分别记录，不计作原生双系统硬件验收。历史版本的散列与结论不能用于本版。软件回归见[本次记录](https://github.com/SoFanzZ/PeriDock/blob/v1.2.0/docs/iteration-1.2.0.md)。

## 早期候选包与实机记录

**本地 1.2.0-preview.4 单独跟踪。** 本轮 Windows 10 x64 上的离线测试、模拟外设和离屏界面检查不计作同包实机验收。后续请使用同一份新版自包含包与对应散列，按[实机验证清单](field-check.md)核对状态、电量、重连、任务栏和提醒。未经授权的厂商试读、通知设置和睡眠测试跳过并记录。

**本地 1.1.0-preview.4 另行验收。** 两台机器应使用[本轮记录](distribution.md)中的同一份自包含包，核对文件名、SHA-256 和版本。Windows 10 已完成启动自检和两轮监听检查，原生 Windows 11 x64 待测。下文 1.0.0-preview.1 的示例文件名与散列仅用于旧包。优先核对以下场景。

1. 在同一键盘的有线、蓝牙和接收器间切换，原分组和偏好不变。在线但没有电量时，不能沿用其他连接的百分比、充电标记和提醒。
2. 同名接收器分别用型号搜索和插拔查找核对。标准 USB 电量读取只在明确允许后执行。拔插、锁屏或暂停后检查授权已失效。
3. 手柄档位、耳机部件、充电标记分别以能独立核对的实物为准。无法确认的项目保持待测。
4. 在不同 DPI 的屏幕间打开和收起面板，检查错误输入框、任务栏位置编辑、长提示、搜索与右键菜单。用真实系统配色复核高对比度。

下表保留此前的观察，其中“1.0 同包”指当时的 `1.0.0-preview.1`。正式版的双系统同包项目仍需逐项复测，不能直接沿用历史结果。

| 编号 | 用普通账户执行并留证 | Windows 10 22H2 x64 | Windows 11 25H2 x64 |
| --- | --- | --- | --- |
| A1 | 干净环境解压同包，无 SDK、无手动补依赖。启动、退出及二次启动，无 UAC 提权 | 1.0 同包普通权限启动、退出和二次启动通过。开发机已装 SDK，干净环境待测 | 待测 |
| A2 | 左击托盘、右键菜单、关闭收起、双启动单实例、100/150/200% 缩放及负坐标屏幕 | 1.0 同包后台双启动、信号打开与面板收起通过。托盘点击、缩放与多屏待测 | 待测 |
| A3 | 关闭厂商工具与网页，蓝牙和接收器同屏各取得两次独立新读数，分别断开时另一台仍可刷新 | 1.0 同包三卡同屏。用户确认已关闭厂商工具与网页。接收器拔出后键盘继续更新，键盘断电时鼠标继续更新。鼠标 55% → 50%，键盘多次读到 100% | 待测 |
| A4 | 按设备确认类型、别名、排序、固定、隐藏、暂停、恢复、静音、合并与撤销。重启且只接一条连接时也可拆分，另一条回归时配置仍在 | 待测 | 待测 |
| A5 | 系统允许通知时实测低电及紧急。全屏、锁屏、静音或禁用通知时不打扰，恢复时复核状态。多台同时低电时先发紧急项，其他项重新核对。点击通知回到对应设备 | 1.0 同包，系统通知总开关关闭。临时提高阈值触发低电标记，未见横幅，已恢复原阈值。程序误记已提醒，需复测开关、横幅与点击 | 待测 |
| A6 | 开启登录启动，注销后登录验证托盘单实例，再关闭并重登验证不自启 | 待测 | 待测 |
| A7 | 热插拔、接口占用、权限拒绝、网页交接及逐接口恢复，单独暂停的设备不自动恢复，无僵死句柄或额外通知 | 1.0 同包监听启停两轮，接收器实物拔插两轮均恢复读数。仍需核验接口占用、权限拒绝与网页交接 | 待测 |
| A8 | 外设休眠、关闭、系统锁屏及系统睡眠再唤醒，断开期间上次证据时间不变 | 1.0 同包鼠标和键盘关机后均收起电量，离线样本的旧读数时间未推进。外设休眠需补逐轮对照，锁屏与电脑睡眠待测 | 待测 |
| A9 | 10 轮真实断开与恢复，逐轮记录恢复耗时、读数、异常和其他设备状态 | 1.0 同包 6 轮能对应实物动作和界面变化。另有 2 轮用户确认的休眠，待逐轮取证。电脑睡眠未测，恢复延迟待测 | 0/10 |
| A10 | 3–5 台真实设备运行 8 小时，确认空闲平均 CPU 小于 0.5%，私有内存和句柄无持续增长 | 1.0 同包两次独立短测。45 分钟无新读数。另测 15 分钟，含人工断连和面板操作，三台有效累计 391.2 秒、最长连续 105.328 秒。8 小时多设备与长期趋势待测 | 待测 |
| A11 | 关自启、退出、移除解压目录，检查无启动项与后台进程，保留或按用户选择移除配置 | 待测 | 待测 |
| P2-1 | 以同一个安装包和普通账户首次安装，检查无提权、开始菜单、版本、离线手册和登录启动默认关闭 | 待测 | 待测 |
| P2-2 | 运行中拒绝覆盖，退出后同版重装并升级，偏好、历史、登录启动不变。拒绝覆盖为低版本 | 待测 | 待测 |
| P2-3 | 隔离环境模拟目录冲突、空间不足、文件占用和登记失败，核对旧版、回退提示与用户资料 | 待测 | 待测 |
| P2-4 | 从应用列表卸载，检查开始菜单和自启，保留个人资料、便携版登录项和非安装文件，核对重装 | 待测 | 待测 |
| P2-5 | 键盘导航、读取最低设备、恢复隐藏设备、确认和取消历史清理、关闭提示、屏幕阅读和高分屏 | 1.0 同包实测设置、任务栏设备列表与管理页导航。快捷键与历史取消有 WPF 回归，完整交互待测 | 待测 |
| V1-1 | 左耳、右耳和充电盒对照厂商读数。分别取下、入盒与断开，核对低电量、充电、历史及选择保持。只有总量的耳机保持单项 | 1.0 同包耳机仅出现一项系统报告的 100%，独立部件待测 | 待测 |
| V1-2 | 实物跨越 80%、90%、明确充满状态。首次高电、抖动和短时重连不重复提醒。检查折叠区低电和单台恢复接口 | 待测 | 待测 |
| V1-3 | 主副屏切换、拖动、自动隐藏、全屏、拔屏与 Explorer 重启。检查不遮挡和恢复，确保任务栏顺序独立 | 待测 | 待测 |
| V1-4 | 在隔离账户导出并恢复偏好，检查未知设备、取消和重新启动。暂停记录再恢复，核对 CSV 归属和清除范围 | 待测 | 待测 |

## 同包核验

**A5 后续修复**　1.0.0-preview.2 本地轻量版在同一台 Windows 10 电脑上完成关闭状态检查，提示可见，脱敏记录回放没有产生新提醒记录。它与上表的公开自包含包分开计数。系统通知保持关闭，暂未实测横幅和点击。见[验证台账](validation.md)。

仓库中的 [Test-WindowsPackage.ps1](https://github.com/SoFanzZ/PeriDock/blob/main/eng/Test-WindowsPackage.ps1) 使用 PowerShell 7。默认只读核对 ZIP 的 SHA-256、x64 程序头、asInvoker 清单、运行时及声明文件。指定 Directory 会核对解压后逐文件哈希、项目程序集版本与额外文件。只有额外传入 LaunchSmoke 才会隐藏创建托盘、运行一轮发现和白名单读取，再请求正常退出。运行前应从可信渠道取得校验值，完全退出已有 PeriDock。若要保留原始记录，可将返回对象用 ConvertTo-Json 保存到解压目录外。

以下命令从仓库根目录执行。把发布页下载的原始 ZIP 放入 `artifacts/releases/v1.0.0-preview.1`，在两台机器上分别解压到新的空目录，不要复制测量文件。同一份源码重新打包也可能产生不同的文件，请勿混用。下方散列只对应公开的 v1.0.0-preview.1 自包含附件。命令执行前请与发布页核对。

```powershell
$zip = '.\artifacts\releases\v1.0.0-preview.1\PeriDock-1.0.0-preview.1-win-x64-self-contained.zip'
$folder = '.\artifacts\candidate-x64\PeriDock'
$sha = '2D4CC9A4DDD28312BDE7FB50AED6CD72218A8F8F4ABCBE68853A29AE3DF27592'
if ($sha -cnotmatch '^[0-9A-Fa-f]{64}$') { throw 'Expected 64 hex digits.' }
if (Test-Path -LiteralPath (Split-Path -Parent $folder)) { throw 'Use an empty destination.' }
.\eng\Test-WindowsPackage.ps1 -Package $zip -ExpectedSha256 $sha
Expand-Archive -LiteralPath $zip -DestinationPath (Split-Path -Parent $folder)
.\eng\Test-WindowsPackage.ps1 -Package $zip -ExpectedSha256 $sha -Directory $folder
.\eng\Test-WindowsPackage.ps1 -Package $zip -ExpectedSha256 $sha -Directory $folder -LaunchSmoke
```

AsInvokerManifest 只证明程序未要求主动提权。需在真实标准用户会话核验权限。SmokeExitCode 为空表示未运行，0 表示这轮启动、发现和退出自检正常，不能推断出硬件兼容或桌面交互通过。

## 测量中的面板检查

在下文的资源测量已经启动、面板已收起且未暂停时，从另一个 PowerShell 7 窗口在仓库根目录运行。脚本只连接指定路径下的已运行实例。`-Duplicate` 测试第二次后台启动是否退出，`-Navigate` 会短暂显示面板并操作设置页、管理页和收起按钮。未指定这两个选项时仅核对心跳。请勿在交互检查期间操作面板或退出托盘程序。

```powershell
$folder = '.\artifacts\candidate-x64\PeriDock'
$id = Get-ChildItem (Join-Path $folder 'measurements') -Directory | Sort-Object Name -Descending | Select-Object -First 1
.\eng\Test-DesktopNavigation.ps1 -Directory $folder -MeasurementId $id.Name -Duplicate -Navigate
```

本地 1.1.0-preview.4 起，可在 `-Navigate` 后加 `-Search`，同时检查首页与管理页打开搜索、退出搜索和返回后的入口。脚本不发送全局按键，不记录设备名称。它通过进程信号打开窗口，只确认手册按钮可用。托盘菜单、实际键盘输入、手册打开、DPI、读屏和系统通知另测。

## Win11 ARM64 补充检查

Windows 构建作业保留验证过的 ZIP，并向后续作业传递散列。另一个作业从同一工作流取包，调用 [Test-Windows11Arm.ps1](https://github.com/SoFanzZ/PeriDock/blob/main/eng/Test-Windows11Arm.ps1)。核验 Windows 客户端、ARM64 宿主、进程 x64、归档哈希、提取结果和提交版本，再运行 --smoke。默认核验脚本依旧只接受 x64 宿主，显式传入 RequireArm64Emulation 则仅接受 ARM64 兼容性环境。

该任务只能补充启动和依赖兼容证据。记录实际系统构建与权限。归档启动后才安装 x64 SDK，两类线程池各跑一次源码测试。另列 ARM64 仿真，不能填写原生 x64 通过、真实托盘点击、通知或蓝牙及接收器的结果。

## 每款设备与每种模式

1. 记录品牌、完整型号、固件、接收器版本、系统构建号和连接方式。依次只开蓝牙、只插接收器、只连数据线。星闪独立建行，特殊串口独立评审。不能实现的模式说明原因。
2. 先用官方工具核对当前电量、充电与外接供电，再完全关闭工具。打开 PeriDock，记录当前来源、数值和时间。两工具轮流使用，避免抢占。至少覆盖三个不同电量点及一次充电开始和结束。有多部件时逐个核对。不将系统缓存或接收器在位列作成功。
3. 设备关机但接收器仍在，核对旧读数退出托盘排序与提醒。唤醒后等自动重试，再测手动重试，记录耗时。切换蓝牙、有线和接收器，已确认合并的设备只保留一张卡片。未确认身份时检查同款设备互不影响。
4. 两套系统分别填表。每次断开前保存初始读数和时间。断开后等待界面确认离线，重连后核对采样时间和数值，观察同屏另一台设备没有停更。多设备轮流操作，不能用驱动模拟、循环重放或系统缓存填实机结果。

2026-12-26 在 Windows 10 22H2 x64 使用公开的 1.0.0-preview.1 自包含包。下表按实际操作顺序列出，时间为本地时间（UTC+8）。箭头两端分别为首次采到“未连接”和随后首次采到有效百分比的时刻。两次观察之间包含等待和手工操作，缺少插回、开机等动作的精确时刻，不能据此计算恢复延迟。详见[验证台账](validation.md)。

| 轮次 | 断开动作 | Win10 观察时间、恢复读数与其他设备 | Win11 恢复耗时、读数、其他设备、异常 |
| --- | --- | --- | --- |
| 1 | 拔插接收器 | 11:48:51 → 11:49:16，鼠标 50%，两条蓝牙读数保持有效 | 待测 |
| 2 | 拔插接收器 | 11:50:10 → 11:50:27，鼠标 50%，键盘在此期间有新读数 | 待测 |
| 3 | 蓝牙键盘断电再开机 | 11:51:24 → 11:51:38，键盘 100%，鼠标在此期间有新读数 | 待测 |
| 4 | 蓝牙键盘断电再开机 | 11:51:51 → 11:51:58，键盘 100%，接收器读数保持有效 | 待测 |
| 5 | 鼠标关机再开机，保留接收器 | 11:52:41 → 11:52:53，鼠标 50%，两条蓝牙读数保持有效 | 待测 |
| 6 | 鼠标关机再开机，保留接收器 | 11:53:01 → 11:53:07，鼠标 50%，键盘在此期间有新读数 | 待测 |
| 7、8 | 鼠标自动休眠后唤醒 | 用户确认操作两次，尚不能将两次动作逐一对应到离线样本，需补测 | 待测 / 待测 |
| 9、10 | Windows 睡眠再唤醒 | 待测 / 待测 | 待测 / 待测 |

## 资源测量

完全退出已有 PeriDock，在仓库根目录继续使用“同包核验”中的 PowerShell 7 会话和 `$zip`、`$sha`、`$folder`。压缩包与解压目录分开放置。测量脚本需要当前账户已有的脚本执行许可。脚本只启动自己的后台实例，沿用本机配置，结束时请求正常退出，不修改系统睡眠设置。

先运行 **3 分钟短测**，每 5 秒记录一次。将真实外设唤醒并连接，关闭可能占用设备的厂商工具和网页。观察心跳、有效设备数和界面操作，核对退出状态与程序文件。短测会显示 `NeedsMoreCoverage = True`，不计入 A10 的连续 8 小时。

检查 `UnexpectedShortIntervals`。除最后一个可缩短的间隔外，若出现小于计划间隔一半的采样间隔，该计数会增加。旧版测量脚本有时会在结尾短时间内连续写入多行，导致内存和句柄中位数偏向最后时刻。遇到此类记录时请保留原始文件，另用新版脚本复测后再作比较。

```powershell
$ErrorActionPreference = 'Stop'
.\eng\Test-WindowsPackage.ps1 -Package $zip -ExpectedSha256 $sha -Directory $folder
& (Join-Path $folder 'Measure-PeriDock.ps1') -DurationSeconds 180 -IntervalSeconds 5
$last = Get-ChildItem -LiteralPath (Join-Path $folder 'measurements') -Directory |
    Sort-Object Name -Descending | Select-Object -First 1
.\eng\Get-MeasurementReport.ps1 -Directory $last.FullName -VerifyProgram $folder
```

单独安排 **A10 长测** 时，将上例参数改为 `-DurationSeconds 29400 -IntervalSeconds 60`。每套系统各运行 8 小时 10 分钟，保持 3–5 台真实设备持续在线。拔插、休眠和断线恢复在其他轮次执行。核对脚本输出的测量路径与 `$last.FullName`，避免混入其他轮次。

每次采样记录进程总 CPU 秒、墙钟耗时、工作集、私有内存、线程数、句柄数、当前有效设备与蓝牙和接收器计数、最后状态更新时间及暂停标志。总 CPU 百分比为处理器时间增量除以墙钟增量和逻辑处理器数，再乘 100。新版本在显式测量模式下补充进程托管内存估计、线程池计数和第 0、2 代回收次数，不主动触发回收。摘要中的 Elevated 只反映测量进程自身是否提升，false 表示未提升，true 需要以普通权限复测，空值表示未知。旧版没有这些字段时报告保留空值。保留完整 CSV 与摘要，分开看冷启动、稳定阶段以及长测前后半小时的中位数，核查心跳空档、系统锁屏、离线及暂停。设备不足、暂停过长或样本中断时只能作为部分数据。无法用一个终点值断言没有泄漏。

OsMedianThreads、OsPeakThreads 统计操作系统看到的进程线程数。PoolMedianThreads、PoolPeakThreads 取自运行时 ThreadPool.ThreadCount，不用于估计进程总线程数。稳定期的句柄、工作集、私有内存同时给出中位数，以免单次回收或突增主导比较。

资源统计跳过前 5 分钟或总时长的一成，取两者较短值。采样连续性覆盖全程。连续未暂停、心跳在 90 秒内且采样间距正常的区间另外计算 CPU。前后窗口分别计算工作集、私有内存和句柄中位数。NeedsMoreCoverage 为真表示时长、稳定采样、设备数量或正常退出等条件不足。即使为假，仍须核对设备、轨迹与原始记录，不能直接判定发布通过。

默认运行 8 小时 10 分钟，为预热及首个稳定采样点留时间。LongestThreeToFiveDeviceSeconds 表示预热后相邻采样点均有 3–5 台有效设备的最长连续观测时长。要达到 8 小时需至少 28,800 秒。心跳缺失、暂停、超长间隔、时钟跳变或设备数超出范围都会打断这段计时。不能将中断前后的时长相加当作连续覆盖。

OneDeviceSamples、TwoDeviceSamples 与 PeakFreshDevices 由稳定段有效心跳中的当前设备数计算。ThreeToFiveDeviceSeconds 只加总两个端点都有 3–5 台、心跳正常且连续的采样间隔。它只代表间隔两端的观测，不能证明中途没有断开。ClockJumpIntervals 统计系统时间跨度与进程计时器相差超过 2 秒的间隔。跳变区间不计入连续覆盖和托盘 CPU。心跳超前超过 2 秒也视作无效。

测量模式记录面板是否可见和可见性切换次数，不记录键鼠输入、窗口内容或其他程序。TrayOnlyCpuPercent 只使用相邻、未暂停、心跳正常、面板均不可见且中间没有切换的区间，TrayOnlySeconds 给出有效秒数。旧版缺少字段时两者留空。BluetoothEvidenceTimes 和 ReceiverEvidenceTimes 分别统计稳定段有有效设备时每种通道最新时间戳的不同取值个数。不能由此推断电量是否有变化、每台设备的成功次数或协议精度。

运行中或被中断的记录若没有 summary.json，可从仓库根目录只读分析。下例在采样电脑上另开 PowerShell 7 运行。选择本次测量的目录，长测将间隔改为 60 秒。异机分析时使用采样机的逻辑处理器数。

```powershell
$last = Get-ChildItem -LiteralPath '.\artifacts\candidate-x64\PeriDock\measurements' -Directory |
    Sort-Object Name -Descending | Select-Object -First 1
.\eng\Get-MeasurementReport.ps1 -Directory $last.FullName -Partial -LogicalProcessors ([Environment]::ProcessorCount) -IntervalSeconds 5
```

Partial 为真时，正常退出和权限状态均未知，不能充当完整长测。不同进程的部分记录不可拼接。

## 记录归属

从 preview.4 起，测量前后会比对桌面入口、四个库、运行时配置和 WinRT 依赖等关键文件。使用同目录的 ProgramIdentity.ps1，缺少该文件时请重新完整解压。对旧包可用仓库中最新的报告脚本指向旧的记录目录。仓库根目录下可以一次核对 ZIP、解压文件和该程序的指定记录。

```powershell
$id = Get-ChildItem (Join-Path $folder 'measurements') -Directory | Sort-Object Name -Descending | Select-Object -First 1
$result = .\eng\Test-WindowsPackage.ps1 -Package $zip -ExpectedSha256 $sha -Directory $folder -MeasurementId $id.Name
$result | ConvertTo-Json -Depth 4
```

Windows 表示运行核验脚本的系统，Recording.RecordingOS 表示采样时记录的系统。ProgramMatch 为 ApplicationComponents 表示关键文件与采样前后均一致。DesktopDllOnly 表示旧包只留下主 DLL 的散列，无法区分两种运行时。没有匹配证据时不填。脚本还会从原始 CPU 秒数复算总体平均值。上述检查用于发现误配和计数异常，不能证明样本真实、主机处于空闲或通过实机验收。
