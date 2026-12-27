using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

/// <summary>The Maya X unnumbered feature report includes a leading zero on Windows.</summary>
public static class Aurora
{
    public static StatusRequest Request()
    {
        var bytes = new byte[65];
        bytes[3] = 2; // mouse
        bytes[4] = 2; // two result bytes
        bytes[6] = 0x83;
        return new(HidExchange.Feature, bytes, 65, packet => Recognize(packet.Span));
    }

    private static bool Recognize(ReadOnlySpan<byte> frame) =>
        frame.Length == 65 && frame[0] == 0 && frame[1] is 0xA1 or 0xA4 or 0x02 &&
        frame[2] == 0 && frame[3] == 2 && frame[4] == 2 && frame[5] == 0 && frame[6] == 0x83;

    public static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now, LinkKind link = LinkKind.Cable)
    {
        if (!Recognize(frame)) return Observation.Fault(Failure.InvalidReport);
        if (frame[1] != 0xA1) return Observation.Fault(Failure.Disconnected, LinkState.NoResponse);
        if (frame[7] > 1 || frame[8] > 100) return Observation.Fault(Failure.InvalidReport);
        if (link == LinkKind.Receiver && frame[8] == 0 && frame[7] == 0)
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charging = frame[7] == 1 ? ChargeState.Charging : ChargeState.NotCharging;
        return Observation.Report(new Cell(Cell.Main, frame[8], null, Origin.VendorHid, now, now, charging));
    }
}
