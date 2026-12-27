<p align="center">
  <img src="assets/logo/peridock.png" alt="PeriDock" width="84">
</p>

<h1 align="center">PeriDock</h1>

<p align="center"><strong>Mouse, keyboard and headset batteries on your Windows taskbar.</strong></p>

<p align="center">
  <a href="https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0"><img alt="GitHub release" src="https://img.shields.io/github/v/release/SoFanzZ/PeriDock?label=release&amp;color=007768"></a>
  <a href="https://github.com/SoFanzZ/PeriDock/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/SoFanzZ/PeriDock/total?color=007768"></a>
  <a href="https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml"><img alt="Windows CI" src="https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml/badge.svg?branch=main"></a>
  <img alt="Windows 10 and 11 x64" src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-2563a8">
</p>

<p align="center">
  <a href="https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0"><strong>Download</strong></a> ·
  <a href="docs/portable.md">User guide (中文)</a> ·
  <a href="docs/compatibility.md">Device list</a> ·
  <a href="https://github.com/SoFanzZ/PeriDock/issues/new/choose">Feedback</a> ·
  <a href="README.md">简体中文</a>
</p>

<p align="center">
  <img src="assets/screenshots/simulated-meters-regular-200.png" width="620" alt="Rings and bars on dark and light taskbars, with and without percentages"><br>
  <sub>Rings above, bars below. Both styles work with or without percentages. Sample data.</sub>
</p>

PeriDock is a tray app for Windows 10 and 11 x64. It shows battery information for supported Bluetooth, 2.4 GHz and wired peripherals. Choose **bars or rings** on the taskbar, with or without percentages. Offline devices keep their names and hide old readings.

## Downloads

