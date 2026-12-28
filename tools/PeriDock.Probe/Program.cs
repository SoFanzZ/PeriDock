using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PeriDock.Application;
using PeriDock.Windows.Shell;
using PeriDock.Core;
using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Windows.Transport;
using PeriDock.Windows.Discovery;

Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args.Contains("--widget-sample"))
{
    if (args.Length != 1) return 2;
    Console.Error.WriteLine("Synthetic widget sample only. No real device data.");
    try { return WidgetSample.Run(Console.Out); }
    catch (IOException) { return 2; }
}
if (args.Contains("--list-rule-templates"))
{
    if (args.Length != 1) return 2;
    Console.WriteLine(RuleReview.TemplateList());
    return 0;
}
if (args.Contains("--validate-rule"))
{
    if (args.Length != 1 || !Console.IsInputRedirected)
    {
        Console.Error.WriteLine("Get-Content -Raw .\\status.json | .\\PeriDock.Probe.exe --validate-rule");
        return 2;
    }
    using var input = Console.OpenStandardInput();
    var verdict = RuleReview.Inspect(input);
    Console.WriteLine(verdict == RuleVerdict.Accepted
        ? "Accepted · 离线样本校验通过，仍需人工审查。未安装规则，未访问硬件。"
        : $"Rejected · {verdict}");
    return verdict == RuleVerdict.Accepted ? 0 : 2;
}
if (args is ["--explain", ..])
{
    // Always exit before creating any Windows discovery or transport, even for malformed input.
    if (args.Length != 1 || !Console.IsInputRedirected)
    {
        Console.Error.WriteLine("Get-Content -Raw .\\report.json | .\\PeriDock.Probe.exe --explain");
        return 2;
    }
    using var input = Console.OpenStandardInput();
    if (ReportInspector.Inspect(input) is not { } result)
    {
        Console.Error.WriteLine("需要完整的单连接 USB 适配报告（UTF-8，最多 128 KiB）。");
        return 2;
    }
    Console.WriteLine(result);
    return 0;
}
if (args is ["--catalog"])
{
    Console.Write(CatalogMarkdown.Generate());
    return 0;
}
if (args is ["--platform"])
{
    // Resolve the actual process architecture independently of the host and of the archive name.
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        app = AppVersion.Current,
        windows = Environment.OSVersion.Version.ToString(),
        osArchitecture = RuntimeInformation.OSArchitecture.ToString(),
        processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
        runtime = Environment.Version.ToString(),
        elevated = WindowsIntegration.IsElevated()
    }));
    return 0;
}
if (args is ["--version"])
{
    Console.WriteLine($"PeriDock.Probe {AppVersion.Current}");
    return 0;
}
bool node75 = args is ["--node75-listen"];
if (args.Contains("--help") || (!node75 && args is not ["--watch-check"] && args.Any(a => a is not "--names" and not "--interfaces" and not "--read" and not "--fresh" and not "--cable" and not "--gamepads")))
{
    Console.WriteLine("PeriDock.Probe [--names] [--interfaces] [--cable] [--gamepads] [--read | --fresh] | --version | --platform | --watch-check | --catalog | --explain | --list-rule-templates | --validate-rule | --widget-sample | --node75-listen");
    Console.WriteLine("--catalog prints built-in HID signatures and desktop activation grades offline.");
    Console.WriteLine("--interfaces lists descriptor matches. autoCandidate is eligibility only, not permission or a measurement.");
    Console.WriteLine("--read and --fresh skip preview HID paths, including automatic candidates and remembered desktop choices.");
    Console.WriteLine("--explain checks one USB compatibility report from stdin offline, without opening devices.");
    Console.WriteLine("--gamepads includes Windows game controllers. Does not read buttons, axes or input.");
    Console.WriteLine("--cable limits output and battery requests to catalogued wired endpoints.");
    Console.WriteLine("--watch-check starts and stops Windows device watchers twice. No battery queries or device names.");
    Console.WriteLine("--node75-listen waits up to 15 s for one Node 75 LP U1 (0043) status report. No HID writes.");
    Console.WriteLine("Close NuPhyIO first. Diagnostic only. Do not combine with other options.");
    Console.WriteLine("--platform reports Windows, .NET, host/process architectures and elevation without scanning devices.");
    Console.WriteLine("--list-rule-templates lists eligible offline review templates as JSON. No hardware access.");
    Console.WriteLine("--validate-rule reviews one UTF-8 JSON proposal on stdin offline. No installation or hardware access.");
    Console.WriteLine("--widget-sample writes two synthetic read-only v1 events as JSON lines. No device data.");
    Console.WriteLine("--fresh also asks already connected BLE devices for an uncached BAS measurement.");
    Console.WriteLine("hostSample is a host observation time. No device-internal clock is implied.");
    return args.Contains("--help") ? 0 : 2;
}

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(node75 ? 26 : 20));
void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
Console.CancelKeyPress += Cancel;
try
{
    await using var inventory = new WindowsDiscovery();
    if (node75) return await CheckNode75Async(inventory, stop.Token);
    if (args is ["--watch-check"]) return await CheckWatchersAsync(inventory, stop.Token);
    inventory.GamepadsEnabled = args.Contains("--gamepads");
    var scan = await inventory.ScanAsync(stop.Token);
    if (inventory.GamepadsEnabled) Console.WriteLine($"Gamepads={scan.GamepadError}");
    Console.WriteLine($"Windows {Environment.OSVersion.Version} | Bluetooth={scan.BluetoothError} BLE={scan.LowEnergyError} USB={scan.UsbError}");
    await using var bluetooth = new BluetoothAdapter(TimeProvider.System, new GattBatteryService(inventory, TimeProvider.System));
    await using var hid = new HidBatteryAdapter(new WindowsHid(inventory), TimeProvider.System);
    await using var usb = new UsbPropertyAdapter(TimeProvider.System);
    await using var gamepad = new GamepadBatteryAdapter(inventory, TimeProvider.System);
    var runner = new PeriDock.Application.QueryRunner(TimeSpan.FromSeconds(6));
    int index = 0;
    foreach (var device in scan.Endpoints)
    {
        if (args.Contains("--cable") && device.Link != LinkKind.Cable) continue;
        var display = args.Contains("--names") ? device.Name : $"{device.Kind}";
        string properties = device.Connection == LinkState.Online && device.SystemPercent is int percent
            ? $"WindowsCache={percent} | WindowsCharge={device.SystemCharge}" : "WindowsCache=--";
        Console.WriteLine($"#{++index} {device.Link} {display} | {device.Connection} | {properties} | {device.DiscoveryError}");
        IDeviceAdapter? adapter = device.IsBluetooth ? bluetooth : gamepad.Matches(device) ? gamepad :
            hid.Matches(device) ? hid : usb.Matches(device) ? usb : null;
        bool requested = args.Contains("--read") || args.Contains("--fresh");
        if (device.PreviewProtocol) Console.WriteLine("  PreviewDisabled (desktop policy only)");
        if (requested && !device.PreviewProtocol && adapter is not null)
        {
            Observation observation;
            try
            {
                observation = await runner.RunAsync(device.BusId, ct => args.Contains("--fresh")
                    ? adapter.ReadFreshAsync(device, ct) : adapter.ReadAsync(device, ct), stop.Token);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested) { observation = Observation.Fault(DeviceErrors.From(ex)); }
            Console.WriteLine($"  {adapter.Protocol} {observation.State} {observation.Error}");
            foreach (var cell in observation.Cells)
                Console.WriteLine($"  {cell.Part}: {(cell.Percent is int n ? $"{n}%" : cell.Tier?.ToString() ?? "--")} {cell.Charge} {cell.Power} {cell.Source} position={cell.Position} read={cell.ReadAt:O} hostSample={cell.SampledAt?.ToString("O") ?? "--"}");
        }
        if (!args.Contains("--interfaces")) continue;
        if (device.Interfaces is { Count: > 0 })
            Console.WriteLine($"  catalog={device.UsbMatch} windowsProperty={device.UsbProperty} listenOnly={device.ListenOnly} slots={device.ReceiverSlots} protocol={device.BatteryProtocol ?? "-"} autoCandidate={device.AutoReadCandidate}");
        if (device.StandardBatteryPreview) Console.WriteLine("  Standard battery feature (desktop policy only)");
        foreach (var i in device.Interfaces ?? [])
            Console.WriteLine($"  {i.ProductId} rev={i.Revision:X4} MI={i.Interface} {i.Page:X4}:{i.Usage:X4} I/O/F={i.InputLength}/{i.OutputLength}/{i.FeatureLength}");
    }
    return scan.Complete ? 0 : 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine(DeviceErrors.From(ex));
    return 1;
}
finally { Console.CancelKeyPress -= Cancel; }

