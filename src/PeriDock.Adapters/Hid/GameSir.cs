using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static class GameSir
{
    internal static HidProfile[] Profiles() =>
    [
        new(0x3537, 0x103e, null, ["GameSir Tarantula Pro"], "GameSir Tarantula Pro",
            DeviceKind.Gamepad, LinkKind.Receiver, HidProtocol.GameSirInfo, new(0xffa0, 1, 64, 32, 0, 1),
            "wdm-1871", Reports: new(7, 6)),
        new(0x3537, 0x103e, null, ["GameSir NovaPro", "GameSir Super Nova"], "GameSir Super Nova",
            DeviceKind.Gamepad, LinkKind.Receiver, HidProtocol.GameSirInfo, new(0xffa0, 1, 64, 32, 0, 1),
            "wdm-2785", Reports: new(7, 6)),
        new(0x3537, 0x1098, null, ["XBOX 360 For Windows", "GameSir Nova 2", "GameSir Nova 2 Lite"],
            "GameSir Nova 系列", DeviceKind.Gamepad, LinkKind.Receiver, HidProtocol.GameSirNova,
            new(0xff7a, 1, 65, 65, 0, 2), "wdm-1169", new(1, 6, 9, 2, 0, 1), Reports: new(0, 0))
    ];

    internal static StatusRequest Request(HidProtocol protocol)
    {
        var packet = new byte[protocol == HidProtocol.GameSirInfo ? 32 : 65];
        ReadOnlySpan<byte> header = protocol switch
        {
            HidProtocol.GameSirInfo => [7, 3, 10, 1],
            HidProtocol.GameSirNova => [0, 1, 1],
            _ => throw new DeviceException(Failure.Unsupported)
        };
        header.CopyTo(packet);
        return new(HidExchange.Output, packet, packet.Length == 32 ? 64 : 65,
            data => Header(protocol, data.Span) && !data.Span.SequenceEqual(packet));
    }

    private static bool Header(HidProtocol protocol, ReadOnlySpan<byte> data) => protocol switch
    {
        // Count starts at the length field. Require the complete device info through type.
        HidProtocol.GameSirInfo => data.Length == 64 && data is [6, >= 14 and < 64, 10, 1, ..],
        // Unnumbered report, including the Windows zero prefix. Ignore unsolicited state frames.
        HidProtocol.GameSirNova => data.Length == 65 && data is [0, 1, ..],
        _ => false
    };

    internal static Observation Decode(HidProtocol protocol, ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!Header(protocol, data)) return Observation.Fault(Failure.InvalidReport);
        bool nova = protocol == HidProtocol.GameSirNova;
        // Require a populated reply. Never persist, display or derive a pairing key
        // from the address that precedes the level in these reports.
        var identity = nova ? data.Slice(2, 5) : data.Slice(7, 6);
        if (!identity.ContainsAnyExcept((byte)0) || !identity.ContainsAnyExcept(byte.MaxValue))
            return Observation.Fault(Failure.InvalidReport);
        byte level = data[nova ? 19 : 13];
        if (level == 0xff)
            return Observation.Report(new Cell(Cell.Main, null, null, Origin.VendorHid, now, now,
                ChargeState.Charging) { ChargeOnly = true });
        if (level == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, ChargeState.NotCharging));
    }
}
