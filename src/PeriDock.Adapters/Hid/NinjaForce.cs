using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Only fixed battery and link commands are permitted. The longer report 04 is
// a descriptor fingerprint, never sent or fetched (it contains profile data).
internal static class NinjaForce
{
    private const string Sora = "Ninjutso Sora V2", Fast = "Ninjutso Sora V2 8K", Prime = "Sprime PM1";
    private const string SoraV3 = "Ninjutso Sora V3", Ten = "Ninjutso Ten / Ten Air";
    private static readonly HidShape Legacy = new(0xffa0, 1, 0, 0, 704, 1);
    private static readonly HidShape Power = new(0xff01, 1, 0, 0, 16, 2, SiblingFeature: 64);
    private static readonly ImmutableArray<string> ReceiverNames =
        [Sora, Sora + " Receiver", Sora + " Dongle", Sora + " 1K", Sora + " 1K Receiver",
         Sora + " 1K Dongle", Sora + " Receiver 1K", Sora + " Wireless Mouse",
         "Sora V2", "Sora V2 Receiver", "Sora V2 Dongle", "Sora V2 1K Receiver"];

    internal static IEnumerable<HidProfile> Profiles()
    {
        yield return Status(0xae11, Sora, LinkKind.Cable, [Sora]) with { ReviewedForAutomatic = true };
        yield return Status(0xae1c, Sora, LinkKind.Receiver, ReceiverNames) with { ReviewedForAutomatic = true };
        foreach (ushort pid in new ushort[] { 0xae8a, 0xae8c })
            yield return Status(pid, Fast, LinkKind.Receiver,
                [Fast, Fast + " Receiver", Fast + " Dongle", Sora + " Receiver 8K", Sora + " Receiver",
                 "Sora V2 8K", "Sora V2 8K Receiver", "Sora V2 8K Dongle", Sora, Sora + " Dongle",
                 "Sora V2", "Sora V2 Receiver", "Sora V2 Dongle"]);
        foreach (ushort pid in new ushort[] { 0xae12, 0xae13, 0xae14, 0xae15, 0xae16 })
            yield return Status(pid, Sora, LinkKind.Cable, [Sora, Sora + " Wired"]);
        foreach (ushort pid in new ushort[] { 0xac11, 0xac12, 0xac13 })
            yield return Status(pid, Prime, LinkKind.Cable, [Prime, Prime + " Wired"]) with { ReviewedForAutomatic = true };
        foreach (ushort pid in new ushort[] { 0xac1c, 0xad8c })
            yield return Status(pid, Prime, LinkKind.Receiver,
                [Prime, Prime + " Receiver", Prime + " Dongle", Prime + " 8K", Prime + " 8K Receiver"]);

        foreach (ushort pid in new ushort[] { 0xeb01, 0xe020, 0xea01, 0xeb02, 0xe010 })
        {
            bool v3 = pid is 0xeb02 or 0xe010;
            bool radio = pid is 0xeb01 or 0xeb02;
            string model = v3 ? SoraV3 : Ten;
            ImmutableArray<string> names = v3 ? [model, "Sora V3"] : ["Ninjutso Ten", "Ninjutso Ten Air", "Ninjutso TenAir"];
            if (radio) names = [.. names, .. names.Select(n => n + " Receiver"), .. names.Select(n => n + " Dongle")];
            yield return new(0x093a, pid, null, names, model, DeviceKind.Mouse,
                radio ? LinkKind.Receiver : LinkKind.Cable, HidProtocol.NinjaPower,
                Power, "ninja-power") { ReviewedForAutomatic = pid is 0xe010 or 0xe020 or 0xea01 };
        }
    }

    private static HidProfile Status(ushort pid, string model, LinkKind link, ImmutableArray<string> names) =>
        new(0x1915, pid, null, names, model, DeviceKind.Mouse, link, HidProtocol.NinjaStatus,
            pid is 0xae8a or 0xae8c ? Legacy with { Feature = 74 } : Legacy, "ninja-status");

