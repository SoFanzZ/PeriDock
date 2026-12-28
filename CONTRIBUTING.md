# 参与 PeriDock

欢迎反馈问题、补充设备实测和改进代码。请先查看[设备清单](docs/compatibility.md)与[已知问题](docs/known-issues.md)，再选择[问题、建议或设备适配表单](https://github.com/SoFanzZ/PeriDock/issues/new/choose)。涉及个人数据或安全风险时请先阅读[安全说明](SECURITY.md)。

已有协议的硬件修订可先按[扩展契约试点](docs/extensions-v1.md)准备正反样例，运行离线校验。工具不会安装规则，也不会访问外设。

## 本地开发

在 Windows x64 上使用 PowerShell 7 及 .NET 10 SDK。SDK 起始版本及选择规则见 [global.json](global.json)。

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet build PeriDock.slnx -c Release --no-restore
dotnet test PeriDock.slnx -c Release --no-build
dotnet run --project tools/PeriDock.Probe -c Release --no-build -- --platform
```

`--platform` 只显示环境与版本。Probe 默认枚举系统属性和描述符，`--names` 可能显示个人名称，`--read` 才请求白名单设备读数。桌面应用按当前 Windows 账户读取和保存设置。使用日常电脑测试前，先退出托盘并单独备份数据目录。安装和卸载自动化使用一次性的 Windows 测试环境。

## 提交变更

- 尽量让一个变更解决一个问题。先看[架构决策](docs/architecture.md)，将设备协议、监控规则、Windows 接口和显示逻辑留在各自的模块。
- 为可能失败的路径加入回归测试。特别注意超时、取消、断连、迟到回调、句柄释放和旧配置读取。新增依赖请说明用途、体积影响和许可来源。
- 调整视图时检查窄窗口、键盘导航、系统缩放及深浅配色。可以[生成离屏图片](assets/README.md)。合成读数必须标明来源。
- 新设备按[适配器指南](docs/adapters.md)限定型号、传输方式、接口和协议。未知设备只枚举。回放测试与实机证据分别记录，其他项目的支持清单不能直接作为本项目的验证结果。
- 提交前检查 `git diff --check` 及待提交文件。不要提交调试日志、个人配置、设备标识、安装包、第三方仓库或构建缓存。

## 测试说明

请在 PR 中说明更改前后的用户行为、系统版本、运行命令、结果和仍未覆盖的环境。报告实机结果时区分蓝牙、2.4G 和有线。遇到设备值不变时说明是否有新的时间证据。测试机的系统电量缓存、应用读数、厂商软件和实物指示可分别列出。

[验证台账](docs/validation.md) · [同包验收](docs/acceptance.md) · [打包与发布](docs/distribution.md) · [参考与许可](docs/references.md)

## English

Use the commands above on Windows x64. Keep changes focused and describe how you tested them. Separate protocol fixtures and UI examples from hardware observations. Include only sanitized evidence. Check third-party licenses before submitting code or resources. See the [English overview](README.en.md) for supported workflows.
