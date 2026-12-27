using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static class KeyboardStatus
{
    internal static StatusRequest Request(HidProtocol protocol)
    {
        var query = new byte[65];
        ReadOnlySpan<byte> prefix = protocol switch
        {
            HidProtocol.MchoseGlw => [0, 0x55, 5, 0, 56, 56],
            HidProtocol.SemicoKeyboard => [0, 0xaa, 0x55, 0xcc, 0x33, 0x0e],
            _ => throw new DeviceException(Failure.Unsupported)
        };
        prefix.CopyTo(query);
        return new(HidExchange.Output, query, 65,
            data => Header(protocol, data.Span) && !data.Span.SequenceEqual(query));
    }

    private static bool Header(HidProtocol protocol, ReadOnlySpan<byte> frame) => frame.Length == 65 &&
        frame[0] == 0 && protocol switch
        {
            HidProtocol.MchoseGlw => frame[1] == 0xaa && frame[2] == 5 && frame[3] == 0 &&
                frame[5] == 56 && frame[6] == 0 && frame[7] == 0 && frame[8] == 0,
            HidProtocol.SemicoKeyboard => frame.Slice(1, 5).SequenceEqual((ReadOnlySpan<byte>)[0xaa, 0x55, 0xcc, 0x33, 14]),
            _ => false
        };

    internal static Observation Decode(HidProtocol protocol, ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (!Header(protocol, frame)) return Observation.Fault(Failure.InvalidReport);
        int level;
        var charge = ChargeState.Unknown;
        if (protocol == HidProtocol.MchoseGlw)
        {
            int sum = 0;
            foreach (byte b in frame[5..]) sum += b;
            if ((sum & 255) != frame[4]) return Observation.Fault(Failure.InvalidReport);
            level = frame[41] & 127;
            charge = (frame[41] & 128) != 0 ? ChargeState.Charging : ChargeState.NotCharging;
        }
        else
        {
            if (frame[7] == 0) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
            if (frame[7] > 3) return Observation.Fault(Failure.InvalidReport);
            level = frame[6];
        }
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        if (level == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, null, charge));
    }
}
