using System.Security.Cryptography;
using System.Text;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static partial class CompX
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
            packet.Length == 17 && packet.Span[0] == 8 && packet.Span[1] == command &&
            !packet.Span.SequenceEqual(bytes));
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

    // Scope the optional radio binding to this receiver. It is not a cross-transport identity.
    public static string? Binding(ReadOnlySpan<byte> frame, string receiver)
    {
        if (Connected(frame) != true || frame[5] < 4) return null;
        var identity = frame.Slice(7, 3);
        if (identity.SequenceEqual(new byte[] { 0, 0, 0 }) || identity.SequenceEqual(new byte[] { 255, 255, 255 }))
            return null;
        byte[] scope = Encoding.UTF8.GetBytes(receiver);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(scope);
        hash.AppendData(identity);
        return Convert.ToHexString(hash.GetHashAndReset())[..32];
    }

    public static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now, bool hasChargeFlag = true)
    {
        if (!Validate(frame, StatusQuery.Battery) || frame[6] > 100 || (frame[5] >= 2 && frame[7] > 1))
            return Observation.Fault(Failure.InvalidReport);
        var state = !hasChargeFlag || frame[5] < 2 ? ChargeState.Unknown :
            frame[7] == 1 ? ChargeState.Charging : ChargeState.NotCharging;
        // Some receivers return an all-zero payload when the mouse sleeps. A zero needs live evidence.
        if (frame[6] == 0 && state != ChargeState.Charging)
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, frame[6], null, Origin.VendorHid, now, now, state));
    }
}
