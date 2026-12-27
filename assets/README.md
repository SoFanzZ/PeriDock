# 界面素材

[应用图标](logo/peridock.png)取自项目自带的 [PeriDock.ico](../src/PeriDock.Desktop/PeriDock.ico) 中的 256 像素 PNG 图层。

[screenshots](screenshots) 中的每张图都由本项目的 WPF 控件或托盘绘图代码生成。图里的名称、电量、时间、提醒及续航估计均为**合成数据**。任务栏透明样例在测试底色上渲染，托盘图标按多种大小排列。它们用于检查布局与可读性，具体设备的实测情况见[兼容性清单](../docs/compatibility.md)。

## 重新生成

在 Windows x64 的 PowerShell 中，进入仓库根目录运行以下命令。此开关只有界面测试读取，应用没有演示数据源。

```powershell
dotnet restore PeriDock.slnx -r win-x64
$previous = $env:PERIDOCK_TEST_RENDER
try {
    $env:PERIDOCK_TEST_RENDER = Join-Path $PWD 'artifacts/gallery'
    dotnet test tests/PeriDock.Windows.Tests -c Release --no-restore
} finally {
    $env:PERIDOCK_TEST_RENDER = $previous
}
```

从输出目录中按同名文件选取需要的图片。六种主题示例由 [Showcase.cs](../tests/PeriDock.Windows.Tests/Showcase.cs) 生成。电量速览、已绑定连接的读取选项、悬停详情和托盘图标分别由对应的界面测试生成。系统字体、补丁和地区设置可能影响栅格化结果。提交前逐图核对，避免带入个人设备或桌面截图。
