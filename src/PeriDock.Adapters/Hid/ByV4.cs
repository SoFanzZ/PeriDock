using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// This direct status query is independent of 20-byte CompX and Wireless8K
// fragmentation. Never switch to an alternative report ID or transport.
internal static class ByV4
{
    private const byte Report = 9;

    internal static HidProfile[] Profiles() =>
    [
        Keyboard(0x2a03, "VGN V98Pro V4 8K", 3, 4945),
        Keyboard(0x2a04, "VGN V98Pro V4", 1, 4558),
        Keyboard(0x200b, "VGN V98Pro V4 8K", 3, 3768)
    ];

    private static HidProfile Keyboard(ushort pid, string model, int mi, int issue)
    {
        bool wired = pid == 0x200b;
        return new(0x391d, pid, null, [wired ? model : model + " 2.4G Dongle"], model, DeviceKind.Keyboard,
            wired ? LinkKind.Cable : LinkKind.Receiver, HidProtocol.ByV4, new(0xff60, 0x61, 64, 64, 0, mi),
            $"wdm-{issue}", Capabilities: Capability.Percent, Reports: wired ? new(Report, Report) : null)
            { ReviewedForAutomatic = pid is 0x200b or 0x2a03 or 0x2a04 };
    }

    internal static bool ReviewedCable(HidProfile p) =>
        p is { Vid: 0x391d, Pid: 0x200b, Revision: null, Link: LinkKind.Cable, Kind: DeviceKind.Keyboard,
            Protocol: HidProtocol.ByV4, Products: ["VGN V98Pro V4 8K"], Model: "VGN V98Pro V4 8K",
            Source: "wdm-3768", Capabilities: Capability.Percent, Companion: null, StatusProduct: null,
            Reports: { Output: Report, Input: Report } } && p.Channel == new HidShape(0xff60, 0x61, 64, 64, 0, 3);

    internal static StatusRequest Request()
    {
        var packet = new byte[64];
        packet[0] = Report;
        packet[1] = 0x87;
        packet[4] = 1;
        packet[^1] = 0x6e;
        return new(HidExchange.Output, packet, 64, response => Header(response.Span)) { ExpectedReport = Report };
    }

    private static bool Header(ReadOnlySpan<byte> data) => data.Length == 64 &&
        data.StartsWith((ReadOnlySpan<byte>)[Report, 0x87, 0, 0, 1, 0, 2]);

    internal static Observation Decode(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!Header(data)) return Observation.Fault(Failure.InvalidReport);
        int sum = 0;
        foreach (var b in data) sum += b;
        if ((sum & 255) != 255 || data[7] > 100) return Observation.Fault(Failure.InvalidReport);
        if (data[7] == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        // No proof of charging semantics or a fresh sample time on this firmware.
        return Observation.Report(new Cell(Cell.Main, data[7], null, Origin.VendorHid, now, null, ChargeState.Unknown));
    }
}
