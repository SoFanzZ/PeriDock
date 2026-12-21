# 兼容性清单

## 外部资料

仅为调查线索，详见[固定版本与许可](references.md)。

| 品牌与型号 | 连接方式 | 外部证据 |
| --- | --- | --- |
| ATK X1 Ultimate | 373B:108C 接收器、108B 有线 | HaloBattery 报告读取，按 NearLink 另列。不同接收器不可通用。 |
| LAMZU Maya X | 373E:001E 8K、001C 有线 | HaloBattery 有记录。8K 是接收器规格。 |
| NuPhy WH80 | 蓝牙、19F5:A011 有线 | 社区报告系统和 GATT 可读。有线协议独立。 |
| NuPhy Node 75 | 蓝牙、U1、USB | Battery Hub 对 Node 系列部分组合未确认。 |
| 华为 FreeClip 2 | 蓝牙 | OpenFreebuds 有 SPP 说明，与系统报告分开核验。 |

## 本项目回放

CompX 17 字节链路和电量回放、BAS 0–100 边界、模拟品牌接入与故障注入通过。所有合成夹具仅存在于 tests。

## 本项目实机

2026-12-21，Windows 10 Pro 22H2 x64 19045.6466。型号仅按系统报告或接收器名称列出，不记录个人设备标识。

| 对象 | 通道 | 本项目实测范围 | 仍待核对 |
| --- | --- | --- | --- |
| Wireless mouse 8k dongle-M | ATK 373B:1303，bcdDevice 0120，MI 01 | **单次读通**。在线确认后 95%，未充电。仅接收器身份已核对 | 鼠标具体型号及固件、网页关闭对照、3 个电量点、充电、断电和唤醒 |
| HUAWEI FreeClip 2 | 经典蓝牙 | 枚举、离线判定，Windows 有缓存，未当作在线读数 | 在线、精度、续航与分耳能力 |
| Node 75 LP-1 | BLE | 枚举、离线判定，Windows 有缓存，主动读取跳过 | 在线、GATT 服务及通知、充电与唤醒 |
| Rainy 75 RT | USB 36B0:352F | 仅枚举，未发送厂商命令 | 未知型号不声明支持 |

bcdDevice 是 USB 版本字段，不能作为鼠标固件证明。没有通过完整型号验收的设备。其他未知 HID 仅在管理页显示。
