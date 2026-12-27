using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PeriDock.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using static PeriDock.Windows.Discovery.NativeDevices;

namespace PeriDock.Windows.Discovery;

internal static partial class BluetoothInventory
{
    internal const string IsConnected = "System.Devices.Aep.IsConnected";
    private const string Address = "System.Devices.Aep.DeviceAddress";
    private const string ContainerProperty = "System.Devices.ContainerId";
    private const string MajorClass = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string MinorClass = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string Appearance = "System.Devices.Aep.Bluetooth.Le.Appearance";
    private const string BatteryLife = "System.Devices.BatteryLife";
    private const string Charging = "System.Devices.ChargingState";
    internal static readonly string[] Properties =
        [IsConnected, Address, ContainerProperty, MajorClass, MinorClass, Appearance, BatteryLife, Charging];

    internal static string Selector(bool le) => le
        ? BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)
        : BluetoothDevice.GetDeviceSelectorFromPairingState(true);

    internal sealed record Node(string? Address, Guid? Container, int Value, int? ChargingState = null);
    internal readonly record struct BatteryMatch(int? Percent, Failure Error, bool? Charging = null);

    [GeneratedRegex(@"(?:DEV_|&|_)([0-9a-f]{12})(?:_|\\|&|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    internal static string? GetAddress(string id)
    {
        var match = AddressPattern().Match(id);
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
    }

    internal static BatteryMatch MatchLevel(string? address, Guid? container, LevelSnapshot snapshot,
        byte? endpointLevel = null, byte? endpointCharging = null)
    {
        var properties = new BatteryProperties();
        // Endpoints with no matching battery property cannot lend a charging
        // flag to a different devnode, even when the container matches.
        if (endpointLevel is <= 100) properties.Add(endpointLevel, endpointCharging);
        if (snapshot.Error != Failure.None)
            return properties.Percent.HasValue && snapshot.Error != Failure.InvalidReport
                ? new(properties.Percent, Failure.None, properties.Charging) : new(null, snapshot.Error);
        var normalized = Normalize(address);
        if (!IsAddress(normalized)) normalized = null;
        var matches = snapshot.Items.Where(n => normalized != null && n.Address == normalized).ToArray();
        if (matches.Length == 0 && DeviceNames.ValidContainer(container))
        {
            matches = snapshot.Items.Where(n => n.Container == container).ToArray();
            // Containers can be shared by several functions. Never override a contradictory radio identity.
            var identities = matches.Select(n => n.Address).Where(IsAddress).Distinct().ToArray();
            if (identities.Length > 1 || (normalized != null && identities.Length == 1 && identities[0] != normalized))
                return new(null, Failure.InvalidReport);
        }

        foreach (var node in matches) properties.Add(node.Value, node.ChargingState);
        return properties.Invalid || properties.Conflicting
            ? new(null, Failure.InvalidReport) : new(properties.Percent, Failure.None, properties.Charging);
    }

    private static string? Normalize(string? address) => address?.Replace(":", "").Replace("-", "").ToUpperInvariant();

    internal static string? RadioHint(string? address)
    {
        var normalized = Normalize(address);
        return IsAddress(normalized) ? DeviceNames.Key("radio:" + normalized) : null;
    }

    private static bool IsAddress(string? value) => value is { Length: 12 } and not ("000000000000" or "FFFFFFFFFFFF")
        && value.All(char.IsAsciiHexDigit);

    internal static async Task<IReadOnlyList<Endpoint>> EnumerateAsync(bool le,
        Task<LevelSnapshot> levelsTask, Dictionary<string, string> paths, CancellationToken token)
    {
        var result = new List<Endpoint>();
        token.ThrowIfCancellationRequested();
        var peers = await DeviceInformation.FindAllAsync(Selector(le), Properties, DeviceInformationKind.AssociationEndpoint)
            .AsTask(token).ConfigureAwait(false);
        var snapshot = await levelsTask.WaitAsync(token).ConfigureAwait(false);
        foreach (var item in peers)
        {
            token.ThrowIfCancellationRequested();
            var state = item.Properties.GetValueOrDefault(IsConnected) is bool connected
                ? (connected ? LinkState.Online : LinkState.Offline) : LinkState.Unknown;
            var address = item.Properties.GetValueOrDefault(Address) as string;
            var container = item.Properties.GetValueOrDefault(ContainerProperty) as Guid?;
            var (level, error, charging) = MatchLevel(address, container, snapshot,
                item.Properties.GetValueOrDefault(BatteryLife) as byte?, item.Properties.GetValueOrDefault(Charging) as byte?);
            string name = DeviceNames.Display(item.Name, "蓝牙设备");
            var kind = DeviceNames.BluetoothKind(name, le,
                item.Properties.GetValueOrDefault(Appearance) as ushort?,
                item.Properties.GetValueOrDefault(MajorClass) as ushort?,
                item.Properties.GetValueOrDefault(MinorClass) as ushort?);
            var key = new ChannelKey(DeviceNames.Key("bt:" + item.Id), le ? LinkKind.BluetoothLE : LinkKind.Bluetooth);
            paths[key.Id] = item.Id;
            result.Add(new Endpoint(key, name, kind, state, DeviceNames.Brand(name),
                level, DiscoveryError: error)
                { ContainerHint = DeviceNames.ContainerHint(container), RadioHint = RadioHint(address), SystemCharging = charging });
        }
        return result;
    }

    internal static IReadOnlyList<Node> ReadLevels(CancellationToken token)
    {
        var nodes = new List<Node>();
        foreach (var name in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE", "BTHHFENUM" })
        {
            using var set = GetNodes(0, name, 0, Present | AllClasses);
            if (set.IsInvalid) continue;
            for (uint index = 0; ; index++)
            {
                token.ThrowIfCancellationRequested();
                var device = DeviceData.New();
                if (SetupDiEnumDeviceInfo(set, index, ref device) == 0)
                {
                    if (Marshal.GetLastPInvokeError() == NoMoreItems) break;
                    throw new DeviceException(Failure.SystemError);
                }
                var bluetooth = Level(set, device);
                var standard = ByteProperty(set, device, NativeDevices.BatteryLife);
                if ((bluetooth ?? standard) is not (>= 0 and <= 100)) continue;
                AddNode(nodes, GetAddress(DeviceId(set, device) ?? ""), ContainerId(set, device), bluetooth, standard,
                    ByteProperty(set, device, NativeDevices.ChargingState));
            }
        }
        return nodes;
    }

    internal static void AddNode(List<Node> nodes, string? address, Guid? container,
        int? bluetooth, int? standard, int? charging)
    {
        // Check both property keys on one devnode. A disagreement follows the
        // same conservative rule as two disagreeing interfaces.
        if (bluetooth is >= 0 and <= 100) nodes.Add(new(address, container, bluetooth.Value, charging));
        if (standard is >= 0 and <= 100 && standard != bluetooth)
            nodes.Add(new(address, container, standard.Value, charging));
    }
}
