using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static partial class CompX
{
    internal static bool ReviewedCable(HidProfile profile) =>
        (profile.Vid, profile.Pid) is (0x373b, 0x1015 or 0x10c7 or 0x11e4 or 0x1293 or 0x12a9) or
            (0x3554, 0xf50f or 0xf511 or 0xf5f6) or (0x3770, 0x0100) && DedicatedStatusLayout(profile);

    internal static bool DedicatedStatusLayout(HidProfile profile) =>
        profile.Kind == DeviceKind.Mouse && (profile.Channel == new HidShape(0xff02, 2, 17, 17, 0, 1) ||
            profile.Vid == 0x373b && profile.Pid == 0x10c7 && profile.Channel == new HidShape(0xff02, 2, 17, 17, 0, 1, 20)) &&
        profile.Companion == new HidShape(0xff04, 2, 0, 0, 8, 1) && profile.Reports is { Output: 8, Input: 8 };

    internal static StatusRequest BuildRequest(HidTarget target, StatusQuery query) => target.Protocol switch
    {
        // Recheck the single report on the actual handle, even after a hot swap.
        HidProtocol.CompX when target.AutoReadCandidate &&
            (query == StatusQuery.Battery || target.Link == LinkKind.Receiver && query == StatusQuery.ReceiverLink)
            => Request(query) with { ExpectedReport = 8 },
        HidProtocol.CompX when target.Link == LinkKind.Receiver || query == StatusQuery.Battery => Request(query),
        HidProtocol.CompXControl when target.Link == LinkKind.Receiver =>
            Request(query) with { Exchange = HidExchange.SetOutput },
        _ => throw new DeviceException(Failure.Unsupported)
    };

    internal static async Task<Observation> ReadAsync(IStatusTransport transport, Endpoint endpoint,
        HidTarget target, TimeProvider time, CancellationToken token)
    {
        if (target is { InputQuery: true, AutomaticRead: true })
        {
            if (!target.RespondingToInput) return Observation.Fault(Failure.PreviewDisabled);
            var power = await transport.QueryAsync(endpoint, StatusQuery.Battery, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return Decode(power.Span, time.GetUtcNow(), (target.Capabilities & Capability.Charging) != 0);
        }
        if (target.Link == LinkKind.Receiver)
            return (await ReadReceiverAsync(transport, endpoint, target, time, null, token).ConfigureAwait(false))!;
        token.ThrowIfCancellationRequested();
        var reply = await transport.QueryAsync(endpoint, StatusQuery.Battery, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return Decode(reply.Span, time.GetUtcNow(), (target.Capabilities & Capability.Charging) != 0);
    }

    internal static bool SupportsLinkCheck(Endpoint endpoint, HidTarget target) =>
        endpoint is { Link: LinkKind.Receiver, Kind: DeviceKind.Mouse, PreviewProtocol: false,
            ListenOnly: false, PollSensitive: false, ReceiverSlots: 0 } &&
        target is { Link: LinkKind.Receiver, Kind: DeviceKind.Mouse, Protocol: HidProtocol.CompX,
            Vendor: Vendor.Atk, RequiresPreview: false, Collection: { Vid: 0x373B, Pid: 0x1303, Revision: 0x0120 } };

    // Share one claim and one validated link reply for both normal reads and wake-up.
    // Never request the battery of a sleeping child or renew an unchanged reading's age.
    internal static async Task<Observation?> ReadReceiverAsync(IStatusTransport transport, Endpoint endpoint,
        HidTarget target, TimeProvider time, ReceiverLink? previous, CancellationToken token)
    {
        var link = await transport.QueryAsync(endpoint, StatusQuery.ReceiverLink, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (Connected(link.Span) is not { } online) throw new DeviceException(Failure.InvalidReport);
        string? binding = online && !target.RequiresPreview ? Binding(link.Span, endpoint.BusId) : null;
        ReceiverLink? current = SupportsLinkCheck(endpoint, target) ? new ReceiverLink(online, binding) : null;
        if (previous.HasValue && previous == current) return null;
        if (!online) return Observation.Fault(Failure.Disconnected, LinkState.Offline) with { RadioLink = current };
        try
        {
            var reply = await transport.QueryAsync(endpoint, StatusQuery.Battery, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return Decode(reply.Span, time.GetUtcNow(), (target.Capabilities & Capability.Charging) != 0)
                with { BindingToken = binding, RadioLink = current };
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            // The receiver already confirmed a different owner or a returning
            // radio. A failed battery exchange must not leave the old level live.
            return BatteryProtocols.ReadFailure(ex) with { RadioLink = current };
        }
    }
}
