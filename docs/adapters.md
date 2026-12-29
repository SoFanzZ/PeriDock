# 接入和验证一个新设备

## 首次读取与唤醒验收

使用独立测试配置、默认设置、已唤醒的真实电池外设。从程序启动且设备已连接时计时，或在运行中从外设连接时计时。保持同一种起点，在来源记录中注明。60 秒内不手动刷新、开启试读、更改绑定或打开厂商工具。随后用相同连接的独立来源核对。误认设备或电量错误优先记录为失败。另记唤醒到新值的时间、额外读写次数及连接异常。没有独立对照的续航数据不推断耗电量。

用 UTF-8 CSV 单独保存这轮观察，按以下顺序命名列。没有实物记录时不生成成功率，禁止把模拟报告写入实机表。

```csv
version,os,model,link,revision,defaultAwake,independentRead,result,firstMs,source,phase
```

- `version` 为程序版本号，`os` 取 Win10 或 Win11，`link` 使用 hardware-samples.csv 的连接名，`revision` 填具体硬件版本或 Unknown，`source` 填脱敏的对照记录编号。按版本、系统、型号、连接、修订和计时起点去重，重复记录先复核。
- `phase` 可填 Startup、Connect、Activity 或 Wake，分别以软件启动、接入、首次有效活动或唤醒为起点。旧表缺该列时按 Startup 处理，请先核对旧记录的真实起点。各阶段单独统计。
- 参与统计的 `defaultAwake` 必须为 Yes。`independentRead` 取 Yes、No 或 Unknown，表示能否独立确认此连接可提供电量。程序自动计算全部样本和独立确认子集两个分母。
- `result` 为 Percent、Approximate、Tier、ChargeOnly、Nearby、None、WrongDevice 或 WrongLevel。前三种代表身份可信的百分比、约值或档位。充电标记、附近估读、无读数、认错设备和错误读数均不计入成功。仅电压填 Voltage，计时但不计成功。未显示填 None，执行失败填 Failed，均计入分母。用户停用填 Disabled，未产生活动填 NoActivity，缺硬件填 NoHardware，三者单列并排除在分母外，允许 `defaultAwake` 填 No 或 Unknown。后五类 `firstMs` 留空，其余填第一次出现该结果的毫秒数。只观察了部分时间的记录不参与。
- 运行 `./eng/Get-FirstReadReport.ps1 -Samples <CSV路径>`，按系统和版本查看 10 秒、60 秒成功数。使用 `-SelfTest` 只运行合成反例。已有的硬件对照台账继续单独维护。

对于未收录的 USB 编号，在用户同意的脱敏规格上运行 `PeriDock.Probe --explain`。只检查本地报告。相似布局仅供调查，缺少报告编号时不得补猜。新增规则须保留同布局不同协议、同协议不同修订、升级接口和多设备冲突等反例。

## 2.0.0-preview.2 接入顺序

先看操作系统是否给出归属明确的电量，再检查 BLE 标准服务、标准 HID 字段和已有协议。已有设备的新修订可用探针的 `--list-rule-templates` 查找离线模板。覆盖 5 个协议族、159 个模板，另有协议需提交源码与回放测试。参见[扩展约定](extensions-v1.md)。

设备报告应只含一个来源，提供有效的读取时间和互不重复的部件名。Windows 属性不附加推测的采样时间。接收器所有权只能随符合约定的厂商报告更新。主动访问必须经过已编译的匹配、授权和实际句柄复核。

## 2.0.0-preview.1 接入试点

已有协议的硬件修订请先查看[离线规则模板](extensions-v1.md)。提交描述符、来源、正反样本和受影响的修订。离线校验通过后仍需代码审查和独立实机验证。主程序不会加载样例文件。标准 HID、NinjaForce 和 Rapoo VT 的内置实现参见 [BatteryProtocols](../src/PeriDock.Adapters/Hid/BatteryProtocols.cs)。

## 1.2.1-preview.6 新增接入方式

- 多个硬件修订共用协议时，每条规则分别记录 VID/PID、完整产品名、接口、集合、报告编号与读取权限。先复用现有协议。共享接收器、存在配置区或描述符较长时，不能只看最大长度。参见 NinjaForce、NativeDevices.FeatureLayout 及 NinjaFeatureTests。
- 标准 USB 优先检查现有字段，不发送猜测的厂商命令。独立状态集合须能唯一关联本机外设，不能混读键鼠输入或把接收器当作外设。
- 耳机广播先定义清晰的帧边界、缺失部件和电量粒度，再做匹配。回放必须包括同型号多副、随机地址、充电盒离开、广播晚于直读、权限撤销和切换设备。设备显示名、信号强度和产品型号均不能单独授权自动采用读数。

