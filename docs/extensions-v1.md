# PeriDock 2.0 扩展契约试点

本轮开放两条开发者验证路径。桌面端不会查找、挂载或执行外部扩展。规则通过校验后仍须代码审查、回放和随版发布。只读组件目前仅使用开发工具产生的合成数据。两条路径都不读取本机外设或生产设置。

## 1　提交设备资料

按设备与报告类型选择样例。下表中的样本均为合成测试数据，只有模板编号和协议约束来自内置目录。通过回放不会新增硬件支持。

| 样例 | 协议 | 单条输入长度 | 正反例检查 |
| --- | --- | ---: | --- |
| [鼠标接收器](../samples/extensions/status.json) | NinjaStatus | 32 | 电量、在线和充电标记 |
| [鼠标被动监听](../samples/extensions/listen.json) | RapooVt | 19 | 机身标识与连接类型 |
| [早期鼠标接收器](../samples/extensions/legacy.json) | RapooLegacy | 7 | 监听包头和充电状态 |
| [耳机被动监听](../samples/extensions/headset.json) | AulaG9 | 64 | 连接标记和电量 |
| [键盘状态](../samples/extensions/keyboard.json) | ByV4 | 64 | 报告格式和校验和 |

不要提交序列号、MAC 地址、输入内容、配置、原始抓包或私人路径。只保留经过脱敏的专用电量状态报告。来源和许可证由维护者在合并前核实。

在仓库根目录完成 Release 构建后运行以下命令。校验器只读标准输入，退出码 0 表示通过离线检查，2 表示拒绝。

```powershell
$probe = (Get-ChildItem tools/PeriDock.Probe/bin/Release -Recurse -Filter PeriDock.Probe.exe | Select-Object -First 1).FullName
$templates = & $probe --list-rule-templates | ConvertFrom-Json
$templates | Group-Object protocol | Select-Object Name, Count
Get-Content -Raw -Encoding utf8 samples/extensions/status.json | & $probe --validate-rule
Get-Content -Raw -Encoding utf8 samples/extensions/listen.json | & $probe --validate-rule
Get-Content -Raw -Encoding utf8 samples/extensions/rejected.json | & $probe --validate-rule
```

列表会从已编译协议表中排除未明确允许回放的协议、多步握手、共享槽位和存在歧义的模板。输出中 collection 下的 null 表示模板未限定该字段，提交时须用实际描述符的具体数值填写，不能照抄 null。0 表示明确没有该方向的报告。frameBytes 是解码器接受的状态帧长度，可能小于接口缓冲区。列表字段用于选型，提交文件仍须遵循样例的严格结构。

最后一条应返回 `Rejected`。该[反例](../samples/extensions/rejected.json)只多声明了自动授权。请勿删除权限检查来使反例通过。

| 字段 | 语义及边界 |
| --- | --- |
| schema / behavior / version | JSON 格式及协议行为当前均为 1。贡献版本为正整数，行为升级需重新审查 |
| publisher / id / evidence | 发布者、贡献和证据编号。每项 2–64 个 ASCII 字母、数字、横线或下划线，首字符为字母或数字。证据编号仅供人工对照，不解析路径或网址 |
| protocol / templatePid / link | 引用同一厂商、连接类型、协议的单一内置模板。当前允许的五个协议见上表，以校验器输出为准。多步查询、握手、共享槽位须单独审查 |
| vid / pid / revision / name | 三个四位十六进制值和确切的公开产品名。修订必须明确，拒绝保留标识、已覆盖的编号范围、已知拒绝修订和跨族覆盖 |
| collection | 接口号、用途页、用途、输入/输出/特征长度。必须满足模板，资料可以收窄模板范围 |
| positive / invalidReport | 一条入站状态报告及期望百分比、充电枚举，一条应当判为无效的入站报告。十六进制串长度必须符合既有解码器。工具不会发送或生成硬件指令 |

