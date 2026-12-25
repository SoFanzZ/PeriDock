# PeriDock 0.4.0-preview.7

面向 Windows 10 / 11 原生 x64 的中文托盘电量工具。**这是未签名的预发布版**，适合试用和反馈。初次使用建议下载 `-self-contained.zip`。请核对下方的文件名和 SHA-256，完整解压后双击 `PeriDock.exe`。

## 这一版的变化

- 设置改为四组，版本更新移至最下方。默认启动时检查一次 GitHub 发布版，可关闭或手动检查。若有新版，点击主面板的提示即可定位到下载入口。更新包校验后由用户安装或解压。
- 点名称旁的铅笔可直接编辑设备别名。键盘聚焦卡片后也可按 `F2`，回车保存、`Esc` 取消。留空保存恢复默认名称。别名仅在 PeriDock 内生效。
- 设备名称下方只显示“蓝牙 · 3 分钟前”“2.4G · 刚刚”等简短信息。没有有效读数时只显示连接方式。点开设备详情仍可查看电量来源。
- 设备列表和管理页增加“驱动”按钮。用“驱动 +”填写网址并保存，之后点“驱动 ↗”即可在默认浏览器中打开。每台设备可单独修改或清空。
- 设备离线时隐藏电量、充电信息、最近读数和历史曲线。保留本地设置及历史，重新连接后按有效读数更新。
- “设置 → 界面配色”提供松石青、曜石黑、雾藤紫、灰原棕、海盐蓝和蔷薇粉。切换后立即生效并自动记住选择。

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
