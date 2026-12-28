# PeriDock 2.0.0-beta.2

**Windows 10 / 11 x64 本地测试版** · [稳定版 1.2.0](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0) · [公开测试版 Beta 1](https://github.com/SoFanzZ/PeriDock/releases/tag/v2.0.0-beta.1) · [反馈兼容性](https://github.com/SoFanzZ/PeriDock/issues/new?template=device.yml)

## 一台外设，多种连接

- 切换有线、2.4G 或蓝牙后，首页可能提示两条连接来自同一台外设。选择“核对绑定”查看设备名称、连接方式和要保留的设置，确认后再合并。“稍后”只在本次运行中跳过，“不是同一台”会记住这对连接。
- 蓝牙与有线已经绑定的键盘，可以从历史记录找到原来的组并加入接收器。三种连接共用别名、颜色和提醒，每条连接单独记录电量。
- 部分 Logitech HID++ 鼠标和键盘在接收器和有线连接都提供一致的单机标识及型号时可以自动归组。存在重复、冲突或独立有线设置时保留原卡片。此功能还需实机对照。

## 如何试用

本次本地包 **PeriDock-2.0.0-beta.2-win-x64-desktop-runtime.zip** 需要 .NET 10 桌面运行时 x64。完整解压到新目录后运行 `PeriDock.exe`。该包未签名。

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
