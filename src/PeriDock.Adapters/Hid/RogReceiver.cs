using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// The pair table lists models, not live status and not serial numbers. Never
// query an unknown model or try another channel if the selected one fails.
internal static class RogReceiver
{
    internal static HidProfile[] Profiles() =>
    [
        Receiver(0x1ace, "ROG OMNI RECEIVER", "ROG Omni", 1500),
        Receiver(0x1ad0, "ROG SPEEDNOVA 8K RECEIVER", "ROG SpeedNova 8K", 140)
    ];

    private static HidProfile Receiver(ushort pid, string name, string label, int issue) =>
        new(0x0b05, pid, null, [name], label, DeviceKind.Receiver, LinkKind.Receiver,
            HidProtocol.RogReceiver, Port(0xff02, 1), $"wdm-{issue}", Port(0xff00, 2),
            Slots: 2, SecondRole: Port(0xff01, 3));

    private static HidShape Port(ushort page, byte report) => new(page, 1, 64, 64, 0, 2, DedicatedReport: report);

    private static string? Model(byte channel, ushort pid) => (channel, pid) switch
    {
        (2, 0x1a85) => "ROG Azoth",
        (2, 0x1c12) => "ROG Azoth 96 HE",
        (2, 0x1c24 or 0x1c25) => "ROG Azoth X",
        (2, 0x1b42) => "ROG Azoth Extreme",
        (2, 0x1cf1) => "ROG Azoth Extreme SE",
        (2, 0x1ab0) => "ROG Strix Scope II 96 Wireless",
        (2, 0x1b7a) => "ROG Strix Scope II 96 RX Wireless",
        (2, 0x1b06) => "ROG Falchion RX Low Profile",
        (2, 0x1cea) => "ROG Strix Morph 96 Wireless",
        (3, 0x1b65) => "ROG Harpe Ace Mini",
        (3, 0x1c0e) => "ROG Keris II Origin",
        (3, 0x1d4e) => "ROG Keris II Origin KJP",
        (3, 0x1a94) => "ROG Harpe Ace Aim Lab Edition",
        (3, 0x1ad7) => "ROG Strix Impact III Wireless",
        (3, 0x1a72) => "ROG Gladius III Wireless AimPoint",
        (3, 0x1a68 or 0x1a6a) => "ROG Keris Wireless AimPoint",
        (3, 0x1b1a or 0x1b18) => "ROG Keris II Ace",
        (3, 0x1b68 or 0x1b69) => "ROG Harpe Ace Extreme",
        _ => null
    };

    internal static StatusRequest Request(HidTarget target, StatusQuery query)
    {
        var channel = target.PortFor(query).DedicatedReport ?? throw new DeviceException(Failure.Unsupported);
        var packet = new byte[64];
        packet[0] = channel;
        (packet[1], packet[2]) = (channel, query) switch
        {
            (1, StatusQuery.ReceiverLink) => ((byte)0xa0, (byte)0),
            (2, StatusQuery.Battery) => ((byte)0x12, (byte)1),
            (3, StatusQuery.Battery) => ((byte)0x12, (byte)7),
            _ => throw new DeviceException(Failure.Unsupported)
        };
        return new(HidExchange.Output, packet, 64,
            input => input.Length == 64 && input.Span[0] == channel &&
                (Rejected(input.Span) || input.Span[..3].SequenceEqual(packet.AsSpan(0, 3))))
            { ExpectedReport = channel };
    }

    private static bool Rejected(ReadOnlySpan<byte> bytes) => bytes[1] == 0xff && bytes[2] == 0xaa;

    private static ushort Select(ReadOnlySpan<byte> table, byte selected)
    {
        if (Rejected(table)) throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.DeviceRejected };
        if (table[3] > 2 || table[4] != 0) throw new DeviceException(Failure.InvalidReport);
        int seen = 0;
        ushort match = 0;
        for (int i = 0; i < table[3]; i++)
        {
            var row = table.Slice(5 + i * 4, 4);
            ushort pid = BinaryPrimitives.ReadUInt16LittleEndian(row);
            byte role = row[2];
            if (pid is 0 or 0xffff || (role, row[3]) is not ((2, 4) or (3, 5)) || (seen & 1 << role) != 0)
                throw new DeviceException(Failure.InvalidReport);
            seen |= 1 << role;
            if (role == selected) match = pid;
        }
        if (table[(5 + table[3] * 4)..].ContainsAnyExcept((byte)0)) throw new DeviceException(Failure.InvalidReport);
        return match;
    }

    internal static async Task<Observation> ReadAsync(IStatusTransport io, Endpoint endpoint, HidTarget target,
        TimeProvider time, CancellationToken token)
    {
        if (!endpoint.FixedReceiverRoles || endpoint.Key.Slot is not (1 or 2) || endpoint.Key.Child != null)
            return Observation.Fault(Failure.Unsupported);
        byte role = (byte)(endpoint.Key.Slot.Value + 1);
        if (target.Companion?.DedicatedReport != role) return Observation.Fault(Failure.Unsupported);

        var pairs = await io.QueryAsync(endpoint, StatusQuery.ReceiverLink, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!Request(target, StatusQuery.ReceiverLink).IsReply(pairs)) return Observation.Fault(Failure.InvalidReport);
        var pid = Select(pairs.Span, role);
        if (pid == 0) return Observation.Fault(Failure.Unavailable);
        if (Model(role, pid) is not { } model) return Observation.Fault(Failure.Unsupported);

        var data = await io.QueryAsync(endpoint, StatusQuery.Battery, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!Request(target, StatusQuery.Battery).IsReply(data)) return Observation.Fault(Failure.InvalidReport);
        if (Rejected(data.Span)) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        int level = data.Span[role == 3 ? 5 : pid == 0x1b06 ? 11 : 6];
        if (level == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        var charge = data.Span[role == 3 ? 10 : 9] switch
        {
            0 => ChargeState.NotCharging, 1 => ChargeState.Charging, _ => ChargeState.Unknown
        };
        var now = time.GetUtcNow();
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, charge)) with
        {
            ReportedKind = role == 2 ? DeviceKind.Keyboard : DeviceKind.Mouse, ReportedModel = model
        };
    }
}
