using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// CompX BY is a 20-byte keyboard protocol. It never shares either a buffer or a
// parser with the 17-byte mouse protocol on collections with the same usage.
internal static class ByKeyboard
{
    private const byte Model = 5;
    private const byte Push = 0x0a;
    private const byte Battery = 0x4a;

    internal static StatusRequest Request(HidProtocol protocol) => protocol switch
    {
        HidProtocol.ByShared => Make(Model, HidExchange.Output) with { FollowUp = ChooseRoute },
        HidProtocol.ByControl => Make(Battery, HidExchange.SetOutput),
        HidProtocol.ByKeyboard => Make(Battery, HidExchange.Output),
        _ => throw new DeviceException(Failure.Unsupported)
    };

    private static StatusRequest Make(byte command, HidExchange exchange)
    {
        var bytes = new byte[20];
        bytes[0] = 0x13;
        bytes[1] = command;
        bytes[2] = 1;
        bytes[19] = Sum(bytes);
        return new(exchange, bytes, 20, r => Header(r.Span, command) && r.Span[4] != 0);
    }

    private static bool Header(ReadOnlySpan<byte> frame, byte command) =>
        frame.Length == 20 && frame[0] == 0x13 && frame[1] == command && frame[2] == 1 && frame[3] == 0;

    private static byte Sum(ReadOnlySpan<byte> frame)
    {
        int total = 0;
        foreach (var b in frame[..19]) total += b;
        return unchecked((byte)total);
    }

    // No persisted model cache. Only the reply from the currently open handle can decide
    // what happens next. A keyboard model identifies a format, never a physical unit.
    private static StatusRequest ChooseRoute(ReadOnlyMemory<byte> reply)
    {
        var frame = reply.Span;
        if (!Header(frame, Model) || frame[4] is not (6 or 10) || frame[5] != 3 ||
            frame[6] != 0 || frame[7] != 0 || frame[8] != 0 || frame[19] != Sum(frame))
            throw new DeviceException(Failure.InvalidReport);

        var code = BinaryPrimitives.ReadUInt16BigEndian(frame[9..]);
        return code switch
        {
            // F99 Pro, F99, K98. A matching ACK is followed by a push, no second write.
            0x0158 or 0x00a4 or 0x0212 => new(HidExchange.Listen, [], 20,
                r => Header(r.Span, Push) && r.Span[4] == 4 && r.Span[5] == 5),
            // MCHOSE G87, K99 / V2, G98, X75 / V2, G75 Pro, KX75, GX87 / V2 and K87.
            0x021c or 0x0077 or 0x01df or 0x0132 or 0x00d6 or 0x01c6 or
            0x0115 or 0x01c7 or 0x0174 or 0x01ed or 0x0135 => Make(Battery, HidExchange.Output),
            _ => throw new DeviceException(Failure.Unsupported)
        };
    }

    internal static Observation Decode(HidProtocol protocol, ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        bool push = protocol == HidProtocol.ByShared && Header(frame, Push) && frame[4] == 4 && frame[5] == 5;
        if (!push && (!Header(frame, Battery) || frame[4] != 2))
            return Observation.Fault(Failure.InvalidReport);
        if (frame[19] != Sum(frame)) return Observation.Fault(Failure.InvalidReport);
        int value = push ? frame[6] : frame[5];
        // A 0A state notification is not a battery. Some shared receivers also reply 01 in sleep.
        if (value == 0 || value == 1 && protocol == HidProtocol.ByShared)
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        if (value > 100) return Observation.Fault(Failure.InvalidReport);
        byte flags = push ? frame[7] : frame[6];
        var charge = flags switch
        {
            0 or 1 => ChargeState.NotCharging,
            0x10 or 0x11 => ChargeState.Charging,
            _ => ChargeState.Unknown
        };
        // A receiver may repeat a cached sample. No device sampling clock is available.
        return Observation.Report(new Cell(Cell.Main, value, null, Origin.VendorHid, now, null, charge));
    }
}
