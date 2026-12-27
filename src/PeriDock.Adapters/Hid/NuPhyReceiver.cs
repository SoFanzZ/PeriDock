using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Recognition for manual binding only. A label is never permission to query.
internal static class NuPhyReceiver
{
    internal const string Node75Product = "Node 75 LP Dongle";
    internal const string Node75Model = "NuPhy Node 75 LP";
    internal sealed record Identity(string Product, string Model, int Issue);
    internal static IReadOnlyList<Identity> Known { get; } = Array.AsReadOnly<Identity>(
    [
        new(Node75Product, Node75Model, 5221),
        new("Node 75 LP ISO Dongle", "NuPhy Node 75 LP ISO", 3627),
        new("Node 75 HP Dongle", "NuPhy Node 75 HP", 4591),
        new("Node 75 HP JIS Dongle", "NuPhy Node 75 HP JIS", 3688),
        new("Node 100 LP Dongle", "NuPhy Node 100 LP", 4744),
        new("NuPhy Node 100 LP Dongle", "NuPhy Node 100 LP", 5137),
        new("Node 100 HP Dongle", "NuPhy Node 100 HP", 4952),
        new("Air65 V3 Dongle", "NuPhy Air65 V3", 5158),
        new("Air75 V3 Dongle", "NuPhy Air75 V3", 5042),
        new("Air75 V3 JIS Dongle", "NuPhy Air75 V3 JIS", 4685),
        new("Air100 V3 Dongle", "NuPhy Air100 V3", 5328),
        new("Kick75 IO Dongle", "NuPhy Kick75 IO", 4433),
        new("NuPhy Kick75 IO Dongle", "NuPhy Kick75 IO", 5331)
    ]);

    internal static IReadOnlyList<Identity> Qmk { get; } = Array.AsReadOnly<Identity>(
    [
        new("NuPhy Halo96 V2 Dongle", "NuPhy Halo96 V2", 347),
        new("NuPhy Halo75 V2 Dongle", "NuPhy Halo75 V2", 1747),
        new("NuPhy Gem80 Dongle", "NuPhy Gem80", 1652),
        new("NuPhy Air60 V2 Dongle", "NuPhy Air60 V2", 3789),
        new("NuPhy Air75 V2 Dongle", "NuPhy Air75 V2", 2380)
    ]);

    private static readonly HidShape[] QmkLayout =
    [
        new(1, 6, 9, 2, 0, 0), new(1, 6, 16, 2, 0, 1),
        new(1, 2, 6, 0, 0, 1), new(1, 0x80, 3, 0, 0, 1),
        new(0x0c, 1, 3, 0, 0, 1), new(0xff31, 0x74, 65, 65, 0, 2)
    ];
    private static readonly HidShape[] AirLayout =
        [QmkLayout[0], QmkLayout[1] with { Output = 0 }, .. QmkLayout[2..]];

    private static readonly HidShape[] Layout =
    [
        new(1, 6, 9, 2, 0, 0), new(1, 6, 20, 2, 0, 1),
        new(1, 2, 6, 0, 0, 2), new(1, 0x80, 3, 0, 0, 2),
        new(0x0c, 1, 3, 0, 0, 2), new(1, 0, 65, 65, 0, 3)
    ];

    internal static string? Model(Endpoint device)
    {
        if (device.Link != LinkKind.Usb || device.Interfaces is not { Count: > 0 } all ||
            all[0] is not { Vid: 0x19f5, Pid: 0x2620 or 0x3247 } ||
            !all.All(i => i.Vid == 0x19f5 && i.Pid == all[0].Pid && i.Revision == all[0].Revision)) return null;
        if (all[0].Pid == 0x3247)
        {
            var found = Qmk.FirstOrDefault(i => i.Product.Equals(device.Name, StringComparison.OrdinalIgnoreCase));
            return found != null && Matches(all, found.Model == "NuPhy Air75 V2" ? AirLayout : QmkLayout)
                ? found.Model : null;
        }
        var entry = Known.FirstOrDefault(i => i.Product.Equals(device.Name, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return null;
        // Keep the original Node 75 LP recognition even with partial enumeration.
        return entry.Product == Node75Product || CompleteLayout(all) ? entry.Model : null;
    }

    internal static bool CompleteLayout(IReadOnlyList<HidInterface> all) => Matches(all, Layout);

    private static bool Matches(IReadOnlyList<HidInterface> all, HidShape[] layout)
    {
        if (all.Count != layout.Length || all.Any(i => string.IsNullOrWhiteSpace(i.HandleKey)) ||
            all.Select(i => i.HandleKey).Distinct(StringComparer.OrdinalIgnoreCase).Count() != all.Count) return false;
        foreach (var shape in layout)
            if (all.Count(i => i.Interface == shape.Interface && i.Page == shape.Page && i.Usage == shape.Usage &&
                i.InputLength == shape.Input && i.OutputLength == shape.Output && i.FeatureLength == shape.Feature) != 1)
                return false;
        return true;
    }
}
