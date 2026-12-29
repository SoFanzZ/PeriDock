# 外设协议来源与复用

## 2.0.0-beta.4 · 单鼠标接收器

- 对照 [MyFinder #2904 的描述符及评论](https://github.com/wushuai0802/myfinder-device-battery/issues/2904)及其[有效数据长度算法](https://github.com/wushuai0802/myfinder-device-battery/blob/1ef6b8cf08a551799cd6e92d0a4ae83b6c7d0331/engine/hid_inventory.py#L123-L151)。Windows 报告的有效字段位数可能仅能说明最小值。仅对 1915:AE1C 修订 0200 和 AE11 修订 0100 的精确产品、完整五集合、MI01 Col04、最大 704 字节且 04 和 05 各 16 位的组合，另行验证系统解析器可本地初始化两个报告编号。仍只发送一次 05/15，不读取 04。
- [接收器反馈 #479](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/479)、[用户报告 #252](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/252)和[读取等待参考](https://github.com/Fan4Metal/mouse_tray/blob/master/mouse_tray/drivers/vendor/ninjutso.py#L28-L39)用于核对状态时序。首次读取留 90 毫秒，限制 GET 次数，丢弃回显。外部报告不计入本项目实测。
- 华硕沿用下文 [BatteryTray 接口、刻度及设备表](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L60-L254)和 [Battery Hub 报告长度](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L772-L817)的交叉核对。自动查询限定 11 条独立鼠标接收器规则，仍使用本项目的 RogDirect 实现。本轮仅参考公开规格、问题记录和行为，没有引入外部源码、脚本或运行库。

## 2.0 · 标准 HID 和蓝牙电池服务

- 对照 [Bluetooth SIG Assigned Numbers §2.4.2.1](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/Assigned_Numbers/out/en/index-en.html) 与 [Battery Service §3.2.1.3](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) 核对部件标识。状态中的编号与同服务的有效格式描述必须一致。当前拒绝大于 0x0110 的保留值，0x010D、0x010E 可标记左右，0x0106 主电池和 0x0110 外部电池均不能单独证明是充电盒。
- Windows HID 解析器的 [HIDP_VALUE_CAPS 布局](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_value_caps)、[数值字段](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/value-capability-arrays)与[数据索引](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/data-indices)用于核对特性报告中的范围和位置。PeriDock 只接受有独立编号、完整索引、容量有效的旁路控制字段。只读取唯一电池报告。
- Windows 手柄使用 [BatteryReport](https://learn.microsoft.com/en-us/uwp/api/windows.devices.power.batteryreport) 中剩余与完全充电容量的比值。不同控制器的[上报单位可能不同](https://learn.microsoft.com/en-us/uwp/api/windows.devices.power.batteryreport.fullchargecapacityinmilliwatthours)，因此只展示原始容量比，不自行标注能量单位。只有原始量程相同、分子发生变化时，才把相同的取整百分比视为新容量证据。
- [Bluetooth SIG Battery Service 1.1](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) 第 3.1、3.2 节区分电量值、可选状态、部件归属和电池是否存在。仅在同一个服务内配对。一次收到的状态只有携带有效百分比时才能更新电量。

## 1.2.1-preview.6 · 鼠标、标准 HID 和蓝牙音频

先核对三款软件的识别顺序，再按 PeriDock 现有的设备、适配器与读数模型独立实现。三款参考项目均以 GPL-3.0 发布。本轮只参考协议事实和处理思路，未复制源码、设备定义文件、驱动、脚本或资源，未新增运行时依赖。

| 参考实现 | 有价值的做法 | PeriDock 采用的边界 |
| --- | --- | --- |
| [BatteryHub v1.1.5](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/devices.cpp#L145-L208) | 先判断已知协议，结合设备属性和标准字段。[AirPods 路径](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/airpods.cpp)区分广播与专用驱动 | 复用系统信息和标准接口，仅解析公开广播字段，不安装驱动 |
| [HaloBattery v2.1.1](https://github.com/HeyOkay/HaloBattery/blob/v2.1.1/src/HaloBattery.Core/Providers/Generic/GenericHidProtocolProvider.cs) | 同一协议族按设备定义复用，[蓝牙属性](https://github.com/HeyOkay/HaloBattery/blob/v2.1.1/src/HaloBattery.Core/Providers/BluetoothPnpProvider.cs#L260-L325)与[耳机广播](https://github.com/HeyOkay/HaloBattery/blob/v2.1.1/src/HaloBattery.Core/Providers/Vendors/Earbuds/AdvertBudsProvider.cs#L352-L400)分离 | 在静态规则中限定允许的状态命令。公开地址与配对连接匹配且无产品冲突时才可自动采用 |
| [BatteryHub Taskbar v3.1](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/autodetect.rs#L1-L11) | 区分同族候选与明确命中，按[产品信息与广播](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/airpods.rs#L117-L178)判断耳机 | 未命中专用协议时仅走有证据的系统和标准路径。不向未知 HID 枚举试发命令 |

- 鼠标协议参考 [C++](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/ninjutso.cpp)、[HaloBattery 定义](https://github.com/HeyOkay/HaloBattery/blob/v2.1.1/src/HaloBattery.Core/Providers/Definitions/ninjutso_sprime.json)、[Rust](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L297)、[接口尺寸](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/docs/compatibility.md#L82)、[请求回显](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/252)及[双集合案例](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1198)。05/15 状态报告只解码 32 字节，04 只核对描述符。Windows [SetFeature](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_setfeature) 和 [GetFeature](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_getfeature) 的缓冲区长度取自集合能力。
- [USB HID Usage Tables 1.6](https://usb.org/sites/default/files/hut1_6.pdf) 第 33、87、126 页与 [HIDP_VALUE_CAPS](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_value_caps) 用于核对键盘、耳机、电池字段及位宽。独立集合不得混读按键，只有同报告且证据明确的标志才表示充电。
- 端点和设备容器参见 [Windows 设备信息](https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/device-information-properties)。耳机型号与电量布局另核对 [CAPod](https://github.com/d4rken-org/capod/tree/1c2bb94924bb742c25064cff54807483cf4c772b/app/src/main/java/eu/darken/capod/pods/core/apple/ble/devices) 和 [Google Fast Pair Battery Notification](https://developers.google.com/nearby/fast-pair/specifications/extensions/batterynotification)。解析不保留账户过滤数据、原始广播或蓝牙地址。

## 1.2.1-preview.5 · 唤醒与显示

- 参考 [BatteryHub 的接收器连接事件](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/hidpp_events.h#L2-L10)和 [Solaar 的通知处理](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/notifications.py#L189-L199)核对 HID++ 通知。限定四个接收器型号、FF00:0001 专用集合、7 字节短报告和已授权槽位。未写入开启通知的寄存器。
- 参考 [HaloBattery 的系统蓝牙属性读取](https://github.com/HeyOkay/HaloBattery/blob/v2.1.1/src/HaloBattery.Core/Providers/BluetoothPnpProvider.cs#L653-L686)和[轮询协调](https://github.com/HeyOkay/HaloBattery/blob/v2.1.1/src/HaloBattery.Core/Scheduling/PollingCoordinator.cs#L240-L281)，在现有 .NET 发现与调度中实现一次性补查和并发限制。
- 参考 [BatteryHub Taskbar 的任务栏实现](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/bin/taskbar.rs#L8307-L8363)，沿用本项目独立的 WPF 渲染、空位验证与悬浮详情，加入示例预览、短时无读数留位和自动压缩。
- 以上为行为和协议参考。本轮未引入这些项目的源码、可执行文件、图标或运行时依赖。

## 1.2.1-preview.5 · 华硕有线键鼠自动试读

- 核对 [BatteryTray 的只读命令和直连接口](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L5-L22)、[各型号有线编号与刻度](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207)、Battery Hub 的[鼠标报告长度](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L772-L805)与[键盘状态字段](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1266-L1288)。沿用 PeriDock 的 RogDirect 解码器，逐条允许 20 条有线鼠标和 8 条有线键盘规则在满足 B 级条件时自动试读。
- 仅允许独立的厂商集合，输入和输出都要明确为无编号报告。读取时再次核对报告 ID 00。鼠标只查 `12 07`，键盘只查 `12 01`。MD301 限 MI3，四款短报告鼠标只接受 64/64/0 布局。五款仅有四级电量的鼠标保留原始档位。无响应、零值和休眠回复均不显示 0%。无线接收器、Omni 和 SpeedNova 未扩大权限。
- 仅完成软件回放。实际 USB 名称、接口布局和固件支持仍需实机确认。

## 1.2.0-preview.8 · 复核既有规则的读取条件

- [SCYROX V6 的接口记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1930)与 [LAMZU THORN 的接口记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3456)给出对应有线编号和集合长度。结合 BatteryTray 的[设备表](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/oem_mouse.rs#L156-L162)、[有线传输类型](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/oem_mouse.rs#L98-L112)和[查询路径](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/oem_mouse.rs#L411-L450)，本项目仍使用自己的 CompX 解码器。额外要求本机描述符证明双向独占 ID 08，收到的电量报告须满足 17 字节、命令 04、长度和校验条件。产品名相近的其他型号不沿用。
- [VigilWatt 的 VXE R1 有线记录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md#L556-L598)给出了 10C7 的两个不同长度集合和有线充电应答。[雷柏 1244 的接口记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2258)也显示了同用途的不同长度集合。PeriDock 只在有独立报告编号的证据时自动区分这两类接口。未取得编号的重叠布局仍需确认。
- 标准电量集合参照 Microsoft 的 [HIDP_CAPS](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_caps)、[HIDP_BUTTON_CAPS](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_button_caps) 和 [HidD_GetFeature](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_getfeature)。数据索引总数覆盖多个报告，实际只请求电池字段所属的报告。
- 标准接口缺失产品名时，依据 [SetupDiOpenDeviceInterfaceW](https://learn.microsoft.com/en-us/windows/win32/api/setupapi/nf-setupapi-setupdiopendeviceinterfacew) 和 [SetupDiGetDeviceInterfaceDetailW](https://learn.microsoft.com/en-us/windows/win32/api/setupapi/nf-setupapi-setupdigetdeviceinterfacedetailw) 复核同一路径的当前设备节点。接口被移除、路径变更、容器或名称不一致都取消本次读取。
- 仅交叉核对协议事实及设备描述，未引入外部源码或二进制文件。已核对 [BatteryTray 许可证](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/LICENSE)和 [VigilWatt 许可证](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/LICENSE)。外部记录不能替代本项目实物验收。[Node 75 LP 接收器的公开反馈](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5221#issuecomment-8006092834)仍缺乏电量报文，保留拒绝记录。

## 1.2.0-preview.4 · 键盘与手柄的同编号保护

- 8BitDo Retro 87 X 使用[专用状态帧说明](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/docs/8bitdo_retro87.md)和[无线](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/763)、[有线](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1236)两组描述符。只核对键盘接口的元数据，发现手柄或游戏杆时拒绝。2.4G 必须先明确在线，键盘直连只读电量。不对 Retro 18 发起请求。Ultimate 2 的 310B 仍有[直连和接收器复用接口的歧义](https://github.com/MiguelSanzBr/8bitdo-ultimate2-linux/blob/HEAD/docs/PROTOCOL.md)，未启用。
- AJAZZ AK820 MAX Plus 只接受 [0138 的 FEFE 接口和状态记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2854)。电量和模式均在第一页，检查内部产品 0C45:8044。无需第二页，也不对同号其他固件试探不同指令。
- GameSir 依据[专用状态查询](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/controllers.rs#L265-L319)、[SAPJoy 设备信息格式](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/pull/2785)、[103E](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1871)和[1098](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1169)接口。手柄充电哨兵 FF 无百分比，地址字段不保存、不上传、不用作身份。1050 的连接方式缺少一致证据，普通游戏输入帧不作为状态接口。
- 核对过 [GPLv3 项目的许可证](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/LICENSE)。只参考其公开硬件描述及协议事实，由 PeriDock 独立编写固定查询、状态机和回放测试。其他项目实测不计入本项目样本。

## 1.2.0-preview.4 · 按连接选择试读

复核了 BatteryTray、Battery Hub 与 VigilWatt 对应提交的 MIT 许可，在随包的 Protocol-LICENSES.txt 保留声明。设备反馈只用作公开型号、接口和状态字段的佐证。以本项目的固定查询和 C# 解析器实现，未加载第三方插件或运行外部脚本。

- 华硕独立设备依据 [BatteryTray 的型号、接口与刻度表](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L60-L254)、[Battery Hub 的鼠标记录](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L772-L817)及[键盘记录](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1266-L1288)。按明确型号、接口、读写长度和无编号报告筛选，Windows 报告保留首字节 00。老款只上报档位。Falchion 系列单独取第 11 偏移，不把第 6 偏移的粗略值显示成百分比。仅有公开型号而无原始 USB 产品串时，保守地只接受该精确型号名，实际设备可能无法匹配。
- Omni 与 SpeedNova 依据 [配对表和分通道规则](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L335-L419)、[Scope II 96 对照](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/asus-rog.md#L3-L54)、[Azoth 96 HE 的 1C12 记录](https://github.com/HeyOkay/HaloBattery/issues/238#issuecomment-6876578460)和 [Azoth X 的通道差异](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4762)。只查询用户选择的角色，每次核对同一总线的配对表、报告编号和类别，未知型号、角色冲突、睡眠或拔插都无法产生新电量。没有可靠子设备序列号，不按型号归并或保存历史。
- Delta II、Pelta、Cetra 两代依据 [耳机状态键](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/usb_headsets.rs#L927-L978)、[左右耳和盒子字段](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L2048-L2103)及[外部耳机实测](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/asus-rog.md#L62-L98)。先核电量再读充电，第二次查询超时只保留新电量，充电未知。缺耳不补零、不沿用上次值，盒子无充电依据。两款 Cetra 的偏移和命令不同。
- [VGN KC2](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/vgn.md#L12-L55)和 [适用产品表](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1829-L1847)只发 B3 06 并收 B4 06，不轮询 Keychron 槽位。仅 F1 V5 Turbo+ 采用公开充电位，其余保留未知。狼蛛 V9 Pro+ 依据[产品名与 1A 状态](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/aula.md#L138-L145)沿用先等心跳的保护，不回退到其他同 PID 鼠标。
- [ATK、VXE 直连与 NANO](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md#L275-L289)、[R1 Nearlink 双接口](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md#L584-L594)、[11FE 单次状态与关机记录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md#L627-L650)和 [CompX 设备表](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/oem_mouse.rs#L113-L205)。11FE 只发有证据的 04，其他需链路确认的接收器保留 03 前置条件。不同报告长度、名称和重复集合不授权查询。
- NuPhy 共享接收器只帮助识别、绑定。目录中 3247 和 2620 分别核对不同的六集合布局。参考 [U1 拒绝读取的记录](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L496-L508)。不重复本机已被拒绝的命令。

2026-12-26。沿用 PeriDock 的平台访问、授权、解绑、任务调度与数据模型。复用已公开的通信格式、字段和硬件指纹，用 C# 实现严格子集。未引入上游程序、脚本、安装器或整份设备库。合成测试由本项目编写，外部项目的设备结果只作线索。随包提供四个 MIT 参考项目的原许可与署名，见 notices/Protocol-LICENSES.txt。

## P0 与 P1

- 原有 atk-arc、x1、aurora、wh80 证据仍见 references.md。新增规则中 wdm-编号 指向 [Wireless Device Battery Monitor 的公开用户反馈](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues)。只核对 USB 产品字符串与描述符等事实，未复制其 GPL 源码。用户填写的型号不作为可靠身份。
- 17 字节接收器和直连鼠标，参考 [BatteryTray / oem_mouse.rs](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/oem_mouse.rs#L1-L27)、[Voltide / VxeProvider.cs](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/VxeProvider.cs#L10-L46) 与 [ATKA9AiraddProvider.cs](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/ATKA9AiraddProvider.cs#L9-L64)。结合 [10C9 双长度接口](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1958)选 17 字节通道。只对有 SET_REPORT 使用依据的组合指定 [HidD_SetOutputReport](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_setoutputreport)，不自动更换发送方法。需确认链路的接收器若拒绝 03 就停止。本机旧 ATK 的独立绑定标识规则不套用到其他固件。
- Aurora 的限定设备参考 [BatteryTray / compx_page.rs](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/compx_page.rs#L1-L28)。只读 83 状态，未增加其他鼠标的配对命令。接收器给出未充电的零值时保持待确认。
- SONiX 的通用 33 字节状态格式参考 [VigilWatt / EWEADN](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/eweadn.md#L9-L20)、[BatteryTray / sonix_keyboard.rs](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/sonix_keyboard.rs#L1-L23)。有精确 X87 名称时按 [Voltide / EweadnX87Provider.cs](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/EweadnX87Provider.cs#L306-L355)核对信息页制造商 2、产品 5 与无线模式。共享名称只给通用键盘标识，紧凑报告没有充电位。

## P2

- 20 字节 BY 通道依据 [VigilWatt / F99](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/aula.md#L7-L43)、[K98](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/lingbao.md#L59-L80)、[迈从](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/mchose.md#L22-L48)、[BatteryTray / 型号证据](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/aula_mchose.rs#L93-L117)和 [Voltide / MchoseProvider.cs](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/MchoseProvider.cs#L156-L178)。只接受已知布局和已验证校验和的子集。未将设备名或型号代码当作个人设备标识。使用 [VGN 型号匹配依据](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/aula_mchose.rs#L52-L63)限定 VGN 的直接查询。AULA 的 SONiX 接口另见 [#1291](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1291)。
- 只读 VT 候选取 [VigilWatt 的 Rapoo Hub 硬件目录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/src/VigilWatt.Core/Plugins/Rapoo/rapoo-catalog.json) 与 [BatteryTray 的被动报告表](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/passive_mice.rs#L214-L290)中明确相符的 VT 编号对，排除 [Voltide 记录的歧义](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/RapooProvider.cs#L28-L40)。按 [VigilWatt 的硬件记录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/rapoo.md#L25-L43)核验无线链路、状态和本体 PID。目录来自厂商资料，只作候选。

## P3

- [Logitech 的公开协议目录](https://github.com/Logitech/cpg-docs/blob/f9107a4e3190d798f9be8c5d596f255f5e5741d2/hidpp20/README.rst#L1-L7)、[TaskbarLogiBattery 的双集合访问](https://github.com/batuhanbecel/TaskbarLogiBattery/blob/f3883064aa8e4254efc3c8605b20ee9e66420940/src/Hidpp.cs#L17-L65)和[电量功能](https://github.com/batuhanbecel/TaskbarLogiBattery/blob/f3883064aa8e4254efc3c8605b20ee9e66420940/src/Devices.cs#L518-L567)用于核对报文格式。只实现 HID++ 2.x 的状态读取，不发送配对、改键、配置、启用事件或固件指令。
- [VigilWatt 的连接记录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/logitech.md#L23-L35)、[接收器目录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/src/VigilWatt.Core/Plugins/Logitech/logitech-hidpp.json#L2-L26)和[状态与类型字段](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/src/VigilWatt.Core/Plugins/Logitech/HidppCodec.cs#L95-L165)用于区分长短请求、槽位、功能和充电状态。统一电量的能力标志见 [Linux HID++ 驱动的公开定义](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-logitech-hidpp.c#L1460-L1508)，仅核对字段，未引入驱动代码。仅有毫伏时显示电压。
- 设备线索来自 [PRO X SUPERLIGHT 2](https://github.com/libratbag/libratbag/issues/1572)、[接收器](https://github.com/pwr-Solaar/Solaar/issues/3372)和 [PRO X TKL](https://github.com/pwr-Solaar/Solaar/issues/3155) 等用户记录。接收器 PID 不代表已确定配对型号。型号、设备身份及接口均需在实际机器上核对。

## 追加键盘与耳机

- [BatteryTray 的键盘接收器分类](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/keyboards.rs#L352-L500)、[Voltide 的 ATK V75X 字段对照](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/ATKV75KeyboardProvider.cs#L12-L55)和 [VigilWatt 的 V98 Pro 记录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/vgn.md#L101-L113)。目录中的 vgn-1a、atk-1a、ak992、cherry-3 分别锁定产品串、固定或计数标签、长度和辅助条件。不会对 320F:5088 的其他键盘尝试指令。AULA 8K 依据[先监听在线心跳的做法](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/keyboards.rs#L514-L553)，未收到明确在线消息时不发送请求。
- [ATK N9V2](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/ATKN9V2UltimateProvider.cs#L12-L62)限定 FF90 状态集合。[nova-pro 基站](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/SteelSeriesNovaProvider.cs#L9-L24)和[第二份状态说明](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/headset.rs#L749-L754)用来核对连接标志和八级刻度，仅发布档位。以上都没有独立实物验收。

## 只读监听

- [BatteryTray / passive_mice](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/passive_mice.rs#L5-L36)与[旧型号编号对](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/passive_mice.rs#L213-L219)说明了雷柏 BB B0 与 Incott 09 状态格式。目录中 rapoo-bb 仅针对具体接收器。093A:522C 也用于其他品牌，未将 W1、SC900PRO 等产品纳入。
- [AULA G9 两种消息格式](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/aula.md#L105-L116)只核对连接字节与百分比。两个 PID 均要求 AULA G9 产品名和专用集合。不会使用音效字段或发送任何命令。

## 雷蛇鼠标

- [OpenRazer 状态命令](https://github.com/openrazer/openrazer/blob/d2ef6275b0a4b8accc30df10993dd0c2ed7f26dd/driver/razerchromacommon.c#L1057-L1070)和[校验格式](https://github.com/openrazer/openrazer/blob/d2ef6275b0a4b8accc30df10993dd0c2ed7f26dd/driver/razercommon.c#L111-L123)仅用于核对协议事实，原驱动为 GPL-2.0-or-later，没有引入驱动代码。[BatteryTray 的接口和时序](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/razer_peripheral.rs#L67-L141)、[VigilWatt 的 Viper 实测记录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/devices/razer-viper-se.md#L21-L53)和[设备证据表](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/src/VigilWatt.Core/Plugins/Razer/razer-catalog.json)用于核对目录中的 razer-feature。按独立的型号、PID 和电源类型建立规则。
- 交叉检查 59 个不同 PID 的型号、传输方式、事务号、等待时间和可选充电查询，未发现字段冲突。仅限指定集合、MI 与 91 字节 Feature。不会访问其他协议、灯光、按键或共享底座。不把忙碌应答当作成功，不对休眠零值发提醒。

## 更多键盘、耳机和手柄

- 05AC:024F 只尝试[有记录的 20 01 单次状态](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/ganss.md#L26-L48)。[GS3104T-Pro](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5124) 和 [GS3075T](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4963) 都要求 MI3 的 33 字节 FF60 与 MI4 的 65 字节 FF59，后者只核对布局。GS3075T 依据同族布局列为候选，尚无电量实测。[狼蛛 F108 Pro](https://github.com/evren-oct/vigil-watt/pull/34) 另按完整产品名独立匹配。报告号、校验和、命令与来源都需一致。不会把共享编号视为品牌或查询许可。
- [飞智手柄的报告、型号代码及档位](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/controllers.rs#L67-L98)、[状态解析](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/controllers.rs#L219-L258)、[黑武士 5 Pro 无线和有线对照](https://github.com/HeyOkay/HaloBattery/issues/191#issuecomment-5975670003)及 [MI2 实例](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4747)。APEX 6 和黑武士 5 Pro 的 33 字节报告使用编号 0。只接受 FFEE 接收器布局和来自匹配型号的无线回复。充电时不从低四位恢复电量。黑武士 5 Pro 在 Windows 手柄接口返回放电中 1000/1000 且无速率时跳过这个已知占位组合。
- 罗技 Centurion 参考 [BatteryTray 的公开格式和型号](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/centurion.rs#L1-L20)、[外部报文对照](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/centurion.rs#L346-L501)、[PRO X 2 记录](https://github.com/Sapd/HeadsetControl/issues/539#issuecomment-4985410798)、[G325 记录](https://github.com/Sapd/HeadsetControl/issues/581)及[第二位 G325 用户](https://github.com/Sapd/HeadsetControl/pull/671)。先查接收器桥接服务 0003，再查耳机的 0104 电池功能，均与对应型号的已知编号一致才读状态。三次收发共享同一时限、句柄和试读授权，拒绝回显、分片和不一致的设备或软件标识。G325 使用与 G HUB 显示一致的第二个电量字节，其他型号取首字节。PRO X 2 的 03 不视为充满。
- G733 的 [0AFE 布局](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2152) 和 [FF43 通道](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/headset.rs#L152-L163) 支持一个手动 HID++ 尝试。只询问声明的电量功能，未获百分比时保留实际电压或档位，不套用第三方放电曲线。[Node 75 LP 的新增反馈](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5221)仍无可靠电量字段，保持仅识别接收器。

## 更多鼠标和手柄

- [Pulsar X2 V2](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/pulsar.md#L8-L42) 与 X2H Mini 共享 3554:F508。分别限定产品名，X2 V2 还要求报告 08。[漫步者接收器](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/hecate.md#L46-L83) 35BB:D3FB 仅纳入固件 0102，先确认连接再读百分比，无充电位实证。另一条 [G5M Pro](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/hecate.md#L85-L108) 在 FF1C:0092 使用命令 1A，过滤心跳、自身回显及零占位，满电标志需与 100% 一致。
- [英菲克 KP 8K](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/inphic.md#L7-L22) 仅监听 MI2 的 FF00:0001 五字节 03 76 41 状态，FF01 接口只作身份校验。同名但集合不同的 [#861](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/861) 或同编号异名的 [#2807](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2807) 都不授权。
- [飞智 APEX 5](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/flydigi.md#L12-L68) 使用 [#950](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/950) 和 [#3742](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3742) 的 USB 布局交叉核对。只读 FFA0:0001 的 03 → 04 心跳，逐字节核对状态头。电量按原始档位显示，11h 仅表示正在充电。排除蓝牙、FFEE 输出和标准输入。

## HyperX

- [Cloud Flight 2 应答和错误接口](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5318)、[完整布局](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/2813)与 [VigilWatt 设备记录](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/hyperx-cf2.md#L10-L66) 证明 FF90:FF00 和 FF13:0001 分工不同。只在前者先查在线再读电量，忽略确认帧和事件。该型号暂不推断充电。Cloud III 过滤[休眠占位帧](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L176-L189)，同一次请求仍可等待有效回复。
- [Kingston 经典款协议](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L975-L991)、[Flight S 端口](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/348) 和 [Cloud II Wireless 反馈](https://github.com/HeyOkay/HaloBattery/issues/192)。两者均限 FF13:0001，分别要求 MI5、MI3 以及 06 输出与 0B 输入报告。只有收到有效百分比才查充电状态，零值不作读数。以上均为外部资料和协议回放，待本项目实机核对。


- [BatteryTray 的两代 Pulsefire 交互](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/hyperx.rs#L221-L380)与[配套耳机格式](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/headset.rs#L544-L608)。参照[上游 Haste 2 的唤醒记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/docs/hyperx_haste_2.md#L25-L43)，在每条连接的遥测层用单调时钟复核，不共享型号级缓存。Haste 一代的两个通路见 [#1009](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1009)。
- [HeadsetControl 的 Cloud Alpha 收发次序](https://github.com/Sapd/HeadsetControl/blob/580e62d43a1f6bb9be0c2f90a589fc68a2ae6c25/lib/devices/hyperx_cloud_alpha_wireless.hpp#L56-L115)与目录内的原始设备报告用于对照。仅研究公开协议字段，独立编写 C# 查询和测试。排除不同集合的 Cloud III S、未经确认的其他相似 PID 及基于电压拟合的百分比。

## VGN V98Pro V4

- 查询与校验对照 [VigilWatt 的实物报告摘要](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/vgn.md#L130-L138)、[Windows 64 字节数据布局](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/tests/vgn_protocol_test.cpp#L202-L252)和[另一款接收器的描述](https://github.com/wushuai0802/myfinder-device-battery/issues/702)。另查阅 [MyFinder 的证据说明](https://github.com/wushuai0802/myfinder-device-battery/blob/43ea590cacabd3f365cf6c39f88ce43cf407ed07/engine/providers/vgn_v4_keyboard.py#L1-L30)，后者为 AGPLv3，不移植实现。C# 独立实现 09 87 的直接读法。没有把同用途页的其他设备加入规则。
- Windows 使用 [HIDP_CAPS](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_caps) 和 [HidP_GetValueCaps](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/nf-hidpi-hidp_getvaluecaps) 验证输入和输出均为单一 09 号报告，带按钮或不能确认的集合不发包。

## 赛睿与补充有线

- 鼠标的[两代数据格式](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/steelseries.rs#L182-L239)及[耳机的型号分支](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/headset.rs#L757-L809)。对照 HeadsetControl 的 [GameBuds 左右耳字段](https://github.com/Sapd/HeadsetControl/blob/580e62d43a1f6bb9be0c2f90a589fc68a2ae6c25/lib/devices/steelseries_arctis_gamebuds.hpp#L32-L42)、[Nova 7 百分比与档位的型号分界](https://github.com/Sapd/HeadsetControl/blob/580e62d43a1f6bb9be0c2f90a589fc68a2ae6c25/lib/devices/steelseries_arctis_nova_7.hpp#L134-L162)、[7+ 档位](https://github.com/Sapd/HeadsetControl/blob/580e62d43a1f6bb9be0c2f90a589fc68a2ae6c25/lib/devices/steelseries_arctis_7_plus.hpp#L99-L124)及 [Nova 系列 Windows 报告](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/steelseries.cpp#L90-L122)。仅借鉴协议字段，未移植外部代码。
- [Omni 的不同电源标志解释](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/steelseries_elite.cpp#L80-L109)存在差异。本实现要求主机及耳机均有连接证据，忽略事件帧，不把 99% 抬升到 100%。[Haste 2 有线记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/376)提供了 0D97 接口的用途与长度，限定同名的唯一 64 字节集合。

## USB HID 标准通用路径

- 按 [USB-IF HID Usage Tables 1.6](https://www.usb.org/sites/default/files/hut1_6.pdf#page=380) 和 [Windows SDK 用途表](https://github.com/microsoft/win32metadata/blob/7c49607e21cdfa37d302f651bfa031beb7b81760/generation/WinSDK/RecompiledIdlHeaders/shared/hidusage.h)核对。原有 06/20 保留其描述符量程。新增 85/64 只接收 0–100 的相对剩余电量，排除设计容量百分比、原始剩余容量等字段。依据 [HID Power Devices 的字段定义](https://www.usb.org/sites/default/files/pdcv10_0.pdf#page=37)。
- 顶层集合为 01/02、01/04、01/05、01/06、06/01、0B/05、0C/01。只读取独立的标准电池 Feature，无输出、无输入流。
- [Windows SDK 电池状态用途](https://github.com/microsoft/win32metadata/blob/7c49607e21cdfa37d302f651bfa031beb7b81760/generation/WinSDK/RecompiledIdlHeaders/shared/hidusage.h#L420-L422)和[二值字段结构](https://github.com/microsoft/win32metadata/blob/7c49607e21cdfa37d302f651bfa031beb7b81760/generation/WinSDK/RecompiledIdlHeaders/shared/hidpi.h#L68-L105)用于核对 85/44–46。仅认可与电量字段同一报告和同一集合的二值状态，或逻辑范围明确为 0–1、位宽 2–32、计数为 1 的独立标量。[HidP_GetUsages](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/nf-hidpi-hidp_getusages) 只解析已获取的 Feature。状态矛盾、范围不明、重复字段或混入其他功能时拒读。
- 适配层按 [Data Indices](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/data-indices) 与 [HIDP_BUTTON_CAPS](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_button_caps) 核对同一集合内全部 Feature 用途的索引和长度。标量由 [HidP_GetUsageValue](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidpi/nf-hidpi-hidp_getusagevalue) 从同一份电量报告提取。多位状态值必须为 0 或 1，其他值不能解释为充电。位宽和范围是本项目的保守读取条件，未验证具体固件。

## ATK、MCHOSE 和 Corsair 耳机

- 对照 [BatteryTray 记录的 55 65 型号与接口](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/headset.rs#L432-L515)和[回包字段](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/headset.rs#L899-L999)。1A 在不同固件可表示休眠或未知，一律不使用附带电量。V9 Pro 的充电码 00 与其他型号不同，排除原始命令回显。S9 Pro 共用 291D:385D，名称不符时不授权。
- [Bragi 的只读电量属性](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/headset.rs#L1022-L1063)。锁定专用接收器、耳机目标、读取操作及成功状态。排除不带属性号的极小值、接收器自身与音量事件，不切换硬件模式，不写配置。

## 游戏控制器的 Windows 通用入口

- 对照微软的 [RawGameController](https://learn.microsoft.com/en-us/uwp/api/windows.gaming.input.rawgamecontroller) 和 [TryGetBatteryReport](https://learn.microsoft.com/en-us/uwp/api/windows.gaming.input.rawgamecontroller.trygetbatteryreport)，以及项目引用的 Windows SDK 元数据。仅在设置开启后生效，不访问输入/震动。额外的系统控制器不保证具有电池报告。

## NuPhy U1 识别

- [专用目录尾部](hid-catalog.md)逐项列出公开名称及接口报告。U1 型号不能用 19F5:2620 唯一区分。新增名称只在公开的六个接口组合完全吻合时显示。桌面端不依靠产品名称开启通信。
- [Battery Hub 对 NuPhy IO 和 Air75 V3 ISO 的观察](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1580-L1594)与 [nuphykit 对 Air100 V3 的电量路径观察](https://github.com/gig3m/nuphykit/blob/d92d8ae748705dd938363268d7328a2c67e5dd66/PROTOCOL.md#L3221-L3224)仅作为反例。两者均不能证明 Node 75 LP 各固件版本的查询能力。用户可通过蓝牙查看键盘独立上报的电量。

### Node 75 LP 专项

- [NuPhy Node75 LP 官方手册](https://cdn.shopify.com/s/files/1/0268/7297/1373/files/NuPhy_Node75-LP_260225.pdf?v=1782790459#page=2)第 03、09 节给出无线通道、点阵快捷键与五档范围。诊断页独立绘制对照图。没有将指示灯解释成电脑采集的测量值。
- 参照 [NuPhyIO 网页驱动](https://drive.nuphy.io/static/js/main.558f2a63.js)与 [Node75 Companion 的协议记录](https://github.com/sasa233333a/node75-companion/blob/main/docs/protocol.md#battery-investigation)区分模式查询、有线功能页和不同产品。仅核对公开字段。已测 0043 接收器拒绝模式查询后立即停止，交付版本不含该请求。
- [BrimDeck 对 NuPhy 事件的记录](https://github.com/MoFeng2223/BrimDeck/blob/3c2494d965315427f25feaa84560073f6a4c19d6/src/BrimDeck.Core/Brands/NuPhy.cs)采用 Apache-2.0。只参考其他型号的 FA FB 06、07 事件格式，独立编写候选判定与反例测试，未复制实现。若看到相同格式，仍须独立验证型号、数值变化和离线行为。
- `PeriDock.Probe.exe --node75-listen` 是独立、手动的诊断操作。要求唯一 U1、准确产品名、0043、六个集合及 MI 03 专用字段均吻合，关闭 NuPhyIO 后使用。最多等 15 秒收取一个状态帧，不发送命令、不读取按键接口，不输出原始内容，不向桌面、提醒或历史写入结果。退出、移除或监听失效时关闭句柄。

## 罗技 Nano 与音频补充

- 参考 [Solaar 的接收器规格](https://github.com/pwr-Solaar/Solaar/blob/e7304c4c451cc9bb4f206a914844525e67856a28/lib/logitech_receiver/base_usb.py#L149-L178)、[直连设备](https://github.com/pwr-Solaar/Solaar/blob/e7304c4c451cc9bb4f206a914844525e67856a28/lib/logitech_receiver/descriptors.py#L420-L424)及 [ADC](https://github.com/pwr-Solaar/Solaar/blob/e7304c4c451cc9bb4f206a914844525e67856a28/lib/logitech_receiver/hidpp20.py#L2271-L2277)，对照 [Wireless Device Battery Monitor 的集合分类](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/logitech.cpp#L30-L38)和[地址选择](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/logitech.cpp#L354-L370)。仅依据协议事实独立编写，没有并入这些项目的代码。每个接口组合的报告编号见目录。
- [VigilWatt 的电压与充电标志](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/logitech.md#L48-L55)、[PRO X 2 独立报文](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/logitech.md#L130-L142)。MIT 声明见随包许可。保守拒绝未知 ADC 状态，不引入电压换算曲线。

## Keychron 8K 系列

- 独立实现。参考 [接收器槽位格式](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/keychron.cpp#L31-L45)、[Link-KM 对应关系](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/keychron.cpp#L364-L402)、[HaloBattery 的型号线索](https://github.com/HeyOkay/HaloBattery/blob/ee15d11bf5a360d84db7ef44b9a38930b18ec0fb/src/HaloBattery.Core/Providers/Vendors/KeychronProvider.cs#L24-L28)与 [Battery Hub 记录的 SKN 及 8K 状态字段](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1825-L1847)。未采用通用 PID 范围或复制源代码。
- 只解析带明确应答 ID 的帧。不使用 008C 接口，不查询键盘或切换配对槽。接收器名称和公开反馈名可能不同，详见目录中的各条来源。

## 键鼠补充

- 迈从 [GLW 命令及接口](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/mchose_keyboard.cpp#L1-L25)与 [0900 设备信息字段](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/mchose_modern.cpp#L1-L27)。同时对照 [BatteryTray 的 K87 V3 记录](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/keyboards.rs#L612-L665)与 [HaloBattery 用户提供的产品名及 1018 集合](https://github.com/HeyOkay/HaloBattery/issues/618)。只读一个端点，按名称和校验阻止跨型号。未移植源码。报告 4D 需要描述符再次声明输入与输出。
- [Battery Hub 的 AJAZZ 与 Weikav 接口记录](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1561-L1577)用于约束已有 SONiX 通道。未确认的充电字段不展示。[Semico 帧](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/semico.cpp#L1-L17)和 [BatteryTray 的 Apex 读数单位](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/keyboards.rs#L27-L33)仅复用协议事实。

## 同用途接口与 Razer 音频

- [迈从 A7 V3 Pro 用户报告](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5081)、[HECATE G5 Max 指令格式](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/hecate_mojhon.cpp#L7-L44)及 [G3 Max 共用协议的线索](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1724-L1741)。借助系统已解析的描述符定位唯一报告通道，未复用轮流尝试集合或灯光唤醒策略。部分固件可能不满足专用报告条件。
- [Razer V2 与 Kraken 读取及校验](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/razer_headset.cpp#L98-L134)、[V3 应答格式](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L276-L312)。独立实现，只使用 FF14 的 GET 21、2A，拒绝不同路由、校验不符及未请求的推送。

## 主动查询与休眠

- [BatteryTray 的固件休眠观察](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/keyboards.rs#L257-L263)和 [Razer 耳机过频查询反馈](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js#L1849-L1858)提示，不同外设可承受的查询频率不同。PeriDock 在自身调度器中分别控制刷新间隔。32 分钟与 12 秒是本项目试验参数，均需要实测复核。

## 罗技 HID++ 电量精度

- [0x1000 的状态、能力位与档位数量](https://github.com/torvalds/linux/blob/v6.15/drivers/hid/hid-logitech-hidpp.c#L1166-L1294)及 [0x1004 的能力位、支持的档位掩码与错误状态](https://github.com/torvalds/linux/blob/v6.15/drivers/hid/hid-logitech-hidpp.c#L1553-L1652)。只查阅公开字段及分档依据，独立实现。标准电池功能先调用只读能力查询，档位少于 10 或缺少里程标志时只显示低、中、高。30 起显示中，80 以上显示高。充满以充电状态为准。统一电池功能的档位必须受支持且唯一。两者的零值不作为百分比，允许独立的充电或已充满标志。

## 罗技 G735 与海盗船键鼠

- G735 对照 [接口记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/806)、[G HUB 对照及 F2 字段](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/logitech_g735.cpp#L1-L12)和 [Battery Hub 的协议记录](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/logitech-f2.js#L1-L22)。只核对公开事实，独立实现。必须符合两路接口，确认双向 271 字节 F2，电池功能 0104 确认在 02 才读取。只接受匹配本次请求的回复，忽略下一档字段。其他 F2 设备和 G435 未启用。
- 仅限 [K65 PLUS 接收器](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/668)、[有线](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/3920)和 [HARPOON 接收器](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1692)。核对 [BatteryTray 的只读属性、单机和配对型号](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/corsair.rs#L1-L24)与[产品列表](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/corsair.rs#L98-L144)，对照 [K65 的外部电量记录和类型误判](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5043)。键盘不能凭伴随鼠标接口归类。先关闭 iCUE。仅 FF42:0001 无编号通道，FF42:0002 仅核对规格。接收器第一槽返回匹配产品后再读 0F 属性，要求同一次试读两次读数相同，不把低位电源状态码当作电量，不发保活或模式切换命令。未使用 iCUE SDK，不支持通用共享接收器。
