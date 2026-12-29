# Beta 9 · 雷柏鼠标被动电量

本轮新增 12 条连接规则，涵盖 8 条接收器和 4 条有线连接。它们都只监听厂商状态集合，既不发送状态请求，也不读取键盘或鼠标的操作输入。一个型号的两种连接各占一条。下表是协议覆盖范围，尚待 PeriDock 实机验收。

| 雷柏系列 | 接收器 PID | 有线 PID | 读取条件 |
|---|---|---|---|
| VT9 Air | 1200 | — | 7 字节 BB |
| VT9 Pro | 1211、1601、185A | — | 7 字节 BB，1601 兼容通用 HID 名称 |
| VT1 Pro Max | 1235 | 4433 | 7 字节 BB |
| VT3 Pro | — | 4415 | 7 字节 BB |
| MT760 | 1870 | — | 7 字节 BB，空产品名要求完整复合设备布局 |
| VT2 RT V2 | 1B20 | 4B20 | 07，核对本体 PID |
| VT3S V2 | 1464 | 4664 | 07，仅 MI 1 的 19/19/0，核对本体 4664 |

## 选取与解码

- 所有连接都限定 VID 24AE、已知 PID 和 FF00:0002。BB 只接收 MI 1 的 7/7/0，核对 BB B0 帧头、状态和百分比。出现同用途的 10 字节设置集合或 1601 的 12 字节集合时，只有两个独立报告 ID 都得到确认且电量报告为 BB，才能自动读取。缺少报告描述、冲突、同号或多余集合均无法自动放行。
- 1870 在部分 Windows 环境没有 HID 产品名。必须同一总线、容器、版本，七个集合的接口、用途和长度全部对应，且没有固件更新标志，才按 MT760 选择状态接口。重新打开时只允许只读的 7 字节状态接口使用空名。静置期间可能没有上报，延长被动静默窗口到 75 秒，不增加轮询。
- 07 的 19 字节常规布局要求模式及内嵌本体 PID 一致，接收器另查末字节高位。1417、1421 的状态 00 也可以代表放电。其余 19 字节接收器仅在本体和无线状态均匹配时保留有效百分比，充电方向显示未知。
- 部分固件另有 MI 1 的 16/16/0 布局，仍要求内嵌本体 PID。无本体字段的 13/13/0 只接受 1413、4613、1417、1423、4616。VT7 短帧按高半字节识别链路，跳过 0% 和 1% 占位。1464 与 4664 均不走短帧。实际监听按当前描述符取长度，离线通用回放工具仍使用 19 字节主布局。

## 依据与验证

参考 [Taskbar v3.1 雷柏驱动](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/rapoo.rs) 和 [旧版 C++ 协议说明](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/rapoo.cpp)。两者属 GPL 系列，PeriDock 依据协议事实独立编写 C#，未引入其源码或二进制。

外部报告可复核 [VT3S V2 本体标识](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/647)、[VT3S Max 状态 00](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/1288)、[MT760 完整集合](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/464)、[MT760 空名称与厂商读数对照](https://github.com/wushuai0802/myfinder-device-battery/issues/1463) 和 [VT9 PRO 通用名称](https://github.com/wushuai0802/myfinder-device-battery/issues/1172)。

自动测试使用合成描述符和状态帧，覆盖不同固件长度、错误链路、本体错配、占位和无效百分比、报告冲突、空名称及缺失接口。后续需在真实设备上对照厂商软件读数，复查休眠唤醒、充电切换、驱动共存和持续监听功耗。
