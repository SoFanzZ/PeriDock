using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static class NuPhyWh80
{
    internal static bool ReviewedCable(HidProfile p) =>
        p is { Vid: 0x19f5, Pid: 0xa011, Revision: 0x0116, Link: LinkKind.Cable, Kind: DeviceKind.Keyboard,
            Protocol: HidProtocol.NuPhy, Vendor: Vendor.NuPhy, Model: "NuPhy WH80", Products: ["NUPHY WH80", "WH80"],
            Source: "wh80", Companion: null, StatusProduct: null, Reports: { Output: 0, Input: 0 } } &&
        p.Channel == new HidShape(1, 0, 65, 65, null, 1);

    // 0001:0000 is not a vendor page. Admit only the complete WH80 cable
    // descriptor set (#1466), with an independently verified, unnumbered
    // 64-byte mailbox. The input collections below are never opened.
    internal static bool AllowsSource(HidProfile p, Endpoint device)
    {
        if (!ReviewedCable(p) || device is not { Link: LinkKind.Usb or LinkKind.Cable,
            Kind: DeviceKind.Keyboard or DeviceKind.Other, Interfaces: { Count: 7 } ports } ||
            !device.Name.Equals("NuPhy WH80", StringComparison.OrdinalIgnoreCase)) return false;
        int seen = 0;
        for (int i = 0; i < ports.Count; i++)
        {
            var port = ports[i];
            if (port is not { Vid: 0x19f5, Pid: 0xa011, Revision: 0x0116, FeatureLength: 0 } ||
                string.IsNullOrWhiteSpace(port.HandleKey)) return false;
            for (int j = 0; j < i; j++)
                if (ports[j].HandleKey == port.HandleKey) return false;
            seen |= (port.Interface, port.Page, port.Usage, port.InputLength, port.OutputLength) switch
            {
                (0, 1, 6, 9, 2) => 1,
                (1, 1, 0, 65, 65) when port is { DedicatedReport: 0, DirectionalReports: null } => 2,
                (2, 1, 2, 8, 0) => 4,
                (2, 12, 1, 3, 0) => 8,
                (2, 1, 6, 16, 0) => 16,
                (2, 1, 0x80, 3, 0) => 32,
                (2, 1, 12, 2, 0) => 64,
                _ => 0
            };
        }
        return seen == 0x7f;
    }

    // Read one byte at offset 0x20. Byte 0 is the Windows unnumbered-report prefix.
    public static StatusRequest Request()
    {
        var payload = new byte[65];
        payload[1] = 0x55;
        payload[2] = 5;
        payload[5] = 1;
        payload[6] = 0x20;
        payload[4] = Checksum(payload);
        return new(HidExchange.Output, payload, payload.Length, packet => Recognize(packet.Span));
    }

    private static bool Recognize(ReadOnlySpan<byte> data) =>
        data.Length == 65 && data[0] == 0 && data[1] == 0xAA && data[2] == 5 && data[3] == 0 &&
        data[5] == 1 && data[6] == 0x20 && data[7] == 0 && data[8] == 0;

    private static byte Checksum(ReadOnlySpan<byte> data)
    {
        int sum = 0;
        foreach (var value in data[5..]) sum += value;
        return (byte)(sum & 0xff);
    }

    public static Observation Decode(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!Recognize(data) || data[4] != Checksum(data)) return Observation.Fault(Failure.InvalidReport);
        int level = data[9] & 0x7f;
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        var charge = (data[9] & 0x80) == 0 ? ChargeState.NotCharging : ChargeState.Charging;
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, charge));
    }
}
