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
    internal static readonly string[] Properties = [IsConnected, Address, ContainerProperty];

    internal static string Selector(bool le) => le
        ? BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)
        : BluetoothDevice.GetDeviceSelectorFromPairingState(true);

    internal sealed record Node(string? Address, Guid? Container, int Value);

    [GeneratedRegex(@"(?:DEV_|&|_)([0-9a-f]{12})(?:_|\\|&|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    internal static string? GetAddress(string id)
    {
        var match = AddressPattern().Match(id);
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
    }

    internal static (int? Percent, Failure Error) MatchLevel(string? address, Guid? container, LevelSnapshot snapshot)
    {
        if (snapshot.Error != Failure.None) return (null, snapshot.Error);
        var normalized = Normalize(address);
        if (!IsAddress(normalized)) normalized = null;
        var matches = snapshot.Items.Where(n => normalized != null && n.Address == normalized).ToArray();
        if (matches.Length == 0 && DeviceNames.ValidContainer(container))
        {
            matches = snapshot.Items.Where(n => n.Container == container).ToArray();
            // Containers can be shared by several functions. Never override a contradictory radio identity.
            var identities = matches.Select(n => n.Address).Where(IsAddress).Distinct().ToArray();
            if (identities.Length > 1 || (normalized != null && identities.Length == 1 && identities[0] != normalized))
                return (null, Failure.InvalidReport);
        }

        var values = matches.Select(n => n.Value).Distinct().ToArray();
        if (values.Length == 0) return (null, Failure.None);
        return values.Length == 1 && values[0] is >= 0 and <= 100
            ? (values[0], Failure.None) : (null, Failure.InvalidReport);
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
            var (level, error) = MatchLevel(address, container, snapshot);
            string name = DeviceNames.Display(item.Name, "蓝牙设备");
            var key = new ChannelKey(DeviceNames.Key("bt:" + item.Id), le ? LinkKind.BluetoothLE : LinkKind.Bluetooth);
            paths[key.Id] = item.Id;
            result.Add(new Endpoint(key, name, DeviceNames.Kind(name), state, DeviceNames.Brand(name),
                level, DiscoveryError: error)
                { ContainerHint = DeviceNames.ContainerHint(container), RadioHint = RadioHint(address) });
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
                if (Level(set, device) is int level)
                    nodes.Add(new(GetAddress(DeviceId(set, device) ?? ""), ContainerId(set, device), level));
            }
        }
        return nodes;
    }
}
