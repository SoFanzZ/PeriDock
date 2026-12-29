using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class HyperX
{
    private static IEnumerable<HidProfile> LegacyAudio()
    {
        const string alpha = "HyperX Cloud Alpha Wireless";
        foreach (ushort pid in new ushort[] { 0x1743, 0x1765 })
            yield return new(0x0951, pid, null, [alpha], alpha, DeviceKind.Headset, LinkKind.Receiver,
                HidProtocol.CloudAlpha, new(0xff43, 0x0202, 31, 31, 0), "halo-211", Capabilities: Capability.Percent);

        const string alpha2 = "HyperX Cloud Alpha 2 Wireless";
        yield return new(0x03f0, 0x08be, null, [alpha2], alpha2, DeviceKind.Headset, LinkKind.Receiver,
            HidProtocol.CloudAlpha2, new(0xff13, 0xff00, 64, 64, 0), "halo-211");

        const string flight = "HyperX Cloud Flight Wireless";
        foreach (var (vid, pid) in new (ushort, ushort)[]
                 { (0x0951, 0x16c4), (0x0951, 0x1723), (0x0951, 0x1749), (0x03f0, 0x0e90) })
            yield return new(vid, pid, null, [flight], flight, DeviceKind.Headset, LinkKind.Receiver,
                HidProtocol.CloudFlight, new((ushort)(pid == 0x16c4 ? 0xff53 : 0xff90), 0x0303, 20, 20, 0),
                "taskbar-family", Capabilities: Capability.Voltage);
    }

    internal static HidInterface? FlightChannel(IReadOnlyList<HidInterface> all, out bool ambiguous)
    {
        ambiguous = false;
        HidInterface? result = null;
        foreach (var port in all)
        {
            if (port is not { Page: 0xff53 or 0xff90, Usage: 0x0303, InputLength: 20, OutputLength: 20 }) continue;
            if (result != null) { ambiguous = true; return null; }
            result = port;
        }
        return result is { FeatureLength: 0 } ? result : null;
    }

    internal static StatusRequest RadioRequest(HidTarget target)
    {
        if (target.Protocol == HidProtocol.CloudAlpha2) return Query(64, [0x50, 2], [0x51, 2]);
        byte[] packet = new byte[20];
        packet[0] = 0x21;
        packet[1] = 0xff;
        packet[2] = 5;
        return new(HidExchange.Output, packet, 20, r => r.Length == 20 &&
            r.Span is [0x21, 0xff, 5, _, _, ..] && (r.Span[3] | r.Span[4]) != 0);
    }

    internal static Observation RadioDecode(HidTarget target, ReadOnlyMemory<byte> frame, DateTimeOffset now)
    {
        if (!RadioRequest(target).IsReply(frame)) return Observation.Fault(Failure.InvalidReport);
        var f = frame.Span;
        if (target.Protocol == HidProtocol.CloudAlpha2)
        {
            if (f[2] > 100) return Observation.Fault(Failure.InvalidReport);
            if (!f[2..].ContainsAnyExcept((byte)0)) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
            // Published parsers disagree about the charging field on this ID.
            // Keep a valid level, but do not trigger an alert on a conflict.
            var charge = (f[3], f[6] & 0x80) switch
            {
                (1, 0x80) => ChargeState.Charging,
                (0, 0) => ChargeState.NotCharging,
                _ => ChargeState.Unknown
            };
            return Observation.Report(new Cell(Cell.Main, f[2], null, Origin.VendorHid, now, now, charge));
        }

        // Firmware variants disagree on the level curve and the charging threshold.
        // Keep the actual voltage, never create a percentage or low-battery alert from it.
        int mv = BinaryPrimitives.ReadUInt16BigEndian(f[3..]);
        if (mv is < 3000 or > 4600) return Observation.Fault(Failure.InvalidReport);
        return Observation.Report(new Cell(Cell.Main, null, null, Origin.VendorHid, now, now,
            ChargeState.Unknown, Volts: mv / 1000m));
    }
}
