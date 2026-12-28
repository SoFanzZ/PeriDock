using System.Runtime.InteropServices;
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
    internal const string AepContainer = "System.Devices.Aep.ContainerId";
    internal const string ModelName = "System.Devices.Aep.ModelName";
    private const string MajorClass = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string MinorClass = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string Appearance = "System.Devices.Aep.Bluetooth.Le.Appearance";
    private const string BatteryLife = "System.Devices.BatteryLife";
    private const string Charging = "System.Devices.ChargingState";
    internal static readonly string[] Properties =
        [IsConnected, Address, ContainerProperty, AepContainer, ModelName, MajorClass, MinorClass, Appearance, BatteryLife, Charging];

    internal static string Selector(bool le) => le
        ? BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)
        : BluetoothDevice.GetDeviceSelectorFromPairingState(true);

    internal sealed record Node(string? Address, Guid? Container, int? Value, int? ChargingState = null)
    {
        internal LinkKind? Root { get; init; }
        internal string? RootName { get; init; }
        internal bool? Connected { get; init; }
        internal ushort? AppleProduct { get; init; }
        internal bool AudioSink { get; init; }
    }
    internal readonly record struct BatteryMatch(int? Percent, Failure Error, bool? Charging = null);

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
            var endpoint = Resolve(item.Id, item.Name, le, item.Properties, snapshot);
            paths[endpoint.Id] = item.Id;
            result.Add(endpoint);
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
                bool hasLevel = (bluetooth ?? standard) is >= 0 and <= 100;
                if (!hasLevel && name is not ("BTHENUM" or "BTHLE")) continue;
                var id = DeviceId(set, device) ?? "";
                if (!TryNodeAddress(id, out var address)) continue;
                var container = ContainerId(set, device);
                if (hasLevel) AddNode(nodes, address, container, bluetooth, standard,
                    ByteProperty(set, device, NativeDevices.ChargingState));
                if (DescribeNode(id, container, address) is { } metadata)
                {
                    if (metadata.Root.HasValue)
                        metadata = metadata with { Connected = RootConnection(set, device), RootName = Name(set, device, FriendlyName) };
                    nodes.Add(metadata);
                }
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
