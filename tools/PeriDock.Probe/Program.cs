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
if (args.Contains("--help") || (args is not ["--watch-check"] && args.Any(a => a is not "--names" and not "--interfaces" and not "--read" and not "--fresh")))
{
    Console.WriteLine("PeriDock.Probe [--names] [--interfaces] [--read | --fresh] | --version | --platform | --watch-check");
    Console.WriteLine("--watch-check starts and stops Windows device watchers twice. No battery queries or device names.");
    Console.WriteLine("--platform reports Windows, .NET, host/process architectures and elevation without scanning devices.");
    Console.WriteLine("--fresh also asks already connected BLE devices for an uncached BAS measurement.");
    Console.WriteLine("hostSample is a host observation time. No device-internal clock is implied.");
    return args.Contains("--help") ? 0 : 2;
}

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
Console.CancelKeyPress += Cancel;
try
{
    await using var inventory = new WindowsDiscovery();
    if (args is ["--watch-check"]) return await CheckWatchersAsync(inventory, stop.Token);
    var scan = await inventory.ScanAsync(stop.Token);
    Console.WriteLine($"Windows {Environment.OSVersion.Version} | Bluetooth={scan.BluetoothError} BLE={scan.LowEnergyError} USB={scan.UsbError}");
    await using var bluetooth = new BluetoothAdapter(TimeProvider.System, new GattBatteryService(inventory, TimeProvider.System));
    await using var hid = new HidBatteryAdapter(new WindowsHid(inventory), TimeProvider.System);
    var runner = new PeriDock.Application.QueryRunner(TimeSpan.FromSeconds(6));
    int index = 0;
    foreach (var device in scan.Endpoints)
    {
        var display = args.Contains("--names") ? device.Name : $"{device.Kind}";
        Console.WriteLine($"#{++index} {device.Link} {display} | {device.Connection} | WindowsCache={device.SystemPercent?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "--"} | {device.DiscoveryError}");
        IDeviceAdapter? adapter = device.IsBluetooth ? bluetooth : hid.Matches(device) ? hid : null;
        bool requested = args.Contains("--read") || args.Contains("--fresh");
        if (device.PreviewProtocol) Console.WriteLine("  PreviewDisabled (desktop opt-in only)");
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
                Console.WriteLine($"  {cell.Part}: {(cell.Percent is int n ? $"{n}%" : "--")} {cell.Charge} {cell.Power} {cell.Source} position={cell.Position} read={cell.ReadAt:O} hostSample={cell.SampledAt?.ToString("O") ?? "--"}");
        }
        if (!args.Contains("--interfaces")) continue;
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
