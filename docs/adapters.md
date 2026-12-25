# 接入和验证一个新设备

## 开始前

先登记目标型号、硬件修订、固件、接收器、连接方式和系统版本。确认公开协议、状态查询与风险，登记上游固定版本和许可。只有 VID、产品名或品牌相似时，维持只枚举。标准键盘、鼠标输入集合禁止用作电量通道。蓝牙有现成系统电量时，优先沿用 BluetoothAdapter。

## 代码路径

1. 标准通道直接复用。新 HID 型号优先在 [HidCatalog](../src/PeriDock.Adapters/Hid/StatusQuery.cs) 增加精确匹配，核对 VID/PID、修订、厂商集合、接口、报告类型及长度。出现多解时拒绝。把未实测新路径标记为 PreviewProtocol，桌面每次新连接默认关闭，Probe 不启用。
2. 在 Adapters 内实现纯解码器，输入只读字节和时间，返回 Observation，校验长度、报告号、操作、序列、状态、范围和协议要求的校验值。只开放已核对的 StatusQuery 枚举。Windows 复查真实句柄。不得从配置、文件或 CLI 接受任意报文。一次交换中的请求写入仅用于查询，禁止写配置。
3. 协议独立时实现 [IDeviceAdapter](../src/PeriDock.Core/Ports.cs)，在 [WindowsPlatform](../src/PeriDock.Windows/WindowsPlatform.cs) 注册。Matches 无 I/O，Capabilities 只报确实支持的项。ReadAsync 必须接受取消，ReadFreshAsync 用于已连接设备的强制刷新。订阅成功返回 IAsyncDisposable，退订需幂等。当前连接没有通知能力时返回 null。配置失败时释放已取得的资源并抛出 DeviceException，用户可以手动重试。首次通知可以早于订阅完成，只有成功的连接能提交暂存事件。禁止持有窗口对象或阻塞 UI。
4. 每个通道以实例、链路、槽位、子设备区分。不同槽位共用 BusId 互斥。BindingToken 仅可用通过验证的子设备信息在接收器内生成，不记录原始地址。ConfirmedIdentity 必须有跨通道同一性证据，否则交给用户关联。不得用同名、型号或 VID/PID 自动合并。
5. 切实区分设备在线与接收器存在。子设备离线时返回 Disconnected，停止电量查询。按实际协议返回百分比、档位或电压。真实零可返回 0，协议中的睡眠零需先判别。上次可信值由 Application 保管。多部件各用稳定的 Part，未知左右耳时保留编号。外接电源和充电相互独立。无采样时间填 null，保留 ReadAt，缓存重复读取不会重置时间。
6. 跑测试后登记 [兼容表](compatibility.md) 和 [验收表](acceptance.md)。新增型号通常无需改动提醒、调度或 UI。模拟品牌的最小注册、显示百分比和触发提醒见 [MonitorTests](../tests/PeriDock.Tests/MonitorTests.cs) 与测试专用的 [TestBrand](../tests/PeriDock.Tests/Support.cs)。

## 多部件更新

只在已完成一轮全量采集时设置 `Observation.IsSnapshot`。这一轮未读到的部件保留上次证据，并退出当前值、排序和提醒。单独部件通知默认按增量处理，不会清除其他部件。协议提供的位置写入可选的 `Cell.Position`。一般 BLE 多电池按属性句柄区分。对于明确报告位置的耳机，使用 left、right、case 三个固定部件键，减少单耳重连时句柄变化的影响。只读系统已提供的描述，遇到矛盾不猜测。缺失、重复或格式不符时继续以编号显示。已知方向的描述与 2BED 标识不一致时丢弃冲突部件。查看 [位置与快照测试](../tests/PeriDock.Tests/BatteryPositionTests.cs)。

## 服务、识别与回归

- 标准电池服务只在已配对且在线的 BLE 通道读取。优先订阅 2A19。没有该通知时可订阅同服务唯一的 2BED，只有数据包自身带有效百分比才能更新。不要用供电状态变更刷新旧电量的时间。参见 [通知测试](../tests/PeriDock.Windows.Tests/NotificationTests.cs) 与 [蓝牙测试](../tests/PeriDock.Tests/BluetoothTests.cs)。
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
