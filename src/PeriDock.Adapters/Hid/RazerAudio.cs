using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// This family uses numbered audio output reports. It does not share a wire
// format or transport with the 91-byte features used by Razer mice.
internal static class RazerAudio
{
    internal static HidProfile[] Profiles() =>
    [
        Device(0x0565, ["Razer BlackShark V2 HS 2.4"], "BlackShark V2 HyperSpeed", 3, 9, 1891),
        Device(0x056e, ["Razer BlackShark V2 HS USB"], "BlackShark V2 HyperSpeed", 3, 9, 3901)
            with { ReviewedForAutomatic = true, Reports = new(2, 2) },
        Device(0x056c, ["Razer Kraken V4", "Razer Kraken V4 - Chat"], "Kraken V4", 5, 9, 472),
        Device(0x0574, ["Razer Barracuda X Chroma"], "Barracuda X Chroma", 3, 9, 405),
        Device(0x057a, ["BlackShark V3 HID"], "BlackShark V3", 5, 0, 1150) with { ReviewedForAutomatic = true },
        Device(0x101e, ["BlackShark V3 PS HID"], "BlackShark V3 PS", 5, 0, 2795)
    ];

    private static HidProfile Device(ushort pid, System.Collections.Immutable.ImmutableArray<string> names,
        string model, int mi, int features, int issue) =>
        new(0x1532, pid, null, names, "Razer " + model, DeviceKind.Headset,
            pid == 0x056e ? LinkKind.Cable : LinkKind.Receiver, HidProtocol.RazerAudio,
            new(0xff14, 1, 64, 64, features, mi), $"wdm-{issue}", new(0xff13, 1, 62, 62, 0, mi));

    internal static bool ReviewedCable(HidProfile p) =>
        p is { Vid: 0x1532, Pid: 0x056e, Revision: null, Source: "wdm-3901", Kind: DeviceKind.Headset,
            Protocol: HidProtocol.RazerAudio, Link: LinkKind.Cable, Products: ["Razer BlackShark V2 HS USB"],
            Model: "Razer BlackShark V2 HyperSpeed", Reports: { Output: 2, Input: 2 }, StatusProduct: null } &&
        p.Channel == new HidShape(0xff14, 1, 64, 64, 9, 3) && p.Companion == new HidShape(0xff13, 1, 62, 62, 0, 3);

    private static byte Xor(ReadOnlySpan<byte> bytes)
    {
        byte sum = 0;
        foreach (byte value in bytes) sum ^= value;
        return sum;
    }

    internal static StatusRequest Request(HidTarget target, StatusQuery query)
    {
        if (target.AutomaticRead && (!target.AutoReadCandidate || target.Link != LinkKind.Cable ||
            query != StatusQuery.Battery)) throw new DeviceException(Failure.Unsupported);
        var packet = new byte[64];
        packet[0] = 2;
        packet[2] = 0x60;
        packet[6] = 4;
        packet[9] = target.Link == LinkKind.Cable ? (byte)0 : (byte)0x80;
        packet[10] = query switch
        {
            StatusQuery.Battery => 0x21,
            StatusQuery.Charging => 0x2a,
            _ => throw new DeviceException(Failure.Unsupported)
        };
        packet[62] = Xor(packet.AsSpan(0, 62));
        return new(HidExchange.Output, packet, 64, input => Matches(target, input.Span, packet[10]));
    }

    internal static bool Matches(HidTarget target, ReadOnlySpan<byte> input, byte command, bool pushed = false)
    {
        if (input.Length != 64 || input[0] != 2 || input[2] != 0x60 || input[3] != 0 || input[4] != 0 ||
            input[5] != 0 || input[6] != 5 || input[7] != 0 ||
            input[9] != (target.Link == LinkKind.Cable ? 0 : 0x80) || input[10] != command ||
            input[11] != (pushed ? 2 : 1) || input[12] != 1) return false;
        if (target.Collection.Pid is 0x057a or 0x101e or 0x0574 && input[1] != 2) return false;
        if ((target.Collection.Pid == 0x0574 || target is { AutomaticRead: true, Link: LinkKind.Cable }) &&
            input[8] != 0x80) return false;
        // Depending on firmware the reply checksum includes or excludes the report ID.
        byte sum = Xor(input[1..62]);
        return input[62] == sum || input[62] == (sum ^ input[0]);
    }

    internal static async Task<Observation> ReadAsync(IStatusTransport io, Endpoint endpoint, HidTarget target,
        TimeProvider time, CancellationToken token)
    {
        var reply = await io.QueryAsync(endpoint, StatusQuery.Battery, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!Matches(target, reply.Span, 0x21)) return Observation.Fault(Failure.InvalidReport);
        byte power = reply.Span[13];
        if (power == 255) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        if (power > 100) return Observation.Fault(Failure.InvalidReport);
        if (power == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var sampled = time.GetUtcNow();
        if (target.AutomaticRead)
            return Observation.Report(new Cell(Cell.Main, power, null, Origin.VendorHid, sampled, sampled, ChargeState.Unknown));
        var charge = ChargeState.Unknown;
        try
        {
            var state = await io.QueryAsync(endpoint, StatusQuery.Charging, token).ConfigureAwait(false);
            if (Matches(target, state.Span, 0x2a))
                charge = state.Span[13] switch
                {
                    0 => ChargeState.NotCharging, 1 => ChargeState.Charging, _ => ChargeState.Unknown
                };
        }
        catch (DeviceException e) when (e.Reason == Failure.Timeout) { /* Optional charge query. */ }
        token.ThrowIfCancellationRequested();
        return Observation.Report(new Cell(Cell.Main, power, null, Origin.VendorHid, sampled, sampled, charge));
    }
}