## 1.2.0 目录与反馈流程

优先核对单条 USB 报告。可把 JSON 经标准输入传给 `PeriDock.Probe --explain`，在离线环境中按当前目录重算布局候选。报告不带产品名称，不能直接用于自动添加型号。新规则应逐项附上独立依据和[实机复核记录](field-check.md)。

使用复合 HID 接口时检查所选集合自己的产品名。需要 `DedicatedReport` 的规则必须在枚举和打开句柄两个阶段证明输入、输出只声明同一报告编号。不能从重复接口随意选第一个。对于可能被查询唤醒的固件，在匹配处声明 `PollSensitive`，继续使用统一调度器。

先核对已有的标准通道，再查看[目录](hid-catalog.md)和[来源](protocol-sources.md)。专用 USB 规则放在 src/PeriDock.Adapters/Hid 下。HidProfile 保存身份、接口、能力、来源及自动读取审查结果。新增路径默认需确认。必须同时检查未知型号、额外集合、共用编号、断开和畸形响应。硬件回包不能直接作为下一条请求。HID++ 另用受限会话，同总线多槽位串行访问。

完成 Release 构建后，运行以下命令。第一条更新清单，第二条只核对。两者都使用 Probe 的离线目录模式，不扫描设备。

```powershell
./eng/Update-HidCatalog.ps1
./eng/Update-HidCatalog.ps1 -Check
./eng/Get-CompatibilityCoverage.ps1 -SelfTest | Format-List
./eng/New-CompatibilityGuide.ps1
```

最后一条命令将实物记录、只识别名称和专用规则合并为可离线搜索的 HTML，输出到 artifacts。生成时核对各连接和启用方式的小计。多槽位接收器按一条连接规则计。查询只查资料，不会访问设备。

验收指南时，用同一型号或 VID/PID 分别筛选“实物证据”和“读取方式”下的选项，再限定连接方式。“实物曾读到”包括“已完成对照”，不计入仅匹配查询规则的条目。“B 自动监听”有被动解析路径，“D 仅识别”只提供身份信息。搜索结果中的规则条数、曾读到条数和完成对照条数分别核对。没有修订限制的规则能出现在修订号搜索结果中，不能用作该修订的实测证据。

## 桌面读取分级

1.2.1-preview.5 的 B 级包括 144 条监听、9 条有线 CompX 和 28 条华硕有线键鼠。华硕直连需核对独立接口、输入输出报告编号 00 与实际长度，鼠标和键盘使用各自的状态请求。四档设备按档位显示。无线接收器沿用原权限。核对依据见[协议来源](protocol-sources.md)。

| 级别 | 启用方式 | 目录边界 |
| --- | --- | --- |
| A 默认读取 | 沿用既有默认路径 | 仅两条指定硬件修订的 ATK 规则 |
| B 自动读取候选 | 允许自动尝试，可关闭 | 专用状态监听和少数有线电量查询。独立的标准 HID 电池字段另计 |
| C 需确认 | 用户选择本次或始终允许 | 默认适用于其他试验规则。多槽位接收器仅允许本次选择 |
| D 仅识别 | 禁止厂商电量查询 | 如 NuPhy U1/3247 接收器，仍可手动绑定。未识别的型号不能用名称猜测协议 |

分级只描述读取方式。目录与桌面使用同一个 [HidProfile.AutoReadCandidate](../src/PeriDock.Adapters/Hid/HidProfiles.cs) 判断。B、C 保留 `RequiresPreview` 和 `PreviewProtocol`。桌面先核对当前连接、热插拔监听、Windows 设备容器、接口特征和用户选择。自动尝试还要求没有槽位选择、休眠敏感标记、同用途集合歧义或系统属性冲突。异常时停止自动尝试。不能根据名称、曾有读数或绑定关系给其他通道授权。

