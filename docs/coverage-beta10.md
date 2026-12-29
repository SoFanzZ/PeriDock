# Beta 10 外设兼容性对照

2026-12-29 · 本地测试版 · Windows 10 / 11 x64

如果要查自己的设备，请先看[按品牌查找](devices.md)，再按[接口和 USB 编号](hid-catalog.md)核对连接方式。使用蓝牙电池服务、Windows 电量属性、标准 HID 电池字段或手柄系统接口的设备，可以无需厂商专用规则就取得读数。

## 这次扩展了什么

相对 Beta 9，新增 201 条专用规则、186 组不同的 USB 编号、94 个型号或系列条目。新增规则中 190 条允许在条件具备时自动尝试，11 条无线耳机规则需用户确认。另外 34 条原来需要确认的规则改为对应设备活动后自动读取。用户关闭的连接和全局开关继续生效。总数请看[兼容性清单](compatibility.md)。

| 对照对象 | Beta 9 | Beta 10 | Beta 10 其中可自动尝试 | 核对范围 |
| --- | ---: | ---: | ---: | --- |
| [Taskbar 共享设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/known_receivers.rs) | 328 / 337 | 337 / 337 | 304 | VID、PID、有线或无线方向、对应协议族 |
| [Taskbar CompX](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/compx.rs) 和 [扩展表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/compx_extra.rs) | 142 / 145 | 145 / 145 | 143 | 同上，重复 USB 编号合并 |
| [BatteryHub 共享设备表](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/known_receivers.cpp) | 191 / 241 | 231 / 241 | 197 | 同上，保留更专用的本地路径差异 |
| [HaloBattery PulsarProvider](https://github.com/HeyOkay/HaloBattery/blob/v2.1.1/src/HaloBattery.Core/Providers/Vendors/PulsarProvider.Tables.cs) | 81 / 128 | 125 / 128 | — | 只比较明确收录的 USB 编号，124 项落在 CompX 鼠标路径 |
| [HaloBattery 41 份协议定义](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers/Definitions) | 104 / 188 | 168 / 188 | — | 只比较去重的明确 USB 编号，排除任意 PID 规则 |

每行有自己的分母，表间有重复，不能相加。自动尝试要求当地连接满足完整接口、状态、所有权和用户偏好条件。两个 Taskbar 表中还有 33 和 2 项需要确认。表格没有覆盖全部独立驱动，也没有测量实际成功率、市场覆盖率或功耗。

## 从三个项目采用的做法

- **Taskbar** 按协议族选择状态命令，再用实际报告验证。PeriDock 允许部分有完整接口证据的接收器使用通用名称。重名或多接口时不会把鼠标活动归到另一台设备。对照 [Delux](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/delux.rs) 后，M800 系列、初代 Sora 和联想 M6X 系列的充电状态与百分比分开。充电时可能读到虚高值，只显示充电，充满标志单独处理。
- **BatteryHub** 同一品牌按不同厂商通道分流。[Telink / 机械师](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/machenike.cpp) 的 008C 接口只允许 5 个已知编号、固定 33/33/1001 布局和状态报告 51。仅在这个报告上收发 21 字节。休眠时拒绝缓存百分比，明确在线时接受有效的 0%。[JBL Quantum](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/jbl.cpp) 使用 Feature 88 和输入 86，不发送输出 87。
- **HaloBattery** 把同一编号的多套固件布局分开。G-Wolves 的 FF02 按 CompX 读取，FFFF 独立 65 字节 Feature 走另一套查询。两条同时满足时停止，避免多发。VAXEE 和部分 Teevolution 即使没有独立型号条目，也可凭明确的无线标记和对应接口进入活动后读取。
- **蓝牙耳机** 对照 [Taskbar BLE](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/ble.rs)、[BatteryHub Fast Pair](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/fastpair.cpp) 和 [HaloBattery 耳机实现](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers/Vendors/Earbuds)。按 [Google 电量字段顺序](https://developers.google.com/nearby/fast-pair/specifications/extensions/batterynotification) 解析左右耳与盒子，兼容只含双耳的短消息。不给缺失部件补值。AirPods Pro 的随机地址最多提供附近估读。单次强信号预览要求已知型号或精确系列名加双耳、没有第二个可能来源。附近估读不参与提醒、统计和历史。
- **耗电控制** 不增加常驻扫描，不用定时命令寻找休眠鼠标。新增无线键鼠只在对应设备有活动后发一次状态请求，普通刷新不触发。间隔至少为鼠标 3 分钟、键盘 15 分钟。允许短时间获取同一查询的返回值，不用多种命令试探。蓝牙沿用原有被动扫描窗口。厂商工具或已知电量程序占用时暂缓自动查询。

## 还不能下结论的部分

- BatteryHub 的 320F:706B、373B:129E 与本地有线方向定义不同。另有 320F:706E、7065、7063、7067、22BA 和 35BB:D00B、D00F、A226 使用不同的专用分支。保留差异，未为了提高数字而合并统计。
- HaloBattery 的 3554:FB2D 涉及充电时不可靠的电量推算，F5BB、F522 只在明确无线且布局匹配时按通用路径处理。41 份定义中还缺 20 个明确编号，含若干 HyperX 耳机、旧版 JBL、Alienware 键盘和其他专用鼠标。3554:FC0A 的公开说明指出接收器可在拔掉鼠标电池后仍回传缓存值，暂未作为实时来源。
- 新增路径未做本项目实物验收。尚不能承诺 TYPE33ES、Sora V2、AirPods Pro 在任意电脑正常读数。NuPhy Node 75 LP 的 0043 接收器和 0028 有线固件仍只识别连接，不能拿蓝牙旧读数替代。

## 复核方法

1. 退出其他电量软件和网页驱动，先记录电脑系统版本、设备型号、USB 编号、固件和连接方式。不开启额外试读，移动对应鼠标或轻按键盘 Shift。
2. 核对首页和任务栏。对照同一设备的厂商程序时轮流运行。记录首次读数时间、充电、休眠再唤醒、拔插和切换连接时有无重复卡片或旧值。
3. 优先验证 TYPE33ES 的 373E:0084 与 0054、Sora V2 的 AE11、AE1C、AE8A 或 AE8C、AirPods Pro 开盖和合盖，再核对 Telink、G-Wolves、JBL 和多设备共存。无法读数可在诊断页预览适配报告。
4. 只复查静态表时，可在本地仓库运行以下命令。固定输入版本，解析器在行数变化时会报错。对比 Beta 9 可换用该版本的目录文件。

```powershell
node eng/Compare-Taskbar.mjs '../Taskbar-v3.1' 'docs/hid-catalog.md' '../BatteryHub-v1.1.5' '../HaloBattery-v2.1.1'
```

## 版本与许可

核对 [BatteryHub v1.1.5](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/c745b8f81357fd368a506d3080117f50b14d82f7)、[Taskbar v3.1](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/b63efa738d2f1b9d32ac91a65ed9c79b48d667cf) 及 [HaloBattery v2.1.1](https://github.com/HeyOkay/HaloBattery/tree/ee15d11bf5a360d84db7ef44b9a38930b18ec0fb)。前两者采用 GPL v3 或更高版本，HaloBattery 为 GPL v3 only，另附特定的附加许可。本轮依据公开接口事实独立实现，未打包第三方源码、二进制或构建脚本。
