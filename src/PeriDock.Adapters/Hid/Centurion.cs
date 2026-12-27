using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// A single opt-in transaction on one receiver. No retained feature indexes:
// a replacement headset or a new firmware can have a different service table.
internal static class Centurion
{
    private const byte Bridge = 3;
    private static int nextTag;
    private enum Step { Receiver, Headset, Level }

    private static byte BatteryIndex(ushort pid) => pid switch
    {
        0x0af7 => 4, // PRO X 2
        0x0b18 => 2, // G522
        0x0b45 => 5, // PRO X 3
        0x0b35 => 6, // A20 X
        0x0b21 => 7, // G325
        _ => throw new DeviceException(Failure.Unsupported)
    };

    internal static StatusRequest Request(ushort pid)
    {
        byte battery = BatteryIndex(pid);
        byte tag = (byte)(1 + unchecked((uint)Interlocked.Increment(ref nextTag)) % 9);
        bool legacy = pid == 0x0af7;

        StatusRequest Build(Step step)
        {
            // Read the receiver bridge descriptor, then the device's 0104
            // descriptor. Only a confirmed pair permits the battery getter.
            byte relay = (byte)(0x10 | tag);
            ReadOnlySpan<byte> payload = step switch
            {
                Step.Receiver => [0, tag, 0, Bridge],
                Step.Headset => [Bridge, relay, 0, 5, 0, 0, tag, 1, 4],
                _ => [Bridge, relay, 0, 3, 0, battery, tag]
            };
            var frame = new byte[64];
            int start = legacy ? 3 : 4;
            frame[0] = (byte)(legacy ? 0x51 : 0x50);
            if (!legacy) frame[1] = 0x23;
            frame[start - 2] = (byte)(payload.Length + 1);
            payload.CopyTo(frame.AsSpan(start));

            bool Accept(ReadOnlyMemory<byte> result)
            {
                var failure = Match(result.Span, legacy, step, battery, tag);
                if (failure is Failure.Disconnected or Failure.Unsupported) throw new DeviceException(failure);
                return failure == Failure.None;
            }

            StatusRequest Advance(ReadOnlyMemory<byte> result)
            {
                var failure = Match(result.Span, legacy, step, battery, tag);
                if (failure != Failure.None) throw new DeviceException(failure);
                var data = Payload(result.Span, legacy);
                if (step == Step.Receiver && data[2] == Bridge) return Build(Step.Headset);
                if (step == Step.Headset && data[7] == battery) return Build(Step.Level);
                throw new DeviceException(Failure.Unsupported);
            }

            return new(HidExchange.Output, frame, 64, Accept)
            {
                ExchangeLimit = step == Step.Receiver ? 3 : 2,
                FollowUp = step == Step.Level ? null : Advance
            };
        }
        return Build(Step.Receiver);
    }

    private static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> frame, bool legacy)
    {
        if (frame.Length != 64 || !(legacy ? frame[0] == 0x51 : frame[0] == 0x50 && frame[1] == 0x23))
            return [];
        int start = legacy ? 3 : 4;
        int count = frame[start - 2] - 1;
        if (frame[start - 1] != 0 || count < 2 || count > frame.Length - start) return [];
        return frame.Slice(start, count);
    }

    // Ignore acknowledgements, different software IDs, truncated packets
    // and unrelated traffic. An explicit refusal ends this transaction.
    private static Failure Match(ReadOnlySpan<byte> frame, bool legacy, Step step, byte battery, byte tag)
    {
        var data = Payload(frame, legacy);
        if (tag is 0 or > 15) return Failure.InvalidReport;
        if (step == Step.Receiver)
        {
            if (data is [0xff, 0, var errorTag, ..] && errorTag == tag) return Failure.Unsupported;
            return data is [0, var echo, _, _, _] && echo == tag ? Failure.None : Failure.InvalidReport;
        }
        if (data is [Bridge, 0, 0, 0]) return Failure.Disconnected;
        if (data is [0xff, Bridge, var rejected, ..] && rejected == (0x10 | tag)) return Failure.Unsupported;
        if (data is not [Bridge, 0x10, 0, var size, 0, ..] || size != data.Length - 4) return Failure.InvalidReport;
        byte feature = step == Step.Headset ? (byte)0 : battery;
        if (data is [_, _, _, _, _, 0xff, var id, var call, ..] && id == feature && call == tag)
            return Failure.Unsupported;
        return size == 6 && data[5] == feature && data[6] == tag ? Failure.None : Failure.InvalidReport;
    }

    internal static Observation Decode(ushort pid, ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        bool legacy = pid == 0x0af7;
        var data = Payload(frame, legacy);
        // TransferAsync has already checked the original request tag on the
        // live handle. Re-check structure here as well for offline replays.
        byte tag = data.Length > 6 ? data[6] : (byte)0;
        if (data is [Bridge, 0, 0, 0]) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        var failure = Match(frame, legacy, Step.Level, BatteryIndex(pid), tag);
        if (failure != Failure.None) return Observation.Fault(failure);
        // Only the G325's second byte is documented as the displayed level.
        int value = pid == 0x0b21 ? data[8] : data[7];
        if (value > 100 || pid == 0x0b21 && data[7] > 100) return Observation.Fault(Failure.InvalidReport);
        if (value == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charge = data[9] switch
        {
            0 => ChargeState.Discharging,
            2 => ChargeState.Charging,
            1 when !legacy && pid != 0x0b21 => ChargeState.Charging,
            3 when !legacy && pid != 0x0b21 && value == 100 => ChargeState.Full,
            _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, value, null, Origin.VendorHid, now, now, charge));
    }
}
