<p align="center">
  <img src="assets/logo/peridock.png" alt="PeriDock" width="84">
</p>

<h1 align="center">PeriDock</h1>

<p align="center"><strong>Mouse, keyboard, headset and gamepad batteries on your Windows taskbar</strong></p>

<p align="center">
  <a href="https://github.com/SoFanzZ/PeriDock/releases/tag/v2.0.0"><img alt="GitHub release" src="https://img.shields.io/github/v/release/SoFanzZ/PeriDock?label=release&amp;color=007768"></a>
  <a href="https://github.com/SoFanzZ/PeriDock/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/SoFanzZ/PeriDock/total?color=007768"></a>
  <a href="https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml"><img alt="Windows CI" src="https://github.com/SoFanzZ/PeriDock/actions/workflows/windows.yml/badge.svg?branch=main"></a>
  <img alt="Windows 10 and 11 x64" src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-2563a8">
</p>

<p align="center">
  <a href="https://github.com/SoFanzZ/PeriDock/releases/tag/v2.0.0"><strong>Download</strong></a> ·
  <a href="docs/portable.md">User guide (中文)</a> ·
  <a href="docs/devices.md">Device index</a> ·
  <a href="https://github.com/SoFanzZ/PeriDock/issues/new/choose">Feedback</a> ·
  <a href="README.md">简体中文</a>
</p>

<p align="center">
  <img src="assets/screenshots/simulated-meters-regular-200.png" width="620" alt="Rings and bars on dark and light taskbars, with and without percentages"><br>
  <sub>Rings above, bars below. Both styles work with or without percentages. Sample data.</sub>
</p>

Pin your peripherals to the taskbar, choose **bars or rings** and hover for details. Group Bluetooth, 2.4 GHz and wired connections on one card. Offline devices hide their readings. Optional battery history stays on your PC.

**New in 2.0** · Eligible receivers check the battery after you move the mouse or use the keyboard, reducing idle queries. Linked connections now share settings and battery history.

