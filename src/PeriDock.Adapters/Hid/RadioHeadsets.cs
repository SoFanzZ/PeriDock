using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// These headsets have no attributable mouse/keyboard activity. Keep them opt-in
// until standby behaviour is known. Never send ED wake/setup or try another opcode.
internal static class RadioHeadsets
{
    internal static bool RequiresAudioSource(HidProtocol protocol, ushort vid) =>
        Supports(protocol) || protocol == HidProtocol.CloudAlpha && vid == 0x0951;

    internal static bool Supports(HidProtocol id) =>
        id is HidProtocol.HecateRadio or HidProtocol.BlkRadio or HidProtocol.XiberiaRadio or HidProtocol.QuantumRadio or
            HidProtocol.AstroBase or HidProtocol.QuantumLegacy or HidProtocol.CloudFlight or HidProtocol.CloudAlpha2;

    internal static IEnumerable<HidProfile> Profiles()
    {
        static HidProfile Audio(ushort vid, ushort pid, string model, HidProtocol protocol, ushort page = 0xff90) =>
            new(vid, pid, null, [model], model, DeviceKind.Headset, LinkKind.Receiver, protocol,
                new(page, (ushort)(page == 0xff02 ? 2 : 1), 64, 64, 0,
                    DedicatedReport: protocol == HidProtocol.HecateRadio ? (byte)0xd0 : (byte)0x55),
                "taskbar-family", Capabilities: protocol == HidProtocol.XiberiaRadio
                    ? Capability.Percent : Capability.Percent | Capability.Charging);

        foreach (var (pid, model) in new (ushort, string)[] { (0x0b1c, "ASTRO A50 Gen 5"), (0x0b0b, "ASTRO A50 X") })
            yield return new(0x046d, pid, null, [model], model, DeviceKind.Headset, LinkKind.Receiver,
                HidProtocol.AstroBase, new(0xff32, 0x74, 64, 64, null, DedicatedReport: 2), "batteryhub-115");
        foreach (var legacy in QuantumLegacy.Profiles()) yield return legacy;
        foreach (var pair in QuantumStatus.Models)
            yield return new(0x0ecb, pair.Radio, null, [pair.Model], pair.Model, DeviceKind.Headset,
                LinkKind.Receiver, HidProtocol.QuantumRadio, QuantumStatus.Channel, "batteryhub-115",
                Reports: QuantumStatus.Reports);
        yield return Audio(0x35bb, 0xa228, "HECATE G5 Max", HidProtocol.HecateRadio, 0xff02)
            with { Source = "batteryhub-115" };
        yield return Audio(0x38a6, 0x0002, "AULA A7", HidProtocol.BlkRadio) with { Source = "batteryhub-115" };
        foreach (var (pid, model) in new (ushort, string)[]
        {
            (0xa008, "G5"), (0xa22b, "G3 Max"), (0xa22d, "G4 Max"), (0xa239, "G2 Max"),
            (0xa213, "AIR 3"), (0xa217, "GX03 Ultra"), (0xa220, "G3"), (0xa221, "GX05 Master"),
            (0xa250, "SX50"), (0xa23f, "G5 Max V2"), (0xa233, "V5 Max"), (0xa235, "V3 Max"),
            (0xa24a, "G2 Max"), (0xa22f, "GX07 Ultra")
        }) yield return Audio(0x35bb, pid, "HECATE " + model, HidProtocol.HecateRadio, 0xff02);

        foreach (var (vid, pid, model) in new (ushort, ushort, string)[]
        {
            (0x0d8c, 0x0343, "MCHOSE V9 Pro"), (0x0d8c, 0x05c7, "MCHOSE G9 Pro"),
            (0x0d8c, 0x0331, "XIBERIA S21GS Pro"), (0x0d8c, 0x0347, "XIBERIA K03S Wireless 7.1"),
            (0x0d8c, 0x0379, "Graphite 2 Pro"), (0x2b0d, 0x0168, "Lomz Clear W"),
            (0x3299, 0x2725, "Crave Pro Wireless"), (0x1b1c, 0x2a13, "CORSAIR HS35 V3 Wireless"),
            (0x10d6, 0x0019, "VXE V1"), (0x38a6, 0x0020, "AULA A8"),
            (0x3142, 0x00c3, "FIFINE AmpliGame HT6"), (0x0d8c, 0x033b, "Lunacy Louder")
        }) yield return Audio(vid, pid, model, HidProtocol.BlkRadio);

        yield return Audio(0x0d8c, 0x0334, "iKF V11 Max", HidProtocol.BlkRadio, 0xff02);
        yield return Audio(0x0d8c, 0x035a, "Picun G2 Pro", HidProtocol.BlkRadio, 0xff02);
        yield return Audio(0x3654, 0x4255, "DaiLing G3 / G4", HidProtocol.BlkRadio, 0xff02);
        yield return Audio(0x0d8c, 0x035b, "TAIDU THS326", HidProtocol.BlkRadio, 0xff02);

        foreach (var (pid, model) in new (ushort, string)[]
        {
            (0xf001, "XIBERIA T10"), (0xf002, "XIBERIA K06S"), (0xf008, "XIBERIA T7"), (0xf016, "XIBERIA K03S"),
            (0xf009, "CROCIRIS T7 GT"), (0xf027, "XIBERIA K03S V2 Pro"), (0xc004, "XIBERIA DM01 Max"),
            (0xc006, "XIBERIA WG600S"), (0xc007, "XIBERIA WG800"), (0xc009, "XIBERIA K03S"),
            (0xc010, "XIBERIA K03S"), (0xd009, "XIBERIA WG550")
        }) yield return Audio(0x36f9, pid, model, HidProtocol.XiberiaRadio);
    }

