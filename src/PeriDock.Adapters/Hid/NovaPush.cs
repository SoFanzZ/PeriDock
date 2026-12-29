using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// SteelSeries sync events are delivered on a separate vendor collection.
// The command port proves the generation, but is never opened by this path.
internal static class NovaPush
{
    internal static bool UsesSyncPort(HidProtocol protocol) =>
        protocol is HidProtocol.NovaHub or HidProtocol.Nova5 or HidProtocol.Nova7;

    internal static bool Approved(HidProtocol protocol, ushort pid, string model, HidShape command, HidShape? sync)
    {
        static bool Radio(HidShape command, HidShape? sync, int featureLength) =>
            command == new HidShape(0xffc0, 1, 65, 65, featureLength, 3) &&
            sync == new HidShape(0xff00, 1, 65, 65, 0, 5);
        return (protocol, pid, model) switch
        {
            (HidProtocol.NovaHub, 0x2270, "Arctis Nova Elite") or
            (HidProtocol.NovaHub, 0x2290, "Arctis Nova Pro Omni") =>
                command == new HidShape(0xffc0, 1, 64, 64, 1036, 3) &&
                sync == new HidShape(0xff00, 1, 64, 64, 64, 3),
            (HidProtocol.Nova5, 0x2269, "Arctis Nova 3P Wireless") or
            (HidProtocol.Nova5, 0x226d, "Arctis Nova 3X Wireless") => Radio(command, sync, 1025),
            (HidProtocol.Nova5, 0x2264, "SteelSeries Arctis Nova 5X") or
            (HidProtocol.Nova7, 0x22a1, "Arctis Nova 7") or
            (HidProtocol.Nova7, 0x22a5, "Arctis Nova 7X") or
            (HidProtocol.Nova7, 0x22a7, "Arctis Nova 7P") => Radio(command, sync, 515),
            _ => false
        };
    }

    internal static StatusRequest Listen(HidProtocol protocol)
    {
        // Link state lives only within this ordered input stream. The dock can
        // report its spare while the headset is offline. A link-up alone never
        // restores a value or extends the previous reading's lifetime.
        bool disconnected = false;
        bool Accept(ReadOnlyMemory<byte> report)
        {
            var frame = report.Span;
            if (!HasHeader(protocol, frame)) return false;
            if (frame[1] == 0xb7) return !disconnected;
            disconnected = !Connected(protocol, frame);
            return disconnected;
        }
        return new(HidExchange.Listen, [], protocol == HidProtocol.NovaHub ? 64 : 65, Accept);
    }

    // Windows includes a leading zero on the unnumbered 65-byte receivers.
    // B5 on those devices is Bluetooth, not the radio link. BB carries
    // charging on its own and cannot certify a previously reported level.
    private static bool HasHeader(HidProtocol protocol, ReadOnlySpan<byte> frame) => protocol switch
    {
        HidProtocol.NovaHub => frame.Length == 64 && frame is [7, 0xb5 or 0xb7, ..],
        HidProtocol.Nova5 or HidProtocol.Nova7 => frame.Length == 65 && frame is [0, 0xb7 or 0xb9, ..],
        _ => false
    };

    private static bool Connected(HidProtocol protocol, ReadOnlySpan<byte> frame) =>
        protocol == HidProtocol.NovaHub ? frame[4] == 8 : frame[2] == 3;

    internal static Observation Decode(HidProtocol protocol, ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (!HasHeader(protocol, frame)) return Observation.Fault(Failure.InvalidReport);
        bool hub = protocol == HidProtocol.NovaHub;
        if (frame[1] != 0xb7)
        {
            if (Connected(protocol, frame)) return Observation.Fault(Failure.InvalidReport);
            bool down = hub ? frame[4] is 1 or 2 or 4 : frame[2] <= 2;
            return down ? Observation.Fault(Failure.Disconnected, LinkState.Offline) :
                Observation.Fault(Failure.Pending, LinkState.NoResponse);
        }

        // The hub's byte 3 is a spare in the base. It must never substitute
        // for a missing or invalid headset level, regardless of charge state.
        int level = frame[2];
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        if (level == 0 || hub && frame[4] is not (2 or 4 or 8))
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charge = !hub ? ChargeState.Unknown : frame[4] switch
        {
            2 => ChargeState.Charging, 4 => ChargeState.NotCharging, _ => ChargeState.Discharging
        };
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.PassiveHid, now, now, charge));
    }
}
