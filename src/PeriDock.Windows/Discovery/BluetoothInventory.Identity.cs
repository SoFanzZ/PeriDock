using System.Globalization;
using System.Text.RegularExpressions;
using PeriDock.Core;
using static PeriDock.Windows.Discovery.NativeDevices;

namespace PeriDock.Windows.Discovery;

internal static partial class BluetoothInventory
{
    // Only on the remote Bluetooth root, not on the PC radio or a child
    // service. The AEP connection state is authoritative whenever present.
    private static readonly PropertyKey BluetoothConnected = new(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 15);
    private static unsafe bool? RootConnection(DeviceSet set, DeviceData device)
    {
        byte flag;
        if (Property(set, ref device, BluetoothConnected, out var type, &flag, 1, out var size, 0) == 0 ||
            type != 0x11 || size != 1) return null;
        return flag switch { 0 => false, 0xff or 1 => true, _ => null };
    }

    [GeneratedRegex(@"^Bluetooth(?:LE)?#Bluetooth(?:LE)?[0-9a-f]{2}(?::[0-9a-f]{2}){5}-([0-9a-f]{2}(?::[0-9a-f]{2}){5})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EndpointAddresses();

    internal static string? RemoteAddress(string id, string? property, out bool conflict)
    {
        string? normalized = Normalize(property);
        // AEP IDs contain a local and a remote address. Never take the first
        // text that happens to look like an address, or parse the friendly name.
        var match = EndpointAddresses().Match(id);
        var remote = match.Success ? Normalize(match.Groups[1].Value) : null;
        conflict = IsAddress(remote) && IsAddress(normalized) && remote != normalized;
        if (conflict) return null;
        return IsAddress(normalized) ? normalized : IsAddress(remote) ? remote : null;
    }

    [GeneratedRegex(@"_VID&0001004C_PID&([0-9a-f]{4})(?:\\|_|&|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppleProduct();

    internal static Node? DescribeNode(string id, Guid? container)
    {
        var address = GetAddress(id);
        if (!IsAddress(address)) address = null;
        if (address != null && (id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase)))
            return new(address, container, null)
                { Root = id.StartsWith(@"BTHLE\", StringComparison.OrdinalIgnoreCase) ? LinkKind.BluetoothLE : LinkKind.Bluetooth };
        if (!id.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase)) return null;
        // Bluetooth SIG service UUIDs for audio sink, headset and hands-free.
        bool sink = id.StartsWith(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith(@"BTHENUM\{00001108-0000-1000-8000-00805F9B34FB}", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith(@"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}", StringComparison.OrdinalIgnoreCase);
        var apple = AppleProduct().Match(id);
        if (!sink && !apple.Success) return null;
        return new(address, container, null)
        {
            AudioSink = sink,
            AppleProduct = apple.Success ? ushort.Parse(apple.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null
        };
    }

    internal static Endpoint Resolve(string id, string? title, bool le, IReadOnlyDictionary<string, object> properties,
        LevelSnapshot snapshot)
    {
        LinkKind link = le ? LinkKind.BluetoothLE : LinkKind.Bluetooth;
        string? address = RemoteAddress(id, properties.GetValueOrDefault(Address) as string, out bool conflict);
        var container = properties.GetValueOrDefault(ContainerProperty) as Guid?;
        if (!DeviceNames.ValidContainer(container)) container = properties.GetValueOrDefault(AepContainer) as Guid?;
        if (!DeviceNames.ValidContainer(container)) container = null;
        var nodes = snapshot.Items;
        Node? root = null;
        if (!conflict && snapshot.Error == Failure.None && (address != null || container.HasValue))
        {
            foreach (var node in nodes)
            {
                if (node.Root != link || (address != null ? node.Address != address : node.Container != container)) continue;
                if (root != null || container != null && node.Container != null && node.Container != container)
                {
                    conflict = true;
                    root = null;
                    break;
                }
                root = node;
            }
        }

        // A trustworthy remote root can join an unaddressed battery service to
        // a paired endpoint. A shared container cannot select between radios.
        var joinedAddress = address ?? root?.Address;
        container ??= root?.Container;
        bool shared = container != null && (joinedAddress != null
            ? nodes.Any(n => n.Container == container && n.Address != null && n.Address != joinedAddress)
            : nodes.Where(n => n.Container == container && n.Address != null)
                .Select(n => n.Address).Distinct().Skip(1).Any());
        // When two radios share a container, only exact address evidence is
        // eligible. An address inferred from that container cannot disambiguate.
        if (shared && address == null) { root = null; conflict = true; }
        address ??= root?.Address;
        bool audio = false, ambiguousProduct = false;
        ushort? product = null;
        if (!conflict && snapshot.Error == Failure.None)
        {
            foreach (var node in nodes)
            {
                if (node.Container != null && container != null && node.Container != container) continue;
                if (shared && node.Address == null) continue;
                if (node.Address != null && address != null && node.Address != address) continue;
                if (!(address != null && node.Address == address || container != null && node.Container == container)) continue;
                audio |= node.AudioSink;
                if (node.AppleProduct is not ushort pid) continue;
                if (product != null && product != pid) ambiguousProduct = true;
                product = pid;
            }
        }
        bool uncertain = conflict || ambiguousProduct || product.HasValue && !EarbudModels.IsKnown(product);
        if (uncertain) product = null;
        bool? connected = properties.GetValueOrDefault(IsConnected) as bool? ?? (!conflict ? root?.Connected : null);
        var state = connected switch { true => LinkState.Online, false => LinkState.Offline, _ => LinkState.Unknown };
        var model = DeviceNames.Display(properties.GetValueOrDefault(ModelName) as string, EarbudModels.Name(product) ?? "蓝牙设备");
        string name = DeviceNames.Display(title, DeviceNames.Display(root?.RootName, model));
        var kind = DeviceNames.BluetoothKind(name, le, properties.GetValueOrDefault(Appearance) as ushort?,
            properties.GetValueOrDefault(MajorClass) as ushort?, properties.GetValueOrDefault(MinorClass) as ushort?);
        if (kind == DeviceKind.Other) kind = DeviceNames.Kind(model);
        if ((product.HasValue || audio && !conflict && !le) && kind == DeviceKind.Other) kind = DeviceKind.Headset;
        var (level, error, charging) = MatchLevel(conflict ? null : address, conflict || shared ? null : container, snapshot,
            properties.GetValueOrDefault(BatteryLife) as byte?, properties.GetValueOrDefault(Charging) as byte?);
        var key = new ChannelKey(DeviceNames.Key("bt:" + id), link);
        return new Endpoint(key, name, kind, state, DeviceNames.Brand(name), level, DiscoveryError: error)
        {
            ContainerHint = conflict || shared ? null : DeviceNames.ContainerHint(container),
            RadioHint = uncertain ? null : RadioHint(address),
            AppleModel = kind == DeviceKind.Headset ? product : null,
            SystemCharging = charging
        };
    }
}