- **被动监听**仅限 RapooVt、RapooLegacy、Incott、AulaG9 和 InphicKp。匹配后只打开厂商状态集合，要求请求为 Listen、载荷为空、没有后续命令。标准键鼠输入集合不得用于监听。旧款雷柏的 7 字节集合与同用途 10 字节集合并存时，要求前者的独立报告编号为 BB，后者为另一个非零编号，且均为 MI1。只监听前者。
- **有线 CompX** 仅在逐项标记的九条直连鼠标规则上自动尝试。要求 MI1、FF02:0002 的 17/17/0 及 FF04:0002 的 0/0/8 布局。枚举需证明输入和输出都只用报告 ID 08，实际句柄仍复核字段与长度。只发送固定电量查询 04，不发接收器链路命令。仅 373B:10C7 可同时有一个 MI1 的 FF02:0002 20/20/0 集合，且必须独立声明另一非零报告编号。该集合不打开数据流。无线接收器 10C9 仍需确认。
- **其他主动协议**保留用户确认。需选择槽位的 HID++ 与 ROG 共用接收器要先确认目标。Aurora 与 RazerFeature 的厂商交互包含 Feature 写入。部分键盘、耳机和手柄在主动查询下可能延迟休眠。多轮查询、共享命令通道和缺少独立报告证据的规则也不自动启用。增加 B 级规则前应逐项审查传输方向、固定请求、回显过滤、其他用途集合与恢复行为。
- **标准 HID** 只考虑未匹配厂商规则的直接 USB 外设，使用独立的电池 Feature。有效系统电量优先，冲突、未知修订导致的布局不符及 19F5:1030、2620、3247 均不自动启用该路径。句柄使用零访问掩码，仅调用 GetFeature，不开输入流，不发送输出或设置请求。
- **复合设备** 只接受唯一可确定用途的电池集合。其他编号的按钮、指示灯、消费控制或厂商开关可以并存，不读取这些报告。只接受同编号、同集合且明确声明的充电位。混用无编号报告、别名、索引数不符、同一报告夹带未知用途时放弃。接口产品名不同时，要求有效容器，重新打开后核对电池接口本身的名称摘要。产品名缺失时只对已知路径检查当前接口是否活动、总线名称和容器是否一致。任何接口带接收器名称都不自动使用通用电量归属。厂商传输仍核对原产品名。

`PeriDock.Probe --catalog` 与 `--explain` 离线运行。`--interfaces` 显示的 `autoCandidate` 只说明描述符条件。Probe 的 `--read` 和 `--fresh` 不执行 B、C 级查询，也不继承桌面保存的授权。独立的 Node 75 监听诊断不参与桌面分级。

[真实样本](hardware-samples.csv)由维护者根据明确授权的公开反馈或项目测试记录整理。只保留型号、分类、连接、产品修订、结果、首次读取方式和证据出处。型号加连接加修订去重，同键矛盾记录必须先复核。未知修订后续明确时更新原记录。不要添加硬件唯一编号或原始字节。

Observed 表示本项目读到过电量。Compared 需空白配置、两个不同电量点分别与可信读数分时对照、核对声明的充电状态与精度、完成十轮断开或休眠恢复并通过双系统验证。Blocked 表示有明确阻碍，Pending 表示还缺实物或协议证据。以上均计入分母，仅 Compared 计入对照分子。Unclassified 单独统计，例如尚未确认是否带电池的硬件。首次读取仅按证据填 Automatic、Manual、Unrecorded，未读到填 None。缺样本的分类不计算比例。90% 是目标，用户反馈和市场份额需分别统计。

首次登记 Compared 时，在 `docs/hardware-comparisons.csv` 补充一行脱敏验收记录，表头如下。

```csv
model,kind,link,revision,source,cleanProfile,distinctLevels,precision,charging,recoveries,win10,win11
```

前五列与实物样本逐字匹配，source 指向可供复核的实测记录。同一条连接只对应一行。cleanProfile、precision、win10、win11 通过时填 Pass，charging 通过时填 Pass，设备未声明该能力时填 NotReported。distinctLevels 填对照过的不同电量点数，至少为 2。recoveries 填成功恢复次数，至少为 10。统计脚本检查这些字段，证据原文仍须人工核对。没有 Compared 记录时无需创建文件。

## 开始前

先登记目标型号、硬件修订、固件、接收器、连接方式和系统版本。确认公开协议、状态查询与风险，登记上游固定版本和许可。只有 VID、产品名或品牌相似时，维持只枚举。禁止读取键鼠输入报告或在标准键鼠集合上发送厂商命令。蓝牙有现成系统电量时，优先沿用 BluetoothAdapter。

## 先核对公开电池接口