每次输入限一份 UTF-8 JSON，最多 16 KiB，深度上限 6。未知字段、重复字段、缺少必填项、脚本、权限和指令一律拒绝。[审查器](../tools/PeriDock.Probe/RuleReview.cs)复用生产匹配逻辑核验正例以及名称、修订、接口和重复集合反例。回复由已编译的专用解码器验证。拒绝原因区分 `Malformed`、`Version`、`Identity`、`Reserved`、`Conflict`、`Template`、`Layout`、`Descriptor` 和 `Replay`。

提交时附上来源、许可、脱敏样本及预期变化。维护者手动核对硬件证据后，在[已编译协议定义](../src/PeriDock.Adapters/Hid/BatteryProtocols.cs)对应的既有型号表增加一条定义和测试。新增规则默认待确认，禁止从模板继承自动授权。用 `eng/Update-HidCatalog.ps1` 与 `eng/Update-DeviceList.ps1` 重新生成目录。回退通过撤回该定义并重新构建完成，用户数据不依赖外部 JSON。

## 2　只读组件

以下命令通过本机标准输出管道把合成的两帧数据交给[独立组件](../samples/extensions/widget.mjs)。只需要 Node.js 和已编译的 Probe。PeriDock 桌面运行不依赖 Node.js。

```powershell
$probe = (Get-ChildItem tools/PeriDock.Probe/bin/Release -Recurse -Filter PeriDock.Probe.exe | Select-Object -First 1).FullName
& $probe --widget-sample | node samples/extensions/widget.mjs
./eng/Test-ExtensionContracts.ps1
```

第一帧示范 64% 电量条，第二帧模拟断开并清空显示。对外传输仅含单行 JSON。最小事件含 `api`、`device`、`sequence`、`state`。仅在 Available 时出现 `percent` 和 `approximate`，只有单独允许且状态明确时才有 `charge`。粗粒度读数保留约数标记。其他状态都要清空读数。Unavailable 允许同一会话后续恢复，Disconnected、Revoked、Expired、Failed 结束该次订阅。消费者按会话代号检查严格递增序号，拒绝额外字段和越界值。

- 主程序侧的[订阅试点](../src/PeriDock.Application/Services/Extensions/WidgetSubscription.cs)只消费现有可信快照。默认无授权。授权绑定发布者、组件、版本、字段、逻辑设备、具体通道和会话，只能消费一次，有效期最多 30 分钟。切换连接或新增绑定不会自动扩大授权。
- 授权生成和消费时均要求同一连接在线、未隐藏且已恢复接口。无效授权不能在设备恢复显示时转为有效。每次授权使用独立随机代号。不输出设备名、别名、原始地址、序列号、历史、输入内容或错误详情。没有反向查询接口，不提高原有硬件刷新频率。
- 每个订阅仅保留最新一项，每秒至多发一条有效电量。过期立即清空。撤权、断开和超时丢弃排队读数。回执须对应本订阅最近一条实际发出的消息，只处理一次。重复、迟到、串到其他订阅的回执均丢弃。连续三次有效投递失败只停本订阅。卸载释放队列及标识引用。无独立计时器或后台常驻任务。
- 只允许同发布者、同组件、同接口及行为、同字段的更高版本在原授权时限内替换。校验失败保留旧订阅。升级后按原限速重新投递最新值，过期只清空，升级不会延长授权。变更权限或行为需要新授权。
- 示例消费端每行限 512 字节，整组最多 4 KiB、8 条消息。它只演示文本和电量条，不提供任意布局、网络、文件或设备操作接口。

## 3　开放条件

尚未接入真实桌面订阅、用户授权界面或外部可执行插件。后续开放前须验证进程隔离、权限与资源配额、用户撤权和审计、异常进程终止及全局禁用。当前无第三方常驻进程。删除示例不会影响已有设备、绑定、提醒和历史。独立贡献者实交、真实设备和跨系统行为仍需另验。