    internal static StatusRequest Request(HidTarget t)
    {
        if (t.AutomaticRead || t.Link != LinkKind.Receiver || t.Kind != DeviceKind.Headset)
            throw new DeviceException(Failure.PreviewDisabled);
        if (t.Protocol == HidProtocol.QuantumRadio) return QuantumStatus.Request();
        if (t.Protocol == HidProtocol.QuantumLegacy) return QuantumLegacy.Request(t);
        if (t.Protocol is HidProtocol.CloudFlight or HidProtocol.CloudAlpha2) return HyperX.RadioRequest(t);
        byte[] head = t.Protocol switch
        {
            HidProtocol.HecateRadio => [0xd0, 0x35, 0xbb, 1],
            HidProtocol.AstroBase => [2, 12, 3, 0, 6, 12],
            HidProtocol.BlkRadio => [0x55, 0x65, 1],
            // K06S may return a constant 100 to 55 65 00. Require the live 2.4G link bit.
            HidProtocol.XiberiaRadio => [0x55, 0x10, 1],
            _ => throw new DeviceException(Failure.Unsupported)
        };
        byte[] query = new byte[64];
        head.CopyTo(query, 0);
        return new(HidExchange.Output, query, 64, reply => Recognize(t.Protocol, reply.Span))
            { ExpectedReport = head[0] };
    }

    private static bool Recognize(HidProtocol id, ReadOnlySpan<byte> f) => f.Length == 64 && id switch
    {
        HidProtocol.HecateRadio => f is [0xd0, 0x35, 0xbb, 3 or 4 or 10, 0, 1, _, <= 1, ..],
        HidProtocol.BlkRadio => f is [0x55, 0x65, _, 2 or 3 or 4, ..],
        HidProtocol.XiberiaRadio => f is [0x55, 0x10, 1, _, 1, ..],
        HidProtocol.QuantumRadio => QuantumStatus.Matches(f),
        HidProtocol.AstroBase => f is [2, 12, >= 6 and <= 61, 0, 6, 0 or 12, <= 100, _, <= 1, ..],
        _ => false
    };

    internal static Observation Decode(HidTarget t, ReadOnlyMemory<byte> frame, DateTimeOffset now)
    {
        var f = frame.Span;
        if (t.Protocol == HidProtocol.QuantumLegacy) return QuantumLegacy.Decode(f, now);
        if (t.Protocol is HidProtocol.CloudFlight or HidProtocol.CloudAlpha2) return HyperX.RadioDecode(t, frame, now);
        if (!Recognize(t.Protocol, f)) return Observation.Fault(Failure.InvalidReport);
        var (level, charge) = t.Protocol switch
        {
            HidProtocol.HecateRadio => ((int)f[6], f[7] == 1 ? ChargeState.Charging : ChargeState.NotCharging),
            HidProtocol.QuantumRadio => (f[15] & 127, f[15] >= 128 ? ChargeState.Charging : ChargeState.NotCharging),
            HidProtocol.AstroBase => ((int)f[6], f[8] == 1 ? ChargeState.Charging : ChargeState.NotCharging),
            HidProtocol.BlkRadio => ((int)f[2], f[3] switch
            {
                3 => ChargeState.Charging, 4 when f[2] == 100 => ChargeState.Full,
                4 => ChargeState.Unknown, _ => ChargeState.NotCharging
            }),
            _ => (f[7] & 0x7f, ChargeState.Unknown)
        };
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        if (level == 0 || t.Protocol == HidProtocol.BlkRadio && f[3] == 4 && level != 100)
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, charge));
    }
}