[2.0.0 stable release notes](https://github.com/SoFanzZ/PeriDock/releases/tag/v2.0.0) · [Local preview notes](docs/release.md) · [Changelog](CHANGELOG.md)

## Downloads

[PeriDock 2.0.0](https://github.com/SoFanzZ/PeriDock/releases/tag/v2.0.0) runs on Windows 10 and 11 x64. Choose **one** package. All three have the same features. The interface and bundled guide are in Simplified Chinese.

- **[Self-contained ZIP](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-self-contained.zip)** includes the runtime. Choose this if you're unsure whether .NET is installed.
- **[Lite ZIP](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-desktop-runtime.zip)** requires the .NET 10 Desktop Runtime x64.
- **[Installer](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-setup.exe)** includes the runtime and adds a Start menu shortcut for the current user on native x64.

**This release is unsigned.** Download from this repository and check the [SHA-256 list](https://github.com/SoFanzZ/PeriDock/releases/download/v2.0.0/PeriDock-2.0.0-win-x64-SHA256SUMS.txt) before starting. For either ZIP, extract all files to a new folder, then launch <code>PeriDock.exe</code>.

**Upgrading?** All three packages share the same data folder. Exit the old copy from the tray and back up the entire <code>%LOCALAPPDATA%\PeriDock</code> folder. For an installed copy, run the new installer. If moving a portable copy, turn off launch at sign-in before exiting the old copy and re-enable it in the new one. To roll back, exit the new version and restore your backup.

## Device compatibility

**[Find your model](docs/devices.md)** · [Identification-only receivers](docs/devices.md#nuphy-receivers) · [Hardware observations and limitations](docs/compatibility.md)

**Bluetooth** devices can report levels through Windows or the standard Bluetooth Battery Service. For **USB and 2.4 GHz**, PeriDock can also read standard HID battery fields, gamepad APIs and vendor reports. Devices that use a standard interface can work even if they are absent from the index.

The 2.0 catalog lists **587 models, series and receiver entries** across **88 brand groups** and other devices. Check the column for your connection, since different modes of the same device can use different protocols.

| Type | Entries | Selected models and series |
| --- | ---: | --- |
| Mice | 419 | HyperX Pulsefire Haste 2 S, Cooler Master MM712, LunaFury TYPE33ES, G-Wolves HTR Pro, LAMZU Inca, Attack Shark R6, ATK ARC 01 ULTIMATE+, Ninjutso Sora V2, Razer Viper V3 Pro, Logitech PRO X SUPERLIGHT 2, Rapoo VT9 PRO V2, AJAZZ AJ159 NearLink |
| Keyboards | 56 | Firewing K81, AJAZZ AK820 MAX, IQUNIX F97, ROG Azoth, VGN V98 PRO, NuPhy WH80, 8BitDo Retro 87 X |
| Headsets | 100 | JBL Quantum 350 / 650, HyperX Cloud Alpha 2, ASTRO A50 X, HECATE G5 Max, XIBERIA K06S, SteelSeries Arctis Nova 7, HyperX Cloud III Wireless, Logitech G733, ASTRO A20 X, MCHOSE V9 Turbo+ |
| Gamepads | 6 | Flydigi APEX 5, GameSir Tarantula Pro, GameSir Nova series |
| Receivers | 6 | Logi Bolt, ROG Omni, ROG SpeedNova 8K |

| Index | Brand and model lists |
| --- | --- |
| 0–C | [8BitDo](docs/devices.md#8bitdo) · [Acer](docs/devices.md#acer) · [AJAZZ](docs/devices.md#ajazz) · [Akko](docs/devices.md#akko) · [ARDOR](docs/devices.md#ardor) · [ASTRO](docs/devices.md#astro) · [ASUS / ROG / TUF](docs/devices.md#asus) · [ATK](docs/devices.md#atk) · [Attack Shark](docs/devices.md#attack-shark) · [AULA](docs/devices.md#aula) · [CHERRY](docs/devices.md#cherry) · [Chimera](docs/devices.md#chimera) · [Cooler Master](docs/devices.md#cooler-master) · [CORSAIR](docs/devices.md#corsair) · [Cougar](docs/devices.md#cougar) · [CRDRAKO](docs/devices.md#crdrako) · [CROCIRIS](docs/devices.md#crociris) |
| D–I | [DaiLing](docs/devices.md#dailing) · [DAREU](docs/devices.md#dareu) · [Darmoshark](docs/devices.md#darmoshark) · [Delux](docs/devices.md#delux) · [ENDORFY](docs/devices.md#endorfy) · [EVGA](docs/devices.md#evga) · [EWEADN](docs/devices.md#eweadn) · [FIFINE](docs/devices.md#fifine) · [Firewing](docs/devices.md#firewing) · [Flydigi](docs/devices.md#flydigi) · [G-Wolves](docs/devices.md#g-wolves) · [GameSir](docs/devices.md#gamesir) · [GANSS](docs/devices.md#ganss) · [Glorious](docs/devices.md#glorious) · [GravaStar](docs/devices.md#gravastar) · [HECATE](docs/devices.md#hecate) · [Higround](docs/devices.md#higround) · [Hitscan](docs/devices.md#hitscan) · [HUAWEI](docs/devices.md#huawei) · [HyperX](docs/devices.md#hyperx) · [iKF](docs/devices.md#ikf) · [Incott](docs/devices.md#incott) · [Inphic](docs/devices.md#inphic) · [IQUNIX](docs/devices.md#iqunix) · [iRocks](docs/devices.md#irocks) |
| J–P | [JBL](docs/devices.md#jbl) · [Keychron](docs/devices.md#keychron) · [LAMZU](docs/devices.md#lamzu) · [Lenovo](docs/devices.md#lenovo) · [Lofree](docs/devices.md#lofree) · [Logitech](docs/devices.md#logitech) · [LunaFury](docs/devices.md#lunafury) · [MACHENIKE](docs/devices.md#machenike) · [MADLIONS](docs/devices.md#madlions) · [MCHOSE](docs/devices.md#mchose) · [MSI](docs/devices.md#msi) · [Ninjutso](docs/devices.md#ninjutso) · [Noir](docs/devices.md#noir) · [NuPhy](docs/devices.md#nuphy) · [NZXT](docs/devices.md#nzxt) · [Orbital](docs/devices.md#orbital) · [Philips](docs/devices.md#philips) · [Picun](docs/devices.md#picun) · [Press Play](docs/devices.md#press-play) · [Pulsar](docs/devices.md#pulsar) · [Pwnage](docs/devices.md#pwnage) |
| R–T | [RAKK](docs/devices.md#rakk) · [Rapoo](docs/devices.md#rapoo) · [Razer](docs/devices.md#razer) · [Redragon](docs/devices.md#redragon) · [RK](docs/devices.md#rk) · [ROCCAT](docs/devices.md#roccat) · [SCYROX](docs/devices.md#scyrox) · [SKN](docs/devices.md#skn) · [Sprime](docs/devices.md#sprime) · [SteelSeries](docs/devices.md#steelseries) · [TAIDU](docs/devices.md#taidu) · [Teevolution](docs/devices.md#teevolution) · [Thunderobot](docs/devices.md#thunderobot) |
| U–Z | [UGREEN](docs/devices.md#ugreen) · [Unius](docs/devices.md#unius) · [Vancer](docs/devices.md#vancer) · [VAXEE](docs/devices.md#vaxee) · [VGN](docs/devices.md#vgn) · [VXE](docs/devices.md#vxe) · [WAIZOWL](docs/devices.md#waizowl) · [WALLHACK](docs/devices.md#wallhack) · [Weikav](docs/devices.md#weikav) · [WLmouse](docs/devices.md#wlmouse) · [XIBERIA](docs/devices.md#xiberia) · [Zaopin](docs/devices.md#zaopin) |

[Other models](docs/devices.md#other) · [Look up a USB ID](docs/hid-catalog.md)

**How do I read the index?** Find your model and check the 2.4 GHz, USB or NearLink column. **A** means default reading, **B** automatic attempts after checks, **C** confirmation required and **D** receiver identification only. A listing describes a rule. Actual readings depend on the firmware, interface and receiver revision.

<details>
<summary>Automatic reads, hardware examples and test coverage</summary>

- PeriDock 2.0 includes 1375 matching rules. Two read by default, 174 listen automatically, 1018 can query after checks and 181 require approval. Many catalog entries still need hardware verification. See [eligibility](docs/compatibility.md) and [protocol comparisons and tests](docs/coverage-beta11.md).
- To turn off automatic trials, open **设置 → 设备与历史 → 自动试读外设电量**. PeriDock saves permissions separately for each connection. Some JBL and HyperX headsets require confirmation in device details. Original Cloud Flight receivers report voltage only.
- Eligible TYPE33ES, Sora V2 1K and 8K (AE8A and AE8C) and selected ASUS receivers can check the battery when the mouse moves. For some AirPods, Beats and Fast Pair earbuds, the home panel can show a temporary estimate from nearby broadcasts. Unverified estimates stay out of the taskbar, history and alerts. Hardware validation is pending.
- Windows 10 observations include the ATK ARC 01 ULTIMATE+ over USB and 2.4 GHz, the NuPhy Node 75 LP over Bluetooth and a combined level for HUAWEI FreeClip 2. The Node 75 LP has no confirmed wired or 2.4 GHz reading. Switching modes never reuses its Bluetooth level.
- Previous tests include a Windows 10 PC, x64 emulation on Windows 11 ARM64 and installer tests on Windows Server. Native Windows 11 x64, extended multi-device sessions and physical reconnects still need verification. See the [test records](docs/validation.md) and [acceptance checklist](docs/acceptance.md).

</details>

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

**Using one device in several modes?** Open **显示 → 绑定连接** in the device details. Select a connection, including one seen earlier that is now offline. Check the model and choose which settings to keep. Name, color and alerts are shared across the group. A combined graph shows the history of all linked connections. Each connection keeps its own records when unlinked. Undo within 30 seconds or unlink an individual connection later.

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

## FAQ

**Can I use the Lite ZIP?**

Run `dotnet --list-runtimes` in a 64-bit terminal. Look for `Microsoft.WindowsDesktop.App 10.0.x` in your x64 runtime directory. `Microsoft.NETCore.App` alone is insufficient. If the command is missing or you are unsure, the portable ZIP includes the runtime.

**Why is a connected device missing its level?**

Move the mouse or tap Shift on the keyboard, then open **诊断** in device details. If PeriDock reports a conflict, close other battery monitors or the vendor's web driver. `F5` refreshes the list. Activity-based checks still require input from the device. Stale and offline readings disappear. Saved history remains available until it expires.

**Why is the taskbar empty?**

PeriDock needs a fresh reading and room on a horizontal taskbar. Full-screen windows, auto-hide or limited space can hide the strip. If you keep device positions, a connected receiver can retain a gray icon for up to two minutes after its reading expires. The old percentage stays hidden.

**Does 100% mean fully charged?**

The check mark requires an explicit full state. Low-battery notifications are suppressed if the charging state is unknown, readings are stale, the device is offline or alerts are muted. If Windows notifications are off, low-battery indicators remain visible. Open **提醒** (Alerts) for details.

**How do I keep history while taking a break?**

Choose **暂停记录** to pause. Retention still applies. Turning history off and confirming clears every device. To clear just one, open that device and choose **清除本设备历史**.

## Privacy and updates

- Device monitoring, alerts and history run locally. Launch at sign-in, taskbar display and history are off by default. Export diagnostics manually and review them before sharing.
- Stable builds check GitHub Releases for newer stable versions once at startup by default. Turn this off under **设置 → 版本更新**. Requests omit device data. Downloads are checked against SHA-256 before you install or extract them. The Gitee mirror is disabled.
- Preference exports omit aliases by default and exclude vendor links, history, associations, startup registration and update consent. Back up the data folder separately before upgrading. See [security and privacy](SECURITY.md).

## Build and contribute

[Device tests and protocol comparisons](docs/coverage-beta11.md) · [HID catalog](docs/hid-catalog.md) · [Extension examples](docs/extensions-v1.md)

Include the model, connection, firmware version and reading source in compatibility reports. Check diagnostic exports for personal information before sharing.

Use PowerShell 7 on Windows x64 with the .NET 10 SDK. Run these commands from the repository root.

```powershell
dotnet restore PeriDock.slnx -r win-x64
dotnet build PeriDock.slnx -c Release --no-restore
dotnet test PeriDock.slnx -c Release --no-build
dotnet run --project src/PeriDock.Desktop -c Release --no-build
```

[Contributing](CONTRIBUTING.md) · [Architecture](docs/architecture.md) · [Adapters](docs/adapters.md) · [Test results](docs/validation.md) · [Distribution](docs/distribution.md) · [Changelog](CHANGELOG.md) · [Known issues](docs/known-issues.md)

## Acknowledgments and licensing

Thanks to BatteryTray, HaloBattery, Wireless Device Battery Monitor and Battery Hub for their public device notes and examples. See [references and third-party licenses](docs/references.md) and [UI render sources](assets/README.md). The owner has not selected an open-source license for PeriDock's own code.
