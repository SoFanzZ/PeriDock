using System.Globalization;
using System.Runtime.InteropServices;
using PeriDock.Core;
using PeriDock.Adapters.Hid;
using static PeriDock.Windows.Discovery.NativeDevices;

namespace PeriDock.Windows.Discovery;

internal static class HidInventory
{
    private sealed record Collection(string Bus, string Product, string Path, HidInterface Info, string? ContainerHint);

    internal static IReadOnlyList<Endpoint> Enumerate(Dictionary<string, string> paths, CancellationToken token)
    {
        HidD_GetHidGuid(out var guid);
        using var set = GetInterfaces(guid, null, 0, Present | DeviceInterface);
        if (set.IsInvalid) throw new DeviceException(Failure.SystemError);
        var collections = new List<Collection>();
        for (uint index = 0; ; index++)
        {
            token.ThrowIfCancellationRequested();
            var data = DeviceData.New();
            if (SetupDiEnumDeviceInterfaces(set, 0, guid, index, ref data) == 0)
            {
                if (Marshal.GetLastPInvokeError() == NoMoreItems) break;
                throw new DeviceException(Failure.SystemError);
            }
            if (Describe(set, data) is not { } descriptor) continue;
            paths[descriptor.Info.HandleKey] = descriptor.Path;
            collections.Add(descriptor);
        }
        var results = new List<Endpoint>();
        foreach (var group in collections.GroupBy(c => c.Bus))
        {
            var interfaces = group.Select(c => c.Info).OrderBy(i => i.HandleKey).ToArray();
            var primary = interfaces[0];
            var name = DeviceNames.Display(group.Select(c => c.Product).FirstOrDefault(n => n.Length > 0),
                $"USB 设备 {primary.ProductId}");
            var vendor = DeviceNames.Brand(name, primary.Vid);
            results.Add(HidCatalog.Classify(new Endpoint(new(group.Key, LinkKind.Usb), name, DeviceNames.Kind(name),
                LinkState.Unknown, vendor, Interfaces: interfaces)
                { ContainerHint = group.First().ContainerHint }));
        }
        return results;
    }

    // Access mask 0 is deliberate. Enumeration never opens an input stream.
    private static unsafe Collection? Describe(DeviceSet set, DeviceData data)
    {
        var device = DeviceData.New();
        const int capacity = 8192;
        byte* buffer = stackalloc byte[capacity];
        *(int*)buffer = IntPtr.Size == 8 ? 8 : 6;
        if (Detail(set, ref data, buffer, capacity, out var needed, ref device) == 0 || needed is < 8 or > capacity)
            return null;
        var path = new string((char*)(buffer + 4), 0, ((int)needed - 4) / 2).TrimEnd('\0');
        if (!path.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)) return null;
        using var file = Open(path, 0, 3, 0, 3, 0, 0);
        if (file.IsInvalid) return null;
        Attributes attr = new() { Size = Marshal.SizeOf<Attributes>() };
        if (HidD_GetAttributes(file, ref attr) == 0 || !TryCaps(file, out var caps)) return null;
        int index = path.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
        int mi = index >= 0 && path.Length >= index + 6 && int.TryParse(path.AsSpan(index + 4, 2),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;
        var container = ContainerId(set, device);
        string bus = DeviceNames.Key($"hid:{attr.Vid:x4}:{attr.Pid:x4}:{container?.ToString() ?? path}");
        var iface = new HidInterface(DeviceNames.Key(path), attr.Vid, attr.Pid, attr.Revision,
            mi, caps.Page, caps.Usage, caps.Input, caps.Output, caps.Feature);
        return new(bus, Product(file) ?? Name(set, device, BusName) ?? "", path, iface, DeviceNames.ContainerHint(container));
    }
}