    // Only current-protocol direct products with separate, documented
    // receiver PIDs. Never infer the same from a shared product string.
    internal static bool ReviewedPower(HidProfile profile) =>
        profile is { Vid: 0x093a, Revision: null, Kind: DeviceKind.Mouse, Link: LinkKind.Cable,
            Protocol: HidProtocol.NinjaPower, Companion: null, Reports: null, SecondRole: null,
            Slots: 0, StatusProduct: null, Vendor: Vendor.Other, Source: "ninja-power" } &&
        profile.Channel == Power && profile.Capabilities == (Capability.Percent | Capability.Charging) &&
        profile is ({ Pid: 0xe010, Model: SoraV3, Products: [SoraV3, "Sora V3"] } or
            { Pid: 0xe020 or 0xea01, Model: Ten, Products: ["Ninjutso Ten", "Ninjutso Ten Air", "Ninjutso TenAir"] });

    // The collection may have a second, independent 64-byte feature mailbox.
    // Never send to the sibling or use it when the 16-byte mailbox fails.
    internal static bool AutomaticPowerChannel(HidInterface channel, IReadOnlyList<HidInterface> all) =>
        channel is { Vid: 0x093a, Pid: 0xe010 or 0xe020 or 0xea01, DedicatedReport: null, DirectionalReports: null } &&
        Power.Select(all, out _) == channel;

    internal static bool ReviewedCable(HidProfile profile) =>
        profile is { Vid: 0x1915, Kind: DeviceKind.Mouse, Link: LinkKind.Cable, Protocol: HidProtocol.NinjaStatus,
            Companion: null, Reports: null, Source: "ninja-status" } && profile.Channel == Legacy &&
        (profile is { Pid: 0xae11, Model: Sora, Products: [Sora] } ||
         profile is { Pid: 0xac11 or 0xac12 or 0xac13, Model: Prime, Products: [Prime, "Sprime PM1 Wired"] });

    // Only the single-mouse 1K receiver has corroborated status-only reads.
    // Neither the 8K profile command nor the configuration report is needed.
    internal static bool ReviewedReceiver(HidProfile profile) =>
        profile is { Vid: 0x1915, Pid: 0xae1c, Revision: null, Kind: DeviceKind.Mouse, Link: LinkKind.Receiver,
            Protocol: HidProtocol.NinjaStatus, Model: Sora, Companion: null, Reports: null, SecondRole: null, Slots: 0,
            StatusProduct: null, Source: "ninja-status", Vendor: Vendor.Other } &&
        profile.Capabilities == (Capability.Percent | Capability.Charging) &&
        profile.Channel == Legacy && profile.Products.AsSpan().SequenceEqual(ReceiverNames.AsSpan());

    // Two pointer collections and an emulated keyboard belong to one mouse
    // in this exact layout. No key events participate in mouse wake hints.
    internal static bool HasDualPointerLayout(HidInterface port, IReadOnlyList<HidInterface> all)
    {
        if (all.Count != 5 || port is not { Vid: 0x1915, Interface: 1, Page: 0xffa0, Usage: 1,
                InputLength: 0, OutputLength: 0, FeatureLength: 704 } ||
            (port.Pid, port.Revision) is not ((0xae1c, 0x0200) or (0xae11, 0x0100))) return false;
        int seen = 0;
        foreach (var peer in all)
        {
            if (peer.Vid != port.Vid || peer.Pid != port.Pid || peer.Revision != port.Revision || peer.OutputLength != 0)
                return false;
            seen |= (peer.Interface, peer.Page, peer.Usage, peer.InputLength, peer.FeatureLength) switch
            {
                (0, 1, 2, 7, 0) => 1,
                (1, 1, 2, 8, 0) => 2,
                (1, 1, 6, 16, 0) => 4,
                (1, 12, 1, 3, 0) => 8,
                _ when peer == port => 16,
                _ => 0
            };
        }
        return seen == 31;
    }

