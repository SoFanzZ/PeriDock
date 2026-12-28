# PeriDock 2.0.0-beta.1

**Windows 10 / 11 x64 公开测试版** · [稳定版 1.2.0](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0) · [查询设备](https://github.com/SoFanzZ/PeriDock/blob/v2.0.0-beta.1/docs/devices.md) · [反馈兼容性](https://github.com/SoFanzZ/PeriDock/issues/new?template=device.yml)

## 如何试用

推荐下载 **PeriDock-2.0.0-beta.1-win-x64-self-contained.zip**，内含运行环境，完整解压到新目录后运行 `PeriDock.exe`。已安装 .NET 10 桌面运行时 x64 的用户也可以选择 `desktop-runtime.zip`。`setup.exe` 会更新当前用户的安装版本。所有程序包均未签名。

**先退出旧版，完整备份 `%LOCALAPPDATA%\PeriDock`。** 安装版与便携版共用设置和历史。保存新的耳机广播读数后，1.2.0 可能以只读方式打开。回退时先退出 Beta，再还原备份和原程序。1.2.0 的常规更新检查会跳过此测试版。

## 相比 1.2.0 有哪些变化

- **设备识别**。扩展 Ninjutso、Sprime 和通用 HID 读取，改进多接口设备匹配。新增对部分 AirPods、Beats 和 Fast Pair 耳机电量广播的处理。
- **电量与续航**。分开记录左右耳、充电盒和各连接的有效数据。单独的充电状态变化不会让旧读数重新生效。历史样本充分时，首页可查看预估续航。
- **休眠与切换**。利用可用的设备事件恢复查询，减少重复刷新。切换连接、换绑接收器或从网页驱动恢复时重新核对设备身份。
- **任务栏与设置**。优化多设备显示和偏好保存，减少列表刷新时的内存分配。保留已有绑定、别名和颜色。

## 欢迎重点测试

- **Ninjutso Sora V2**。有线 AE11 满足条件后自动试读。AE12 至 AE16 及 AE1C、AE8A、AE8C 接收器需在诊断页确认试读。请先关闭厂商工具与网页驱动。
- **AirPods Pro**。在 Windows 配对并连接。系统没有电量时，可在“诊断 → 查看附近广播”检查。Apple 广播约 10% 一档。归属未核实的结果仅供临时对照。

欢迎按[试用与反馈说明](https://github.com/SoFanzZ/PeriDock/blob/v2.0.0-beta.1/docs/beta-testing.md)提交设备型号、连接方式和结果。请勿公开蓝牙地址、序列号、原始报文或个人配置。

## 已知限制

目录收录 475 条厂商规则。Sora V2 和 AirPods Pro 仍需实机对照。NuPhy Node 75 LP 已知有线 0028 和接收器 0043 只识别连接，不能读取电量。FreeClip 2 目前仅有系统总电量记录。Windows 11 原生 x64、多屏、实际耗电及整机休眠恢复仍待复核。详见[兼容性说明](https://github.com/SoFanzZ/PeriDock/blob/v2.0.0-beta.1/docs/compatibility.md)。
