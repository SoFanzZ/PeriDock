using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows;

public sealed class WindowsPlatform
{
    public WindowsDiscovery Discovery { get; }
    public IReadOnlyList<IDeviceAdapter> Adapters { get; }
    public WindowsPlatform(TimeProvider time)
    {
        Discovery = new(time);
        var hid = new WindowsHid(Discovery);
        Adapters =
        [
            new BluetoothAdapter(time, new GattBatteryService(Discovery, time)),
            new GamepadBatteryAdapter(Discovery, time),
            new HidBatteryAdapter(hid, time),
            new UsbPropertyAdapter(time),
            new StandardBatteryAdapter(hid, time)
        ];
    }
}
