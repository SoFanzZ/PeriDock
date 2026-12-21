using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PeriDock.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using static PeriDock.Windows.Discovery.NativeDevices;

namespace PeriDock.Windows.Discovery;

internal static partial class BluetoothInventory
{
    private const string IsConnected = "System.Devices.Aep.IsConnected";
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

    internal static async Task<IReadOnlyList<Endpoint>> EnumerateAsync(bool le,
        Task<(List<Node> Items, Failure Error)> levelsTask, Dictionary<string, string> paths, CancellationToken token)
    {
        var result = new List<Endpoint>();
        token.ThrowIfCancellationRequested();
        var peers = await DeviceInformation.FindAllAsync(Selector(le), Properties, DeviceInformationKind.AssociationEndpoint)
            .AsTask(token).ConfigureAwait(false);
        var (nodes, nodeError) = await levelsTask.WaitAsync(token).ConfigureAwait(false);
        foreach (var item in peers)
        {
            token.ThrowIfCancellationRequested();
            var state = item.Properties.GetValueOrDefault(IsConnected) is bool connected
                ? (connected ? LinkState.Online : LinkState.Offline) : LinkState.Unknown;
            var address = (item.Properties.GetValueOrDefault(Address) as string)?
                .Replace(":", "").Replace("-", "").ToUpperInvariant();
            var container = item.Properties.GetValueOrDefault(ContainerProperty) as Guid?;
            var same = nodes.Where(n => address is { Length: 12 } && n.Address == address).ToArray();
            if (same.Length == 0 && container.HasValue && container != Guid.Empty)
                same = nodes.Where(n => n.Container == container).ToArray();
            var levels = same.Select(n => n.Value).Distinct().ToArray();
            string name = DeviceNames.Display(item.Name, le ? "低功耗蓝牙设备" : "蓝牙设备");
            var key = new ChannelKey(DeviceNames.Key("bt:" + item.Id), le ? LinkKind.BluetoothLE : LinkKind.Bluetooth);
            paths[key.Id] = item.Id;
            result.Add(new Endpoint(key, name, DeviceNames.Kind(name), state, DeviceNames.Brand(name),
                levels.Length == 1 ? levels[0] : null,
                DiscoveryError: levels.Length > 1 ? Failure.InvalidReport : nodeError));
        }
        return result;
    }

    internal static (List<Node> Items, Failure Error) TryReadLevels(CancellationToken token)
    {
        try { return (ReadLevels(token), Failure.None); }
        catch (Exception ex) when (!token.IsCancellationRequested) { return ([], DeviceErrors.From(ex)); }
    }

    private static List<Node> ReadLevels(CancellationToken token)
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