static async Task<int> CheckNode75Async(WindowsDiscovery discovery, CancellationToken token)
{
    var start = Stopwatch.StartNew();
    discovery.StartWatching();
    try
    {
        while (!discovery.HidWatchReady && start.Elapsed < TimeSpan.FromSeconds(8))
            await Task.Delay(80, token);
        Console.WriteLine("Node 75 LP · 2.4G · 19F5:2620 / 0043 · 仅作兼容性核对");
        Console.WriteLine("只监听专用接口，最长 15 秒。可唤醒键盘。");
        var result = await new WindowsHid(discovery).ListenNode75Async(token);
        Console.WriteLine(result.Result switch
        {
            Node75Result.Silent => "未收到状态报告，无法确认键盘在线或电量。",
            Node75Result.LinkEvent => "收到疑似连接事件，无电量数据。",
            Node75Result.PushCandidate =>
                $"出现候选值 {result.Candidate}（{result.Result}）。需与键盘实际电量及断开状态对照，未写入软件。",
            _ => "没有可验证的电量报告，已停止。"
        });
        return 0;
    }
    catch (DeviceException ex) when (ex.Reason == Failure.Unsupported)
    {
        Console.Error.WriteLine("未找到唯一符合条件的 Node 75 LP 接收器。请核对名称、修订和六个接口。");
        return 1;
    }
    finally { discovery.StopWatching(); }
}

static async Task<int> CheckWatchersAsync(WindowsDiscovery discovery, CancellationToken token)
{
    bool all = true;
    for (int cycle = 1; cycle <= 2; cycle++)
    {
        token.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew();
        WatchReadiness state;
        try
        {
            discovery.StartWatching();
            while (!discovery.WatchState.Complete && watch.Elapsed < TimeSpan.FromSeconds(8))
                await Task.Delay(TimeSpan.FromMilliseconds(100), token).ConfigureAwait(false);
            state = discovery.WatchState;
        }
        finally { discovery.StopWatching(); }

        var referencesCleared = discovery.WatchState == default;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            cycle, classic = state.Classic, ble = state.LowEnergy, hid = state.Hid,
            elapsedMs = watch.ElapsedMilliseconds, referencesCleared
        }));
        all &= state.Complete && referencesCleared;
    }
    return all ? 0 : 1;
}
