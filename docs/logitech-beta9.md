# Beta 9 · 罗技 HID++ 适配记录

## 覆盖范围

本轮增加 7 条直连鼠标规则及 1 条接收器规则。静态 HID++ 自动候选从 6 条有线、9 条无线变为 13 条有线、10 条无线。接收器可能对应多个商品型号，不能把接收器数当作鼠标数量。下表链接是公开 USB 描述符线索，本轮没有在这些设备上实测电量。

| USB ID | 对应产品或接口 | 状态集合 | 接口来源 |
|---|---|---|---|
| 046D:C086 | G903 有线 | MI01 FF00 | [#2153](https://github.com/wushuai0802/myfinder-device-battery/issues/2153) |
| 046D:C088 | G PRO Wireless 有线 | MI02 FF00 | [#3447](https://github.com/wushuai0802/myfinder-device-battery/issues/3447) |
| 046D:C08D | G502 LIGHTSPEED 有线 | MI02 FF00 | [#3568](https://github.com/wushuai0802/myfinder-device-battery/issues/3568) |
| 046D:C094 | PRO X Wireless 有线 | MI02 FF00 | [#2555](https://github.com/wushuai0802/myfinder-device-battery/issues/2555) |
| 046D:C09A | PRO 2 MOUSE 有线 | MI02 FF43 | [#3118](https://github.com/wushuai0802/myfinder-device-battery/issues/3118) |
| 046D:C09F | PRO X SUPERLIGHT 2c 有线 | MI02 FF00 | [#1986](https://github.com/wushuai0802/myfinder-device-battery/issues/1986) |
| 046D:C0A7 | G304 X LIGHTSPEED 有线 | MI02 FF00 | [#2773](https://github.com/wushuai0802/myfinder-device-battery/issues/2773) |
| 046D:C543 | LIGHTSPEED 接收器 | MI02 FF00 | [#4503](https://github.com/wushuai0802/myfinder-device-battery/issues/4503)、[Linux 接收器表](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-logitech-dj.c) |

## 通用路径

[Taskbar v3.1 的 Logitech 驱动](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/logitech.rs#L1019-L1045) 在同一物理设备下查找长短 HID++ 集合，再发现电池特性。我们借鉴这种按能力查询的方式，按 PeriDock 的传输、归属及电源管理方式独立实现。上游 [Cargo.toml](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/Cargo.toml) 声明 GPL-3.0-or-later，本次未复制上游代码。

静态目录未收录某个产品编号时，可以在本机按描述符识别一部分新 G 系列直连鼠标。这条动态路径不计入静态规则数量。

1. 参考 [Solaar 的 USB 设备分类](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/base_usb.py)，本轮只检查 046D:C07D–C0AF 范围，限制在普通 USB 或有线模式。已收录编号的产品名、接口不符时仍按原规则拒绝。
2. 产品名称须符合 G 加三位数字及限定的无线鼠标系列后缀。只看名称不能判断接线方式，必须同时匹配 MI00 单鼠标、MI01 辅助按键、媒体及系统控制和两条同接口的 FF00 状态集合。只检查描述符，不读取键鼠输入。多余集合、重复路径、固件升级接口、缺失报告编号、跨接口拼接均不进入这条路径。
3. 自动读取需要短报告 10 和长报告 11 的双向专用描述符。打开时再次验证。直连只查询地址 FF。动态产品仅显示通用系列标签，绑定身份沿用原有设备身份校验，不以型号建立绑定。
4. C543 沿用 LIGHTSPEED 的活动门控。只在同一来源鼠标活动后检查接收器本地容量和首个配对类型，明确单槽鼠标后才查询子设备，并复核设备身份。多槽、键盘、身份缺失均停止。空闲期间不扫槽，不改配对、通知掩码或固件设置。
5. 参考 [HID++ 1.x 错误定义](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/hidpp10_constants.py#L129-L140)，连接失败、未知设备按连接不可用处理，忙碌和资源错误暂时退让。错误帧仍需匹配本次请求和地址。保持 1004、1000、1001 的电池特性发现顺序，只有档位或毫伏时按原单位显示。

## 验证边界

自动化用例见 `HidPlusDirectTests`、`HidPlusTests` 和 `AutomaticSessionTests`。合成样例覆盖目录外匹配、用户关闭自动读取、接收器活动来源、空闲静默、双向报告、归属与错误分类。实机仍需核对这 8 种 USB 接口在不同固件下的报告编号、与厂商软件读数的一致性、充电切换、休眠恢复和功耗。
