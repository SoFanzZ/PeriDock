# 安全与隐私

## 报告安全问题

如果问题可能导致个人资料泄露、获取非预期权限或错误执行下载内容，请勿在公开 Issue、PR 或截图中发布细节。

1. 打开仓库的 [Security](https://github.com/SoFanzZ/PeriDock/security) 页面。如有 **Report a vulnerability**，请使用[私密报告](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/report-privately)。
2. 如果没有该入口，请仅在普通 Issue 中请求维护者提供私下联系方式。请先保留细节，等待双方确认私下渠道。
3. 私下报告中写明 PeriDock 版本、文件来源与 SHA-256、Windows 版本、受影响的功能和已知影响。勿发送凭据、完整个人配置或可执行样本。

当前优先处理最新公开预发布包和主分支可复现的问题。旧版本请同时注明是否能在新版本复现。设备读数、适配或界面问题可使用[反馈表单](https://github.com/SoFanzZ/PeriDock/issues/new/choose)。

## 可信下载

仅从[本仓库 Releases](https://github.com/SoFanzZ/PeriDock/releases) 获取成品。当前预发布文件未做代码签名。可在下载目录用 PowerShell 计算文件散列，与该版本的 `SHA256SUMS.txt` 及[分发记录](docs/distribution.md)核对。

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath (Read-Host '输入下载文件的路径')
```

校验值可以发现内容不一致，无法独立证明发布者身份。若散列不同、来源异常或系统提示风险，请暂停使用并保留检测信息。请勿关闭防护、添加排除项或从隔离区恢复文件来尝试运行。应用更新下载后由用户决定是否安装，应用不自动执行下载内容。请只把可信厂商网址设为网页驱动。

## 本地数据

有已授权且等待恢复的键鼠接收器时，桌面应用临时向 Windows 登记对应的设备类别。只请求 [RAWINPUTHEADER](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getrawinputdata) 并核对[设备接口名称](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getrawinputdeviceinfow)。不读取按键、按钮、滚轮或坐标，不安装输入钩子。用于合并重复消息的句柄和短期限流计时仅保留在内存中，不保存活动记录。没有候选、暂停或退出时撤销登记。

| 内容 | 处理方式 |
| --- | --- |
| 设置和自动副本 | 位于 `%LOCALAPPDATA%\PeriDock`，可能含别名、设备关联和网页驱动网址。不要将账号、密码或临时令牌写入网址 |
| 手动备份 | 使用设备标识摘要匹配，别名可选。备份可以直接读取，请勿公开分享 |
| 电量历史与 CSV | 记录默认关闭。历史按保留时间清理。导出的 CSV 包含时间和电量变化，需自行保存和删除 |
| 诊断与日志 | 诊断可预览后保存，可选 USB 型号和版本。请检查内容后只分享必要部分。事件日志留在本机 |
| 发布检查 | 启动时默认查询 GitHub，设置底部可关闭。请求中不附带外设列表和电量。主动打开厂商网页时由浏览器连接该站点 |

卸载会保留个人数据。移除最后一个版本后，如需删除这些资料，请先关闭托盘程序，确认无保留或回退需要。操作说明见[使用手册](docs/portable.md)。

## English

Use the private reporting option under [Security](https://github.com/SoFanzZ/PeriDock/security) if available. Otherwise, request a private contact in a public issue without disclosing the vulnerability. Include the affected version and impact only through the private channel. Never attach secrets, personal settings or executable samples. Preview binaries are unsigned. Verify the published SHA-256 and leave system protection enabled.
