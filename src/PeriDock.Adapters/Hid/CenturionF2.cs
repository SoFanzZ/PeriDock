using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// G735 wraps one HID++ call in a 271-byte F2 report. No receiver bridge,
// vendor event subscription or audio-mode switch is needed.
internal static class CenturionF2
{
    private const int Length = 271;
    private const byte Battery = 2;
    private static int sequence;

    internal static StatusRequest Request()
    {
        byte tag = (byte)(1 + unchecked((uint)Interlocked.Increment(ref sequence)) % 9);
        StatusRequest Build(byte index)
        {
            var request = new byte[Length];
            ReadOnlySpan<byte> header = [0xf2, 1, 5, 0x1e, 0xfa, 0x82, 0x40, 0xce, 0, 0, 0, 0x20];
            header.CopyTo(request);
            request[16] = index;
            request[17] = tag;
            if (index == 0)
            {
                request[18] = 1;
                request[19] = 4;
            }
            bool Accept(ReadOnlyMemory<byte> reply)
            {
                var frame = reply.Span;
                if (!IsEnvelope(frame)) return false;
                if (frame[16] == 0xff && frame[17] == index && frame[18] == tag)
                    throw new DeviceException(Failure.Unsupported);
                return frame[16] == index && frame[17] == tag;
            }
            StatusRequest Advance(ReadOnlyMemory<byte> reply)
            {
                if (!Accept(reply)) throw new DeviceException(Failure.InvalidReport);
                // Never use an arbitrary returned feature index as an address.
                if (reply.Span[18] != Battery) throw new DeviceException(Failure.Unsupported);
                return Build(Battery);
            }

            return new(HidExchange.Output, request, Length, Accept) { FollowUp = index == 0 ? Advance : null };
        }
        return Build(0);
    }

    private static bool IsEnvelope(ReadOnlySpan<byte> data) =>
        data.Length == Length && data[0] == 0xf2 && data[1] == 0;

    internal static Observation Decode(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!IsEnvelope(data) || data[16] != Battery || data[17] is < 1 or > 9 || data[18] > 100)
            return Observation.Fault(Failure.InvalidReport);
        if (data[18] == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var state = data[20] switch
        {
            1 or 2 => ChargeState.Charging,
            0 => ChargeState.Discharging,
            _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, data[18], null, Origin.VendorHid, now, now, state));
    }
}
