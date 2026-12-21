using PeriDock.Core;
using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Windows.Transport;
using PeriDock.Windows.Discovery;

Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args.Any(a => a is not "--names" and not "--interfaces" and not "--read"))
{
    Console.WriteLine("PeriDock.Probe [--names] [--interfaces] [--read]");
    return 2;
}

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
await using var inventory = new WindowsDiscovery();
try
{
    var scan = await inventory.ScanAsync(stop.Token);
    Console.WriteLine($"Windows {Environment.OSVersion.Version} | Bluetooth={scan.BluetoothError} USB={scan.UsbError}");
    await using var bluetooth = new BluetoothAdapter(TimeProvider.System, new GattBatteryService(inventory, TimeProvider.System));
    await using var hid = new HidBatteryAdapter(new WindowsHid(inventory), TimeProvider.System);
    int index = 0;
    foreach (var device in scan.Endpoints)
    {
        var display = args.Contains("--names") ? device.Name : $"{device.Kind}";
        Console.WriteLine($"#{++index} {device.Link} {display} | {device.Connection} | WindowsCache={device.SystemPercent?.ToString() ?? "--"} | {device.DiscoveryError}");
        IDeviceAdapter? adapter = device.IsBluetooth ? bluetooth : hid.Matches(device) ? hid : null;
        if (args.Contains("--read") && adapter is not null)
        {
            var observation = await adapter.ReadAsync(device, stop.Token);
            Console.WriteLine($"  {adapter.Protocol} {observation.State} {observation.Error}");
            foreach (var cell in observation.Cells)
                Console.WriteLine($"  {cell.Part}: {cell.Percent}% {cell.Charge} {cell.Source} {cell.ReadAt:O}");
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
