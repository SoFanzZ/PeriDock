using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Only the battery status Feature. These products expose a non-vendor usage
// page also used by unrelated barcode equipment. Never open a generic 008C
// path, read input reports, or request the large settings/macro report.
internal static class TelinkStatus
{
    internal static bool Port(HidInterface p) =>
        p is { Vid: 0x248a, Page: 0x008c, Usage: 1, InputLength: 33, OutputLength: 33, FeatureLength: 1001 } &&
        p.Pid switch
        {
            0xff4e => p.Interface == 2,
            0xff4c => p.Interface == 1,
            0xff41 or 0xff43 or 0xff4b => p.Interface is >= 0 and <= 255,
            _ => false
        };

    internal static bool Fits(HidInterface p, StatusRequest q) => Port(p) &&
        q is { Exchange: HidExchange.Feature, Payload.Length: 21, ReplyLength: 21, FollowUp: null } &&
        q.FeatureLayout == new FeatureReportLayout(0x51, 21) && q.Payload is [0x51, 6, ..] &&
        !q.Payload.AsSpan(2).ContainsAnyExcept((byte)0);

    internal static StatusRequest Request(HidTarget t)
    {
        if (!Port(t.Collection) || (t.Collection.Pid == 0xff4e) != (t.Link == LinkKind.Cable))
            throw new DeviceException(Failure.Unsupported);
        byte[] message = new byte[21];
        message[0] = 0x51;
        message[1] = 6;
        return new(HidExchange.Feature, message, message.Length, r => Matches(t, r.Span, out _))
        {
            FeatureLayout = new(0x51, 21), FeatureReadIntervalMs = 40, ExchangeLimit = 1
        };
    }

    // An asleep receiver can keep reporting its last percentage. The link bit
    // takes precedence over both numeric fields, including a stale 100%.
    private static bool Matches(HidTarget t, ReadOnlySpan<byte> f, out bool linked)
    {
        linked = false;
        if (f.Length != 21 || f is not [0x51, 6, 1, _, 0x8a, 0x24, ..] || !Port(t.Collection)) return false;
        bool cable = t.Collection.Pid == 0xff4e;
        if (t.Link != (cable ? LinkKind.Cable : LinkKind.Receiver) || (f[10] & 7) != (cable ? 0 : 1) ||
            t.Collection.Pid is 0xff4c or 0xff4e && f[6..8] is not [0x4e, 0xff]) return false;
        linked = cable || (f[10] & 8) != 0;
        return !linked || f[11] <= 100 && f[12] <= 1;
    }

    internal static Observation Decode(HidTarget t, ReadOnlySpan<byte> f, DateTimeOffset now)
    {
        if (!Matches(t, f, out bool linked)) return Observation.Fault(Failure.InvalidReport);
        if (!linked) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, f[11], null, Origin.VendorHid, now, now,
            f[12] == 1 ? ChargeState.Charging : ChargeState.NotCharging));
    }
}
