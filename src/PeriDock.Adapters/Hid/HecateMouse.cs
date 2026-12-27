using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// D00B is distinct from both the D3FB mouse and the D0 audio report.
internal static class HecateMouse
{
    internal static StatusRequest Request()
    {
        var payload = new byte[64];
        payload[0] = 4;
        payload[3] = 0x1a;
        return new(HidExchange.Output, payload, 64, frame => Status(frame.Span));
    }

    private static bool Status(ReadOnlySpan<byte> data) =>
        data.Length == 64 && data is [4, 0, 0, 0x1a, 0, 0, 0, 0, ..] &&
        (data[8] != 0 || data[9] != 0);

    internal static Observation Decode(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!Status(data) || data[8] > 100) return Observation.Fault(Failure.InvalidReport);
        if (data[8] == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charge = data[9] switch
        {
            0 => ChargeState.Discharging,
            1 => ChargeState.Charging,
            2 when data[8] == 100 => ChargeState.Full,
            _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, data[8], null, Origin.VendorHid, now, now, charge));
    }
}