- Windows 电量属性只在来源一致、数值有效时使用。检查独立的充电属性，保留未知状态。重复读取同一缓存不能更新证据时间，也不能添加历史采样。
- 查看 [标准 USB 适配器](../src/PeriDock.Adapters/Hid/StandardBatteryAdapter.cs) 与 [HID 描述符检查](../src/PeriDock.Windows/Discovery/NativeDevices.Battery.cs)。仅接收具有一个 Battery Strength 或 Relative State Of Charge 字段的独立 Feature 报告，后者逻辑范围必须为 0–100。允许同一报告、同一集合明确声明的充电、放电和充满标记，见[状态字段校验](../src/PeriDock.Windows/Discovery/NativeDevices.PowerSignals.cs)。也可从已识别外设的标准耳机、摇杆或消费控制集合读取电量。排除身份或用途不匹配、混有其他功能的报告、接收器、异常长度和多个候选。每次连接重新核对当前策略与接口，实际读取前再次检查句柄。无法以最小权限访问时放弃读取，不转用输入或输出报告。
- [Windows 手柄通道](../src/PeriDock.Windows/Transport/GamepadBatteryAdapter.cs) 仅访问系统电池报告。按稳定标识判别实例，冲突时不合并。不读取按键、摇杆或振动状态。与 USB 共用量程换算规则，粗粒度档位不换成虚构百分比。
- 新型号需分别记录“能枚举”“能读到百分比”“有可信充电位”和“断线后能恢复”。查找 USB、设置图标和手动绑定都不会改变硬件支持等级。

## 代码路径

1. 标准通道直接复用。新 HID 型号在[设备目录](../src/PeriDock.Adapters/Hid/HidProfiles.cs)登记。填写原始产品名、VID/PID、证据来源、连接、修订、集合用途和报告长度。空长度表示该项无约束，0 表示必须没有该方向的报告。默认禁止同用途的重复集合，只有证据明确时允许按长度区分，仍须唯一匹配。新增路径保留 PreviewProtocol，未经专项审查不得设置 ReviewedForAutomatic。运行 [CatalogTests](../tests/PeriDock.Tests/CatalogTests.cs) 检查冲突、近似名称、标准输入和授权范围。
2. 在 Adapters 内实现纯解码器，输入只读字节和时间，返回 Observation，校验长度、报告号、操作、序列、状态、范围和协议要求的校验值。只开放已核对的 StatusQuery 枚举。Windows 复查真实句柄。不得从配置、文件或 CLI 接受任意报文。一次交换中的请求写入仅用于查询，禁止写配置。
3. 协议独立时实现 [IDeviceAdapter](../src/PeriDock.Core/Ports.cs)，在 [WindowsPlatform](../src/PeriDock.Windows/WindowsPlatform.cs) 注册。Matches 无 I/O，Capabilities 只报确实支持的项。ReadAsync 必须接受取消，ReadFreshAsync 用于已连接设备的强制刷新。订阅成功返回 IAsyncDisposable，退订需幂等。当前连接没有通知能力时返回 null。配置失败时释放已取得的资源并抛出 DeviceException，用户可以手动重试。首次通知可以早于订阅完成，只有成功的连接能提交暂存事件。禁止持有窗口对象或阻塞 UI。
4. 每个通道以实例、链路、槽位、子设备区分。不同槽位共用 BusId 互斥。BindingToken 仅可用通过验证的子设备信息在接收器内生成，不记录原始地址。ConfirmedIdentity 必须有跨通道同一性证据，否则交给用户关联。不得用同名、型号或 VID/PID 自动合并。
5. 切实区分设备在线与接收器存在。子设备离线时返回 Disconnected，停止电量查询。按实际协议返回百分比、档位或电压。真实零可返回 0，协议中的睡眠零需先判别。上次可信值由 Application 保管。多部件各用稳定的 Part，未知左右耳时保留编号。外接电源和充电相互独立。无采样时间填 null，保留 ReadAt，缓存重复读取不会重置时间。
6. 跑测试后登记 [兼容表](compatibility.md) 和 [验收表](acceptance.md)。新增型号通常无需改动提醒、调度或 UI。模拟品牌的最小注册、显示百分比和触发提醒见 [MonitorTests](../tests/PeriDock.Tests/MonitorTests.cs) 与测试专用的 [TestBrand](../tests/PeriDock.Tests/Support.cs)。

## 多部件更新

