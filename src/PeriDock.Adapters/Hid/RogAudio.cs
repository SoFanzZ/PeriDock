using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Read-only power keys on the named receiver's FF00 status collection.
// Similar-looking Cetra models use different keys and payload offsets.
internal static class RogAudio
{
    private const ushort Pelta = 0x1b84, Delta = 0x1afa, SpeedNova = 0x1ad3, Open = 0x1cac;

    internal static HidProfile[] Profiles() =>
    [
        Receiver(Delta, "ROG DELTA II (2.4GHz)", "ROG Delta II", 1028),
        Receiver(Pelta, "ROG PELTA (2.4GHz)", "ROG Pelta", 95),
        Receiver(SpeedNova, "ROG CETRA TRUE WIRELESS SPEEDNOVA", "ROG Cetra SpeedNova", 1023),
        Receiver(Open, "ROG CETRA OPEN WIRELESS", "ROG Cetra Open Wireless", 486)
    ];

    private static HidProfile Receiver(ushort pid, string product, string name, int issue) =>
        new(0x0b05, pid, null, [product], name, DeviceKind.Headset, LinkKind.Receiver, HidProtocol.RogAudio,
            new(0xff00, 1, 64, 64, 0, 3), $"wdm-{issue}",
            pid == Pelta ? new(0xff07, 0x212, 63, 61, 63, 3) : new(0xff13, 1, 62, 62, 0, 3),
            Capabilities: Capability.Percent | Capability.Charging |
                (pid is SpeedNova or Open ? Capability.MultipleCells : Capability.None), Reports: new(0xcc, 0xcc));

    private static byte Key(ushort pid, StatusQuery query) => (pid, query) switch
    {
        (Open, StatusQuery.Battery) => 0x12,
        (Open, StatusQuery.Charging) => 0x11,
        (Delta or Pelta or SpeedNova, StatusQuery.Battery) => 7,
        (Delta or Pelta or SpeedNova, StatusQuery.Charging) => 8,
        _ => throw new DeviceException(Failure.Unsupported)
    };

    internal static StatusRequest Request(HidTarget target, StatusQuery query)
    {
        byte key = Key(target.Collection.Pid, query);
        byte[] frame = new byte[64];
        frame[0] = 0xcc;
        frame[1] = 0x12;
        frame[2] = key;
        return new(HidExchange.Output, frame, 64, input => Matches(input.Span, key));
    }

    private static bool Matches(ReadOnlySpan<byte> input, byte key) =>
        input.Length == 64 && input[0] == 0xcc &&
        (input[1] == 0x12 && input[2] == key || input[1] == 0xff && input[2] == 0xaa);

    private static bool Absent(ReadOnlySpan<byte> frame) =>
        frame[1] == 0xff || frame[5] == 0xff && frame[6] == 0xaa;

    internal static async Task<Observation> ReadAsync(IStatusTransport io, Endpoint endpoint, HidTarget target,
        TimeProvider time, CancellationToken token)
    {
        ushort pid = target.Collection.Pid;
        var level = await io.QueryAsync(endpoint, StatusQuery.Battery, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!Matches(level.Span, Key(pid, StatusQuery.Battery))) return Observation.Fault(Failure.InvalidReport);
        if (Absent(level.Span)) return Observation.Fault(Failure.Disconnected, LinkState.Offline);

        var sampled = time.GetUtcNow();
        bool stereo = pid is SpeedNova or Open;
        int offset = pid == Open ? 5 : 6;
        int first = level.Span[offset], second = level.Span[offset + 1], box = level.Span[offset + 2];
        static bool Valid(int value) => value is >= 1 and <= 100;
        if (!Valid(first) && (!stereo || !Valid(second)))
        {
            if (!stereo && first is > 100 and < 254) return Observation.Fault(Failure.InvalidReport);
            // Empty echoes, waking receivers, and a case alone cannot establish a live earbud.
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        }

        byte? bits = null;
        try
        {
            var reply = await io.QueryAsync(endpoint, StatusQuery.Charging, token).ConfigureAwait(false);
            if (Matches(reply.Span, Key(pid, StatusQuery.Charging)))
            {
                if (Absent(reply.Span)) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                if (reply.Span[5] <= (stereo ? 3 : 1)) bits = reply.Span[5];
            }
        }
        catch (DeviceException error) when (error.Reason == Failure.Timeout) { /* No charge evidence. */ }
        token.ThrowIfCancellationRequested();

        Cell Part(string part, BatteryPosition position, int percent, int bit) =>
            new(part, percent, null, Origin.VendorHid, sampled, sampled,
                bit == 0 || bits == null ? ChargeState.Unknown :
                    (bits & bit) != 0 ? ChargeState.Charging : ChargeState.NotCharging, Position: position);
        if (!stereo) return Observation.Report(Part(Cell.Main, BatteryPosition.Main, first, 1));

        var cells = new List<Cell>(3);
        if (Valid(first)) cells.Add(Part("left", BatteryPosition.Left, first, 1));
        if (Valid(second)) cells.Add(Part("right", BatteryPosition.Right, second, 2));
        if (Valid(box)) cells.Add(Part("case", BatteryPosition.Case, box, 0));
        return new(LinkState.Online, cells, IsSnapshot: true);
    }
}
