using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Application.Services;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows;

public sealed class WindowsPlatform
{
    // Pure lookup over existing descriptors, without constructing the platform
    // or starting a watcher. Only the catalog can qualify a reference model.
    public static SampleOutcome ReferenceSample(Endpoint device) =>
        HardwareSamples.Find(device, HidCatalog.ReferenceModel(device));

    public WindowsDiscovery Discovery { get; }
    public EarbudScanner Earbuds { get; }
    public IReadOnlyList<IDeviceAdapter> Adapters { get; }
    public WindowsPlatform(TimeProvider time, HidTraffic? traffic = null)
    {
        Discovery = new(time);
        Earbuds = new(time);
        var hid = new WindowsHid(Discovery, traffic);
        Adapters =
        [
            new BluetoothAdapter(time, new GattBatteryService(Discovery, time), Earbuds),
            new GamepadBatteryAdapter(Discovery, time),
            new HidBatteryAdapter(hid, time),
            new UsbPropertyAdapter(time),
            new StandardBatteryAdapter(hid, time)
        ];
    }
}
