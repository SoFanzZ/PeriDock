# 制作与发布

目标为 Windows 10 22H2 与 Windows 11 25H2 的原生 x64 系统。发布时单独核对[同包验收表](acceptance.md)、[兼容清单](compatibility.md)、[第三方声明](references.md)与[已知问题](known-issues.md)。

## v2.0.0 正式版

[GitHub Release](https://github.com/SoFanzZ/PeriDock/releases/tag/v2.0.0) 提供安装版、自包含便携版、依赖 .NET 10 桌面运行时的轻量便携版、各包校验值、[统一清单](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-SHA256SUMS.txt)、离线手册和发行说明。发布时核实同一源提交与归档，安装包嵌入自包含 ZIP 的 SHA-256。此版本未签名。

从 1.x 升级前请退出旧程序并备份整个 `%LOCALAPPDATA%\PeriDock`。安装版运行新版安装程序，便携版解压到新文件夹。退回旧版前请恢复升级前的数据备份。

## v1.2.0 自动读取与多模式连接

[发布页](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0)包含 Windows x64 安装版、自包含便携版和依赖桌面运行时的轻量包。另有逐包校验文件、统一 SHA-256 清单、离线手册和发行说明。三种程序包采用同一份源代码。使用 [SHA-256 清单](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-SHA256SUMS.txt)核对公开文件。本版未签名，校验文件用于检查完整性，不能验证发布者身份。

正式版的发布流程先核对主分支提交、Windows 构建结果和归档摘要，再逐项核对文件名、长度、SHA-256 和说明中的校验值。发布作业只使用同一提交的成功构建产物。安装生命周期检查在临时 Windows 实例中从 1.0.0 升级。

准备正式签名时，使用 Windows 当前用户的有效代码签名证书。下例中的 `$id` 为指定证书的 40 位十六进制指纹，`$compiler` 为本地 NSIS 编译器压缩包的路径。

```powershell
./eng/Test-Publisher.ps1
./eng/Publish-Portable.ps1 -SigningThumbprint $id
./eng/Publish-Installer.ps1 -SigningThumbprint $id -CompilerArchive $compiler
./eng/New-ReleaseDraft.ps1
./eng/Test-ReleaseAssets.ps1 -PublisherThumbprint $id
```

签名构建同时生成两种 ZIP。对主程序、探测程序和六个项目 DLL 签名并验证，两个包复用相同的项目文件。安装器打包前验证自包含包，打包后对安装器签名。最后一步只检查成品的嵌入签名和证书指纹，不需要私钥。运行时依赖保持原样。尚未接入可信时间戳服务，NSIS 内嵌卸载器未单独签名。脚本使用 PowerShell 的[签名命令](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.security/set-authenticodesignature?view=powershell-7.5)和[验签命令](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.security/get-authenticodesignature?view=powershell-7.5)。

## 本地 1.2.0-preview.4

此版仅制作 Windows x64 便携包。使用系统 .NET 10 桌面运行时的版本为 `PeriDock-1.2.0-preview.4-win-x64-desktop-runtime.zip`，自带运行时的版本以 `-self-contained.zip` 结尾。随包有用户手册和离线兼容性目录。先核对 ZIP 和交付时对应的 `.sha256`，再完整解压到独立的新目录。本版未签名，不提供自动覆盖安装。

本版本的 `PeriDock.exe --smoke-ui` 可在不启动硬件监控的情况下隐藏加载界面并退出，返回 0 表示自检成功。它不验证设备通信、桌面交互或通知送达。仅对已确认支持该选项的构建使用。旧版 `--smoke` 会刷新设备。实机验证另见[单独清单](field-check.md)。

## 本地 1.1.0-preview.6

2026-12-26，提交 `871a21767084a5522b5b8afb9fc9bb4c3e7fc886` 的精简版 `PeriDock-1.1.0-preview.6-win-x64-desktop-runtime.zip` 共 7,673,055 字节，解压后 29 个文件共 28,248,874 字节。SHA-256 为 `7BCAA11AD471367C865BA4632D356413C021CCB0BE0F8A0D7F64770C260DF048`。已核对解压内容和启动自检，仅供本地试用。

## 本地 1.1.0-preview.5

2026-12-26，基于提交 `a155442a4342011ec490a8eb48cb64575aa4c50d` 构建精简版 `PeriDock-1.1.0-preview.5-win-x64-desktop-runtime.zip`。文件大小 7,672,279 字节，解压后 29 个文件共 28,246,868 字节。SHA-256 为 `C27B6788D9B413D1E469DB8DB2E3B058DEECAEBCD1CAE38BD8381C4780D94EEF`。

已核对解压文件、便携手册链接和普通用户启动自检。本次只提供本地试用，未更新 GitHub Release。包内的验证记录为构建时快照，包体散列记录在构建后的仓库文档中。

## 本地 1.1.0-preview.4

本机于 2026-12-26 验证以下两个 Windows x64 便携包，程序提交为 `2c2b7b5b2b332609cd558dd6a0b462961a9bd8f3`。这两份文件仅供本地试用。未制作本版安装器，未提交到公开发行页。

| 文件名结尾 | ZIP 字节 | 解压字节 | SHA-256 |
| --- | ---: | ---: | --- |
| `desktop-runtime.zip` | 7,660,992 | 28,221,998 | `ABEA53A8263CE1EC8C8B8F39D4520D007891C2E9D7411CC68B3140B7F1F18E89` |
| `self-contained.zip` | 77,952,571 | 191,010,893 | `3427E95FF04C42EB10A8BD8C7BE6DE55A10CF6B4D78E93043E5BB2C67F0A1983` |

两个 ZIP 均通过普通权限启动和退出检查。查看[验证台账](validation.md)了解实测范围。校验值在打包后写入仓库记录，原始包内的文档保持构建时的版本。

使用 `eng/Publish-Portable.ps1` 时，每次发布使用单独的编译目录。桌面程序和探测工具共享这次构建结果，普通开发构建的内嵌调试符号不会被带入。归档前检查项目 DLL 的调试记录和解压布局下的文档引用。两种运行时打包方式分别生成散列文件。换目录重建时可核对每个解压文件的内容。ZIP 时间戳可能变化，分发和验收一律核对交付的原始 ZIP 散列。

执行 `eng/Test-PackageChecks.ps1` 时会核对同一版本两个 ZIP 中的共用文件、程序依赖版本、目标架构与运行时类型。单独保留的本地试用版仍可执行单包核验。准备发行时，`eng/Test-ReleaseAssets.ps1` 再对两个变体执行相同检查。

## v1.0.0 任务栏电量与提醒

项目维护者已确认以 1.0.0-preview.4 的功能发布 1.0.0。此次保留未签名状态，在[1.0.0 版本说明](https://github.com/SoFanzZ/PeriDock/blob/v1.0.0/docs/release.md)逐项列出实物和原生系统验收缺口。此前的预发布包和自动化记录各自保留，不据此上调设备适配等级。请从[正式版发布页](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.0.0)下载对应文件，并核对[正式版 SHA-256 清单](https://github.com/SoFanzZ/PeriDock/releases/download/v1.0.0/PeriDock-1.0.0-win-x64-SHA256SUMS.txt)。

## 已发布的 v1.0.0-preview.1

2026-12-26 公开的 [1.0.0-preview.1](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.0.0-preview.1) 为未签名预发布版。程序提交 [f02b493](https://github.com/SoFanzZ/PeriDock/commit/f02b4937e2cd3e62d0ba0ff6fb2b5e18771cdabc)，来自[Windows 构建 62](https://github.com/SoFanzZ/PeriDock/actions/runs/51842775607) 的归档 `PeriDock-preview-62`。该构建归档的 SHA-256 为 `B6E252947B7D734C7EE29CE036B76FF125E719E5863874A1FE1BCEDC23A43182`，单独下载时请用下表或[文件校验清单](https://github.com/SoFanzZ/PeriDock/releases/download/v1.0.0-preview.1/PeriDock-1.0.0-preview.1-win-x64-SHA256SUMS.txt)。

| Windows x64 文件 | 字节 | SHA-256 |
| --- | ---: | --- |
| `desktop-runtime.zip` | 7,632,791 | `868FFC7D15FCDE461C872649C7BAA84F8B84EE80C5A1254FDCA8882EAD554F34` |
| `self-contained.zip` | 77,971,852 | `2D4CC9A4DDD28312BDE7FB50AED6CD72218A8F8F4ABCBE68853A29AE3DF27592` |
| `setup.exe` | 74,974,063 | `222E199338192F1471069B7730EA9209739B2F136CC2EF93767B7656351A757E` |

在 Windows 10 普通权限下核对两个 ZIP，轻量版解压后 28,040,349 字节，自包含版解压后 190,917,620 字节。轻量版需要本机的 .NET 10 桌面运行时 x64，其中 Windows SDK 投影程序集占 26,086,944 字节。自包含版和安装版随包提供运行时。安装时另有卸载程序和声明文件。以上为磁盘文件大小，运行内存见[测量记录](v1-progress.md)。

[发布作业](https://github.com/SoFanzZ/PeriDock/actions/runs/51849655833)仅在 `publish/v1.0.0-preview.1` 分支上运行。发布使用已核对的原始构建，复查了主分支、标签、附件数量、长度和 GitHub 提供的逐文件摘要。公开后已取回全部 9 个文件并核对，内容与测试包相同。尚未完成的[双系统同包验收](acceptance.md)将使用公开的 `self-contained.zip`。从主分支再次打包可能得到同版本号的不同文件。

## 已发布的 v0.4.0-preview.2

2026-12-22，[GitHub 预发布版](https://github.com/SoFanzZ/PeriDock/releases/tag/v0.4.0-preview.2)关联程序提交 [59eb956](https://github.com/SoFanzZ/PeriDock/commit/59eb9562ef41c90e6de85e4a3b82784c7c7a6694)。[构建 32](https://github.com/SoFanzZ/PeriDock/actions/runs/51025660512) 的归档 `PeriDock-preview-32` 提供了全部 9 个附件。压缩归档 SHA-256 为 `4447AB612D3041DBFF8A332E9BD4EE482461A6EE282FBD8AA059122FB51AFDCB`。归档仅用于传递构建产物，下载单个文件时请使用下表。

| Windows x64 文件 | 字节 | SHA-256 |
| --- | ---: | --- |
| `self-contained.zip` | 77,773,917 | `B1F995E71681234985554AD120F1B1ED3F949D7CC8094F8602D05356B6ADD70E` |
| `desktop-runtime.zip` | 7,434,854 | `EFD79265E03A1A31C276B8A854D70C4513034A1AE46BC7429669AD493B2182F8` |
| `setup.exe` | 74,778,747 | `527E63ABBA64BC9266C9C60E0826AFA95E5B477DCB83AEF4E040FB828F9C3A18` |

[本次发布作业](https://github.com/SoFanzZ/PeriDock/actions/runs/51029984966)仅在独立的 `publish/v0.4.0-preview.2` 分支上运行。它检查主分支提交、成功的构建编号和归档标识，重新下载原产物，核对文件数量、大小、散列及说明，创建草稿并复查 GitHub 返回的 9 个散列，再公开为 pre-release。发布后复核了标签指向、非草稿状态、预发布标记和附件内容。常规工作流继续保持仓库只读权限，推送主分支不会自动发布。复测时请从 Release 获取同一文件，后续构建的版本号可能相同。

## 1.2.1-preview.2 起的程序目录

- 便携版的 `PeriDock/` 只保留 `PeriDock.exe` 和四个子目录。安装版需要额外的 `Uninstall.exe`。用户设置与历史仍位于 `%LOCALAPPDATA%\PeriDock`。
- `runtime/` 供桌面程序与探测工具共用。打包时由 .NET SDK 的 `CreateAppHost` 指定相对路径，无需自解压或后台启动器。`tools/` 包含探测工具与测量脚本，`docs/` 包含离线手册与型号索引，`notices/` 保存声明和许可。
- 历史发行包保持原布局。安装器根据已知文件清单处理旧版平铺文件。升级、卸载和回退应在隔离 Windows 环境测试，避免影响现用程序。
- 更新厂商规则后，依次运行 `./eng/Update-HidCatalog.ps1` 和 `./eng/Update-DeviceList.ps1`，同步两份 README 中的分类统计和品牌链接。`./eng/Test-Documentation.ps1` 会校验当前目录。

## 本机桌面快捷方式

在 Windows 上，可用 `./eng/Sync-DesktopShortcut.ps1 -Package $zip -ExpectedSha256 $sha -Create` 为当前工作区启用一次。请使用已核实的便携包及对应的 SHA-256。已有的其他同名快捷方式会保留。

之后本机通过 `eng/Publish-Portable.ps1` 成功打包时，脚本会校验新包及解压结果，并同步桌面上的 `PeriDock.lnk`。同一版本重新打包也可切换。旧版本、校验失败和普通编译均不改变入口。若使用 GitHub 上的构建，下载并核对后运行同一同步脚本，省略 `-Create`。删除快捷方式即可停止同步。清理目录时保留当前链接目标所在的 `artifacts/desktop` 子目录。

## 制作发布文件

在 Windows x64 的 PowerShell 7 中执行，安装 .NET 10 SDK。先提交代码并使用干净工作树，核对 `Directory.Build.props` 的版本与 `docs/release.md` 首行。以下过程不运行桌面程序或安装包。

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet build PeriDock.slnx -c Release --no-restore
./eng/Publish-Portable.ps1 -NoRestore
./eng/Publish-Portable.ps1 -NoRestore -FrameworkDependent
./eng/Publish-Installer.ps1
./eng/New-ReleaseDraft.ps1
```

已有 [NSIS 3.13 原版便携 ZIP](https://sourceforge.net/projects/nsis/files/NSIS%203/3.13/) 时，可将安装包构建命令改为 `./eng/Publish-Installer.ps1 -CompilerArchive 'D:\cache\nsis-3.13.zip'`。否则脚本使用 curl.exe 经 HTTPS 从 [SourceForge 下载服务与镜像](https://sourceforge.net/p/forge/documentation/Downloading%20files%20via%20the%20command%20line/)获取。任何来源均须通过固定的 SHA-256 校验才能解包和执行。更换编译器前应复核官方归档、许可和校验值。普通应用用户无需安装 NSIS。

输出目录为 `artifacts/distribution`。每次便携版打包完成后，`Limit-PreviewHistory.ps1` 会按版本号保留当前预览版和前三个历史版本。不同格式的 ZIP 计为同一版本。删除前校验这四版的压缩包和同名 SHA-256 文件，校验异常则停止清理。可以用 `./eng/Limit-PreviewHistory.ps1 -WhatIf` 预览。

清理只匹配该目录第一层的 PeriDock 预览版分发文件及配套清单。重建旧版时保留更高版本。正式版、子目录、实测数据和无关文件不参与轮换。已发布的原始文件可从 GitHub Release 取回。需要长期保留的其他验收材料请先移出分发目录。

本地只需解压当前使用的版本。换版时先退出旧程序，核对启动项、快捷方式和实测记录再移除旧解压目录。自动化测试的截图、临时浏览器配置和安装演练目录在核对后清理。开发期间删除项目的 `bin` 和 `obj` 后，按上面的还原步骤即可重新构建。

| 文件名后缀 | 用途 |
| --- | --- |
| `-setup.exe` | 当前用户安装包。输入为同次构建的自包含 ZIP |
| `-self-contained.zip` | 包含运行时的完整便携版，作为双系统同包验收基准 |
| `-desktop-runtime.zip` | 依赖外部 .NET 10 Desktop Runtime x64 的便携版 |
| `.sha256` 和 `-SHA256SUMS.txt` | 各包对应的校验文件与三包汇总 |
| `-guide.html` | 自包含 ZIP 内离线手册的副本 |
| `-release.md` | 本次预览版说明和实际文件散列，可用于撰写 GitHub Release 草稿 |

每次重新构建都需重新生成安装包、清单和说明，记录提交号以及实际下载文件的散列。备份旧文件后再重做同一版本，避免覆盖已有的实机验收依据。安装包的版本资源会记录输入 ZIP 的散列。散列相符仅能检查文件一致性，不能代替代码签名或实机验证。

## 安装程序维护

- 应用安装于 `%LOCALAPPDATA%\Programs\PeriDock\app`。开始菜单指向这一固定路径，数据目录仍为 `%LOCALAPPDATA%\PeriDock`。便携版和安装版共用设置，迁移时需手动转移登录启动项。
- 版本 `A.B.C-preview.N` 排序为 `A.B.C.N`，正式版使用保留值 65535。新向导拒绝直接覆盖为更低版本。升级的旧文件与新文件分开存放，文件切换失败时尝试恢复旧目录。
- 安装中断、掉电或杀毒软件占用可能留下 `incoming` 或 `previous`。出现冲突先关闭所有相关程序并备份三个目录及个人设置。若 `app` 缺失而 `previous` 完整，应先核对旧版来源、卸载记录和版本，再恢复旧目录。不要混合两套运行时。无法核实时保留原状并记录故障。
- 新版按自身清单清理旧目录，用户文件及新版已移除的旧组件可能留下。核对后将残余目录移出安装路径保存。卸载不清空数据目录。

## 回归与实机验证

Windows 工作流在推送主分支、P2 测试分支、创建拉取请求或手动运行时执行自动化测试。推送和手动触发时，还会在 Windows Server 及 Windows 11 ARM64 两项作业成功后复用同一份归档，生成独立的发布附件。跨作业 ZIP 和测试报告保留 1 天，待发布附件保留 3 天。该工作流没有发布权限。

`eng/Test-InstallerLifecycle.ps1` 只在 GitHub 提供的全新 x64 测试机上运行。它会核对旧版安装包散列、安装 1.0.0 正式版、升级到当前候选版、检查偏好、文件与注册项，再执行重装和故障测试，临时创建两个不同路径的登录启动项并卸载程序。脚本拒绝已有安装、数据、启动项或托盘进程的环境。不要在个人电脑模拟这些条件。

```powershell
dotnet test PeriDock.slnx -c Release --no-build
./eng/Test-PackageChecks.ps1
./eng/Test-ReleaseAssets.ps1
```

本机输出目录允许保留其他版本。对准备发布的独立目录，再执行 `./eng/Test-ReleaseAssets.ps1 -Folder <目录> -RequireExactSet`，核对 9 个文件、说明原文、三个下载包的散列与手册。这个目录只放原始成品，其他解压产物、诊断、日志或子目录均会使校验失败。

1. 保留源提交、两套 ZIP、安装包、说明及对应散列。对同一安装包分别执行 P2-1 至 P2-5，异常路径使用可还原的独立环境。为升级准备两个版本，确认快捷方式、版本、数据、卸载入口和登录启动指向。
2. 完整实机验收要求两套原生系统各完成 A1 至 A11 和 V1-1 至 V1-4。安装版还需单独核对桌面交互与权限。若换包、换签名或改动运行时，重新核对受影响的验收项。提前发布时应记录维护者的决定和剩余范围，发布页逐项列出实机缺口。
3. 对照实测结果修订版本说明与兼容清单。确定分发许可及签名策略。签名会改变文件散列，签名后再打包、生成散列和验收。
4. 发布时仅选已审核的版本文件。GitHub 上先准备带目标提交的 Release 草稿，核对标签与资产，预览版标记为 pre-release，不标为最新版。不得把原始日志、诊断、个人配置、测试报告或整个 CI 附件上传为下载包。
