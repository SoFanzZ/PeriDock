# Beta 9 的 USB 电量适配与 Taskbar 对照

本轮以 BatteryHub Taskbar v3.1 的公开协议、USB 编号及连接方式为参照。在 PeriDock 中独立实现查询与解析，沿用 Windows 设备容器、会话、用户停用和绑定规则。未运行第三方程序，未向真实设备发送测试请求。新规则均待硬件核验。

## P0　哪些设备有读取路径

Taskbar 把设备发现与通信分开。它既有[共享表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/known_receivers.rs)，也有[独立驱动](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers)，还提供默认关闭的[未知设备试探](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/autodetect.rs)。同一套电量指令可以服务不同品牌和固件，部分条目来自其他项目的资料和用户反馈。收录不要求每一台实物都由作者亲测。

下表按 USB VID:PID 去重，要求有线或无线方向一致以及电量协议族可对应。对照时将 2.4G 和星闪都归为无线。固件修订、报告长度、接口编号、商品名、其他必要条件以及能否成功读取均不纳入统计。

| Taskbar v3.1 数据范围 | 上游编号 | 对应协议 | 默认或条件自动 | 需确认 | 差异 |
| --- | ---: | ---: | ---: | ---: | ---: |
| known_receivers.rs | 337 | 328 | 295 | 33 | 9 |
| compx.rs 与 compx_extra.rs 的固定产品表 | 145 | 142 | 126 | 16 | 3 |

两表有交集，不可相加。Beta 8 在共享表中只有 1 组 USB 编号相交。以上样本不包含 Taskbar 的全部驱动、蓝牙或全市场产品，不能用作实机成功率或市场覆盖率。按已检出的设备数、有效样本数和交叉对照数分别登记现场结果。

在项目根目录运行 `node eng/Compare-Taskbar.mjs <Taskbar v3.1 源码目录>` 可复算。只读取三个 Rust 文本文件与 [PeriDock 规则目录](hid-catalog.md)。脚本验证输入行数，默认不会联网或执行上游程序。

- 共享表未计入 4 组 Holtek（Feature 发送、Input 返回），1 组使用非厂商页的 Telink，1 组 YJX 的 K81 键盘（上游用了鼠标路径），3 组需要额外身份或电压解释的 DeluxM800。不能把电压、等级或命令应答直接当成百分比。
- CompX 固定产品表中的 3554:F515 涉及多款产品，260D:1175 要确认子设备。3770:0300 本版采用 DriverCore，未按 CompX 重复计入。ATK Hub 的 162 项混合列表单独用于辅助识别，未叠加到固定产品表中。
- [DriverCore](drivercore-beta9.md) 增加 176 个编号。[罗技](logitech-beta9.md)增加 8 条静态规则及 G 系列有线后备识别。[雷柏](passive-beta9.md)增加 12 条只监听规则。其余 437 条是自动查询候选，42 条为新收录的可选无线耳机。合计新增 675 条，原有硬件验证分级保持不变。

## P1　怎样识别和读取

| 设备路径 | 匹配与读取 | 失败时的处理 |
| --- | --- | --- |
| [CompX](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/compx.rs) 与[补充表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/compx_extra.rs) | FF02:0002 独占 08，17 字节电量回复，核对命令及校验和 | 111A 另核对 MI 和有效载荷。拒绝错误校验与睡眠零值 |
| [ATK / VXE Bitmouse](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/atk.rs) | FF05:0001，按连接确定目标，124C 单独处理 | 只取电量。拒绝码不当读数，不追加充电命令 |
| [Evision](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/evision.rs) | 区分鼠标、普通键盘、VGN 和 G3M。按收到的序号核对回复 | IQUNIX F97 只在 320F:5048 使用零序号与状态字段，不伪造充电状态 |
| [Raigor](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/raigor.rs)、[Semico](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/semico.rs)、[Sinowealth](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/sinowealth.rs) | 核对独立状态集合和协议头，区分连接状态和百分比 | Raigor 的 40h 表示已连接，不作为 64% |
| 星闪与其他鼠标 | 分开处理 [A0/A1](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ml903_nearlink.rs)、[ICARUS](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/pressplay.rs)、[SCYROX](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/scyrox.rs)、[CROCIRIS](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/crociris.rs)、[YJX](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/mchose_g3.rs) 和 [Launcher](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/darmoshark_m3pro.rs) | 只使用已知指令，不发厂商初始化序列。枚举不全的纯无线编号保留原连接方式，避免借用 USB 电量 |
| [HECATE](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/hecate.rs)、[BLK](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/headsets_55.rs)、[XIBERIA](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/xiberia.rs) | 11 条 HECATE 有线候选仅使用 E0。42 条无线默认不发请求，用户确认后才查 | 不发可能导致爆音的 ED 唤醒序列。BLK 仅有充满标志时不补 100%，K06S 只接受带在线位的状态回复 |

先匹配现有目录。新协议允许商品名不同，仍要求对应硬件编号、同一 USB 设备的专用状态接口和适用的输入来源。升级模式、不同产品共用接口、同类输入重复或报告不符都不放行。TYPE33ES 接受制造商前缀、空格和接收器后缀，仍要求完整型号、对应编号及正常通信布局。共用协议不会自动绑定不同外设。

表外接收器要求明确的接收器名称、相符的厂商范围、唯一鼠标或键盘输入来源和独占报告。补充路径包括 CompX、Bitmouse、Raigor 和 Semico 键盘。ATK 清单以外的 CompX 需要另一个已知伴随接口。多种布局同时成立即停止，不循环发送候选命令。罗技直连则另外要求完整双报告拓扑。

## P2　可靠性与现场检查

- 新增主动无线键鼠只在对应输入源有新活动后查询。活动识别沿用输入头部，不采集按键内容。正常读数后鼠标至少间隔 3 分钟，受管 HID++ 单槽接收器至少 5 分钟，键盘至少 15 分钟。静置时不因定时器到期发包。只监听的设备继续等待真实上报。
- 检测到已知配置程序后让出接口。系统无法可靠识别所有浏览器内的网页驱动，验证时请先退出其他工具。同一组已在使用有线连接时，不重复查询其接收器。
- 使用 `SharedBatteryTests` 和 `SharedRadioReadingTests` 验证。静默、错误、回显和无法确认归属的回复都不写成有效电量。本轮没有测量耗电量和音质。
- 现场优先用 TYPE33ES、非本机品牌的 2.4G 键鼠、星闪和耳机核验。记录首次读数、与厂商工具错时对照的读数、休眠恢复、插线和充电、用户停用与重连。见[实机测试说明](beta-testing.md)。