只在已完成一轮全量采集时设置 `Observation.IsSnapshot`。同一轮中，快照和有效电量通知都未覆盖的部件保留上次证据，并退出当前值、排序和提醒。单独部件通知默认按增量处理，不会清除其他部件。协议提供的位置写入可选的 `Cell.Position`。一般 BLE 多电池按属性句柄区分。对于明确报告位置的耳机，使用 left、right、case 三个固定部件键，减少单耳重连时句柄变化的影响。只读系统已提供的描述，遇到矛盾不猜测。缺失、重复或格式不符时继续以编号显示。已知方向的描述与 2BED 标识不一致时丢弃冲突部件。查看 [位置与快照测试](../tests/PeriDock.Tests/BatteryPositionTests.cs)。

## 蓝牙电池服务

只在已配对且在线的 BLE 通道访问标准电池服务。按服务实例核对电量特征 2A19 和状态特征 2BED。两者在同一服务内各有一个时，才把状态关联到该电池。依据 [BAS 1.1 第 3.2 节](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) 校验标识、长度、保留位和状态矛盾。

- 主动读取先查可读的 2BED。有效状态已带百分比时只需一次读取。在位但缺少百分比时再查可读的 2A19。明确不在位时撤下该部件，防止迟到通知、并发旧快照或 Windows 汇总值填回旧电量。见[部件读取测试](../tests/PeriDock.Windows.Tests/GattBatteryComponentTests.cs)。
- 两个特征均提供通知时可同时订阅。可选的 2BED 订阅被拒绝时保留已建立的 2A19 订阅。单靠状态通知不能延长轮询间隔。见[订阅测试](../tests/PeriDock.Windows.Tests/NotificationTests.cs)。
- 2BED 只报告供电或充电状态时，使用 `Observation.Status`。状态只能更新本次连接、同一部件仍有效的 GATT 读数，不能给系统缓存补充充电标记，也不续期或新增电量采样。仅收到 2A19 百分比时，不推断充电或充满。见[蓝牙解码测试](../tests/PeriDock.Tests/BluetoothTests.cs)。

## 服务、识别与回归

- 同步回放主动查询、通知和断线。按部件比较采样时间，明确断线时丢弃本轮暂存事件。重连后原样返回的 Windows 离线缓存只供比对。测试不同连接同一百分比、重启、迟到事件及单耳撤回，见[监控回归](../tests/PeriDock.Tests/AdaptiveMonitoringTests.cs)。
- 试读操作需同时匹配设备组、当前通道、会话、槽位及启停方向。用[试读测试](../tests/PeriDock.Tests/PreviewIntentTests.cs)核对重插、切换连接和重复操作，防止先前的点击授权新连接。
- 名称用于分类和展示，不授予读取权限。临时的系统容器线索与蓝牙地址线索只在 Windows 层取摘要。只允许 [关联建议](../src/PeriDock.Application/DeviceAssociations.cs) 提示用户选择，不能写入分组、遥测、备份或诊断。存在多个候选或地址冲突时不提示。
- 新的电池位置、配置枚举及文件格式均需验证降级保护。按部件校验主卡、悬停、低电、充电、历史、缺失与恢复，缺实物的状态写入兼容表。用可控时钟和替身驱动重连，不为验证通知而强制切换真实无线电。

## 脱敏样本

[compx.synthetic.json](../tests/PeriDock.Tests/Fixtures/compx.synthetic.json) 是内嵌测试资源，用生产解码器读取，完全不经过真实设备。根对象包含 schema、provenance、protocol、query、cases。每条用例只有 replyHex、error、percent 和 charge。十六进制按 Windows 报告布局书写，包含报告号，未编号集合的前导零也须保留。合成数据标为 synthetic，实物脱敏样本标为 sanitized-capture，并单独说明型号、固件、系统、连接方式和观察依据。

切勿提交原始输入、按键、地址、序列号、用户名、别名、容器、设备路径或绑定标识。只留专用状态回复的必要字段，遮盖识别字段后按协议更新校验字节，并说明重算范围。未知字段无法安全剥离时只提供人工构造的最小测试用例。日志和诊断包均不作为报文来源。

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet test tests/PeriDock.Tests -c Release --no-restore --filter "FullyQualifiedName~FixtureTests|FullyQualifiedName~VendorReplayTests"
dotnet test PeriDock.slnx -c Release --no-restore
```

至少覆盖正常回复、0/100 边界、畸形帧、离线、睡眠、取消、拔出、冲突、相同型号不同实例、禁用试验协议零请求。通过回放后，在没有常驻官方工具的普通用户桌面上按通道逐一验证。验证范围和默认开启条件随代码审查记录。
