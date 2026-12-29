using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// 0900 returns model, link, battery and charging in one checksummed record.
// It is unrelated to the GLW config page or the older 20-byte keyboard reports.
internal static class MchoseInfo
{
    internal static HidProfile[] Profiles() =>
    [
        Board("MCHOSE K87 V3", 0x2023, 2695),
        Board("MCHOSE G98 V3", 0x2025, 574),
        new(0x3837, 0x4031, null, ["MCHOSE A7 V3 Pro"], "MCHOSE A7 V3 Pro",
            DeviceKind.Mouse, LinkKind.Cable, HidProtocol.MchoseInfo,
            new(0xff01, 1, 64, 64, null, 2, DedicatedReport: 0x4d), "wdm-5081", StatusProduct: 0x4026,
            Reports: new(0x4d, 0x4d))
            { ReviewedForAutomatic = true },
        new(0x3837, 0x1018, null, ["MCHOSE A7 V3 Ultra+", "MCHOSE K5 Ultra"], "MCHOSE 无线鼠标",
            DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.MchoseInfo, new(0xff01, 1, 64, 64, 64),
            "halo-618", new(0xff0b, 0xc4, 61, 61, 61))
    ];

    internal static bool ReviewedCable(HidProfile profile) =>
        profile is { Vid: 0x3837, Pid: 0x4031, Link: LinkKind.Cable, Kind: DeviceKind.Mouse,
            Products: ["MCHOSE A7 V3 Pro"], StatusProduct: 0x4026, Companion: null, Reports: { Output: 0x4d, Input: 0x4d } } &&
        profile.Channel == new HidShape(0xff01, 1, 64, 64, null, 2, DedicatedReport: 0x4d);

    // #5081: the mouse exposes other FF01 interfaces which reject this request.
    // A Windows collection ordinal is evidence only for this exact product.
    internal static bool IsCableSibling(HidInterface port) =>
        port is { Vid: 0x3837, Pid: 0x4031, Page: 0xff01, Usage: 1 } &&
        (port is { Interface: 2, CollectionNumber: 1 } or { Interface: 3 });

    internal static bool IsolatedCable(HidInterface channel, IReadOnlyList<HidInterface> ports)
    {
        if (channel is not { Interface: 2, CollectionNumber: 2, DedicatedReport: 0x4d }) return false;
        bool first = false, third = false;
        foreach (var port in ports)
        {
            if (ReferenceEquals(port, channel) || port.Page != channel.Page || port.Usage != channel.Usage) continue;
            if (!IsCableSibling(port) || port.HandleKey == channel.HandleKey) return false;
            if (port.Interface == 2)
            {
                if (first) return false;
                first = true;
            }
            else
            {
                if (third) return false;
                third = true;
            }
        }
        return true;
    }

    private static HidProfile Board(string model, ushort code, int issue) =>
        new(0x3837, 0x1015, null, [model + " 2.4G"], model, DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.MchoseInfo, new(0xff80, 1, 64, 64, 0, 2), $"wdm-{issue}",
            new(0xff81, 1, 64, 64, 0, 4), StatusProduct: code);

    internal static StatusRequest Request()
    {
        var data = new byte[64];
        data[0] = 0x4d;
        data[1] = data[2] = 1;
        data[5] = 9;
        data[8] = Check(data.AsSpan(2, 6));
        return new(HidExchange.Output, data, 64, response => Matches(response.Span)) { ExpectedReport = 0x4d };
    }

    private static byte Check(ReadOnlySpan<byte> bytes)
    {
        byte tag = 0;
        foreach (byte value in bytes) tag ^= value;
        return tag;
    }

    private static bool Matches(ReadOnlySpan<byte> data) =>
        data.Length == 64 && data[0] == 0x4d && data[1] == 1 && data[3] is > 0 and <= 55 &&
        data[4] == 0 && data[5] == 9 && data[6] == 0 && data[7] == 0;

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!Matches(data)) return Observation.Fault(Failure.InvalidReport);
        int length = data[3];
        if (length == 1 && data[8] == 255) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        if (length < (target.Kind == DeviceKind.Keyboard ? 20 : 14) ||
            Check(data.Slice(2, 6 + length)) != data[8 + length] ||
            BinaryPrimitives.ReadUInt16LittleEndian(data[8..]) != 0x3837)
            return Observation.Fault(Failure.InvalidReport);

        var model = BinaryPrimitives.ReadUInt16LittleEndian(data[10..]);
        if (target.StatusProduct.HasValue ? target.StatusProduct != model :
            target.Kind != DeviceKind.Mouse || (model >> 8) != 0x40)
            return Observation.Fault(Failure.Unsupported);
        if (data[18] == 0) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        if (data[18] != (target.Link == LinkKind.Cable ? 1 : 2) || data[20] > 100)
            return Observation.Fault(Failure.InvalidReport);
        var charge = data[19] switch
        {
            0 => ChargeState.NotCharging, 1 => ChargeState.Charging, _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, data[20], null, Origin.VendorHid, now, now, charge));
    }
}
