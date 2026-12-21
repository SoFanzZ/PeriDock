using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static class CompX
{
    private static byte Op(StatusQuery query) => query switch
    {
        StatusQuery.ReceiverLink => 3,
        StatusQuery.Battery => 4,
        _ => throw new DeviceException(Failure.Unsupported)
    };

    public static StatusRequest Request(StatusQuery query)
    {
        byte command = Op(query);
        byte[] bytes = new byte[17];
        bytes[0] = 8;
        bytes[1] = command;
        bytes[16] = (byte)(0x55 - 8 - command);
        return new(HidExchange.Output, bytes, 17, packet =>
            packet.Length == 17 && packet.Span[0] == 8 && packet.Span[1] == command);
    }

    private static bool Validate(ReadOnlySpan<byte> frame, StatusQuery query)
    {
        if (frame.Length != 17 || frame[0] != 8 || frame[1] != Op(query) || frame[2] != 0
            || frame[3] != 0 || frame[4] != 0 || frame[5] is 0 or > 10) return false;
        int sum = 0;
        foreach (var b in frame) sum += b;
        return (sum & 255) == 0x55;
    }

    public static bool? Connected(ReadOnlySpan<byte> frame)
    {
        if (!Validate(frame, StatusQuery.ReceiverLink) || frame[6] > 1) return null;
        return frame[6] == 1;
    }

    public static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (!Validate(frame, StatusQuery.Battery) || frame[6] > 100 || (frame[5] >= 2 && frame[7] > 1))
            return Observation.Fault(Failure.InvalidReport);
        var state = frame[5] < 2 ? ChargeState.Unknown :
            frame[7] == 1 ? ChargeState.Charging : ChargeState.NotCharging;
        // Some receivers return an all-zero payload when the mouse sleeps. A zero needs live evidence.
        if (frame[6] == 0 && state != ChargeState.Charging)
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, frame[6], null, Origin.VendorHid, now, now, state));
    }
}