[PeriDock 1.2.0](https://github.com/SoFanzZ/PeriDock/releases/tag/v1.2.0) is the second stable release. Choose **one** Windows x64 package. All three have the same features. The UI and bundled guide are in Simplified Chinese.

- **[Self-contained ZIP](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-self-contained.zip)** includes the runtime. Choose this if you're unsure whether .NET is installed.
- **[Lite ZIP](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-desktop-runtime.zip)** requires the .NET 10 Desktop Runtime x64.
- **[Installer](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-setup.exe)** includes the runtime and adds a Start menu shortcut for the current user on native x64.

**This release is unsigned.** Download it from this repository and check the [SHA-256 list](https://github.com/SoFanzZ/PeriDock/releases/download/v1.2.0/PeriDock-1.2.0-win-x64-SHA256SUMS.txt) before starting. For either ZIP, extract all files to a new folder, then launch <code>PeriDock.exe</code>.

**Upgrading?** If your portable copy starts at sign-in, disable that option first. Exit the old copy from the tray and back up <code>%LOCALAPPDATA%\PeriDock</code>. All editions share this folder. Run the new installer for an installed copy. For a portable copy, re-enable launch at sign-in from the new folder as needed. See the [release notes](https://github.com/SoFanzZ/PeriDock/blob/v1.2.0/docs/release.md).

## A closer look

Real PeriDock controls rendered with **synthetic data**. See the [device list](docs/compatibility.md) for hardware evidence.

<p align="center">
  <img src="assets/screenshots/simulated-showcase-home.png" alt="Grouped devices and earbud levels" width="268">
  <img src="assets/screenshots/simulated-showcase-sample.png" alt="Inspecting a mouse battery history sample" width="268">
  <img src="assets/screenshots/simulated-showcase-taskbar.png" alt="Taskbar devices, order and colors" width="268">
</p>

<details>
<summary>Explore the battery shortcut, linked connections, six themes and taskbar styles</summary>

<p align="center">
  <img src="assets/screenshots/simulated-glance-parts-Graphite.png" alt="Battery glance with earbud and case levels" width="244">
  <img src="assets/screenshots/simulated-reading-bound-restore.png" alt="Restoring a linked receiver from the wired keyboard view" width="288">
</p>

The shortcut shows percentages or low, medium and high levels as reported by the device. Linked connections share one card. You can control battery queries for each connection separately.

<p align="center">
  <img src="assets/screenshots/simulated-shell-standard-200.png" width="440" alt="Low battery and charging indicators">
</p>

<p align="center">
  <img src="assets/screenshots/simulated-showcase-manage.png" alt="Manage devices" width="268">
  <img src="assets/screenshots/simulated-showcase-reminders.png" alt="Low battery and charge targets" width="268">
  <img src="assets/screenshots/simulated-showcase-settings.png" alt="Settings and six themes" width="268">
</p>

<p align="center">
  <img src="assets/screenshots/simulated-hover-headset.png" alt="Earbud and case hover card" width="320">
  <img src="assets/screenshots/simulated-hover-overflow.png" alt="Overflow warnings" width="320">
</p>

<p align="center">
  <img src="assets/screenshots/simulated-earbuds-case.png" alt="Filter history by component" width="315">
  <img src="assets/screenshots/simulated-picker-chestnut.png" alt="Inline RGB and HEX palette" width="265">
</p>

<p align="center">
  <img src="assets/screenshots/simulated-tray-icons.png" alt="Six themed PeriDock tray icons on dark and light backgrounds" width="432">
</p>

The tray icon follows the app's theme. Hover over it to see the battery level and status.

</details>

## First run

1. Pair your device in Windows, or plug in its receiver and wake the device. Open PeriDock and click its icon near the clock. Check the tray overflow if the icon is hidden.
2. Open **设置 → 常用 → 任务栏电量** (Settings → General → Taskbar). Select devices, use the arrows to reorder them and choose a color for each device.
3. **横条式** (Bar) with percentages is the default. Choose **圆环式** (Ring) to show the remaining charge around each device icon. In either style, turn off **显示电量数字** (Show percentage) to save space and hover for the exact reading.
4. Open a device card and select **提醒** (Alerts). Set low and critical thresholds or a charging target, then press `Ctrl+S`. On the home screen, use the pencil or focus the card and press `F2` to rename it.
5. For a graph, enable local history in **设置 → 设备与历史**. Closing the panel keeps monitoring active. Right-click the tray icon to pause or exit.

**Using one device in several modes?** Open **显示 → 绑定连接** in the device details. Select a connection, including one seen earlier that is now offline. Check the model and choose which settings to keep. Name, color and alerts are shared across the group. Undo within 30 seconds or unlink an individual connection later.

## Everyday use

| Goal | What to try |
| --- | --- |
| Watch several devices | Choose a screen, position, density and order. Hover to see details or inspect the `+N` overflow. Low batteries in the overflow get a warning. |
| Take a quick look | Set a shortcut and display time (1–60 seconds) for 电量速览. It only uses existing readings. |
| Follow one device | Pin it in device details, then hover over the tray icon to see its battery level and status. |
| Check an earbud | Separate left, right and case readings appear only when the device reports and identifies them. Select a component to view its history. |
| Reduce interruptions | Mute a device, snooze for an hour or choose an 80%, 90% or confirmed full charge alert. |
| Investigate battery drain | Inspect samples over 24 hours, 7 days or 30 days with the pointer or arrow keys. Export CSV or check the estimate when enough discharge data is available. |
| Use a web driver | Save the vendor URL on a device card. Open it in the default browser, then close the site and choose **恢复** to resume monitoring. Restore multiple interfaces individually in device details. |
| Organize connections | Review suggested matches before merging. Split connections again if needed. Preview matches when restoring exported preferences. |

## Hardware evidence

| Device or link | What has been checked |
| --- | --- |
| Bluetooth mice, keyboards and headsets | Windows battery properties and the standard BLE Battery Service. The panel, taskbar and hover card agreed on a real Bluetooth keyboard. |
| HUAWEI FreeClip 2 | Windows 10 reported a combined level. Proprietary support and separate earbud or case readings remain unverified. |
| ATK ARC 01 ULTIMATE+ | Readings observed on both the 2.4 GHz receiver and USB cable. Precision and cross-platform verification are pending. |
| NuPhy Node 75 LP | BLE battery confirmed. Wired revision 0028 identifies the connection. Radio revision 0043 identifies the receiver. Neither USB mode reuses a Bluetooth level. |
| USB mice, keyboards, headsets and gamepads | When available, PeriDock uses an attributable Windows property, standard HID battery fields, a supported vendor protocol or Windows gamepad readings. Tiers and volts stay in their original units. |

**What runs automatically?** Of 456 matching rules, two use regular reads, 144 can listen for dedicated reports, nine can query a verified wired interface, and 301 require confirmation. Each candidate still has to pass runtime checks. The number of rules does not measure market coverage.

Turn off automatic trials under **设置 → 设备与历史 → 自动试读外设电量**. Regular reads and choices you explicitly saved remain in effect. Permissions are separate for each connection. Even when Bluetooth supplies the current level, you can manage another connected member of the same group in device details.

Check the [device and transport matrix](docs/compatibility.md). Targets are Windows 10 22H2 and Windows 11 25H2 on native x64. Testing includes a Windows 10 PC, x64 emulation on Windows 11 ARM64 and installer tests on Windows Server. Native Windows 11 x64, multi-device stability and physical reconnect cycles on both systems remain on the [acceptance checklist](docs/acceptance.md).

## FAQ

**Can I use the Lite ZIP?**

Run `dotnet --list-runtimes` in a 64-bit terminal. Look for `Microsoft.WindowsDesktop.App 10.0.x` in your x64 runtime directory. `Microsoft.NETCore.App` alone is insufficient. If the command is missing or you are unsure, the portable ZIP includes the runtime.

**Why is a connected device missing its level?**

Windows may still have an old value after reconnection. Wake the device, press `F5` in **管理设备** and open **诊断** in device details. Unsupported devices are grouped under **隐藏**. Going offline hides levels and retains history until it expires.

**Why is the taskbar empty?**

PeriDock needs a fresh level and a safe gap on a horizontal taskbar. Full-screen windows, auto-hide, limited space or an unfamiliar layout can hide the strip. Expand the taskbar section for its status, or use the tray icon.

**Does 100% mean fully charged?**

The check mark requires an explicit full state. Low-battery notifications are suppressed if the charging state is unknown, readings are stale, the device is offline or alerts are muted. If Windows notifications are off, low-battery indicators remain visible. Open **提醒** (Alerts) for details.

**How do I keep history while taking a break?**

Choose **暂停记录** to pause. Retention still applies. Turning history off and confirming clears every device. To clear just one, open that device and choose **清除本设备历史**.

## Privacy and updates

- Device monitoring, alerts and history run locally. Launch at sign-in, taskbar display and history are off by default. Export diagnostics manually and review them before sharing.
- Stable builds check GitHub Releases for newer stable versions once at startup by default. Turn this off under **设置 → 版本更新**. Requests omit device data. Downloads are checked against SHA-256 before you install or extract them. The Gitee mirror is disabled.
- Preference exports omit aliases by default and exclude vendor links, history, associations, startup registration and update consent. Back up the data folder separately before upgrading. See [security and privacy](SECURITY.md).

## Build and contribute

[1.2.0 development and tests](docs/iteration-1.2.0.md) · [HID catalog](docs/hid-catalog.md) · [Hardware checklist](docs/field-check.md)

ROG shared receivers, Logitech, HyperX, Corsair and multi-component headsets still need model-specific hardware checks. PeriDock evaluates standard HID battery fields separately from vendor rules.

Use PowerShell 7 on Windows x64 with the .NET 10 SDK. Run these commands from the repository root.

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet build PeriDock.slnx -c Release --no-restore
dotnet test PeriDock.slnx -c Release --no-build
dotnet run --project src/PeriDock.Desktop -c Release --no-build
```

[Contributing](CONTRIBUTING.md) · [Architecture](docs/architecture.md) · [Adapters](docs/adapters.md) · [Test results](docs/v1-progress.md) · [Distribution](docs/distribution.md) · [Changelog](CHANGELOG.md) · [Known issues](docs/known-issues.md)

## Acknowledgments and licensing

Thanks to BatteryTray, HaloBattery, Wireless Device Battery Monitor and Battery Hub for their public device notes and examples. See [references and third-party licenses](docs/references.md) and [UI render sources](assets/README.md). The owner has not selected an open-source license for PeriDock's own code.
