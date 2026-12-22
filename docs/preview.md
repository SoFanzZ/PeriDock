# PeriDock 0.4.0-preview.2

面向 Windows 10 / 11 原生 x64 的中文托盘电量工具。**这是未签名的预发布版**，适合试用和反馈。初次使用建议下载 `-self-contained.zip`。请核对下方的文件名和 SHA-256，完整解压后双击 `PeriDock.exe`。

## 这一版的变化

- 在“我的外设”旁点击最低电量，直接打开对应设备。已固定的托盘设备保持不变。
- 列表为空时可找回隐藏设备。支持关闭提示，改进了键盘焦点和屏幕阅读器的设备描述。
- 列表中按 `Ctrl+,` 打开设置，按 `Ctrl+M` 切换管理页，按 `Esc` 逐层返回并收起。
- 设置页提供离线手册和本机数据目录。清空历史或缩短保留期前会请求确认。
- 新增仅为当前用户安装的中文向导，继续提供两种便携版。
- 补充了历史清理确认、键盘导航、安装与卸载的自动化检查。未新增已验收的外设型号。
- 修正离线手册目录可能跳错段落的问题。长测报告分别列出累计观测时长和最长连续时长。

## 如何选择

- `setup.exe` 含运行时，从开始菜单启动。可在 Windows 应用列表中卸载。
- `self-contained.zip` 含运行时，解压后直接运行 PeriDock.exe。
- `desktop-runtime.zip` 体积较小，需要 .NET 10 Desktop Runtime x64。

只需下载其中一个版本。升级前退出托盘程序，备份 `%LOCALAPPDATA%\PeriDock`。从便携版迁移时，请先关闭旧版的登录启动，安装后按需重新开启。

## 适用范围与未验收项

- Windows 11 ARM64 上的 x64 兼容运行只作补充。Windows 11 原生 x64 普通账户、两套干净系统和完整安装向导交互仍需验收。
- 两套系统各 10 轮真实断开恢复、3–5 台真实外设同时在线 8 小时、关闭厂商工具后的双通道独立更新、睡眠唤醒、登录启动与实际通知仍待验证。
- 设备能力和连接方式会影响读数。经典蓝牙可能长时间等待系统更新，部分耳机只能报告总电量。没有用系统离线缓存、接收器在位或合成样本确认型号精度。

查看[使用手册](https://github.com/SoFanzZ/PeriDock/blob/main/docs/portable.md)、[兼容清单](https://github.com/SoFanzZ/PeriDock/blob/main/docs/compatibility.md)、[已知问题](https://github.com/SoFanzZ/PeriDock/blob/main/docs/known-issues.md)和[验收进度](https://github.com/SoFanzZ/PeriDock/blob/main/docs/acceptance.md)。