    internal static StatusRequest Request(HidTarget target, StatusQuery query)
    {
        bool legacy = target.Protocol == HidProtocol.NinjaStatus;
        if (!legacy && target.AutomaticRead &&
            (query != StatusQuery.Battery || !target.AutoReadCandidate ||
                target.Link != LinkKind.Cable && !(target.InputQuery && target.RespondingToInput)))
            throw new DeviceException(Failure.Unsupported);
        int length = legacy ? 32 : 16;
        byte report = legacy ? (byte)5 : (byte)6;
        byte command = (legacy, query) switch
        {
            (true, StatusQuery.Battery) => 0x15,
            (false, StatusQuery.Battery) => 0x12,
            (false, StatusQuery.Charging) => 0x11,
            (false, StatusQuery.ReceiverLink) when target.Link == LinkKind.Receiver => 0x13,
            _ => throw new DeviceException(Failure.Unsupported)
        };
        byte[] packet = new byte[length];
        packet[0] = report;
        packet[1] = command;
        packet[4] = 1;
        // A feature mailbox can still contain the request itself. An echoed
        // frame has no status and must not count as a zero or full reading.
        return new(HidExchange.Feature, packet, length, r => IsReply(r.Span, report, command, length))
        {
            FeatureLayout = legacy ? new(report, length, 4, target.Collection.FeatureLength) : new(report, length),
            FinalFeatureDelayMs = legacy && target.Link == LinkKind.Receiver ? 150 : null,
            ProvisionalReply = legacy && target.Link == LinkKind.Receiver
                ? static reply => reply.Span[12] == 0 : null
        };
    }

    private static bool IsReply(ReadOnlySpan<byte> data, byte report, byte command, int length) =>
        data.Length == length && data[0] == report && data[1] == command &&
        // Ignore echoes even when the driver changes unrelated padding.
        // Report 6 acknowledges an actual zero with a one-byte value length.
        (report == 5 ? data[9..13].ContainsAnyExcept((byte)0) : data[6] == 1 || data[8] != 0);

    internal static Observation DecodeStatus(HidTarget target, ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!IsReply(data, 5, 0x15, 32) || data[9] > 100 || data[10] > 1 || data[11] > 1 || data[12] > 1)
            return Observation.Fault(Failure.InvalidReport);
        if (target.Link == LinkKind.Receiver && data[12] == 0)
            return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        // Neither an unconfirmed zero nor a charge flag alone implies 100%.
        if (data[9] == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        bool full = target.Model == Prime && data[11] == 1 && data[9] == 100;
        return Observation.Report(new Cell(Cell.Main, data[9], null, Origin.VendorHid, now, now,
            full ? ChargeState.Full : data[10] == 1 ? ChargeState.Charging : ChargeState.NotCharging));
    }

    internal static async Task<Observation> ReadPowerAsync(IStatusTransport transport, Endpoint endpoint,
        HidTarget target, TimeProvider clock, CancellationToken token)
    {
        async Task<int> Read(StatusQuery query, byte command, byte maximum)
        {
            token.ThrowIfCancellationRequested();
            var reply = await transport.QueryAsync(endpoint, query, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!IsReply(reply.Span, 6, command, 16) || reply.Span[8] > maximum)
                throw new DeviceException(Failure.InvalidReport);
            return reply.Span[8];
        }

        if (target.Link == LinkKind.Receiver && !(target.AutomaticRead && target.InputQuery && target.RespondingToInput) &&
            await Read(StatusQuery.ReceiverLink, 0x13, 1).ConfigureAwait(false) == 0)
            return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        var level = await Read(StatusQuery.Battery, 0x12, 100).ConfigureAwait(false);
        if (level == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        // Automatic reads have a one-command budget. The cable alone says
        // nothing about the charge state. Explicit trials can still ask.
        var charge = target.AutomaticRead ? ChargeState.Unknown :
            await Read(StatusQuery.Charging, 0x11, 1).ConfigureAwait(false) == 1 ?
                ChargeState.Charging : ChargeState.NotCharging;
        var now = clock.GetUtcNow();
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, charge));
    }
}
