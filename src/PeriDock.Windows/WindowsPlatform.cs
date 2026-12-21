using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows;

public sealed class WindowsPlatform
{
    public WindowsDiscovery Discovery { get; } = new();
    public IReadOnlyList<IDeviceAdapter> Adapters { get; }
    public WindowsPlatform(TimeProvider time)
    {
        Adapters =
        [
            new BluetoothAdapter(time, new GattBatteryService(Discovery, time)),
            new HidBatteryAdapter(new WindowsHid(Discovery), time)
        ];
    }
}
